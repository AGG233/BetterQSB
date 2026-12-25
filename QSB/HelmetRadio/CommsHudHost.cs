using QSB.UI;
using UnityEngine;
using UnityEngine.UI;

namespace QSB.HelmetRadio;

/// <summary>
/// Shared HUD canvas hosting both the compact radio status card and the traveler
/// comms / SOS readout inside a single vertical stack so they never overlap.
/// </summary>
internal static class CommsHudHost
{
	private static GameObject _canvasObject;
	private static RectTransform _topLeftColumn;
	private static RectTransform _topCenterSlot;

	public static RectTransform TopLeftColumn
	{
		get
		{
			EnsureBuilt();
			return _topLeftColumn;
		}
	}

	public static RectTransform TopCenterSlot
	{
		get
		{
			EnsureBuilt();
			return _topCenterSlot;
		}
	}

	private static void EnsureBuilt()
	{
		if (_canvasObject != null)
		{
			return;
		}

		_canvasObject = OWUIFactory.CreateCanvas("QSB_CommsHUD", 35, false, out _);
		Object.DontDestroyOnLoad(_canvasObject);

		_topLeftColumn = OWUIFactory.CreateRect("TopLeftCommsStack", _canvasObject.transform);
		_topLeftColumn.anchorMin = new Vector2(0f, 1f);
		_topLeftColumn.anchorMax = new Vector2(0f, 1f);
		_topLeftColumn.pivot = new Vector2(0f, 1f);
		_topLeftColumn.anchoredPosition = new Vector2(22f, -18f);

		var vlg = _topLeftColumn.gameObject.AddComponent<VerticalLayoutGroup>();
		vlg.spacing = 10f;
		vlg.childAlignment = TextAnchor.UpperLeft;
		vlg.childControlWidth = true;
		vlg.childControlHeight = true;
		vlg.childForceExpandWidth = false;
		vlg.childForceExpandHeight = false;

		var fitter = _topLeftColumn.gameObject.AddComponent<ContentSizeFitter>();
		fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
		fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

		_topCenterSlot = OWUIFactory.CreateRect("TopCenterCommsOverlay", _canvasObject.transform);
		_topCenterSlot.anchorMin = new Vector2(0.5f, 1f);
		_topCenterSlot.anchorMax = new Vector2(0.5f, 1f);
		_topCenterSlot.pivot = new Vector2(0.5f, 1f);
		_topCenterSlot.anchoredPosition = new Vector2(0f, -18f);

		var centerVlg = _topCenterSlot.gameObject.AddComponent<VerticalLayoutGroup>();
		centerVlg.childAlignment = TextAnchor.UpperCenter;
		centerVlg.childControlWidth = true;
		centerVlg.childControlHeight = true;
		centerVlg.childForceExpandWidth = false;
		centerVlg.childForceExpandHeight = false;

		var centerFitter = _topCenterSlot.gameObject.AddComponent<ContentSizeFitter>();
		centerFitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
		centerFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
	}

	public static void Reset()
	{
		if (_canvasObject != null)
		{
			Object.Destroy(_canvasObject);
			_canvasObject = null;
			_topLeftColumn = null;
			_topCenterSlot = null;
		}
	}
}
