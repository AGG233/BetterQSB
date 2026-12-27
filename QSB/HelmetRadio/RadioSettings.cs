using QSB.Companion;
using QSB.Inputs;
using QSB.Player;
using QSB.UI;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace QSB.HelmetRadio;

public enum MicMonitorMode
{
	Off = 0,
	Denoised = 1,
	Raw = 2
}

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
	private const string KeyPlayerGains = "QSB.HelmetRadio.PlayerGains";
	private const string KeyPushOnly = "QSB.HelmetRadio.PushOnly";
	private const string KeyDenoiser = "QSB.HelmetRadio.Denoiser";
	private const string KeyDenoiserV2 = "QSB.HelmetRadio.DenoiserV2";
	private const string KeyAutoGain = "QSB.HelmetRadio.AutoGain";
	private const string KeyEffectStrength = "QSB.HelmetRadio.EffectStrength";

	private static bool _pushOnly;
	public static bool PushOnly { get { EnsureLoaded(); return _pushOnly; } private set => _pushOnly = value; }
	public static MicMonitorMode MonitorMode { get; private set; }
	private static readonly Dictionary<uint, float> PlayerGains = new();
	private static readonly Dictionary<uint, string> _gainNamesByPlayer = new();
	private static readonly Dictionary<string, float> _playerGainsByName = new(StringComparer.Ordinal);

	internal static float PlayerGain(uint id)
	{
		EnsureLoaded();
		if (id == 0) return 1f;
		if (PlayerGains.TryGetValue(id, out var gain))
		{
			return gain;
		}
		var name = PlayerNameOf(id);
		if (!string.IsNullOrEmpty(name))
		{
			if (_playerGainsByName.TryGetValue(name, out gain))
			{
				PlayerGains[id] = gain;
				_gainNamesByPlayer[id] = name;
				return gain;
			}
			// One-time migration for legacy case-insensitive gain entries when unambiguous.
			string legacyMatch = null;
			var ambiguous = false;
			foreach (var key in _playerGainsByName.Keys)
			{
				if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
				{
					if (legacyMatch != null) { ambiguous = true; break; }
					legacyMatch = key;
				}
			}
			if (!ambiguous && legacyMatch != null && !AnyOtherPlayerHasExactName(id, legacyMatch))
			{
				gain = _playerGainsByName[legacyMatch];
				_playerGainsByName.Remove(legacyMatch);
				_playerGainsByName[name] = gain;
				PlayerGains[id] = gain;
				_gainNamesByPlayer[id] = name;
				SavePlayerGains();
				_dirty = true;
				PlayerPrefs.Save();
				return gain;
			}
		}
		return 1f;
	}

	internal static void SetPlayerGain(uint id, float gain)
	{
		EnsureLoaded();
		if (id == 0) return;
		gain = VoiceGainPolicy.ClampPlayerGain(gain);
		PlayerGains[id] = gain;
		BindGainName(id, PlayerNameOf(id), gain, alwaysPersist: true);
		_dirty = true;
	}

	private static bool AnyOtherPlayerHasExactName(uint excludeId, string exactName)
	{
		if (string.IsNullOrEmpty(exactName)) return false;
		foreach (var p in QSBPlayerManager.PlayerList)
		{
			if (p != null && p.PlayerId != excludeId && string.Equals(p.Name, exactName, StringComparison.Ordinal))
			{
				return true;
			}
		}
		return false;
	}

	private static bool AnyOtherPlayerHasGainName(uint excludeId, string name)
	{
		foreach (var pair in _gainNamesByPlayer)
		{
			if (pair.Key != excludeId && string.Equals(pair.Value, name, StringComparison.Ordinal))
			{
				return true;
			}
		}
		return false;
	}

	private static void BindGainName(uint id, string name, float gain, bool alwaysPersist = false)
	{
		if (string.IsNullOrEmpty(name)) return;
		if (_gainNamesByPlayer.TryGetValue(id, out var known))
		{
			if (string.Equals(known, name, StringComparison.Ordinal))
			{
				if (!alwaysPersist) return;
			}
			else if (!AnyOtherPlayerHasGainName(id, known))
			{
				_playerGainsByName.Remove(known);
			}
		}
		_gainNamesByPlayer[id] = name;
		_playerGainsByName[name] = gain;
		SavePlayerGains();
		_dirty = true;
	}

	private static string PlayerNameOf(uint id)
	{
		if (id == 0 || !QSBPlayerManager.PlayerExists(id)) return null;
		var name = QSBPlayerManager.GetPlayer(id)?.Name;
		return string.IsNullOrEmpty(name) ? null : name;
	}

	private static void MigrateGainNames()
	{
		if (_gainNamesByPlayer.Count == 0) return;
		var ids = new List<uint>(_gainNamesByPlayer.Keys);
		foreach (var id in ids)
		{
			if (!PlayerGains.TryGetValue(id, out var gain)) continue;
			var name = PlayerNameOf(id);
			if (string.IsNullOrEmpty(name)) continue;
			var known = _gainNamesByPlayer[id];
			if (string.Equals(known, name, StringComparison.Ordinal)) continue;
			if (!AnyOtherPlayerHasGainName(id, known))
			{
				_playerGainsByName.Remove(known);
			}
			_playerGainsByName[name] = gain;
			_gainNamesByPlayer[id] = name;
			SavePlayerGains();
		}
	}

	internal static bool IsPlayerSilent(uint id)
	{
		EnsureLoaded();
		return id != 0 && (IsPlayerMuted(id) || VoiceGainPolicy.IsSilent(PlayerGain(id)));
	}

	internal static void RemovePlayer(uint id, string currentName = null)
	{
		EnsureLoaded();
		_mutedPlayers.Remove(id);
		if (PlayerGains.TryGetValue(id, out var gain))
		{
			var name = !string.IsNullOrEmpty(currentName) ? currentName : PlayerNameOf(id);
			if (!string.IsNullOrEmpty(name)) BindGainName(id, name, gain, alwaysPersist: true);
		}
		PlayerGains.Remove(id);
		_gainNamesByPlayer.Remove(id);
	}
	public static void ClearPlayerMutes()
	{
		if (_loaded) MigrateGainNames();
		_mutedPlayers.Clear();
		PlayerGains.Clear();
		_gainNamesByPlayer.Clear();
		_lastPlayerSignature = null;
	}

	private static bool _loaded;
	private static bool _dirty;
	private static string _deviceName = string.Empty;
	private static float _volume = 1f;
	private static float _gain = 1f;
	private static float _threshold;
	private static bool _muted;
	private static VoiceDenoiserMode _denoiser = VoiceDenoiserMode.GtcrnSpeexWpe;
	private static bool _autoGain = true;
	private static float _effectStrength = 1f;
	private static readonly HashSet<uint> _mutedPlayers = new();
	private static readonly HashSet<string> _mutedNames = new(StringComparer.Ordinal);

	// Modal Settings Panel
	private static GameObject _panelCanvas;
	private static GameObject _fallbackEventSystem;
	private static Text _panelTitle;
	private static Text _deviceHeaderLabel;
	private static OWUIButtonRefs _prevDeviceBtn;
	private static OWUIButtonRefs _nextDeviceBtn;
	private static Text _deviceValueText;
	private static Text _noDeviceNotice;

	private static Text _denoiserHeaderLabel;
	private static OWUIButtonRefs _prevDenoiserBtn;
	private static OWUIButtonRefs _nextDenoiserBtn;
	private static Text _denoiserValueText;
	private static GameObject _denoiserMissingRow;
	private static Text _denoiserMissingText;
	private static OWUIButtonRefs _denoiserDownloadBtn;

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

	private static Text _effectLabel;
	private static Slider _effectSlider;
	private static Text _effectValueText;

	private static OWUIButtonRefs _muteBtn;
	private static OWUIButtonRefs _modeBtn;
	private static OWUIButtonRefs _agcBtn;
	private static OWUIButtonRefs _monitorBtn;
	private static OWUIButtonRefs _recordTestBtn;
	private static OWUIButtonRefs _playDenoisedBtn;
	private static OWUIButtonRefs _playRawBtn;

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
		public Slider Gain;
		public OWUIButtonRefs Button;
		public uint PlayerId;
	}

	public static string DeviceName { get { EnsureLoaded(); return _deviceName; } }
	public static float Volume { get { EnsureLoaded(); return _volume; } }
	public static float Gain { get { EnsureLoaded(); return _gain; } }
	public static float Threshold { get { EnsureLoaded(); return _threshold; } }
	public static bool Muted { get { EnsureLoaded(); return _muted; } }
	public static VoiceDenoiserMode Denoiser { get { EnsureLoaded(); return _denoiser; } }
	public static bool AutoGain { get { EnsureLoaded(); return _autoGain; } }
	public static float EffectStrength { get { EnsureLoaded(); return _effectStrength; } }

	public static void EnsureLoaded()
	{
		if (_loaded) return;
		_loaded = true;

		_deviceName = PlayerPrefs.GetString(KeyDevice, string.Empty) ?? string.Empty;
		_volume = Mathf.Clamp(PlayerPrefs.GetFloat(KeyVolume, 1f), 0f, MaxVolume);
		_gain = Mathf.Clamp(PlayerPrefs.GetFloat(KeyGain, 1f), MinGain, MaxGain);
		var threshold = PlayerPrefs.GetFloat(KeyThreshold, 0f);
		_threshold = threshold < 0.0005f ? 0f : Mathf.Clamp(threshold, 0f, MaxThreshold);
		_muted = PlayerPrefs.GetInt(KeyMuted, 1) == 1;
		PushOnly = PlayerPrefs.GetInt(KeyPushOnly, 0) == 1;
		if (PlayerPrefs.HasKey(KeyDenoiserV2))
		{
			var v2 = PlayerPrefs.GetInt(KeyDenoiserV2, (int)VoiceDenoiserMode.GtcrnSpeexWpe);
			_denoiser = v2 >= 0 && v2 <= (int)VoiceDenoiserMode.DeepFilterNet
				? (VoiceDenoiserMode)v2
				: VoiceDenoiserMode.GtcrnSpeexWpe;
		}
		else if (PlayerPrefs.HasKey(KeyDenoiser))
		{
			var legacy = PlayerPrefs.GetInt(KeyDenoiser, 2);
			_denoiser = legacy switch
			{
				0 => VoiceDenoiserMode.Off,
				1 => VoiceDenoiserMode.Spectral,
				2 => VoiceDenoiserMode.GtcrnSpeexWpe,
				3 => VoiceDenoiserMode.DeepFilterNet,
				4 => VoiceDenoiserMode.PureVox,
				_ => VoiceDenoiserMode.GtcrnSpeexWpe
			};
			PlayerPrefs.SetInt(KeyDenoiserV2, (int)_denoiser);
		}
		else
		{
			_denoiser = VoiceDenoiserMode.GtcrnSpeexWpe;
		}
		_autoGain = PlayerPrefs.GetInt(KeyAutoGain, 1) == 1;
		_effectStrength = Mathf.Clamp01(PlayerPrefs.GetFloat(KeyEffectStrength, 1f));

		ClearPlayerMutes();
		_mutedNames.Clear();
		_playerGainsByName.Clear();
		var savedNames = PlayerPrefs.GetString(KeyMutedNames, string.Empty);
		if (!string.IsNullOrEmpty(savedNames))
		{
			foreach (var part in savedNames.Split('|'))
			{
				if (part.Length == 0) continue;
				try
				{
					var name = Encoding.UTF8.GetString(Convert.FromBase64String(part));
					if (!string.IsNullOrEmpty(name)) _mutedNames.Add(name);
				}
				catch (FormatException)
				{
				}
			}
		}
		var savedGains = PlayerPrefs.GetString(KeyPlayerGains, string.Empty);
		if (!string.IsNullOrEmpty(savedGains))
		{
			foreach (var part in savedGains.Split('|'))
			{
				if (part.Length == 0) continue;
				var separator = part.LastIndexOf(':');
				if (separator <= 0 || separator >= part.Length - 1) continue;
				try
				{
					var name = Encoding.UTF8.GetString(Convert.FromBase64String(part.Substring(0, separator)));
					if (string.IsNullOrEmpty(name)) continue;
					if (!float.TryParse(part.Substring(separator + 1), NumberStyles.Float,
						CultureInfo.InvariantCulture, out var gain)) continue;
					_playerGainsByName[name] = VoiceGainPolicy.ClampPlayerGain(gain);
				}
				catch (FormatException)
				{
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

	public static void SetDenoiser(VoiceDenoiserMode mode)
	{
		EnsureLoaded();
		_denoiser = mode;
		PlayerPrefs.SetInt(KeyDenoiserV2, (int)_denoiser);
		Save();
	}

	public static void ToggleAutoGain()
	{
		EnsureLoaded();
		_autoGain = !_autoGain;
		PlayerPrefs.SetInt(KeyAutoGain, _autoGain ? 1 : 0);
		Save();
	}

	public static void SetEffectStrength(float value)
	{
		EnsureLoaded();
		_effectStrength = Mathf.Clamp01(value);
		PlayerPrefs.SetFloat(KeyEffectStrength, _effectStrength);
		_dirty = true;
	}

	public static void SetMonitorMode(MicMonitorMode mode)
	{
		MonitorMode = mode;
	}

	public static void CycleMonitorMode()
	{
		MonitorMode = (MicMonitorMode)(((int)MonitorMode + 1) % 3);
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
		if (playerId == 0) return false;
		if (_mutedPlayers.Contains(playerId)) return true;
		if (_mutedNames.Count > 0 && QSBPlayerManager.PlayerExists(playerId))
		{
			var name = QSBPlayerManager.GetPlayer(playerId)?.Name;
			if (string.IsNullOrEmpty(name)) return false;
			if (_mutedNames.Contains(name)) return true;
			// One-time migration for legacy case-insensitive muted names when unambiguous.
			string legacyMatch = null;
			var ambiguous = false;
			foreach (var key in _mutedNames)
			{
				if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
				{
					if (legacyMatch != null) { ambiguous = true; break; }
					legacyMatch = key;
				}
			}
			if (!ambiguous && legacyMatch != null && !AnyOtherPlayerHasExactName(playerId, legacyMatch))
			{
				_mutedNames.Remove(legacyMatch);
				_mutedNames.Add(name);
				SaveMutedNames();
				_dirty = true;
				PlayerPrefs.Save();
				return true;
			}
		}
		return false;
	}

	public static void TogglePlayerMute(uint playerId)
	{
		EnsureLoaded();
		if (playerId == 0) return;

		var wasMuted = IsPlayerMuted(playerId);
		var name = QSBPlayerManager.PlayerExists(playerId) ? QSBPlayerManager.GetPlayer(playerId)?.Name : null;
		if (wasMuted)
		{
			_mutedPlayers.Remove(playerId);
			if (!string.IsNullOrEmpty(name))
			{
				var otherOnlineMutedWithSameName = false;
				foreach (var otherId in _mutedPlayers)
				{
					if (otherId != playerId && string.Equals(PlayerNameOf(otherId), name, StringComparison.Ordinal))
					{
						otherOnlineMutedWithSameName = true;
						break;
					}
				}
				if (!otherOnlineMutedWithSameName)
				{
					_mutedNames.Remove(name);
				}
			}
		}
		else
		{
			_mutedPlayers.Add(playerId);
			if (!string.IsNullOrEmpty(name)) _mutedNames.Add(name);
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
		_denoiser = VoiceDenoiserMode.GtcrnSpeexWpe;
		_autoGain = true;
		_effectStrength = 1f;
		MonitorMode = MicMonitorMode.Off;
		ClearPlayerMutes();
		_mutedNames.Clear();
		_playerGainsByName.Clear();
		PlayerPrefs.SetString(KeyDevice, _deviceName);
		PlayerPrefs.SetFloat(KeyVolume, _volume);
		PlayerPrefs.SetFloat(KeyGain, _gain);
		PlayerPrefs.SetFloat(KeyThreshold, _threshold);
		PlayerPrefs.SetInt(KeyMuted, 1);
		PushOnly = false;
		PlayerPrefs.SetInt(KeyPushOnly, 0);
		PlayerPrefs.SetInt(KeyDenoiserV2, (int)_denoiser);
		PlayerPrefs.SetInt(KeyAutoGain, 1);
		PlayerPrefs.SetFloat(KeyEffectStrength, _effectStrength);
		PlayerPrefs.DeleteKey("QSB.HelmetRadio.MutedPlayers");
		SaveMutedNames();
		SavePlayerGains();
		Save();
		OWUITheme.PlayReset();
	}

	public static void Save()
	{
		if (!_loaded) return;
		MigrateGainNames();
		SavePlayerGains();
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
			if (i > 0) builder.Append('|');
			builder.Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(names[i])));
		}
		PlayerPrefs.SetString(KeyMutedNames, builder.ToString());
	}

	private static void SavePlayerGains()
	{
		var names = new List<string>(_playerGainsByName.Keys);
		names.Sort(StringComparer.Ordinal);
		var builder = new StringBuilder();
		for (var i = 0; i < names.Count; i++)
		{
			if (i > 0) builder.Append('|');
			builder.Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(names[i])));
			builder.Append(':');
			builder.Append(_playerGainsByName[names[i]].ToString("R", CultureInfo.InvariantCulture));
		}
		PlayerPrefs.SetString(KeyPlayerGains, builder.ToString());
	}

	private static string T(string english, string chinese) => CompanionSession.Chinese ? chinese : english;
	private static string KeyName(Key key) => key.ToString();

	private static string FormatDenoiserDisplay(VoiceDenoiserMode mode)
	{
		var label = mode switch
		{
			VoiceDenoiserMode.Off => T("Off", "关闭"),
			VoiceDenoiserMode.Spectral => T("Spectral (Built-in C#)", "内置频谱降噪 (纯C#)"),
			VoiceDenoiserMode.GtcrnSpeexWpe => T("Plan A: GTCRN + Speex AEC + WPE", "方案A: GTCRN + Speex回音 + WPE去混响"),
			VoiceDenoiserMode.LocalVqeCompact => T("Plan B: LocalVQE Compact (AEC+NS+Dereverb)", "方案B: LocalVQE 紧凑版 (回音+降噪+去混响)"),
			VoiceDenoiserMode.GtcrnAec3Wpe => T("Plan C: WebRTC AEC3 + GTCRN + WPE", "方案C: WebRTC AEC3 + GTCRN + WPE去混响"),
			VoiceDenoiserMode.PureVox => T("PureVox (48k Low-Latency AI)", "PureVox (48k 低延迟 AI)"),
			VoiceDenoiserMode.DeepFilterNet => T("DeepFilterNet3 (Optional External)", "DeepFilterNet3 (可选外置库)"),
			_ => mode.ToString()
		};

		var active = HelmetRadioManager.ActiveDenoiserName;
		if (mode == VoiceDenoiserMode.DeepFilterNet && !VoiceDenoiserFactory.HasDeepFilterDll())
		{
			label += T(" [Missing DLL]", " [未安装库]");
		}
		else if (mode != VoiceDenoiserMode.Off && mode != VoiceDenoiserMode.Spectral
			&& active != null && active.IndexOf("Fallback", StringComparison.OrdinalIgnoreCase) >= 0)
		{
			label += T(" -> Fallback", " (已回退)");
		}
		return label;
	}

	#region HUD Card

	public static void HideHud()
	{
	}

	public static void TickHud()
	{
		// Radio voice status is embedded directly inside the right-side teammate HUD (PlayerBox)
		// rather than rendered as a standalone top-left overlay.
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
		if (_dirty) Save();
		if (_panelCanvas != null) _panelCanvas.SetActive(false);
		if (_fallbackEventSystem != null)
		{
			UnityEngine.Object.Destroy(_fallbackEventSystem);
			_fallbackEventSystem = null;
		}
	}

	public static void DestroyUI()
	{
		HideHud();
		if (_panelCanvas != null) { UnityEngine.Object.Destroy(_panelCanvas); _panelCanvas = null; }
		if (_fallbackEventSystem != null) { UnityEngine.Object.Destroy(_fallbackEventSystem); _fallbackEventSystem = null; }
		_playerRows.Clear();
		_lastPlayerSignature = null;
	}

	public static void TickPanel()
	{
		if (_panelCanvas == null || !_panelCanvas.activeSelf) return;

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
				if (devices.Length > 0) display += " (" + Shorten(devices[0], 30) + ")";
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

			_denoiserHeaderLabel.text = T("Noise suppression", "降噪引擎");
			OWUIFactory.RefreshTextFont(_denoiserHeaderLabel);
			_denoiserValueText.text = FormatDenoiserDisplay(Denoiser);
			OWUIFactory.RefreshTextFont(_denoiserValueText);

			var missingDeepFilter = Denoiser == VoiceDenoiserMode.DeepFilterNet && !VoiceDenoiserFactory.HasDeepFilterDll();
			if (_denoiserMissingRow != null && _denoiserMissingRow.activeSelf != missingDeepFilter)
			{
				_denoiserMissingRow.SetActive(missingDeepFilter);
				RebuildNavigation();
			}
			if (missingDeepFilter)
			{
				_denoiserMissingText.text = T(
					"Native/deepfilter.dll not found (using fallback). Download from:\n" + VoiceDenoiserFactory.DeepFilterDownloadUrl,
					"未检测到 Native/deepfilter.dll（已自动回退）。请下载后放入 Mod 的 Native 目录：\n" + VoiceDenoiserFactory.DeepFilterDownloadUrl);
				OWUIFactory.RefreshTextFont(_denoiserMissingText);
				_denoiserDownloadBtn.Label.text = T("Open download", "打开下载页");
				OWUIFactory.RefreshTextFont(_denoiserDownloadBtn.Label);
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
				"0 = automatic neural/SNR sensitivity (ignores steady fan & hiss noise)",
				"0 = 自动智能灵敏度（结合人声频段/神经网络过滤风扇与底噪）");
			OWUIFactory.RefreshTextFont(_thresholdHint);

			_effectLabel.text = T("Environment FX", "环境音效强度");
			OWUIFactory.RefreshTextFont(_effectLabel);
			_effectSlider.SetValueWithoutNotify(EffectStrength);
			_effectValueText.text = Mathf.RoundToInt(EffectStrength * 100f) + "%";

			_muteBtn.Label.text = Muted
				? T($"Mic: MUTED [{KeyName(CompanionKeys.Get(Key.F8))}]", $"麦克风：已静音 [{KeyName(CompanionKeys.Get(Key.F8))}]")
				: T($"Mic: live [{KeyName(CompanionKeys.Get(Key.F8))}]", $"麦克风：开启 [{KeyName(CompanionKeys.Get(Key.F8))}]");
			OWUIFactory.RefreshTextFont(_muteBtn.Label);
			_muteBtn.Visual.SetActiveState(Muted);

			_modeBtn.Label.text = PushOnly
				? T("Mode: Push to talk", "模式：按键发言")
				: T("Mode: Voice activation", "模式：自动检测");
			OWUIFactory.RefreshTextFont(_modeBtn.Label);
			_modeBtn.Visual.SetActiveState(PushOnly);

			_agcBtn.Label.text = AutoGain
				? T("Auto gain (AGC): ON", "自动音量平衡：开")
				: T("Auto gain (AGC): OFF", "自动音量平衡：关");
			OWUIFactory.RefreshTextFont(_agcBtn.Label);
			_agcBtn.Visual.SetActiveState(AutoGain);

			_monitorBtn.Label.text = MonitorMode switch
			{
				MicMonitorMode.Denoised => T("Live monitor: DENOISED", "实时监听：降噪后"),
				MicMonitorMode.Raw => T("Live monitor: RAW MIC", "实时监听：原声"),
				_ => T("Live monitor: off", "实时监听：关")
			};
			OWUIFactory.RefreshTextFont(_monitorBtn.Label);
			_monitorBtn.Visual.SetActiveState(MonitorMode != MicMonitorMode.Off);

			UpdateMicMeter();
			UpdateMicTestButtons();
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
		if (threshold < 0.0005f) threshold = 0.01f;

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
			_micTestMutedText.text = T("muted (local test ok)", "已静音（可本地测试）");
			OWUIFactory.RefreshTextFont(_micTestMutedText);
		}

		_micLevelFill.anchorMax = new Vector2(level01, 1f);
		_micLevelFillImage.color = level >= threshold ? OWUITheme.LiveGreen : OWUITheme.SignalCyan;
		_micGateMarker.anchorMin = new Vector2(threshold01, 0f);
		_micGateMarker.anchorMax = new Vector2(threshold01, 1f);

		_micTestHint.text = !capturing
			? T("No microphone input detected. Check input device above.", "未检测到麦克风输入，请检查上方输入设备。")
			: HelmetRadioManager.IsRecordingTest
				? T("Recording 5s test sample... speak normally with background noise.", "正在录制 5 秒测试样本……请带着背景噪音正常说话。")
				: HelmetRadioManager.IsProcessingTest
					? T("Processing recorded test sample...", "正在处理测试录音……")
					: HelmetRadioManager.HasRecordedTest
						? T("Switch denoiser above and replay to A/B compare denoised vs raw voice!", "切换上方降噪引擎后点击“听降噪后 / 听原声”，即可用同一段录音实时对比效果！")
						: T("Use Live monitor or Record 5s to hear your denoised vs raw voice (never sent online).", "使用“实时监听”或“录音测试 (5秒)”试听降噪后与原声对比（仅本地播放，不会发给队友）。");
		OWUIFactory.RefreshTextFont(_micTestHint);
	}

	private static void UpdateMicTestButtons()
	{
		var recording = HelmetRadioManager.IsRecordingTest;
		var processing = HelmetRadioManager.IsProcessingTest;
		var processingRaw = HelmetRadioManager.IsProcessingTestRaw;
		var hasClip = HelmetRadioManager.HasRecordedTest;
		var playing = HelmetRadioManager.IsPlayingTest;
		var playingRaw = HelmetRadioManager.IsPlayingTestRaw;
		var secs = HelmetRadioManager.RecordedTestSeconds;

		_recordTestBtn.Label.text = recording
			? string.Format(CultureInfo.InvariantCulture, T("Stop rec ({0:0.0}s)", "停止录音 ({0:0.0}s)"), secs)
			: hasClip
				? string.Format(CultureInfo.InvariantCulture, T("Re-record ({0:0.0}s)", "重新录音 ({0:0.0}s)"), secs)
				: T("Record test (5s)", "录音测试 (5秒)");
		OWUIFactory.RefreshTextFont(_recordTestBtn.Label);
		_recordTestBtn.Visual.SetActiveState(recording);

		_playDenoisedBtn.Button.interactable = hasClip && !recording && !processing;
		_playDenoisedBtn.Label.text = (processing && !processingRaw)
			? T("Processing...", "处理中…")
			: (playing && !playingRaw)
				? T("Stop playback", "停止播放")
				: T("Play denoised", "听降噪后");
		OWUIFactory.RefreshTextFont(_playDenoisedBtn.Label);
		_playDenoisedBtn.Visual.SetActiveState((playing && !playingRaw) || (processing && !processingRaw));

		_playRawBtn.Button.interactable = hasClip && !recording && !processing;
		_playRawBtn.Label.text = (processing && processingRaw)
			? T("Processing...", "处理中…")
			: (playing && playingRaw)
				? T("Stop playback", "停止播放")
				: T("Play raw mic", "听原声");
		OWUIFactory.RefreshTextFont(_playRawBtn.Label);
		_playRawBtn.Visual.SetActiveState((playing && playingRaw) || (processing && processingRaw));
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
				if (row.Root != null) UnityEngine.Object.Destroy(row.Root);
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
				le.preferredHeight = 38f;
				le.minHeight = 38f;

				var hlg = rowRect.gameObject.AddComponent<HorizontalLayoutGroup>();
				hlg.padding = new RectOffset(14, 10, 4, 4);
				hlg.spacing = 10f;
				hlg.childAlignment = TextAnchor.MiddleLeft;
				hlg.childControlWidth = true;
				hlg.childControlHeight = true;
				hlg.childForceExpandWidth = false;
				hlg.childForceExpandHeight = false;

				var nameText = OWUIFactory.CreateText(rowRect, "PlayerName", "", 18, OWUITheme.SoftWhite);
				nameText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

				var pid = player.PlayerId;
				var value = OWUIFactory.CreateText(rowRect, "Gain", PlayerGain(pid).ToString("P0", CultureInfo.InvariantCulture), 16, OWUITheme.WarmGold);
				value.gameObject.AddComponent<LayoutElement>().preferredWidth = 62f;
				var gain = OWUIFactory.CreateSlider(rowRect, "GainSlider", VoiceGainPolicy.MinPlayerGain,
					VoiceGainPolicy.MaxPlayerGain, PlayerGain(pid), v =>
				{
					SetPlayerGain(pid, v);
					value.text = v.ToString("P0", CultureInfo.InvariantCulture);
				});
				var sizing = gain.gameObject.AddComponent<LayoutElement>();
				sizing.preferredWidth = 148f;
				sizing.preferredHeight = 22f;
				AttachCancelHandler(gain);
				var btn = OWUIFactory.CreateButton(rowRect, "MutePlayer", "", () =>
				{
					TogglePlayerMute(pid);
					TickPanel();
				}, 17, secondary: true, playToggleSound: true, showAccentBar: false);
				var btnLayout = btn.Rect.gameObject.AddComponent<LayoutElement>();
				btnLayout.preferredWidth = 132f;
				btnLayout.preferredHeight = 30f;

				_playerRows.Add(new PlayerMuteRow
				{
					Root = rowRect.gameObject,
					NameText = nameText,
					Gain = gain,
					Button = btn,
					PlayerId = pid
				});
				AttachCancelHandler(btn.Button);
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

		if (rebuilt) RebuildNavigation();
	}

	private static void RebuildNavigation()
	{
		var items = new List<Selectable>
		{
			_prevDeviceBtn.Button,
			_prevDenoiserBtn.Button
		};
		if (_denoiserMissingRow != null && _denoiserMissingRow.activeSelf && _denoiserDownloadBtn?.Button != null)
		{
			items.Add(_denoiserDownloadBtn.Button);
		}
		items.Add(_volumeSlider);
		items.Add(_gainSlider);
		items.Add(_thresholdSlider);
		items.Add(_effectSlider);
		items.Add(_muteBtn.Button);
		items.Add(_agcBtn.Button);
		items.Add(_recordTestBtn.Button);
		for (var i = 0; i < _playerRows.Count; i++)
		{
			items.Add(_playerRows[i].Gain);
			items.Add(_playerRows[i].Button.Button);
		}
		items.Add(_closeBtn.Button);
		OWUIFactory.BindVerticalNavigation(items);

		LinkHorizontal(_prevDeviceBtn.Button, _nextDeviceBtn.Button);
		LinkHorizontal(_prevDenoiserBtn.Button, _nextDenoiserBtn.Button);
		LinkHorizontal(_muteBtn.Button, _modeBtn.Button);
		LinkHorizontal(_agcBtn.Button, _monitorBtn.Button);
		LinkHorizontal(_recordTestBtn.Button, _playDenoisedBtn.Button);
		LinkHorizontal(_playDenoisedBtn.Button, _playRawBtn.Button);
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
		if (_panelCanvas != null) return;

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
		panel.sizeDelta = new Vector2(820f, 895f);

		var rootVlg = panel.gameObject.AddComponent<VerticalLayoutGroup>();
		rootVlg.padding = new RectOffset(26, 26, 18, 18);
		rootVlg.spacing = 7f;
		rootVlg.childAlignment = TextAnchor.UpperLeft;
		rootVlg.childControlWidth = true;
		rootVlg.childControlHeight = true;
		rootVlg.childForceExpandWidth = true;
		rootVlg.childForceExpandHeight = false;

		_panelTitle = OWUIFactory.CreateText(panel, "Title", "", 26, OWUITheme.PrimaryAmber, TextAnchor.MiddleLeft, FontStyle.Bold);
		_panelTitle.gameObject.AddComponent<LayoutElement>().preferredHeight = 32f;

		OWUIFactory.CreateDivider(panel, OWUITheme.BorderNormal, 1.5f);

		// Device row
		var deviceRow = CreateRow(panel, 36f);
		_deviceHeaderLabel = OWUIFactory.CreateText(deviceRow, "DeviceLabel", "", 19, OWUITheme.SoftWhite);
		_deviceHeaderLabel.gameObject.AddComponent<LayoutElement>().preferredWidth = 175f;

		_prevDeviceBtn = OWUIFactory.CreateButton(deviceRow, "PrevDevice", "<", () =>
		{
			CycleDevice(-1);
			TickPanel();
		}, 19, secondary: true, playToggleSound: true, showAccentBar: false);
		_prevDeviceBtn.Rect.gameObject.AddComponent<LayoutElement>().preferredWidth = 42f;

		var devBox = OWUIFactory.CreateFramedPanel(deviceRow, "DeviceValueBox", OWUITheme.PanelSecondaryBackground, OWUITheme.BorderSubtle, false, out _, out _);
		var devBoxLayout = devBox.gameObject.AddComponent<LayoutElement>();
		devBoxLayout.flexibleWidth = 1f;
		devBoxLayout.preferredHeight = 34f;
		_deviceValueText = OWUIFactory.CreateText(devBox, "DeviceValue", "", 18, OWUITheme.WarmGold, TextAnchor.MiddleCenter);
		OWUIFactory.Stretch(_deviceValueText.rectTransform, 6f);

		_nextDeviceBtn = OWUIFactory.CreateButton(deviceRow, "NextDevice", ">", () =>
		{
			CycleDevice(1);
			TickPanel();
		}, 19, secondary: true, playToggleSound: true, showAccentBar: false);
		_nextDeviceBtn.Rect.gameObject.AddComponent<LayoutElement>().preferredWidth = 42f;

		_noDeviceNotice = OWUIFactory.CreateText(panel, "NoDevice", "", 15, OWUITheme.AlertRed);
		_noDeviceNotice.gameObject.AddComponent<LayoutElement>().preferredHeight = 20f;

		// Denoiser engine row
		var denoiserRow = CreateRow(panel, 36f);
		_denoiserHeaderLabel = OWUIFactory.CreateText(denoiserRow, "DenoiserLabel", "", 19, OWUITheme.SoftWhite);
		_denoiserHeaderLabel.gameObject.AddComponent<LayoutElement>().preferredWidth = 175f;

		_prevDenoiserBtn = OWUIFactory.CreateButton(denoiserRow, "PrevDenoiser", "<", () =>
		{
			CycleDenoiser(-1);
			TickPanel();
		}, 19, secondary: true, playToggleSound: true, showAccentBar: false);
		_prevDenoiserBtn.Rect.gameObject.AddComponent<LayoutElement>().preferredWidth = 42f;

		var denBox = OWUIFactory.CreateFramedPanel(denoiserRow, "DenoiserValueBox", OWUITheme.PanelSecondaryBackground, OWUITheme.BorderSubtle, false, out _, out _);
		var denBoxLayout = denBox.gameObject.AddComponent<LayoutElement>();
		denBoxLayout.flexibleWidth = 1f;
		denBoxLayout.preferredHeight = 34f;
		_denoiserValueText = OWUIFactory.CreateText(denBox, "DenoiserValue", "", 18, OWUITheme.SignalCyan, TextAnchor.MiddleCenter);
		OWUIFactory.Stretch(_denoiserValueText.rectTransform, 6f);

		_nextDenoiserBtn = OWUIFactory.CreateButton(denoiserRow, "NextDenoiser", ">", () =>
		{
			CycleDenoiser(1);
			TickPanel();
		}, 19, secondary: true, playToggleSound: true, showAccentBar: false);
		_nextDenoiserBtn.Rect.gameObject.AddComponent<LayoutElement>().preferredWidth = 42f;

		// Optional external DLL missing notice + download link
		var missingRow = CreateRow(panel, 44f);
		_denoiserMissingRow = missingRow.gameObject;
		_denoiserMissingText = OWUIFactory.CreateText(missingRow, "DenoiserMissingText", "", 13, OWUITheme.AlertRed, TextAnchor.MiddleLeft);
		_denoiserMissingText.horizontalOverflow = HorizontalWrapMode.Wrap;
		_denoiserMissingText.verticalOverflow = VerticalWrapMode.Overflow;
		_denoiserMissingText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
		_denoiserDownloadBtn = OWUIFactory.CreateButton(missingRow, "DenoiserDownloadBtn", "", () =>
		{
			Application.OpenURL(VoiceDenoiserFactory.DeepFilterDownloadUrl);
		}, 15, secondary: true, playToggleSound: true, showAccentBar: false);
		var dlLayout = _denoiserDownloadBtn.Rect.gameObject.AddComponent<LayoutElement>();
		dlLayout.preferredWidth = 135f;
		dlLayout.preferredHeight = 32f;
		_denoiserMissingRow.SetActive(false);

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

		_thresholdHint = OWUIFactory.CreateText(panel, "ThresholdHint", "", 15, OWUITheme.MutedText);
		_thresholdHint.gameObject.AddComponent<LayoutElement>().preferredHeight = 20f;

		(_effectLabel, _effectSlider, _effectValueText) = CreateSliderRow(panel, "Effects", 0f, 1f, EffectStrength, v =>
		{
			if (_syncingUi) return;
			SetEffectStrength(v);
			Save();
			TickPanel();
		});

		// Mute & Mode buttons
		var toggleRow1 = CreateRow(panel, 38f);
		_muteBtn = OWUIFactory.CreateButton(toggleRow1, "MuteToggle", "", () =>
		{
			ToggleMuted();
			TickPanel();
		}, 18, playToggleSound: true);
		_muteBtn.Rect.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

		_modeBtn = OWUIFactory.CreateButton(toggleRow1, "ModeToggle", "", () =>
		{
			PushOnly = !PushOnly;
			PlayerPrefs.SetInt(KeyPushOnly, PushOnly ? 1 : 0);
			Save();
			TickPanel();
		}, 18, playToggleSound: true);
		_modeBtn.Rect.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

		// AGC & Local Mic Monitor buttons
		var toggleRow2 = CreateRow(panel, 38f);
		_agcBtn = OWUIFactory.CreateButton(toggleRow2, "AgcToggle", "", () =>
		{
			ToggleAutoGain();
			TickPanel();
		}, 18, playToggleSound: true);
		_agcBtn.Rect.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

		_monitorBtn = OWUIFactory.CreateButton(toggleRow2, "MonitorToggle", "", () =>
		{
			HelmetRadioManager.StopRecordedPlayback();
			CycleMonitorMode();
			TickPanel();
		}, 18, playToggleSound: true);
		_monitorBtn.Rect.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

		// Mic test section
		var micHeaderRow = CreateRow(panel, 24f);
		_micTestLabel = OWUIFactory.CreateText(micHeaderRow, "MicLabel", "", 18, OWUITheme.SoftWhite);
		_micTestLabel.gameObject.AddComponent<LayoutElement>().preferredWidth = 155f;
		_micTestDbText = OWUIFactory.CreateText(micHeaderRow, "MicDb", "", 15, OWUITheme.MutedText);
		_micTestDbText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
		_micTestMutedText = OWUIFactory.CreateText(micHeaderRow, "MicMuted", "", 14, OWUITheme.WarmGold, TextAnchor.MiddleRight, FontStyle.Bold);
		_micTestMutedText.gameObject.AddComponent<LayoutElement>().preferredWidth = 170f;

		var meterOuter = OWUIFactory.CreateFramedPanel(panel, "MicMeter", new Color(0.05f, 0.06f, 0.08f, 0.95f), OWUITheme.BorderSubtle, false, out _, out _);
		var meterLayout = meterOuter.gameObject.AddComponent<LayoutElement>();
		meterLayout.preferredHeight = 16f;
		meterLayout.minHeight = 16f;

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

		// 5s Record & A/B Comparison Playback row
		var recRow = CreateRow(panel, 36f);
		_recordTestBtn = OWUIFactory.CreateButton(recRow, "RecordTest", "", () =>
		{
			SetMonitorMode(MicMonitorMode.Off);
			HelmetRadioManager.ToggleRecordTest();
			TickPanel();
		}, 17, playToggleSound: true);
		_recordTestBtn.Rect.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1.25f;

		_playDenoisedBtn = OWUIFactory.CreateButton(recRow, "PlayDenoised", "", () =>
		{
			SetMonitorMode(MicMonitorMode.Off);
			HelmetRadioManager.PlayRecordedTest(raw: false);
			TickPanel();
		}, 17, secondary: true, playToggleSound: true);
		_playDenoisedBtn.Rect.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

		_playRawBtn = OWUIFactory.CreateButton(recRow, "PlayRaw", "", () =>
		{
			SetMonitorMode(MicMonitorMode.Off);
			HelmetRadioManager.PlayRecordedTest(raw: true);
			TickPanel();
		}, 17, secondary: true, playToggleSound: true);
		_playRawBtn.Rect.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

		_micTestHint = OWUIFactory.CreateText(panel, "MicHint", "", 14, OWUITheme.MutedText);
		_micTestHint.gameObject.AddComponent<LayoutElement>().preferredHeight = 20f;

		OWUIFactory.CreateDivider(panel, OWUITheme.BorderSubtle, 1f);

		// Player mutes
		_playerMuteHeader = OWUIFactory.CreateText(panel, "PlayerMuteHeader", "", 19, OWUITheme.SoftWhite, TextAnchor.MiddleLeft, FontStyle.Bold);
		_playerMuteHeader.gameObject.AddComponent<LayoutElement>().preferredHeight = 24f;

		_noPlayersLabel = OWUIFactory.CreateText(panel, "NoPlayers", "", 16, OWUITheme.MutedText);
		_noPlayersLabel.gameObject.AddComponent<LayoutElement>().preferredHeight = 22f;

		_playerScroll = OWUIFactory.CreateScrollView(panel, "PlayerMuteScroll", 5f);
		var scrollLayout = _playerScroll.ScrollRect.gameObject.AddComponent<LayoutElement>();
		scrollLayout.flexibleHeight = 1f;
		scrollLayout.minHeight = 76f;

		// Footer buttons
		var footerRow = CreateRow(panel, 42f);
		_closeBtn = OWUIFactory.CreateButton(footerRow, "CloseBtn", "", () =>
		{
			HelmetRadioManager.CloseSettings();
		}, 19);
		_closeBtn.Rect.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

		_defaultsBtn = OWUIFactory.CreateButton(footerRow, "DefaultsBtn", "", () =>
		{
			ResetDefaults();
			TickPanel();
		}, 19, secondary: true);
		_defaultsBtn.Rect.gameObject.AddComponent<LayoutElement>().preferredWidth = 165f;

		RebuildNavigation();
		AttachCancelHandlers(_panelCanvas);
		_panelCanvas.SetActive(false);
	}

	private static void AttachCancelHandlers(GameObject root)
	{
		if (root == null) return;
		var selectables = root.GetComponentsInChildren<Selectable>(true);
		for (var i = 0; i < selectables.Length; i++)
		{
			AttachCancelHandler(selectables[i]);
		}
	}

	private static void AttachCancelHandler(Selectable selectable)
	{
		if (selectable == null) return;
		if (selectable.GetComponent<RadioPanelCancelHandler>() == null)
		{
			selectable.gameObject.AddComponent<RadioPanelCancelHandler>();
		}
	}

	private sealed class RadioPanelCancelHandler : MonoBehaviour, ICancelHandler
	{
		public void OnCancel(BaseEventData eventData)
		{
			eventData?.Use();
			HelmetRadioManager.CloseSettings();
		}
	}

	private static Transform CreateRow(Transform parent, float height)
	{
		var row = OWUIFactory.CreateRect("Row", parent);
		var le = row.gameObject.AddComponent<LayoutElement>();
		le.preferredHeight = height;
		le.minHeight = height;

		var hlg = row.gameObject.AddComponent<HorizontalLayoutGroup>();
		hlg.spacing = 10f;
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
		var row = CreateRow(parent, 32f);
		var label = OWUIFactory.CreateText(row, name + "Label", "", 19, OWUITheme.SoftWhite);
		label.gameObject.AddComponent<LayoutElement>().preferredWidth = 175f;

		var slider = OWUIFactory.CreateSlider(row, name + "Slider", min, max, current, onChanged);
		var sliderLayout = slider.gameObject.AddComponent<LayoutElement>();
		sliderLayout.flexibleWidth = 1f;
		sliderLayout.preferredHeight = 22f;

		var value = OWUIFactory.CreateText(row, name + "Value", "", 18, OWUITheme.WarmGold, TextAnchor.MiddleRight);
		value.gameObject.AddComponent<LayoutElement>().preferredWidth = 84f;

		return (label, slider, value);
	}

	#endregion

	private static void CycleDevice(int direction)
	{
		var devices = HelmetRadioManager.Devices ?? Array.Empty<string>();
		var options = new List<string>(devices.Length + 1) { string.Empty };
		options.AddRange(devices);
		var index = options.IndexOf(DeviceName);
		if (index < 0) index = 0;
		index = (index + direction + options.Count) % options.Count;
		SetDevice(options[index]);
	}

	private static void CycleDenoiser(int direction)
	{
		const int count = 7;
		var next = ((int)Denoiser + direction + count) % count;
		SetDenoiser((VoiceDenoiserMode)next);
	}

	private static float ToDb(float value) => 20f * Mathf.Log10(Mathf.Max(value, 0.0001f));

	private static string Shorten(string text, int max)
	{
		if (string.IsNullOrEmpty(text)) return string.Empty;
		return text.Length <= max ? text : text.Substring(0, max - 3) + "...";
	}

	private static string SanitizeName(string name)
	{
		if (string.IsNullOrEmpty(name)) return string.Empty;
		var builder = new StringBuilder(Mathf.Min(name.Length, 24));
		foreach (var c in name)
		{
			if (c == '\r' || c == '\n' || c == '\t') builder.Append(' ');
			else if (!char.IsControl(c)) builder.Append(c);
			if (builder.Length >= 24) break;
		}
		return builder.ToString().Trim();
	}
}
