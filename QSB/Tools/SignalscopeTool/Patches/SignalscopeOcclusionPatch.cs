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
		// Only apply overlay text rendering to the player's own Signalscope HUD/reticle.
		// ShipCockpitUI's SignalscopeUI (_isPlayerScope == false) is mounted on a 3D WorldSpace
		// cockpit monitor (_sigScopeDisplay) and must retain normal depth occlusion.
		if (__instance == null
			|| !__instance._isPlayerScope
			|| !__instance.IsActivated())
		{
			return;
		}

		if (__instance._signalscopeCanvas != null
			&& __instance._signalscopeCanvas.renderMode != RenderMode.ScreenSpaceOverlay
			&& __instance.GetComponentInParent<HUDCamera>() == null)
		{
			var fix = __instance.gameObject.GetComponent<SignalscopeOverlayTextFix>();
			if (fix == null)
			{
				fix = __instance.gameObject.AddComponent<SignalscopeOverlayTextFix>();
			}

			fix.Apply(__instance);
		}

		// Decouple reticle distance text from _nonHudSignalscopeUI so helmet-on unzoomed mode
		// (where __instance is _hudSignalscopeUI under HUDCamera) still protects reticleCtrl._scopeDistanceText.
		if (reticleCtrl != null
			&& reticleCtrl._canvas != null
			&& reticleCtrl._canvas.renderMode != RenderMode.ScreenSpaceOverlay
			&& reticleCtrl.GetComponentInParent<HUDCamera>() == null)
		{
			var reticleFix = reticleCtrl.gameObject.GetComponent<SignalscopeReticleOverlayTextFix>();
			if (reticleFix == null)
			{
				reticleFix = reticleCtrl.gameObject.AddComponent<SignalscopeReticleOverlayTextFix>();
			}

			reticleFix.Apply(reticleCtrl);
		}
	}

	private abstract class OverlayTextFixBase : MonoBehaviour
	{
		private const string OverlayShaderName = "GUI/Text Shader";

		private readonly List<Text> _trackedTexts = new();
		private readonly HashSet<Text> _trackedSet = new();
		private Material _overlayTextMaterial;
		private bool _logged;

		protected abstract bool IsTargetActive();
		protected abstract Canvas TargetCanvas { get; }

		protected void Track(Text text)
		{
			if (text == null || !_trackedSet.Add(text))
			{
				return;
			}

			_trackedTexts.Add(text);
		}

		private void LateUpdate()
		{
			if (!IsTargetActive())
			{
				return;
			}

			ReapplyAll();
		}

		protected void ReapplyAll()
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
						var canvas = TargetCanvas;
						var renderMode = canvas != null
							? canvas.renderMode.ToString()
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

	private sealed class SignalscopeOverlayTextFix : OverlayTextFixBase
	{
		private SignalscopeUI _ui;

		protected override Canvas TargetCanvas => _ui != null ? _ui._signalscopeCanvas : null;

		protected override bool IsTargetActive() => _ui != null && _ui.IsActivated();

		public void Apply(SignalscopeUI ui)
		{
			_ui = ui;
			Track(ui._signalscopeLabel);
			Track(ui._distanceLabel);
			ReapplyAll();
		}
	}

	private sealed class SignalscopeReticleOverlayTextFix : OverlayTextFixBase
	{
		private SignalscopeReticleController _reticle;

		protected override Canvas TargetCanvas => _reticle != null ? _reticle._canvas : null;

		protected override bool IsTargetActive() =>
			_reticle != null && _reticle._canvas != null && _reticle._canvas.enabled;

		public void Apply(SignalscopeReticleController reticleCtrl)
		{
			_reticle = reticleCtrl;
			Track(reticleCtrl._scopeDistanceText);
			ReapplyAll();
		}
	}
}
