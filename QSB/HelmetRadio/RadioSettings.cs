using QSB.Companion;
using QSB.Inputs;
using QSB.Player;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;

namespace QSB.HelmetRadio;

/// <summary>
/// Local-only radio preferences (never synchronized) and the bilingual settings panel.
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
	private static Vector2 _playerScroll;

	private static GUIStyle _title;
	private static GUIStyle _label;
	private static GUIStyle _small;
	private static GUIStyle _value;
	private static GUIStyle _button;
	private static GUIStyle _buttonActive;
	private static GUIStyle _hud;
	private static GUIStyle _hudSmall;
	private static bool _stylesChinese;
	private static Font _stylesFont;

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

	private static void EnsureStyles()
	{
		EnsureLoaded();
		var chinese = CompanionSession.Chinese;
		var font = chinese ? TextTranslation.GetFont(true) : null;
		if (_title != null && _stylesChinese == chinese && _stylesFont == font)
		{
			return;
		}

		_stylesChinese = chinese;
		_stylesFont = font;

		_title = new GUIStyle(GUI.skin.label)
		{
			font = font,
			fontSize = 20,
			fontStyle = FontStyle.Bold,
			richText = false,
			wordWrap = false
		};
		_title.normal.textColor = new Color(0.86f, 0.94f, 1f, 1f);

		_label = new GUIStyle(GUI.skin.label)
		{
			font = font,
			fontSize = 15,
			richText = false,
			wordWrap = false,
			alignment = TextAnchor.MiddleLeft
		};
		_label.normal.textColor = Color.white;

		_small = new GUIStyle(_label)
		{
			fontSize = 12
		};
		_small.normal.textColor = new Color(0.68f, 0.76f, 0.82f, 1f);

		_value = new GUIStyle(_label)
		{
			alignment = TextAnchor.MiddleRight
		};

		_button = new GUIStyle(GUI.skin.button)
		{
			font = font,
			fontSize = 14,
			richText = false,
			wordWrap = false
		};

		_buttonActive = new GUIStyle(_button)
		{
			fontStyle = FontStyle.Bold
		};
		_buttonActive.normal.textColor = new Color(1f, 0.78f, 0.35f, 1f);
		_buttonActive.hover.textColor = new Color(1f, 0.86f, 0.48f, 1f);

		_hud = new GUIStyle(_label)
		{
			fontSize = 14,
			fontStyle = FontStyle.Bold
		};
		_hud.normal.textColor = new Color(0.82f, 0.95f, 1f, 0.95f);

		_hudSmall = new GUIStyle(_label)
		{
			fontSize = 12
		};
		_hudSmall.normal.textColor = new Color(0.8f, 0.86f, 0.9f, 0.85f);
	}

	/// <summary>Settings panel drawn from <see cref="HelmetRadioManager.OnGUI"/> while MenuOpen.</summary>
	public static void DrawPanel()
	{
		EnsureStyles();
		var width = Mathf.Min(640f, Screen.width - 32f);
		var height = Mathf.Min(560f, Screen.height - 32f);
		var panel = new Rect((Screen.width - width) * 0.5f, (Screen.height - height) * 0.5f, width, height);

		var oldColor = GUI.color;
		GUI.color = new Color(0.02f, 0.04f, 0.06f, 0.94f);
		GUI.DrawTexture(panel, Texture2D.whiteTexture);
		GUI.color = new Color(0.48f, 0.64f, 0.76f, 1f);
		GUI.DrawTexture(new Rect(panel.x, panel.y, width, 2f), Texture2D.whiteTexture);
		GUI.DrawTexture(new Rect(panel.x, panel.yMax - 2f, width, 2f), Texture2D.whiteTexture);
		GUI.DrawTexture(new Rect(panel.x, panel.y, 2f, height), Texture2D.whiteTexture);
		GUI.DrawTexture(new Rect(panel.xMax - 2f, panel.y, 2f, height), Texture2D.whiteTexture);
		GUI.color = oldColor;

		GUILayout.BeginArea(new Rect(panel.x + 18f, panel.y + 12f, width - 36f, height - 24f));
		GUILayout.Label(T("HELMET RADIO", "头盔无线电"), _title);
		GUILayout.Space(4f);

		DrawDeviceRow();
		DrawVolumeRow();
		DrawGainRow();
		DrawThresholdRow();
		GUILayout.Label(T("0 = automatic sensitivity (noise floor tracked while not speaking)", "0 = 自动灵敏度（不说话时跟踪环境噪声）"), _small);
		GUILayout.Space(4f);

		if (GUILayout.Button(Muted
			? T($"Microphone: MUTED  ({KeyName(CompanionKeys.Get(Key.F8))})", $"麦克风：已静音  ({KeyName(CompanionKeys.Get(Key.F8))})")
			: T($"Microphone: live  ({KeyName(CompanionKeys.Get(Key.F8))} to mute)", $"麦克风：开启  ({KeyName(CompanionKeys.Get(Key.F8))} 静音)"),
			Muted ? _buttonActive : _button, GUILayout.Height(28f)))
		{
			ToggleMuted();
		}

		GUILayout.Space(2f);
		if (GUILayout.Button(PushOnly ? T("Push to talk", "按键发言") : T("Voice activation", "自动语音检测"), _button))
		{
			PushOnly = !PushOnly;
			PlayerPrefs.SetInt(KeyPushOnly, PushOnly ? 1 : 0);
			Save();
		}
		DrawMicTest();
		GUILayout.Space(4f);
		DrawPlayerMutes();
		GUILayout.FlexibleSpace();

		GUILayout.BeginHorizontal();
		if (GUILayout.Button(T($"Save & close  [{KeyName(CompanionKeys.Get(Key.F9))} / Esc]",
			$"保存并关闭  [{KeyName(CompanionKeys.Get(Key.F9))} / Esc]"), _button, GUILayout.Height(34f), GUILayout.ExpandWidth(true)))
		{
			HelmetRadioManager.CloseSettings();
		}

		if (GUILayout.Button(T("Defaults", "恢复默认"), _button, GUILayout.Height(34f), GUILayout.Width(110f)))
		{
			ResetDefaults();
		}
		GUILayout.EndHorizontal();
		GUILayout.EndArea();

		if (_dirty && Event.current.type == EventType.MouseUp)
		{
			Save();
		}
	}

	private static void DrawDeviceRow()
	{
		GUILayout.BeginHorizontal();
		GUILayout.Label(T("Input device", "输入设备"), _label, GUILayout.Width(150f));
		if (GUILayout.Button("<", _button, GUILayout.Width(34f)))
		{
			CycleDevice(-1);
		}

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

		GUILayout.Label(display, _label, GUILayout.ExpandWidth(true));
		if (GUILayout.Button(">", _button, GUILayout.Width(34f)))
		{
			CycleDevice(1);
		}
		GUILayout.EndHorizontal();
		if (devices.Length == 0)
		{
			GUILayout.Label(T("No recording device found.", "未找到录音设备。"), _small);
		}
	}

	private static void DrawVolumeRow()
	{
		GUILayout.BeginHorizontal();
		GUILayout.Label(T("Volume", "音量"), _label, GUILayout.Width(150f));
		var value = GUILayout.HorizontalSlider(Volume, 0f, MaxVolume, GUILayout.ExpandWidth(true));
		if (Mathf.Abs(value - Volume) > 0.0005f)
		{
			SetVolume(value);
		}
		GUILayout.Label(Mathf.RoundToInt(Volume * 100f) + "%", _value, GUILayout.Width(64f));
		GUILayout.EndHorizontal();
	}

	private static void DrawGainRow()
	{
		GUILayout.BeginHorizontal();
		GUILayout.Label(T("Microphone gain", "麦克风增益"), _label, GUILayout.Width(150f));
		var value = GUILayout.HorizontalSlider(Gain, MinGain, MaxGain, GUILayout.ExpandWidth(true));
		if (Mathf.Abs(value - Gain) > 0.001f)
		{
			SetGain(value);
		}
		GUILayout.Label(Gain.ToString("0.00", CultureInfo.InvariantCulture) + "x", _value, GUILayout.Width(64f));
		GUILayout.EndHorizontal();
	}

	private static void DrawThresholdRow()
	{
		GUILayout.BeginHorizontal();
		GUILayout.Label(T("VAD threshold", "语音阈值"), _label, GUILayout.Width(150f));
		var value = GUILayout.HorizontalSlider(Threshold, 0f, MaxThreshold, GUILayout.ExpandWidth(true));
		if (Mathf.Abs(value - Threshold) > 0.0002f)
		{
			SetThreshold(value);
		}
		GUILayout.Label(Threshold <= 0f
			? T("Auto", "自动")
			: Threshold.ToString("0.000", CultureInfo.InvariantCulture), _value, GUILayout.Width(64f));
		GUILayout.EndHorizontal();
	}

	private static void DrawMicTest()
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

		GUILayout.BeginHorizontal();
		GUILayout.Label(T("Microphone test", "麦克风测试"), _label, GUILayout.Width(150f));
		GUILayout.Label(string.Format(CultureInfo.InvariantCulture, "{0:0} dB   /   {1} {2:0} dB",
			levelDb, T("gate", "门限"), thresholdDb), _small, GUILayout.ExpandWidth(true));
		if (Muted)
		{
			GUILayout.Label(T("muted", "已静音"), _value, GUILayout.Width(64f));
		}
		GUILayout.EndHorizontal();

		var bar = GUILayoutUtility.GetRect(10f, 16f, GUILayout.ExpandWidth(true), GUILayout.Height(16f));
		if (Event.current.type == EventType.Repaint)
		{
			var oldColor = GUI.color;
			GUI.color = new Color(0.08f, 0.1f, 0.12f, 0.95f);
			GUI.DrawTexture(bar, Texture2D.whiteTexture);
			if (level01 > 0f)
			{
				GUI.color = level >= threshold
					? new Color(0.28f, 0.86f, 0.55f, 1f)
					: new Color(0.42f, 0.6f, 0.7f, 1f);
				GUI.DrawTexture(new Rect(bar.x, bar.y, bar.width * level01, bar.height), Texture2D.whiteTexture);
			}

			GUI.color = new Color(1f, 0.92f, 0.55f, 0.95f);
			GUI.DrawTexture(new Rect(bar.x + Mathf.Clamp(bar.width * threshold01 - 1f, 0f, bar.width - 2f), bar.y, 2f, bar.height), Texture2D.whiteTexture);
			GUI.color = oldColor;
		}

		if (!capturing)
		{
			GUILayout.Label(T("No microphone input. Speak to test once recording starts.", "无麦克风输入。开始录音后对着麦克风说话即可测试。"), _small);
		}
		else
		{
			GUILayout.Label(T("Speak to test; the bar shows live input and the marker shows the gate.", "说话即可测试；亮条为实时输入电平，竖线为门限。"), _small);
		}
	}

	private static void DrawPlayerMutes()
	{
		GUILayout.Label(T("Mute individual players", "单人静音"), _label);
		var players = new List<PlayerInfo>();
		var localId = CompanionSession.LocalId;
		foreach (var player in QSBPlayerManager.PlayerList)
		{
			if (player != null && player.PlayerId != 0 && player.PlayerId != localId)
			{
				players.Add(player);
			}
		}

		if (players.Count == 0)
		{
			GUILayout.Label(T("No other players connected.", "没有其他已连接的玩家。"), _small);
			return;
		}

		var listHeight = Mathf.Clamp(players.Count * 30f, 30f, 126f);
		_playerScroll = GUILayout.BeginScrollView(_playerScroll, GUILayout.Height(listHeight));
		foreach (var player in players)
		{
			var muted = IsPlayerMuted(player.PlayerId);
			var name = SanitizeName(player.Name);
			if (string.IsNullOrEmpty(name))
			{
				name = T("Player", "玩家") + " " + player.PlayerId.ToString(CultureInfo.InvariantCulture);
			}

			GUILayout.BeginHorizontal();
			GUILayout.Label(name, _label, GUILayout.ExpandWidth(true));
			if (GUILayout.Button(muted ? T("Unmute", "取消静音") : T("Mute", "静音"),
				muted ? _buttonActive : _button, GUILayout.Width(108f), GUILayout.Height(26f)))
			{
				TogglePlayerMute(player.PlayerId);
			}
			GUILayout.EndHorizontal();
		}
		GUILayout.EndScrollView();
	}

	/// <summary>Small always-on status readout shown while the settings panel is closed.</summary>
	public static void DrawHud()
	{
		if (!HelmetRadioManager.RadioAvailable || HelmetRadioManager.MenuOpen || CompanionSession.BlockShortcuts)
		{
			return;
		}

		if (OWTime.IsPaused() || OWInput.IsInputMode(InputMode.None | InputMode.Menu | InputMode.Map
			| InputMode.KeyboardInput | InputMode.Dialogue | InputMode.ShipComputer | InputMode.Rebinding))
		{
			return;
		}

		if (Event.current.type != EventType.Repaint)
		{
			return;
		}

		EnsureStyles();
		var privateChannel = HelmetRadioManager.PrivateChannel;
		var transmitting = HelmetRadioManager.Transmitting;
		var status = T("RADIO", "无线电") + "  " + (privateChannel ? T("PRIVATE", "私有频道") : T("PUBLIC", "公共频道"));
		if (Muted)
		{
			status += T("   MUTED", "   已静音");
		}
		if (transmitting)
		{
			status += T("   TX", "   发射中");
		}

		if (transmitting && !Muted)
		{
			_hud.normal.textColor = new Color(0.45f, 1f, 0.58f, 0.98f);
		}
		else if (Muted)
		{
			_hud.normal.textColor = new Color(1f, 0.58f, 0.38f, 0.98f);
		}
		else if (privateChannel)
		{
			_hud.normal.textColor = new Color(1f, 0.66f, 0.9f, 0.98f);
		}
		else
		{
			_hud.normal.textColor = new Color(0.82f, 0.95f, 1f, 0.95f);
		}

		var hints = $"{CompanionKeys.Get(Key.F8)} " + T("mic", "麦克风") + $"   {CompanionKeys.Get(Key.F9)} " + T("settings", "设置");
		if (CompanionSession.Enabled) hints += $"   {CompanionKeys.Get(Key.LeftAlt)} " + T("private", "私有");
		var statusSize = _hud.CalcSize(new GUIContent(status));
		var hintSize = _hudSmall.CalcSize(new GUIContent(hints));
		var rect = new Rect(16f, 16f, Mathf.Max(statusSize.x, hintSize.x) + 20f, statusSize.y + hintSize.y + 14f);
		var oldColor = GUI.color;
		GUI.color = new Color(0.02f, 0.04f, 0.06f, 0.5f);
		GUI.DrawTexture(rect, Texture2D.whiteTexture);
		GUI.color = oldColor;
		GUI.Label(new Rect(rect.x + 10f, rect.y + 5f, statusSize.x, statusSize.y), status, _hud);
		GUI.Label(new Rect(rect.x + 10f, rect.y + 7f + statusSize.y, hintSize.x, hintSize.y), hints, _hudSmall);
	}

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
