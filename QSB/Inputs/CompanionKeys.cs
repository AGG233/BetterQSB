using System;
using System.Collections.Generic;
using UnityEngine.InputSystem;

namespace QSB.Inputs;

internal static class CompanionKeys
{
	private static readonly Key[] Defaults = { Key.V, Key.B, Key.H, Key.T, Key.LeftArrow, Key.RightArrow, Key.N,
		Key.G, Key.R, Key.CapsLock, Key.LeftAlt, Key.F7, Key.F8, Key.F9 };
	// the journal hotkey is the only action that handles the C+Y+N / C+Y+M chord
	// itself, so it is the only action that may share a key with that chord.
	private const int JournalIndex = 6;
	private static readonly Dictionary<Key, Key> Bindings = new();
	public static Key Get(Key key) => Bindings.TryGetValue(key, out var mapped) ? mapped : key;

	public static bool Configure(string text)
	{
		var keys = text?.Split(',');
		if (keys == null || keys.Length != Defaults.Length) return false;
		var used = new HashSet<Key>();
		var next = new Key[Defaults.Length];
		for (var i = 0; i < keys.Length; i++)
		{
			if (!Enum.TryParse(keys[i].Trim(), true, out next[i]) || !Enum.IsDefined(typeof(Key), next[i])
				|| next[i] == Key.None || !used.Add(next[i])) return false;
			if (i != JournalIndex && next[i] is Key.C or Key.Y or Key.M or Key.N) return false;
		}
		for (var i = 0; i < keys.Length; i++) Bindings[Defaults[i]] = next[i];
		return true;
	}
}
