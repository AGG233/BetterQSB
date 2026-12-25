using QSB.Utility;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace QSB.PlayerBodySetup.Remote;

[UsedInUnityProject]
public class QSBDitheringAnimator : MonoBehaviour
{
	public bool FullyVisible => !enabled && OWMath.ApproxEquals(_visibleFraction, 1);
	public bool FullyInvisible => !enabled && OWMath.ApproxEquals(_visibleFraction, 0);

	private List<Renderer> _hiddenByInvisibility;
	private float _visibleTarget = 1;
	private float _visibleFraction = 1;
	private float _fadeRate;
	private (OWRenderer Renderer, bool UpdateShadows)[] _renderers;

	private void Awake()
	{
		CacheRenderers();
		enabled = false;
	}

	private void CacheRenderers()
	{
		_renderers ??= GetComponentsInChildren<Renderer>(true)
			.Select(x => (x.gameObject.GetAddComponent<OWRenderer>(), x.shadowCastingMode != ShadowCastingMode.Off))
			.ToArray();
	}

	// Keep the body hidden even when a tool or helmet runs its own fade.
	// Use the prefab renderers captured in Awake so carried world items are unaffected.
	public void SetInvisible(bool invisible)
	{
		if (invisible && _hiddenByInvisibility == null)
		{
			CacheRenderers();
			_hiddenByInvisibility = new List<Renderer>();
			foreach (var (owRenderer, _) in _renderers)
			{
				var renderer = owRenderer != null ? owRenderer.GetRenderer() : null;
				if (renderer != null && !renderer.forceRenderingOff)
				{
					_hiddenByInvisibility.Add(renderer);
					renderer.forceRenderingOff = true;
				}
			}
		}
		else if (!invisible && _hiddenByInvisibility != null)
		{
			foreach (var renderer in _hiddenByInvisibility)
			{
				if (renderer != null)
				{
					renderer.forceRenderingOff = false;
				}
			}
			_hiddenByInvisibility = null;
		}
	}

	public void SetVisible(bool visible, float seconds = 0)
	{
		var visibleTarget = visible ? 1 : 0;
		if (OWMath.ApproxEquals(visibleTarget, _visibleTarget) && (!enabled || seconds != 0))
		{
			return;
		}

		_visibleTarget = visibleTarget;
		if (seconds != 0)
		{
			_fadeRate = 1 / seconds;
			enabled = true;
		}
		else
		{
			// An immediate override cancels any in-progress fade before shadow and HUD checks.
			enabled = false;
			_visibleFraction = _visibleTarget;
			UpdateRenderers();
		}
	}

	private void Update()
	{
		_visibleFraction = Mathf.MoveTowards(_visibleFraction, _visibleTarget, _fadeRate * Time.deltaTime);
		if (OWMath.ApproxEquals(_visibleFraction, _visibleTarget))
		{
			_visibleFraction = _visibleTarget;
			enabled = false;
		}

		UpdateRenderers();
	}

	private void UpdateRenderers()
	{
		CacheRenderers();

		foreach (var (renderer, updateShadows) in _renderers)
		{
			if (renderer == null)
			{
				continue;
			}

			renderer.SetDitherFade(1 - _visibleFraction);
			if (updateShadows)
			{
				renderer._renderer.shadowCastingMode = FullyVisible ? ShadowCastingMode.On : ShadowCastingMode.Off;
			}
		}
	}
}