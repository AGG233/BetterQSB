using QSB.Companion;
using QSB.Inputs;
using QSB.Player;
using QSB.UI;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace QSB.HelmetRadio;

/// <summary>
/// Local-only radio preferences (never synchronized) and the Outer Wilds-styled
/// uGUI settings modal & compact comms status HUD.
/// </summary>
public static class RadioSettings
{
	public const float MinGain = 0.25f;
	public const float MaxGain = 3f;
	public const float MaxVolume = 1.5f;
	public const float MaxThreshold = 0.2f;

	private const string KeyDevice = "QSB.HelmetRadio.Device";
	private const string KeyVolume = "QSB.HelmetRadio.Volume";
	private const string KeyGain = "QSB.HelmetRadio.Gain";
	private const string KeyThreshold = "QSB.HelmetRadio.Threshold";
	private const string KeyMuted = "QSB.HelmetRadio.Muted";
	private const string KeyMutedNames = "QSB.HelmetRadio.MutedNames";
	private const string KeyPushOnly = "QSB.HelmetRadio.PushOnly";

	public static bool PushOnly { get; private set; }
	public static void ClearPlayerMutes() => _mutedPlayers.Clear();
	private static bool _loaded;
	private static bool _dirty;
	private static string _deviceName = string.Empty;
	private static float _volume = 1f;
	private static float _gain = 1f;
	private static float _threshold;
	private static bool _muted;
	private static readonly HashSet<uint> _mutedPlayers = new();
	private static readonly HashSet<string> _mutedNames = new(StringComparer.OrdinalIgnoreCase);

	// Compact HUD card
	private static GameObject _hudCard;
	private static Image _hudAccentBar;
	private static Image _hudBorder;
	private static Text _hudStatusText;
	private static OWUIKeyBadge _hudMicBadge;
	private static Text _hudMicLabel;
	private static OWUIKeyBadge _hudSettingsBadge;
	private static Text _hudSettingsLabel;
	private static GameObject _hudPrivateGroup;
	private static OWUIKeyBadge _hudPrivateBadge;
	private static Text _hudPrivateLabel;

	// Modal Settings Panel
	private static GameObject _panelCanvas;
	private static GameObject _fallbackEventSystem;
	private static Text _panelTitle;
	private static Text _deviceHeaderLabel;
	private static OWUIButtonRefs _prevDeviceBtn;
	private static OWUIButtonRefs _nextDeviceBtn;
	private static Text _deviceValueText;
	private static Text _noDeviceNotice;

	private static Text _volumeLabel;
	private static Slider _volumeSlider;
	private static Text _volumeValueText;

	private static Text _gainLabel;
	private static Slider _gainSlider;
	private static Text _gainValueText;

	private static Text _thresholdLabel;
	private static Slider _thresholdSlider;
	private static Text _thresholdValueText;
	private static Text _thresholdHint;

	private static OWUIButtonRefs _muteBtn;
	private static OWUIButtonRefs _modeBtn;

	private static Text _micTestLabel;
	private static Text _micTestDbText;
	private static Text _micTestMutedText;
	private static RectTransform _micLevelFill;
	private static Image _micLevelFillImage;
	private static RectTransform _micGateMarker;
	private static Text _micTestHint;

	private static Text _playerMuteHeader;
	private static Text _noPlayersLabel;
	private static OWUIScrollViewRefs _playerScroll;
	private static readonly List<PlayerMuteRow> _playerRows = new();
	private static string _lastPlayerSignature;

	private static OWUIButtonRefs _closeBtn;
	private static OWUIButtonRefs _defaultsBtn;
	private static bool _syncingUi;

	private sealed class PlayerMuteRow
	{
		public GameObject Root;
		public Text NameText;
		public OWUIButtonRefs Button;
		public uint PlayerId;
	}

	public static string DeviceName { get { EnsureLoaded(); return _deviceName; } }
	public static float Volume { get { EnsureLoaded(); return _volume; } }
	public static float Gain { get { EnsureLoaded(); return _gain; } }
	/// <summary>0 means automatic sensitivity; otherwise an absolute linear RMS gate.</summary>
	public static float Threshold { get { EnsureLoaded(); return _threshold; } }
	public static bool Muted { get { EnsureLoaded(); return _muted; } }

	public static void EnsureLoaded()
	{
		if (_loaded)
		{
			return;
		}

		_loaded = true;
		_deviceName = PlayerPrefs.GetString(KeyDevice, string.Empty) ?? string.Empty;
		_volume = Mathf.Clamp(PlayerPrefs.GetFloat(KeyVolume, 1f), 0f, MaxVolume);
		_gain = Mathf.Clamp(PlayerPrefs.GetFloat(KeyGain, 1f), MinGain, MaxGain);
		var threshold = PlayerPrefs.GetFloat(KeyThreshold, 0f);
		_threshold = threshold < 0.0005f ? 0f : Mathf.Clamp(threshold, 0f, MaxThreshold);
		_muted = PlayerPrefs.GetInt(KeyMuted, 1) == 1;
		PushOnly = PlayerPrefs.GetInt(KeyPushOnly, 0) == 1;

		_mutedPlayers.Clear();
		_mutedNames.Clear();
		var savedNames = PlayerPrefs.GetString(KeyMutedNames, string.Empty);
		if (!string.IsNullOrEmpty(savedNames))
		{
			foreach (var part in savedNames.Split('|'))
			{
				if (part.Length == 0)
				{
					continue;
				}

				try
				{
					var name = Encoding.UTF8.GetString(Convert.FromBase64String(part));
					if (!string.IsNullOrEmpty(name))
					{
						_mutedNames.Add(name);
					}
				}
				catch (FormatException)
				{
					// Ignore a corrupt preference entry instead of failing the whole panel.
				}
			}
		}
	}

	public static void SetDevice(string device)
	{
		EnsureLoaded();
		_deviceName = device ?? string.Empty;
		PlayerPrefs.SetString(KeyDevice, _deviceName);
		Save();
	}

	public static void SetVolume(float value)
	{
		EnsureLoaded();
		_volume = Mathf.Clamp(value, 0f, MaxVolume);
		PlayerPrefs.SetFloat(KeyVolume, _volume);
		_dirty = true;
	}

	public static void SetGain(float value)
	{
		EnsureLoaded();
		_gain = Mathf.Clamp(value, MinGain, MaxGain);
		PlayerPrefs.SetFloat(KeyGain, _gain);
		_dirty = true;
	}

	public static void SetThreshold(float value)
	{
		EnsureLoaded();
		_threshold = value < 0.0005f ? 0f : Mathf.Clamp(value, 0f, MaxThreshold);
		PlayerPrefs.SetFloat(KeyThreshold, _threshold);
		_dirty = true;
	}

	public static void ToggleMuted()
	{
		EnsureLoaded();
		_muted = !_muted;
		PlayerPrefs.SetInt(KeyMuted, _muted ? 1 : 0);
		Save();
	}

	public static bool IsPlayerMuted(uint playerId)
	{
		EnsureLoaded();
		if (playerId == 0)
		{
			return false;
		}

		if (_mutedPlayers.Contains(playerId))
		{
			return true;
		}

		if (_mutedNames.Count > 0 && QSBPlayerManager.PlayerExists(playerId))
		{
			var name = QSBPlayerManager.GetPlayer(playerId)?.Name;
			return !string.IsNullOrEmpty(name) && _mutedNames.Contains(name);
		}

		return false;
	}

	public static void TogglePlayerMute(uint playerId)
	{
		EnsureLoaded();
		if (playerId == 0)
		{
			return;
		}

		var wasMuted = IsPlayerMuted(playerId);
		var name = QSBPlayerManager.PlayerExists(playerId) ? QSBPlayerManager.GetPlayer(playerId)?.Name : null;
		if (wasMuted)
		{
			_mutedPlayers.Remove(playerId);
			if (!string.IsNullOrEmpty(name))
			{
				_mutedNames.Remove(name);
			}
		}
		else
		{
			_mutedPlayers.Add(playerId);
			if (!string.IsNullOrEmpty(name))
			{
				_mutedNames.Add(name);
			}
		}

		SaveMutedNames();
		Save();
	}

	public static void ResetDefaults()
	{
		EnsureLoaded();
		_deviceName = string.Empty;
		_volume = 1f;
		_gain = 1f;
		_threshold = 0f;
		_muted = true;
		_mutedPlayers.Clear();
		_mutedNames.Clear();
		PlayerPrefs.SetString(KeyDevice, _deviceName);
		PlayerPrefs.SetFloat(KeyVolume, _volume);
		PlayerPrefs.SetFloat(KeyGain, _gain);
		PlayerPrefs.SetFloat(KeyThreshold, _threshold);
		PlayerPrefs.SetInt(KeyMuted, 1);
		PushOnly = false;
		PlayerPrefs.SetInt(KeyPushOnly, 0);
		PlayerPrefs.DeleteKey("QSB.HelmetRadio.MutedPlayers");
		SaveMutedNames();
		Save();
		OWUITheme.PlayReset();
	}

	public static void Save()
	{
		if (!_loaded)
		{
			return;
		}

		PlayerPrefs.Save();
		_dirty = false;
	}

	private static void SaveMutedNames()
	{
		var names = new List<string>(_mutedNames);
		names.Sort(StringComparer.Ordinal);
		var builder = new StringBuilder();
		for (var i = 0; i < names.Count; i++)
		{
			if (i > 0)
			{
				builder.Append('|');
			}

			builder.Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(names[i])));
		}

		PlayerPrefs.SetString(KeyMutedNames, builder.ToString());
	}

	private static string T(string english, string chinese) => CompanionSession.Chinese ? chinese : english;

	private static string KeyName(Key key) => key.ToString();

	#region HUD Card

	public static void HideHud()
	{
		if (_hudCard != null)
		{
			_hudCard.SetActive(false);
		}
	}

	public static void TickHud()
	{
		if (!HelmetRadioManager.RadioAvailable || HelmetRadioManager.MenuOpen || CompanionSession.BlockShortcuts
			|| !GUIMode.AreScreenPromptsVisible()
			|| OWTime.IsPaused()
			|| OWInput.IsInputMode(InputMode.None | InputMode.Menu | InputMode.Map
				| InputMode.KeyboardInput | InputMode.Dialogue | InputMode.ShipComputer | InputMode.Rebinding))
		{
			HideHud();
			return;
		}

		EnsureHudBuilt();
		_hudCard.SetActive(true);

		var privateChannel = HelmetRadioManager.PrivateChannel;
		var transmitting = HelmetRadioManager.Transmitting;
		var status = T("RADIO", "无线电") + " · " + (privateChannel ? T("PRIVATE", "私有频道") : T("PUBLIC", "公共频道"));
		if (Muted)
		{
			status += " · " + T("MUTED", "已静音");
		}
		if (transmitting)
		{
			status += " · " + T("TX", "发射中");
		}

		Color accent;
		if (transmitting && !Muted)
		{
			accent = OWUITheme.LiveGreen;
		}
		else if (Muted)
		{
			accent = OWUITheme.AlertRed;
		}
		else if (privateChannel)
		{
			accent = OWUITheme.PrivateMagenta;
		}
		else
		{
			accent = OWUITheme.SignalCyan;
		}

		_hudAccentBar.color = accent;
		_hudBorder.color = new Color(accent.r, accent.g, accent.b, 0.55f);
		_hudStatusText.color = accent;
		_hudStatusText.text = status;
		OWUIFactory.RefreshTextFont(_hudStatusText);

		_hudMicBadge.SetKey(CompanionKeys.Get(Key.F8));
		_hudMicLabel.text = T("mic", "麦克风");
		OWUIFactory.RefreshTextFont(_hudMicLabel);

		_hudSettingsBadge.SetKey(CompanionKeys.Get(Key.F9));
		_hudSettingsLabel.text = T("settings", "设置");
		OWUIFactory.RefreshTextFont(_hudSettingsLabel);

		var showPrivate = CompanionSession.Enabled;
		_hudPrivateGroup.SetActive(showPrivate);
		if (showPrivate)
		{
			_hudPrivateBadge.SetKey(CompanionKeys.Get(Key.LeftAlt));
			_hudPrivateLabel.text = T("private", "私有");
			OWUIFactory.RefreshTextFont(_hudPrivateLabel);
		}
	}

	private static void EnsureHudBuilt()
	{
		if (_hudCard != null)
		{
			return;
		}

		var rect = OWUIFactory.CreateFramedPanel(
			CommsHudHost.TopLeftColumn,
			"RadioStatusCard",
			OWUITheme.HudBackground,
			OWUITheme.BorderNormal,
			false,
			out _,
			out _hudBorder);
		rect.transform.SetAsFirstSibling();

		var hlg = rect.gameObject.AddComponent<HorizontalLayoutGroup>();
		hlg.padding = new RectOffset(0, 14, 0, 0);
		hlg.spacing = 10f;
		hlg.childAlignment = TextAnchor.MiddleLeft;
		hlg.childControlWidth = true;
		hlg.childControlHeight = true;
		hlg.childForceExpandWidth = false;
		hlg.childForceExpandHeight = true;

		var fitter = rect.gameObject.AddComponent<ContentSizeFitter>();
		fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
		fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

		var barRect = OWUIFactory.CreateRect("AccentBar", rect);
		var barLayout = barRect.gameObject.AddComponent<LayoutElement>();
		barLayout.preferredWidth = 4f;
		barLayout.minWidth = 4f;
		_hudAccentBar = barRect.gameObject.AddComponent<Image>();
		_hudAccentBar.sprite = OWUIKeyIcons.SolidSprite;
		_hudAccentBar.raycastTarget = false;

		var col = OWUIFactory.CreateRect("Content", rect);
		var vlg = col.gameObject.AddComponent<VerticalLayoutGroup>();
		vlg.padding = new RectOffset(0, 0, 8, 8);
		vlg.spacing = 5f;
		vlg.childAlignment = TextAnchor.UpperLeft;
		vlg.childControlWidth = true;
		vlg.childControlHeight = true;
		vlg.childForceExpandWidth = false;
		vlg.childForceExpandHeight = false;

		_hudStatusText = OWUIFactory.CreateText(col, "Status", "", 19, OWUITheme.SignalCyan, TextAnchor.MiddleLeft, FontStyle.Bold);

		var hintsRow = OWUIFactory.CreateRect("Hints", col);
		var hintsHlg = hintsRow.gameObject.AddComponent<HorizontalLayoutGroup>();
		hintsHlg.spacing = 6f;
		hintsHlg.childAlignment = TextAnchor.MiddleLeft;
		hintsHlg.childControlWidth = true;
		hintsHlg.childControlHeight = true;
		hintsHlg.childForceExpandWidth = false;
		hintsHlg.childForceExpandHeight = false;

		_hudMicBadge = OWUIFactory.CreateKeyBadge(hintsRow, Key.F8, 20f);
		_hudMicLabel = OWUIFactory.CreateText(hintsRow, "MicLabel", "", 16, OWUITheme.MutedText);

		AddHudSpacer(hintsRow);
		_hudSettingsBadge = OWUIFactory.CreateKeyBadge(hintsRow, Key.F9, 20f);
		_hudSettingsLabel = OWUIFactory.CreateText(hintsRow, "SettingsLabel", "", 16, OWUITheme.MutedText);

		_hudPrivateGroup = OWUIFactory.CreateRect("PrivateHint", hintsRow).gameObject;
		var privHlg = _hudPrivateGroup.AddComponent<HorizontalLayoutGroup>();
		privHlg.spacing = 6f;
		privHlg.childAlignment = TextAnchor.MiddleLeft;
		privHlg.childControlWidth = true;
		privHlg.childControlHeight = true;
		privHlg.childForceExpandWidth = false;
		privHlg.childForceExpandHeight = false;

		AddHudSpacer(_hudPrivateGroup.transform);
		_hudPrivateBadge = OWUIFactory.CreateKeyBadge(_hudPrivateGroup.transform, Key.LeftAlt, 20f);
		_hudPrivateLabel = OWUIFactory.CreateText(_hudPrivateGroup.transform, "PrivateLabel", "", 16, OWUITheme.MutedText);

		_hudCard = rect.gameObject;
	}

	private static void AddHudSpacer(Transform parent)
	{
		var sp = OWUIFactory.CreateRect("Spacer", parent);
		var le = sp.gameObject.AddComponent<LayoutElement>();
		le.preferredWidth = 6f;
	}

	#endregion

	#region Settings Panel

	public static void ShowPanel()
	{
		EnsureLoaded();
		EnsurePanelBuilt();
		if (_fallbackEventSystem == null)
		{
			_fallbackEventSystem = OWUIFactory.EnsureFallbackEventSystemIfMissing();
		}
		_lastPlayerSignature = null;
		_panelCanvas.SetActive(true);
		TickPanel();
		OWUIFactory.SelectFirst(_prevDeviceBtn?.Button);
	}

	public static void HidePanel()
	{
		if (_dirty)
		{
			Save();
		}
		if (_panelCanvas != null)
		{
			_panelCanvas.SetActive(false);
		}
		if (_fallbackEventSystem != null)
		{
			UnityEngine.Object.Destroy(_fallbackEventSystem);
			_fallbackEventSystem = null;
		}
	}

	public static void DestroyUI()
	{
		HideHud();
		if (_hudCard != null)
		{
			UnityEngine.Object.Destroy(_hudCard);
			_hudCard = null;
		}
		if (_panelCanvas != null)
		{
			UnityEngine.Object.Destroy(_panelCanvas);
			_panelCanvas = null;
		}
		if (_fallbackEventSystem != null)
		{
			UnityEngine.Object.Destroy(_fallbackEventSystem);
			_fallbackEventSystem = null;
		}
		_playerRows.Clear();
		_lastPlayerSignature = null;
	}

	public static void TickPanel()
	{
		if (_panelCanvas == null || !_panelCanvas.activeSelf)
		{
			return;
		}

		EnsureLoaded();
		_syncingUi = true;
		try
		{
			_panelTitle.text = T("HELMET RADIO", "头盔无线电");
			OWUIFactory.RefreshTextFont(_panelTitle);

			_deviceHeaderLabel.text = T("Input device", "输入设备");
			OWUIFactory.RefreshTextFont(_deviceHeaderLabel);

			var devices = HelmetRadioManager.Devices ?? Array.Empty<string>();
			string display;
			if (string.IsNullOrEmpty(DeviceName))
			{
				display = T("System default", "系统默认");
				if (devices.Length > 0)
				{
					display += " (" + Shorten(devices[0], 30) + ")";
				}
			}
			else
			{
				display = Shorten(DeviceName, 38);
			}
			_deviceValueText.text = display;
			OWUIFactory.RefreshTextFont(_deviceValueText);
			_noDeviceNotice.gameObject.SetActive(devices.Length == 0);
			if (devices.Length == 0)
			{
				_noDeviceNotice.text = T("No recording device found.", "未找到录音设备。");
				OWUIFactory.RefreshTextFont(_noDeviceNotice);
			}

			_volumeLabel.text = T("Volume", "音量");
			OWUIFactory.RefreshTextFont(_volumeLabel);
			_volumeSlider.SetValueWithoutNotify(Volume);
			_volumeValueText.text = Mathf.RoundToInt(Volume * 100f) + "%";

			_gainLabel.text = T("Microphone gain", "麦克风增益");
			OWUIFactory.RefreshTextFont(_gainLabel);
			_gainSlider.SetValueWithoutNotify(Gain);
			_gainValueText.text = Gain.ToString("0.00", CultureInfo.InvariantCulture) + "x";

			_thresholdLabel.text = T("VAD threshold", "语音阈值");
			OWUIFactory.RefreshTextFont(_thresholdLabel);
			_thresholdSlider.SetValueWithoutNotify(Threshold);
			_thresholdValueText.text = Threshold <= 0f
				? T("Auto", "自动")
				: Threshold.ToString("0.000", CultureInfo.InvariantCulture);
			OWUIFactory.RefreshTextFont(_thresholdValueText);

			_thresholdHint.text = T(
				"0 = automatic sensitivity (noise floor tracked while not speaking)",
				"0 = 自动灵敏度（不说话时跟踪环境噪声）");
			OWUIFactory.RefreshTextFont(_thresholdHint);

			_muteBtn.Label.text = Muted
				? T($"Microphone: MUTED  [{KeyName(CompanionKeys.Get(Key.F8))}]", $"麦克风：已静音  [{KeyName(CompanionKeys.Get(Key.F8))}]")
				: T($"Microphone: live  [{KeyName(CompanionKeys.Get(Key.F8))} to mute]", $"麦克风：开启  [{KeyName(CompanionKeys.Get(Key.F8))} 静音]");
			OWUIFactory.RefreshTextFont(_muteBtn.Label);
			_muteBtn.Visual.SetActiveState(Muted);

			_modeBtn.Label.text = PushOnly
				? T("Mode: Push to talk", "语音模式：按键发言")
				: T("Mode: Voice activation", "语音模式：自动语音检测");
			OWUIFactory.RefreshTextFont(_modeBtn.Label);
			_modeBtn.Visual.SetActiveState(PushOnly);

			UpdateMicMeter();
			RefreshPlayerMuteList();

			_closeBtn.Label.text = T(
				$"Save & close  [{KeyName(CompanionKeys.Get(Key.F9))} / Esc]",
				$"保存并关闭  [{KeyName(CompanionKeys.Get(Key.F9))} / Esc]");
			OWUIFactory.RefreshTextFont(_closeBtn.Label);

			_defaultsBtn.Label.text = T("Defaults", "恢复默认");
			OWUIFactory.RefreshTextFont(_defaultsBtn.Label);
		}
		finally
		{
			_syncingUi = false;
		}
	}

	private static void UpdateMicMeter()
	{
		var capturing = HelmetRadioManager.Capturing;
		var level = capturing ? HelmetRadioManager.InputLevel : 0f;
		var threshold = HelmetRadioManager.CurrentThreshold;
		if (threshold < 0.0005f)
		{
			threshold = 0.01f;
		}

		var levelDb = ToDb(level);
		var thresholdDb = ToDb(threshold);
		var level01 = Mathf.Clamp01((levelDb + 60f) / 60f);
		var threshold01 = Mathf.Clamp01((thresholdDb + 60f) / 60f);

		_micTestLabel.text = T("Microphone test", "麦克风测试");
		OWUIFactory.RefreshTextFont(_micTestLabel);
		_micTestDbText.text = string.Format(CultureInfo.InvariantCulture, "{0:0} dB   /   {1} {2:0} dB",
			levelDb, T("gate", "门限"), thresholdDb);
		OWUIFactory.RefreshTextFont(_micTestDbText);

		_micTestMutedText.gameObject.SetActive(Muted);
		if (Muted)
		{
			_micTestMutedText.text = T("muted", "已静音");
			OWUIFactory.RefreshTextFont(_micTestMutedText);
		}

		_micLevelFill.anchorMax = new Vector2(level01, 1f);
		_micLevelFillImage.color = level >= threshold ? OWUITheme.LiveGreen : OWUITheme.SignalCyan;
		_micGateMarker.anchorMin = new Vector2(threshold01, 0f);
		_micGateMarker.anchorMax = new Vector2(threshold01, 1f);

		_micTestHint.text = !capturing
			? T("No microphone input. Speak to test once recording starts.", "无麦克风输入。开始录音后对着麦克风说话即可测试。")
			: T("Speak to test; the bar shows live input and the marker shows the gate.", "说话即可测试；亮条为实时输入电平，竖线为门限。");
		OWUIFactory.RefreshTextFont(_micTestHint);
	}

	private static void RefreshPlayerMuteList()
	{
		_playerMuteHeader.text = T("Mute individual players", "单人静音");
		OWUIFactory.RefreshTextFont(_playerMuteHeader);

		var players = new List<PlayerInfo>();
		var localId = CompanionSession.LocalId;
		var sig = new StringBuilder();
		foreach (var player in QSBPlayerManager.PlayerList)
		{
			if (player != null && player.PlayerId != 0 && player.PlayerId != localId)
			{
				players.Add(player);
				sig.Append(player.PlayerId).Append(':').Append(player.Name ?? "").Append(';');
			}
		}

		var signature = sig.ToString();
		var rebuilt = false;
		if (signature != _lastPlayerSignature)
		{
			_lastPlayerSignature = signature;
			rebuilt = true;
			foreach (var row in _playerRows)
			{
				if (row.Root != null)
				{
					UnityEngine.Object.Destroy(row.Root);
				}
			}
			_playerRows.Clear();

			foreach (var player in players)
			{
				var rowRect = OWUIFactory.CreateFramedPanel(
					_playerScroll.Content,
					"PlayerRow",
					OWUITheme.PanelSecondaryBackground,
					OWUITheme.BorderSubtle,
					false,
					out _,
					out _);
				var le = rowRect.gameObject.AddComponent<LayoutElement>();
				le.preferredHeight = 42f;
				le.minHeight = 42f;

				var hlg = rowRect.gameObject.AddComponent<HorizontalLayoutGroup>();
				hlg.padding = new RectOffset(14, 10, 5, 5);
				hlg.spacing = 10f;
				hlg.childAlignment = TextAnchor.MiddleLeft;
				hlg.childControlWidth = true;
				hlg.childControlHeight = true;
				hlg.childForceExpandWidth = false;
				hlg.childForceExpandHeight = false;

				var nameText = OWUIFactory.CreateText(rowRect, "PlayerName", "", 19, OWUITheme.SoftWhite);
				var nameLayout = nameText.gameObject.AddComponent<LayoutElement>();
				nameLayout.flexibleWidth = 1f;

				var pid = player.PlayerId;
				var btn = OWUIFactory.CreateButton(rowRect, "MutePlayer", "", () =>
				{
					TogglePlayerMute(pid);
					TickPanel();
				}, 18, secondary: true, playToggleSound: true, showAccentBar: false);
				var btnLayout = btn.Rect.gameObject.AddComponent<LayoutElement>();
				btnLayout.preferredWidth = 136f;
				btnLayout.preferredHeight = 32f;

				_playerRows.Add(new PlayerMuteRow
				{
					Root = rowRect.gameObject,
					NameText = nameText,
					Button = btn,
					PlayerId = pid
				});
			}
		}

		var hasOthers = players.Count > 0;
		_noPlayersLabel.gameObject.SetActive(!hasOthers);
		_playerScroll.ScrollRect.gameObject.SetActive(hasOthers);
		if (!hasOthers)
		{
			_noPlayersLabel.text = T("No other players connected.", "没有其他已连接的玩家。");
			OWUIFactory.RefreshTextFont(_noPlayersLabel);
		}
		else
		{
			for (var i = 0; i < players.Count && i < _playerRows.Count; i++)
			{
				var player = players[i];
				var row = _playerRows[i];
				var name = SanitizeName(player.Name);
				if (string.IsNullOrEmpty(name))
				{
					name = T("Player", "玩家") + " " + player.PlayerId.ToString(CultureInfo.InvariantCulture);
				}
				row.NameText.text = name;
				OWUIFactory.RefreshTextFont(row.NameText);

				var muted = IsPlayerMuted(player.PlayerId);
				row.Button.Label.text = muted ? T("Unmute", "取消静音") : T("Mute", "静音");
				OWUIFactory.RefreshTextFont(row.Button.Label);
				row.Button.Visual.SetActiveState(muted);
			}
		}

		if (rebuilt)
		{
			RebuildNavigation();
		}
	}

	private static void RebuildNavigation()
	{
		var items = new List<Selectable>
		{
			_prevDeviceBtn.Button,
			_volumeSlider,
			_gainSlider,
			_thresholdSlider,
			_muteBtn.Button,
			_modeBtn.Button
		};
		for (var i = 0; i < _playerRows.Count; i++)
		{
			items.Add(_playerRows[i].Button.Button);
		}
		items.Add(_closeBtn.Button);
		OWUIFactory.BindVerticalNavigation(items);

		// Horizontal linkage for prev/next device and close/defaults
		LinkHorizontal(_prevDeviceBtn.Button, _nextDeviceBtn.Button);
		LinkHorizontal(_closeBtn.Button, _defaultsBtn.Button);
	}

	private static void LinkHorizontal(Selectable left, Selectable right)
	{
		var navL = left.navigation;
		navL.selectOnRight = right;
		left.navigation = navL;

		var navR = right.navigation;
		navR.selectOnLeft = left;
		right.navigation = navR;
	}

	private static void EnsurePanelBuilt()
	{
		if (_panelCanvas != null)
		{
			return;
		}

		_panelCanvas = OWUIFactory.CreateCanvas("QSB_RadioSettingsCanvas", 120, true, out _);
		UnityEngine.Object.DontDestroyOnLoad(_panelCanvas);
		OWUIFactory.CreateBackdropBlocker(_panelCanvas.transform);

		var panel = OWUIFactory.CreateFramedPanel(
			_panelCanvas.transform,
			"RadioSettingsPanel",
			OWUITheme.PanelBackground,
			OWUITheme.PrimaryAmber,
			true,
			out _,
			out _);
		panel.anchorMin = new Vector2(0.5f, 0.5f);
		panel.anchorMax = new Vector2(0.5f, 0.5f);
		panel.pivot = new Vector2(0.5f, 0.5f);
		panel.sizeDelta = new Vector2(760f, 700f);

		var rootVlg = panel.gameObject.AddComponent<VerticalLayoutGroup>();
		rootVlg.padding = new RectOffset(28, 28, 22, 22);
		rootVlg.spacing = 10f;
		rootVlg.childAlignment = TextAnchor.UpperLeft;
		rootVlg.childControlWidth = true;
		rootVlg.childControlHeight = true;
		rootVlg.childForceExpandWidth = true;
		rootVlg.childForceExpandHeight = false;

		_panelTitle = OWUIFactory.CreateText(panel, "Title", "", 28, OWUITheme.PrimaryAmber, TextAnchor.MiddleLeft, FontStyle.Bold);
		_panelTitle.gameObject.AddComponent<LayoutElement>().preferredHeight = 36f;

		OWUIFactory.CreateDivider(panel, OWUITheme.BorderNormal, 1.5f);

		// Device row
		var deviceRow = CreateRow(panel, 38f);
		_deviceHeaderLabel = OWUIFactory.CreateText(deviceRow, "DeviceLabel", "", 20, OWUITheme.SoftWhite);
		_deviceHeaderLabel.gameObject.AddComponent<LayoutElement>().preferredWidth = 175f;

		_prevDeviceBtn = OWUIFactory.CreateButton(deviceRow, "PrevDevice", "<", () =>
		{
			CycleDevice(-1);
			TickPanel();
		}, 20, secondary: true, playToggleSound: true, showAccentBar: false);
		_prevDeviceBtn.Rect.gameObject.AddComponent<LayoutElement>().preferredWidth = 44f;

		var devBox = OWUIFactory.CreateFramedPanel(deviceRow, "DeviceValueBox", OWUITheme.PanelSecondaryBackground, OWUITheme.BorderSubtle, false, out _, out _);
		var devBoxLayout = devBox.gameObject.AddComponent<LayoutElement>();
		devBoxLayout.flexibleWidth = 1f;
		devBoxLayout.preferredHeight = 36f;
		_deviceValueText = OWUIFactory.CreateText(devBox, "DeviceValue", "", 19, OWUITheme.WarmGold, TextAnchor.MiddleCenter);
		OWUIFactory.Stretch(_deviceValueText.rectTransform, 8f);

		_nextDeviceBtn = OWUIFactory.CreateButton(deviceRow, "NextDevice", ">", () =>
		{
			CycleDevice(1);
			TickPanel();
		}, 20, secondary: true, playToggleSound: true, showAccentBar: false);
		_nextDeviceBtn.Rect.gameObject.AddComponent<LayoutElement>().preferredWidth = 44f;

		_noDeviceNotice = OWUIFactory.CreateText(panel, "NoDevice", "", 16, OWUITheme.AlertRed);
		_noDeviceNotice.gameObject.AddComponent<LayoutElement>().preferredHeight = 22f;

		// Sliders
		(_volumeLabel, _volumeSlider, _volumeValueText) = CreateSliderRow(panel, "Volume", 0f, MaxVolume, Volume, v =>
		{
			if (_syncingUi) return;
			SetVolume(v);
			Save();
			TickPanel();
		});

		(_gainLabel, _gainSlider, _gainValueText) = CreateSliderRow(panel, "Gain", MinGain, MaxGain, Gain, v =>
		{
			if (_syncingUi) return;
			SetGain(v);
			Save();
			TickPanel();
		});

		(_thresholdLabel, _thresholdSlider, _thresholdValueText) = CreateSliderRow(panel, "Threshold", 0f, MaxThreshold, Threshold, v =>
		{
			if (_syncingUi) return;
			SetThreshold(v);
			Save();
			TickPanel();
		});

		_thresholdHint = OWUIFactory.CreateText(panel, "ThresholdHint", "", 16, OWUITheme.MutedText);
		_thresholdHint.gameObject.AddComponent<LayoutElement>().preferredHeight = 22f;

		// Mute & Mode buttons
		var toggleRow = CreateRow(panel, 42f);
		_muteBtn = OWUIFactory.CreateButton(toggleRow, "MuteToggle", "", () =>
		{
			ToggleMuted();
			TickPanel();
		}, 19, playToggleSound: true);
		_muteBtn.Rect.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

		_modeBtn = OWUIFactory.CreateButton(toggleRow, "ModeToggle", "", () =>
		{
			PushOnly = !PushOnly;
			PlayerPrefs.SetInt(KeyPushOnly, PushOnly ? 1 : 0);
			Save();
			TickPanel();
		}, 19, playToggleSound: true);
		_modeBtn.Rect.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

		// Mic test section
		var micHeaderRow = CreateRow(panel, 26f);
		_micTestLabel = OWUIFactory.CreateText(micHeaderRow, "MicLabel", "", 19, OWUITheme.SoftWhite);
		_micTestLabel.gameObject.AddComponent<LayoutElement>().preferredWidth = 175f;
		_micTestDbText = OWUIFactory.CreateText(micHeaderRow, "MicDb", "", 16, OWUITheme.MutedText);
		_micTestDbText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
		_micTestMutedText = OWUIFactory.CreateText(micHeaderRow, "MicMuted", "", 16, OWUITheme.AlertRed, TextAnchor.MiddleRight, FontStyle.Bold);
		_micTestMutedText.gameObject.AddComponent<LayoutElement>().preferredWidth = 90f;

		var meterOuter = OWUIFactory.CreateFramedPanel(panel, "MicMeter", new Color(0.05f, 0.06f, 0.08f, 0.95f), OWUITheme.BorderSubtle, false, out _, out _);
		var meterLayout = meterOuter.gameObject.AddComponent<LayoutElement>();
		meterLayout.preferredHeight = 18f;
		meterLayout.minHeight = 18f;

		var meterInner = OWUIFactory.CreateRect("MeterInner", meterOuter);
		OWUIFactory.Stretch(meterInner, 2f);

		var fillRect = OWUIFactory.CreateRect("LevelFill", meterInner);
		fillRect.anchorMin = Vector2.zero;
		fillRect.anchorMax = new Vector2(0f, 1f);
		fillRect.offsetMin = Vector2.zero;
		fillRect.offsetMax = Vector2.zero;
		_micLevelFillImage = fillRect.gameObject.AddComponent<Image>();
		_micLevelFillImage.sprite = OWUIKeyIcons.SolidSprite;
		_micLevelFillImage.color = OWUITheme.SignalCyan;
		_micLevelFill = fillRect;

		var gateRect = OWUIFactory.CreateRect("GateMarker", meterInner);
		gateRect.anchorMin = new Vector2(0.5f, 0f);
		gateRect.anchorMax = new Vector2(0.5f, 1f);
		gateRect.pivot = new Vector2(0.5f, 0.5f);
		gateRect.sizeDelta = new Vector2(3f, 0f);
		gateRect.anchoredPosition = Vector2.zero;
		var gateImg = gateRect.gameObject.AddComponent<Image>();
		gateImg.sprite = OWUIKeyIcons.SolidSprite;
		gateImg.color = OWUITheme.WarmGold;
		_micGateMarker = gateRect;

		_micTestHint = OWUIFactory.CreateText(panel, "MicHint", "", 15, OWUITheme.MutedText);
		_micTestHint.gameObject.AddComponent<LayoutElement>().preferredHeight = 20f;

		OWUIFactory.CreateDivider(panel, OWUITheme.BorderSubtle, 1f);

		// Player mutes
		_playerMuteHeader = OWUIFactory.CreateText(panel, "PlayerMuteHeader", "", 20, OWUITheme.SoftWhite, TextAnchor.MiddleLeft, FontStyle.Bold);
		_playerMuteHeader.gameObject.AddComponent<LayoutElement>().preferredHeight = 26f;

		_noPlayersLabel = OWUIFactory.CreateText(panel, "NoPlayers", "", 17, OWUITheme.MutedText);
		_noPlayersLabel.gameObject.AddComponent<LayoutElement>().preferredHeight = 24f;

		_playerScroll = OWUIFactory.CreateScrollView(panel, "PlayerMuteScroll", 6f);
		var scrollLayout = _playerScroll.ScrollRect.gameObject.AddComponent<LayoutElement>();
		scrollLayout.flexibleHeight = 1f;
		scrollLayout.minHeight = 90f;

		// Footer buttons
		var footerRow = CreateRow(panel, 44f);
		_closeBtn = OWUIFactory.CreateButton(footerRow, "CloseBtn", "", () =>
		{
			HelmetRadioManager.CloseSettings();
		}, 20);
		_closeBtn.Rect.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

		_defaultsBtn = OWUIFactory.CreateButton(footerRow, "DefaultsBtn", "", () =>
		{
			ResetDefaults();
			TickPanel();
		}, 20, secondary: true);
		_defaultsBtn.Rect.gameObject.AddComponent<LayoutElement>().preferredWidth = 170f;

		RebuildNavigation();
		_panelCanvas.SetActive(false);
	}

	private static Transform CreateRow(Transform parent, float height)
	{
		var row = OWUIFactory.CreateRect("Row", parent);
		var le = row.gameObject.AddComponent<LayoutElement>();
		le.preferredHeight = height;
		le.minHeight = height;

		var hlg = row.gameObject.AddComponent<HorizontalLayoutGroup>();
		hlg.spacing = 12f;
		hlg.childAlignment = TextAnchor.MiddleLeft;
		hlg.childControlWidth = true;
		hlg.childControlHeight = true;
		hlg.childForceExpandWidth = false;
		hlg.childForceExpandHeight = true;
		return row;
	}

	private static (Text label, Slider slider, Text value) CreateSliderRow(
		Transform parent,
		string name,
		float min,
		float max,
		float current,
		UnityEngine.Events.UnityAction<float> onChanged)
	{
		var row = CreateRow(parent, 34f);
		var label = OWUIFactory.CreateText(row, name + "Label", "", 20, OWUITheme.SoftWhite);
		label.gameObject.AddComponent<LayoutElement>().preferredWidth = 175f;

		var slider = OWUIFactory.CreateSlider(row, name + "Slider", min, max, current, onChanged);
		var sliderLayout = slider.gameObject.AddComponent<LayoutElement>();
		sliderLayout.flexibleWidth = 1f;
		sliderLayout.preferredHeight = 24f;

		var value = OWUIFactory.CreateText(row, name + "Value", "", 19, OWUITheme.WarmGold, TextAnchor.MiddleRight);
		value.gameObject.AddComponent<LayoutElement>().preferredWidth = 86f;

		return (label, slider, value);
	}

	#endregion

	private static void CycleDevice(int direction)
	{
		var devices = HelmetRadioManager.Devices ?? Array.Empty<string>();
		var options = new List<string>(devices.Length + 1) { string.Empty };
		options.AddRange(devices);
		var index = options.IndexOf(DeviceName);
		if (index < 0)
		{
			index = 0;
		}

		index = (index + direction + options.Count) % options.Count;
		SetDevice(options[index]);
	}

	private static float ToDb(float value) => 20f * Mathf.Log10(Mathf.Max(value, 0.0001f));

	private static string Shorten(string text, int max)
	{
		if (string.IsNullOrEmpty(text))
		{
			return string.Empty;
		}

		return text.Length <= max ? text : text.Substring(0, max - 3) + "...";
	}

	private static string SanitizeName(string name)
	{
		if (string.IsNullOrEmpty(name))
		{
			return string.Empty;
		}

		var builder = new StringBuilder(Mathf.Min(name.Length, 24));
		foreach (var c in name)
		{
			if (c == '\r' || c == '\n' || c == '\t')
			{
				builder.Append(' ');
			}
			else if (!char.IsControl(c))
			{
				builder.Append(c);
			}

			if (builder.Length >= 24)
			{
				break;
			}
		}

		return builder.ToString().Trim();
	}
}
