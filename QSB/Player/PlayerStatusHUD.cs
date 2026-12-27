using System.Linq;
using QSB.Companion;
using QSB.Inputs;
using QSB.Localization;
using QSB.Player.TransformSync;
using QSB.ShipSync;
using QSB.Spectate;
using QSB.TriggerSync.WorldObjects;
using QSB.UI;
using QSB.Utility;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace QSB.Player;

/// <summary>
/// Unified Outer Wilds-styled HUD feedback for player status overlays:
/// invisibility / spectating status capsule, finale signal subtitles, and
/// respawn waiting notice, alongside native <see cref="NotificationManager"/> toasts.
/// </summary>
public class PlayerStatusHUD : MonoBehaviour, IAddComponentOnStart
{
	private static PlayerStatusHUD _instance;

	private GameObject _canvasObject;
	private CanvasGroup _rootGroup;

	private GameObject _statusPanel;
	private CanvasGroup _statusGroup;
	private GameObject _invisibleRow;
	private Text _invisibleStatusText;
	private OWUIKeyBadge _invisibleExitKey;
	private Text _invisibleExitLabel;

	private GameObject _spectateRow;
	private Text _spectateTargetText;
	private OWUIKeyBadge _spectatePrevKey;
	private OWUIKeyBadge _spectateNextKey;
	private Text _spectateSwitchLabel;
	private OWUIKeyBadge _spectateViewKey;
	private Text _spectateViewLabel;
	private OWUIKeyBadge _spectateExitKey;
	private Text _spectateExitLabel;
	private OWUIKeyBadge _spectateHoldKey;
	private Text _spectateHoldLabel;

	private GameObject _signalPanel;
	private CanvasGroup _signalGroup;
	private Text _signalText;

	private GameObject _deathPanel;
	private Text _deathTitleText;
	private Text _deathSubText;

	private void Awake()
	{
		_instance = this;
	}

	private void OnDestroy()
	{
		if (_instance == this)
		{
			_instance = null;
		}
		DestroyHudObjects();
	}

	public static void ResetSession()
	{
		if (_instance != null)
		{
			_instance.HideAll();
		}
	}

	/// <summary>
	/// Post a short message in the game's native HUD notification style.
	/// </summary>
	public static void Notify(string message)
	{
		var manager = NotificationManager.SharedInstance;
		if (manager == null || string.IsNullOrEmpty(message))
		{
			return;
		}

		manager.PostNotification(new NotificationData(NotificationTarget.Player, message, 3f));
	}

	private void LateUpdate()
	{
		if (!QSBCore.IsInMultiplayer)
		{
			HideAll();
			return;
		}

		EnsureBuilt();
		if (_canvasObject == null)
		{
			return;
		}

		var promptsVisible = GUIMode.AreScreenPromptsVisible() || SpectateManager.Instance?.IsRespawnSpectating == true;
		var paused = OWTime.IsPaused();

		var finale = QSBInflationTrigger.Current;
		var inFinale = finale?.FinaleStarted == true;

		UpdateStatusPanel(!paused && promptsVisible && !inFinale && !HUD.FinaleHud.Suppressed);
		UpdateSignalPanel(!paused && inFinale && !HUD.FinaleHud.Suppressed, finale);
		UpdateDeathPanel(!paused && !HelmetRadio.RadioEnvironment.IsCreditsScene(QSBSceneManager.CurrentScene) && !HUD.FinaleHud.Suppressed);

		var anyActive = _statusPanel.activeSelf || _signalPanel.activeSelf || _deathPanel.activeSelf;
		if (_canvasObject.activeSelf != anyActive)
		{
			_canvasObject.SetActive(anyActive);
		}
	}

	private void HideAll()
	{
		if (_statusPanel != null) _statusPanel.SetActive(false);
		if (_signalPanel != null) _signalPanel.SetActive(false);
		if (_deathPanel != null) _deathPanel.SetActive(false);
		if (_canvasObject != null) _canvasObject.SetActive(false);
	}

	private void DestroyHudObjects()
	{
		if (_canvasObject != null)
		{
			Destroy(_canvasObject);
			_canvasObject = null;
		}
	}

	private void UpdateStatusPanel(bool allowed)
	{
		var invisible = allowed && QSBInvisibility.IsInvisible && PlayerTransformSync.LocalInstance?.Player?.IsDead != true;
		var spectateManager = SpectateManager.Instance;
		var spectating = allowed && spectateManager != null && spectateManager.IsSpectating;

		if (!invisible && !spectating)
		{
			_statusPanel.SetActive(false);
			return;
		}

		_statusPanel.SetActive(true);
		_statusGroup.alpha = CompanionSession.Modal ? 0.4f : 1f;

		var chinese = CompanionSession.Chinese;

		_invisibleRow.SetActive(invisible);
		if (invisible)
		{
			_invisibleStatusText.text = chinese ? "隐身中" : "INVISIBLE";
			OWUIFactory.RefreshTextFont(_invisibleStatusText);
			_invisibleExitKey.SetKey(CompanionKeys.Get(Key.V));
			_invisibleExitLabel.text = chinese ? "退出" : "exit";
			OWUIFactory.RefreshTextFont(_invisibleExitLabel);
		}

		_spectateRow.SetActive(spectating);
		if (spectating)
		{
			var targetName = SpectateManager.GetDisplayName(spectateManager.SpectateTarget);
			var waiting = spectateManager.IsRespawnSpectating;
			_spectateTargetText.text = waiting
				? (chinese ? $"已死亡 · 观战：{targetName}" : $"DEAD · SPECTATING: {targetName}")
				: (chinese ? $"观战：{targetName}" : $"SPECTATING: {targetName}");
			OWUIFactory.RefreshTextFont(_spectateTargetText);

			var viewMode = spectateManager.FollowTargetView
				? (chinese ? "跟随" : "FOLLOW")
				: (chinese ? "自由" : "FREE");
			var holdMode = spectateManager.HoldToSpectate
				? (chinese ? "按住" : "HOLD")
				: (chinese ? "持续" : "TOGGLE");

			_spectatePrevKey.SetKey(CompanionKeys.Get(Key.LeftArrow));
			_spectateNextKey.SetKey(CompanionKeys.Get(Key.RightArrow));
			_spectateSwitchLabel.text = chinese ? "切换" : "switch";
			OWUIFactory.RefreshTextFont(_spectateSwitchLabel);

			_spectateViewKey.SetKey(CompanionKeys.Get(Key.T));
			_spectateViewLabel.text = chinese ? $"视角：{viewMode}" : $"view: {viewMode}";
			OWUIFactory.RefreshTextFont(_spectateViewLabel);

			_spectateExitKey.SetKey(CompanionKeys.Get(Key.B));
			_spectateExitLabel.text = waiting ? (chinese ? "返回地图" : "map") : (chinese ? "退出" : "exit");
			OWUIFactory.RefreshTextFont(_spectateExitLabel);

			_spectateHoldKey.SetKey(CompanionKeys.Get(Key.H));
			_spectateHoldLabel.text = chinese ? $"模式：{holdMode}" : $"mode: {holdMode}";
			OWUIFactory.RefreshTextFont(_spectateHoldLabel);
		}
	}

	private void UpdateSignalPanel(bool allowed, QSBInflationTrigger finale)
	{
		if (!allowed || finale == null || finale.WaitingFor <= 0)
		{
			_signalPanel.SetActive(false);
			return;
		}

		_signalPanel.SetActive(true);
		_signalGroup.alpha = .84f;
		_signalText.text = QSBInflationTrigger.Chinese
			? $"等待其余 {finale.WaitingFor} 名同伴"
			: $"WAITING FOR COMPANIONS   {finale.WaitingFor}";
		OWUIFactory.RefreshTextFont(_signalText);
	}

	private void UpdateDeathPanel(bool allowed)
	{
		if (!allowed
			|| SpectateManager.Instance?.IsRespawnSpectating == true
			|| PlayerTransformSync.LocalInstance == null
			|| ShipManager.Instance == null
			|| ShipManager.Instance.ShipCockpitUI == null
			|| QSBPlayerManager.LocalPlayer == null
			|| !QSBPlayerManager.LocalPlayer.IsDead)
		{
			_deathPanel.SetActive(false);
			return;
		}

		var secondText = ShipManager.Instance.IsShipWrecked
			? string.Format(QSBLocalization.Current.WaitingForAllToDie, QSBPlayerManager.PlayerList.Count(x => !x.IsDead))
			: QSBLocalization.Current.WaitingForRespawn;

		if (CompanionSession.Enabled && SpectateManager.OnRespawnMap && SpectateManager.HasTarget)
		{
			var hold = SpectateManager.Instance?.HoldToSpectate == true;
			var key = QSBCore.SpectateKey;
			secondText += CompanionSession.Chinese
				? $"  ·  {(hold ? "按住" : "按")} [{key}] 观战队友"
				: $"  ·  {(hold ? "Hold" : "Press")} [{key}] to spectate";
		}

		_deathPanel.SetActive(true);
		_deathTitleText.text = QSBLocalization.Current.YouAreDead;
		_deathSubText.text = secondText;
		OWUIFactory.RefreshTextFont(_deathTitleText);
		OWUIFactory.RefreshTextFont(_deathSubText);
	}

	private void EnsureBuilt()
	{
		if (_canvasObject != null)
		{
			return;
		}

		_canvasObject = OWUIFactory.CreateCanvas("QSB_PlayerStatusHUD", 40, false, out _rootGroup);
		_canvasObject.transform.SetParent(transform, false);

		BuildStatusCapsule();
		BuildSignalBanner();
		BuildDeathBanner();
		HideAll();
	}

	private void BuildStatusCapsule()
	{
		var panelRect = OWUIFactory.CreateFramedPanel(
			_canvasObject.transform,
			"StatusCapsule",
			OWUITheme.HudBackground,
			OWUITheme.BorderNormal,
			false,
			out _,
			out _);
		panelRect.anchorMin = new Vector2(0.5f, 1f);
		panelRect.anchorMax = new Vector2(0.5f, 1f);
		panelRect.pivot = new Vector2(0.5f, 1f);
		panelRect.anchoredPosition = new Vector2(0f, -16f);

		_statusGroup = panelRect.gameObject.AddComponent<CanvasGroup>();

		var vlg = panelRect.gameObject.AddComponent<VerticalLayoutGroup>();
		vlg.padding = new RectOffset(18, 18, 10, 10);
		vlg.spacing = 6f;
		vlg.childAlignment = TextAnchor.MiddleCenter;
		vlg.childControlWidth = true;
		vlg.childControlHeight = true;
		vlg.childForceExpandWidth = false;
		vlg.childForceExpandHeight = false;

		var fitter = panelRect.gameObject.AddComponent<ContentSizeFitter>();
		fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
		fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

		_statusPanel = panelRect.gameObject;

		// Row 1: Invisible
		_invisibleRow = CreateHudRow(panelRect, "InvisibleRow", OWUITheme.SignalCyan, out _invisibleStatusText);
		AddChipSeparator(_invisibleRow.transform);
		_invisibleExitKey = OWUIFactory.CreateKeyBadge(_invisibleRow.transform, Key.V, 24f);
		_invisibleExitLabel = OWUIFactory.CreateText(_invisibleRow.transform, "ExitLabel", "", 19, OWUITheme.SoftWhite);

		// Row 2: Spectate
		_spectateRow = CreateHudRow(panelRect, "SpectateRow", OWUITheme.PrimaryAmber, out _spectateTargetText);
		_spectateTargetText.color = OWUITheme.WarmGold;
		AddChipSeparator(_spectateRow.transform);
		_spectatePrevKey = OWUIFactory.CreateKeyBadge(_spectateRow.transform, Key.LeftArrow, 24f);
		_spectateNextKey = OWUIFactory.CreateKeyBadge(_spectateRow.transform, Key.RightArrow, 24f);
		_spectateSwitchLabel = OWUIFactory.CreateText(_spectateRow.transform, "SwitchLabel", "", 19, OWUITheme.SoftWhite);
		AddChipSeparator(_spectateRow.transform);
		_spectateViewKey = OWUIFactory.CreateKeyBadge(_spectateRow.transform, Key.T, 24f);
		_spectateViewLabel = OWUIFactory.CreateText(_spectateRow.transform, "ViewLabel", "", 19, OWUITheme.SoftWhite);
		AddChipSeparator(_spectateRow.transform);
		_spectateExitKey = OWUIFactory.CreateKeyBadge(_spectateRow.transform, Key.B, 24f);
		_spectateExitLabel = OWUIFactory.CreateText(_spectateRow.transform, "ExitLabel", "", 19, OWUITheme.SoftWhite);
		AddChipSeparator(_spectateRow.transform);
		_spectateHoldKey = OWUIFactory.CreateKeyBadge(_spectateRow.transform, Key.H, 24f);
		_spectateHoldLabel = OWUIFactory.CreateText(_spectateRow.transform, "HoldLabel", "", 19, OWUITheme.SoftWhite);
	}

	private static GameObject CreateHudRow(Transform parent, string name, Color indicatorColor, out Text statusLabel)
	{
		var row = OWUIFactory.CreateRect(name, parent);
		var hlg = row.gameObject.AddComponent<HorizontalLayoutGroup>();
		hlg.spacing = 8f;
		hlg.childAlignment = TextAnchor.MiddleCenter;
		hlg.childControlWidth = true;
		hlg.childControlHeight = true;
		hlg.childForceExpandWidth = false;
		hlg.childForceExpandHeight = false;

		var dotRect = OWUIFactory.CreateRect("Indicator", row);
		var dotLayout = dotRect.gameObject.AddComponent<LayoutElement>();
		dotLayout.preferredWidth = 12f;
		dotLayout.preferredHeight = 12f;
		var dotImg = dotRect.gameObject.AddComponent<Image>();
		dotImg.sprite = OWUIKeyIcons.DiamondSprite;
		dotImg.color = indicatorColor;
		dotImg.raycastTarget = false;

		statusLabel = OWUIFactory.CreateText(row, "Status", "", 20, indicatorColor, TextAnchor.MiddleLeft, FontStyle.Bold);
		return row.gameObject;
	}

	private static void AddChipSeparator(Transform parent)
	{
		var sep = OWUIFactory.CreateRect("Sep", parent);
		var layout = sep.gameObject.AddComponent<LayoutElement>();
		layout.preferredWidth = 1.5f;
		layout.preferredHeight = 18f;
		var img = sep.gameObject.AddComponent<Image>();
		img.sprite = OWUIKeyIcons.SolidSprite;
		img.color = new Color(OWUITheme.BorderSubtle.r, OWUITheme.BorderSubtle.g, OWUITheme.BorderSubtle.b, 0.65f);
		img.raycastTarget = false;
	}

	private void BuildSignalBanner()
	{
		var rect = OWUIFactory.CreateFramedPanel(
			_canvasObject.transform,
			"FinaleSignalBanner",
			OWUITheme.DialogueBackground,
			OWUITheme.BorderNormal,
			false,
			out _,
			out _);
		rect.anchorMin = new Vector2(0.5f, 0f);
		rect.anchorMax = new Vector2(0.5f, 0f);
		rect.pivot = new Vector2(0.5f, 0.5f);
		rect.anchoredPosition = new Vector2(0f, 228f);

		_signalGroup = rect.gameObject.AddComponent<CanvasGroup>();

		var hlg = rect.gameObject.AddComponent<HorizontalLayoutGroup>();
		hlg.padding = new RectOffset(28, 28, 12, 12);
		hlg.childAlignment = TextAnchor.MiddleCenter;
		hlg.childControlWidth = true;
		hlg.childControlHeight = true;
		hlg.childForceExpandWidth = false;
		hlg.childForceExpandHeight = false;

		var fitter = rect.gameObject.AddComponent<ContentSizeFitter>();
		fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
		fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

		_signalText = OWUIFactory.CreateText(rect, "SignalText", "", 24, OWUITheme.WarmGold, TextAnchor.MiddleCenter);
		var shadow = _signalText.gameObject.AddComponent<Shadow>();
		shadow.effectColor = new Color(0f, 0f, 0f, 0.8f);
		shadow.effectDistance = new Vector2(0f, -1.5f);

		_signalPanel = rect.gameObject;
	}

	private void BuildDeathBanner()
	{
		var rect = OWUIFactory.CreateFramedPanel(
			_canvasObject.transform,
			"DeathWaitBanner",
			OWUITheme.DialogueBackground,
			OWUITheme.BorderNormal,
			false,
			out _,
			out _);
		rect.anchorMin = new Vector2(0.5f, 0.5f);
		rect.anchorMax = new Vector2(0.5f, 0.5f);
		rect.pivot = new Vector2(0.5f, 0.5f);
		rect.anchoredPosition = new Vector2(0f, -210f);

		var vlg = rect.gameObject.AddComponent<VerticalLayoutGroup>();
		vlg.padding = new RectOffset(32, 32, 16, 16);
		vlg.spacing = 6f;
		vlg.childAlignment = TextAnchor.MiddleCenter;
		vlg.childControlWidth = true;
		vlg.childControlHeight = true;
		vlg.childForceExpandWidth = false;
		vlg.childForceExpandHeight = false;

		var fitter = rect.gameObject.AddComponent<ContentSizeFitter>();
		fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
		fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

		_deathTitleText = OWUIFactory.CreateText(rect, "DeathTitle", "", 28, OWUITheme.SoftWhite, TextAnchor.MiddleCenter, FontStyle.Bold);
		_deathSubText = OWUIFactory.CreateText(rect, "DeathSub", "", 22, OWUITheme.WarmGold, TextAnchor.MiddleCenter);

		_deathPanel = rect.gameObject;
	}
}
