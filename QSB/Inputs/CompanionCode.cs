using QSB.Companion;
using QSB.Player;
using UnityEngine;
using UnityEngine.InputSystem;

namespace QSB.Inputs;

internal static class CompanionCode
{
	private static float _start = -1;
	private static bool _latched;
	internal static bool Unlocked => PlayerPrefs.GetInt("QSB.Companion.Unlocked") == 1;
	internal static bool Chord => Keyboard.current is { } kb && kb.cKey.isPressed && kb.yKey.isPressed
		&& (kb.mKey.isPressed || kb.nKey.isPressed);
	internal static bool SuppressMap => Chord && CompanionSession.CanType;

	internal static void Reset()
	{
		_start = -1;
		_latched = false;
	}

	internal static void Update()
	{
		var kb = Keyboard.current;
		if (kb == null || !(kb.cKey.isPressed || kb.yKey.isPressed || kb.mKey.isPressed || kb.nKey.isPressed))
		{
			Reset();
			return;
		}

		if (!Chord || !CompanionSession.CanType || CompanionSession.BlockShortcuts)
		{
			_start = -1;
			return;
		}
		if (_start < 0) _start = Time.unscaledTime;
		if (_latched || Time.unscaledTime - _start < .5f) return;
		_latched = true;
		PlayerPrefs.SetInt("QSB.Companion.Unlocked", 1);
		CompanionSession.SetEnabled(true);
		PlayerStatusHUD.Notify(CompanionSession.Chinese ? "已开启无剧透模式" : "Spoiler-free mode enabled");
	}
}
