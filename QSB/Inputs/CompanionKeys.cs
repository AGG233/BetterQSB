using System;
using System.Collections.Generic;
using UnityEngine.InputSystem;

namespace QSB.Inputs;

internal readonly struct CompanionKeyAction
{
	public readonly int Index;
	public readonly string Id;
	public readonly Key DefaultKey;
	public readonly string EnglishLabel;
	public readonly string ChineseLabel;
	public readonly string EnglishTooltip;
	public readonly string ChineseTooltip;
	public readonly bool CompanionOnly;

	public CompanionKeyAction(
		int index,
		string id,
		Key defaultKey,
		string englishLabel,
		string chineseLabel,
		string englishTooltip,
		string chineseTooltip,
		bool companionOnly = false)
	{
		Index = index;
		Id = id;
		DefaultKey = defaultKey;
		EnglishLabel = englishLabel;
		ChineseLabel = chineseLabel;
		EnglishTooltip = englishTooltip;
		ChineseTooltip = chineseTooltip;
		CompanionOnly = companionOnly;
	}
}

internal enum CompanionRebindResult
{
	Applied,
	Swapped,
	RejectedInvalidKey,
	RejectedReservedChord
}

internal static class CompanionKeys
{
	private static readonly CompanionKeyAction[] ActionTable =
	{
		new(0, "invisibility", Key.V,
			"Quantum State", "量子态",
			"Toggle quantum state invisibility (Spoiler-Free Mode only).",
			"切换量子态（仅在无剧透模式下生效）。",
			companionOnly: true),
		new(1, "spectate", Key.B,
			"Toggle Spectate", "观战切换",
			"Start or stop watching a teammate, including from the respawn map (Spoiler-Free Mode only).",
			"进入或退出观战队友，死亡后也可从复活地图进入（仅限无剧透模式）。",
			companionOnly: true),
		new(2, "spectateHoldMode", Key.H,
			"Spectate Hold / Toggle Mode", "观战按住 / 切换模式",
			"Switch between hold-to-spectate and toggle spectate mode.",
			"切换「按住观战」与「持续观战」触发方式。",
			companionOnly: true),
		new(3, "spectateView", Key.T,
			"Spectate View Mode", "观战视角切换",
			"Switch between following the target's view and free-look while spectating.",
			"观战时在「跟随目标视角」与「自由视角」之间切换。",
			companionOnly: true),
		new(4, "spectatePrevious", Key.LeftArrow,
			"Previous Spectate Target", "上一个观战目标",
			"Switch to the previous player while spectating.",
			"观战时切换到上一位玩家。",
			companionOnly: true),
		new(5, "spectateNext", Key.RightArrow,
			"Next Spectate Target", "下一个观战目标",
			"Switch to the next player while spectating.",
			"观战时切换到下一位玩家。",
			companionOnly: true),
		new(6, "travelJournal", Key.N,
			"Travel Journal", "旅途笔记",
			"Open or close the Travel Journal.",
			"打开或关闭旅途笔记。",
			companionOnly: true),
		new(7, "sosBeacon", Key.G,
			"Hold SOS Distress", "按住发送 SOS",
			"Hold to transmit an SOS distress beacon over the helmet radio.",
			"长按通过头盔无线电向同伴发送紧急求救信标。"),
		new(8, "radioTracking", Key.R,
			"Radio Signal Tracking", "无线电信号追踪",
			"Toggle the signalscope comms band and companion bearing tracker.",
			"打开或关闭信号镜无线电通讯频段与同伴方位追踪。"),
		new(9, "radioPushToTalk", Key.CapsLock,
			"Helmet Radio Push-to-Talk", "头盔无线电按键通话",
			"Hold to transmit over the helmet radio when using Push-to-Talk.",
			"按键通话模式下按住此键通过头盔无线电发言。"),
		new(10, "radioPrivateChannel", Key.LeftAlt,
			"Private Channel", "私密频道",
			"Hold to speak privately in the Spoiler-Free Mode channel.",
			"按住此键仅向同房间的无剧透模式同伴私密通话。",
			companionOnly: true),
		new(11, "companionMode", Key.F7,
			"Toggle Spoiler-Free Mode", "无剧透模式开关",
			"Quickly toggle Spoiler-Free Mode once unlocked.",
			"解锁后快速开启或关闭无剧透模式。",
			companionOnly: true),
		new(12, "radioMute", Key.F8,
			"Helmet Radio Mute", "头盔无线电静音",
			"Quickly mute or unmute your helmet radio microphone.",
			"快速静音或取消静音头盔无线电麦克风。"),
		new(13, "radioSettings", Key.F9,
			"Helmet Radio Settings", "头盔无线电设置",
			"Open or close the in-game Helmet Radio settings panel.",
			"打开或关闭游戏内头盔无线电设置面板。"),
		new(14, "finaleHud", Key.F10,
			"Finale HUD", "结局界面",
			"Show or hide multiplayer indicators in the Eye and credits.",
			"在宇宙之眼和制作人员名单中显示或隐藏多人状态栏。")
	};

	// The journal hotkey is the only action that handles the C+Y+N / C+Y+M chord
	// itself, so it is the only action that may share a key with that chord.
	internal const int JournalIndex = 6;

	// Spare keys used only while repairing invalid/duplicate legacy slots after every
	// per-action default is already taken by a preserved binding.
	private static readonly Key[] FallbackKeys =
	{
		Key.F1, Key.F2, Key.F3, Key.F4, Key.F5, Key.F6, Key.F11, Key.F12,
		Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5,
		Key.Digit6, Key.Digit7, Key.Digit8, Key.Digit9, Key.Digit0,
		Key.A, Key.D, Key.E, Key.F, Key.I, Key.J, Key.K, Key.L, Key.O, Key.P,
		Key.Q, Key.S, Key.U, Key.W, Key.X, Key.Z,
		Key.Home, Key.End, Key.PageUp, Key.PageDown, Key.Insert, Key.Delete,
		Key.UpArrow, Key.DownArrow, Key.LeftShift, Key.LeftCtrl
	};

	private static readonly Dictionary<Key, Key> Bindings = new();

	public static int Count => ActionTable.Length;

	public static CompanionKeyAction[] Actions => ActionTable;

	public static event Action BindingsChanged;

	public static Key Get(Key key) => Bindings.TryGetValue(key, out var mapped) ? mapped : key;

	public static Key GetAt(int index)
	{
		if (index < 0 || index >= ActionTable.Length)
		{
			return Key.None;
		}
		return Get(ActionTable[index].DefaultKey);
	}

	public static Key DefaultAt(int index)
	{
		if (index < 0 || index >= ActionTable.Length)
		{
			return Key.None;
		}
		return ActionTable[index].DefaultKey;
	}

	public static bool IsChordReservedKey(Key key) => key is Key.C or Key.Y or Key.M or Key.N;

	public static bool IsBindableKey(Key key)
	{
		if (!Enum.IsDefined(typeof(Key), key))
		{
			return false;
		}

		return key switch
		{
			Key.None or Key.Escape or Key.LeftWindows or Key.RightWindows
				or Key.ContextMenu or Key.PrintScreen or Key.Pause
				or Key.ScrollLock or Key.NumLock or Key.IMESelected => false,
			_ => true
		};
	}

	public static bool Configure(string text)
	{
		var keys = text?.Split(',');
		if (keys == null || keys.Length != ActionTable.Length)
		{
			return false;
		}
		var used = new HashSet<Key>();
		var next = new Key[ActionTable.Length];
		for (var i = 0; i < keys.Length; i++)
		{
			if (!Enum.TryParse(keys[i].Trim(), true, out next[i])
				|| !IsBindableKey(next[i]) || !used.Add(next[i]))
			{
				return false;
			}
			if (i != JournalIndex && IsChordReservedKey(next[i]))
			{
				return false;
			}
		}
		for (var i = 0; i < keys.Length; i++)
		{
			Bindings[ActionTable[i].DefaultKey] = next[i];
		}
		BindingsChanged?.Invoke();
		return true;
	}

	/// <summary>
	/// Best-effort migration for a legacy comma-separated binding list: preserves every valid,
	/// non-conflicting binding and falls back to defaults only for invalid, forbidden, reserved,
	/// or conflicting slots. Returns false if the input has the wrong slot count or zero valid keys.
	/// </summary>
	public static bool ConfigurePartial(string text)
	{
		var keys = text?.Split(',');
		var legacyFourteen = keys?.Length == 14;
		if (legacyFourteen)
		{
			// Legacy settings predate the optional finale HUD shortcut.
			// Require at least one valid, non-reserved key among the original 14 slots
			// before appending the default F10 so a fully corrupt list keeps its .bak.
			var anyValid = false;
			for (var i = 0; i < 14; i++)
			{
				if (!Enum.TryParse(keys[i].Trim(), true, out Key parsed) || !IsBindableKey(parsed))
				{
					continue;
				}
				if (IsChordReservedKey(parsed))
				{
					continue;
				}
				anyValid = true;
				break;
			}
			if (!anyValid) return false;
			text += ",F10";
			keys = text.Split(',');
		}
		if (keys == null || keys.Length != ActionTable.Length)
		{
			return false;
		}

		if (Configure(text))
		{
			return true;
		}

		var next = new Key[ActionTable.Length];
		var assigned = new bool[ActionTable.Length];
		var used = new HashSet<Key>();
		var validCount = 0;

		// Pass 1: apply every valid, non-reserved, non-duplicate entry from the legacy CSV.
		for (var i = 0; i < ActionTable.Length; i++)
		{
			if (!Enum.TryParse(keys[i].Trim(), true, out Key parsed) || !IsBindableKey(parsed))
			{
				continue;
			}
			if (i != JournalIndex && IsChordReservedKey(parsed))
			{
				continue;
			}
			if (used.Add(parsed))
			{
				next[i] = parsed;
				assigned[i] = true;
				if (!legacyFourteen || i < 14)
				{
					validCount++;
				}
			}
		}

		if (validCount == 0)
		{
			return false;
		}

		// Pass 2: assign own defaults for unassigned slots whenever their default is still free.
		for (var i = 0; i < ActionTable.Length; i++)
		{
			if (assigned[i])
			{
				continue;
			}
			TryAssignFallback(i, ActionTable[i].DefaultKey, next, assigned, used);
		}

		// Pass 3: try defaults of other actions that those actions are not currently using.
		for (var i = 0; i < ActionTable.Length; i++)
		{
			if (assigned[i])
			{
				continue;
			}
			for (var j = 0; j < ActionTable.Length; j++)
			{
				if (TryAssignFallback(i, ActionTable[j].DefaultKey, next, assigned, used))
				{
					break;
				}
			}
		}

		// Pass 4: all defaults are occupied, so use spare allowed keys.
		for (var i = 0; i < ActionTable.Length; i++)
		{
			if (assigned[i])
			{
				continue;
			}
			for (var j = 0; j < FallbackKeys.Length && !assigned[i]; j++)
			{
				TryAssignFallback(i, FallbackKeys[j], next, assigned, used);
			}
		}

		// Last resort: any remaining bindable key keeps the migration total.
		for (var i = 0; i < ActionTable.Length; i++)
		{
			if (assigned[i])
			{
				continue;
			}
			foreach (Key candidate in Enum.GetValues(typeof(Key)))
			{
				if (TryAssignFallback(i, candidate, next, assigned, used))
				{
					break;
				}
			}
		}

		for (var i = 0; i < ActionTable.Length; i++)
		{
			Bindings[ActionTable[i].DefaultKey] = next[i];
		}
		BindingsChanged?.Invoke();
		return true;
	}

	private static bool TryAssignFallback(int slot, Key key, Key[] next, bool[] assigned, HashSet<Key> used)
	{
		if (key == Key.None || used.Contains(key) || !IsBindableKey(key))
		{
			return false;
		}
		if (slot != JournalIndex && IsChordReservedKey(key))
		{
			return false;
		}
		next[slot] = key;
		assigned[slot] = true;
		used.Add(key);
		return true;
	}

	public static CompanionRebindResult TryRebind(int index, Key newKey, out int swappedWithIndex)
	{
		swappedWithIndex = -1;
		if (index < 0 || index >= ActionTable.Length)
		{
			return CompanionRebindResult.RejectedInvalidKey;
		}
		if (!IsBindableKey(newKey))
		{
			return CompanionRebindResult.RejectedInvalidKey;
		}
		if (index != JournalIndex && IsChordReservedKey(newKey))
		{
			return CompanionRebindResult.RejectedReservedChord;
		}

		var currentKey = GetAt(index);
		if (currentKey == newKey)
		{
			return CompanionRebindResult.Applied;
		}

		var conflictIndex = -1;
		for (var i = 0; i < ActionTable.Length; i++)
		{
			if (i != index && GetAt(i) == newKey)
			{
				conflictIndex = i;
				break;
			}
		}

		if (conflictIndex >= 0)
		{
			// Never swap a chord-reserved key onto a non-journal action.
			if (conflictIndex != JournalIndex && IsChordReservedKey(currentKey))
			{
				return CompanionRebindResult.RejectedReservedChord;
			}

			Bindings[ActionTable[index].DefaultKey] = newKey;
			Bindings[ActionTable[conflictIndex].DefaultKey] = currentKey;
			swappedWithIndex = conflictIndex;
			BindingsChanged?.Invoke();
			return CompanionRebindResult.Swapped;
		}

		Bindings[ActionTable[index].DefaultKey] = newKey;
		BindingsChanged?.Invoke();
		return CompanionRebindResult.Applied;
	}

	public static void ResetDefaults()
	{
		for (var i = 0; i < ActionTable.Length; i++)
		{
			Bindings[ActionTable[i].DefaultKey] = ActionTable[i].DefaultKey;
		}
		BindingsChanged?.Invoke();
	}

	public static string Serialize()
	{
		var parts = new string[ActionTable.Length];
		for (var i = 0; i < ActionTable.Length; i++)
		{
			parts[i] = GetAt(i).ToString();
		}
		return string.Join(",", parts);
	}
}
