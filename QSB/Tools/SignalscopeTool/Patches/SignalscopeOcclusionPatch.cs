using System.Collections.Generic;
using HarmonyLib;
using QSB.Patches;
using QSB.Utility;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace QSB.Tools.SignalscopeTool.Patches;

/// <summary>
/// Prevents the player's non-HUD Signalscope text (frequency/channel label,
/// distance readout, and reticle distance text) from being depth-occluded by nearby
/// 3D world geometry. Mods such as OuterWildFixFont swap the font and reset
/// <c>text.material = null</c>, causing Unity's Canvas renderer on non-overlay canvases
/// to fall back to <c>UI/Default</c> with <c>ZTest LEqual</c>. Assigning a dedicated
/// <c>GUI/Text Shader</c> material (hardcoded <c>ZTest Always</c>) preserves the
/// original layout, font, and rich text colors without occlusion.
/// </summary>
[HarmonyPatch]
public class SignalscopeOcclusionPatch : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnModStart;

	[HarmonyPostfix]
	[HarmonyPriority(Priority.Last)]
	[HarmonyPatch(typeof(SignalscopeUI), nameof(SignalscopeUI.Activate))]
	public static void SignalscopeUI_Activate(SignalscopeUI __instance, SignalscopeReticleController reticleCtrl)
	{
		if (__instance == null
			|| !__instance._isPlayerScope
			|| !__instance.IsActivated()
			|| __instance._signalscopeCanvas == null
			|| __instance._signalscopeCanvas.renderMode == RenderMode.ScreenSpaceOverlay
			|| __instance.GetComponentInParent<HUDCamera>() != null)
		{
			return;
		}

		var fix = __instance.gameObject.GetComponent<SignalscopeOverlayTextFix>();
		if (fix == null)
		{
			fix = __instance.gameObject.AddComponent<SignalscopeOverlayTextFix>();
		}

		fix.Apply(__instance, reticleCtrl);
	}

	private sealed class SignalscopeOverlayTextFix : MonoBehaviour
	{
		private const string OverlayShaderName = "GUI/Text Shader";

		private SignalscopeUI _ui;
		private readonly List<Text> _trackedTexts = new();
		private readonly HashSet<Text> _trackedSet = new();
		private Material _overlayTextMaterial;
		private bool _logged;

		public void Apply(SignalscopeUI ui, SignalscopeReticleController reticleCtrl)
		{
			_ui = ui;

			Track(ui._signalscopeLabel);
			Track(ui._distanceLabel);

			if (reticleCtrl != null
				&& reticleCtrl._canvas != null
				&& reticleCtrl._canvas.renderMode != RenderMode.ScreenSpaceOverlay
				&& reticleCtrl.GetComponentInParent<HUDCamera>() == null)
			{
				Track(reticleCtrl._scopeDistanceText);
			}

			ReapplyAll();
		}

		private void Track(Text text)
		{
			if (text == null || !_trackedSet.Add(text))
			{
				return;
			}

			_trackedTexts.Add(text);
		}

		private void LateUpdate()
		{
			if (_ui == null || !_ui.IsActivated())
			{
				return;
			}

			ReapplyAll();
		}

		private void ReapplyAll()
		{
			for (var i = 0; i < _trackedTexts.Count; i++)
			{
				var text = _trackedTexts[i];
				if (text == null)
				{
					continue;
				}

				if (!EnsureMaterial(text))
				{
					continue;
				}

				if (text.material != _overlayTextMaterial)
				{
					if (!_logged)
					{
						_logged = true;
						var renderMode = _ui != null && _ui._signalscopeCanvas != null
							? _ui._signalscopeCanvas.renderMode.ToString()
							: "<null>";
						var origMat = text.material;
						var origMatName = origMat != null ? origMat.name : "<null>";
						var origShaderName = origMat != null && origMat.shader != null ? origMat.shader.name : "<null>";
						var appliedShaderName = _overlayTextMaterial.shader != null ? _overlayTextMaterial.shader.name : "<null>";
						DebugLog.DebugWrite(
							$"SignalscopeOcclusionPatch applied overlay text material on '{text.name}' "
							+ $"(canvasRenderMode={renderMode}, origMat={origMatName}, origShader={origShaderName}, "
							+ $"appliedShader={appliedShaderName}, renderQueue={_overlayTextMaterial.renderQueue}).");
					}

					text.material = _overlayTextMaterial;
				}
			}
		}

		private bool EnsureMaterial(Text sample)
		{
			if (_overlayTextMaterial != null)
			{
				return true;
			}

			var shader = Shader.Find(OverlayShaderName);
			if (shader == null && sample != null && sample.font != null && sample.font.material != null)
			{
				shader = sample.font.material.shader;
			}

			if (shader == null)
			{
				return false;
			}

			_overlayTextMaterial = new Material(shader)
			{
				name = "QSB_SignalscopeOverlayText",
				color = Color.white,
				renderQueue = (int)RenderQueue.Overlay,
				hideFlags = HideFlags.HideAndDontSave
			};

			return true;
		}

		private void OnDestroy()
		{
			if (_overlayTextMaterial != null)
			{
				for (var i = 0; i < _trackedTexts.Count; i++)
				{
					var text = _trackedTexts[i];
					if (text != null && text.material == _overlayTextMaterial)
					{
						text.material = null;
					}
				}

				Destroy(_overlayTextMaterial);
				_overlayTextMaterial = null;
			}

			_trackedTexts.Clear();
			_trackedSet.Clear();
		}
	}
}
