using System;
using System.Linq;
using QSB.Inputs;
using UnityEngine.InputSystem;

class KeysTest
{
	static readonly string Defaults = string.Join(",", Enumerable.Range(0, CompanionKeys.Count)
		.Select(i => CompanionKeys.DefaultAt(i).ToString()));

	static string WithKey(int index, string key)
	{
		var slots = Defaults.Split(',');
		slots[index] = key;
		return string.Join(",", slots);
	}

	static void Check(bool ok, string name)
	{
		if (!ok) throw new Exception(name);
		Console.WriteLine("PASS " + name);
	}

	static bool AllUnique()
	{
		return Enumerable.Range(0, CompanionKeys.Count)
			.Select(CompanionKeys.GetAt)
			.Distinct()
			.Count() == CompanionKeys.Count;
	}

	static void Main()
	{
		Check(CompanionKeys.ConfigurePartial("V,B,H,T,LeftArrow,RightArrow,N,G,R,CapsLock,LeftAlt,F7,F8,F9"), "migrate 14-key legacy bindings");
		Check(CompanionKeys.GetAt(14) == Key.F10 && AllUnique(), "14-key migration appends F10 without conflicts");
		Check(!CompanionKeys.ConfigurePartial("C,Y,M,C,Y,M,Invalid,C,Y,M,C,Y,M,C"),
			"14-key legacy list with only reserved/invalid keys is rejected");
		Check(!CompanionKeys.ConfigurePartial("Bad1,Bad2,Bad3,Bad4,Bad5,Bad6,Bad7,Bad8,Bad9,Bad10,Bad11,Bad12,Bad13,Bad14"),
			"14-key completely corrupt list is rejected before appending F10");
		Check(!CompanionKeys.ConfigurePartial("Bad1,Bad2,Bad3,Bad4,Bad5,Bad6,C,Bad8,Bad9,Bad10,Bad11,Bad12,Bad13,Bad14"),
			"14-key list with only reserved key in journal slot is rejected");
		Check(CompanionKeys.ConfigurePartial("F10,B,H,T,LeftArrow,RightArrow,N,G,R,CapsLock,LeftAlt,F7,F8,F9") && AllUnique(),
			"14-key list conflicting with F10 migrates uniquely");
		Check(CompanionKeys.Configure(Defaults), "default bindings accepted");
		Check(CompanionKeys.Get(Key.N) == Key.N && CompanionKeys.Get(Key.V) == Key.V, "default mappings applied");
		Check(!CompanionKeys.Configure("V,B,H,T,LeftArrow,RightArrow,N,G,R,CapsLock,LeftAlt,F7,F8"), "wrong count rejected");
		foreach (var invalid in new[] { "B", "Bogus", "99999", "-1", "None", "Escape", "LeftWindows", "PrintScreen" })
			Check(!CompanionKeys.Configure(WithKey(0, invalid)), "reject invalid full-length mapping " + invalid);
		Check(!CompanionKeys.IsBindableKey(Key.None) && !CompanionKeys.IsBindableKey(Key.Escape)
			&& !CompanionKeys.IsBindableKey(Key.LeftWindows) && !CompanionKeys.IsBindableKey(Key.RightWindows)
			&& !CompanionKeys.IsBindableKey(Key.ContextMenu) && !CompanionKeys.IsBindableKey(Key.PrintScreen)
			&& !CompanionKeys.IsBindableKey(Key.Pause) && !CompanionKeys.IsBindableKey(Key.ScrollLock)
			&& !CompanionKeys.IsBindableKey(Key.NumLock) && !CompanionKeys.IsBindableKey(Key.IMESelected)
			&& CompanionKeys.IsBindableKey(Key.V) && CompanionKeys.IsBindableKey(Key.CapsLock),
			"IsBindableKey blocks forbidden system keys");
		Check(!CompanionKeys.Configure("C,B,H,T,LeftArrow,RightArrow,N,G,R,CapsLock,LeftAlt,F7,F8,F9,F10"),
			"non-journal action cannot bind a chord key");
		Check(!CompanionKeys.Configure("V,N,H,T,LeftArrow,RightArrow,N,G,R,CapsLock,LeftAlt,F7,F8,F9,F10"),
			"cannot bind N to another action");
		Check(CompanionKeys.Get(Key.V) == Key.V && CompanionKeys.Get(Key.N) == Key.N, "rejected config leaves bindings unchanged");
		Check(CompanionKeys.Configure("V,B,H,T,LeftArrow,RightArrow,M,G,R,CapsLock,LeftAlt,F7,F8,F9,F10") && CompanionKeys.Get(Key.N) == Key.M,
			"journal hotkey may still use a guarded chord key");
		Check(CompanionKeys.Configure("A,B,H,T,LeftArrow,RightArrow,N,G,R,CapsLock,LeftAlt,F7,F8,F9,F10") && CompanionKeys.Get(Key.V) == Key.A,
			"regular rebinding still works");

		// Per-action rebinding (vanilla-style UI flow)
		var changeCount = 0;
		CompanionKeys.BindingsChanged += () => changeCount++;
		CompanionKeys.ResetDefaults();
		Check(CompanionKeys.Serialize() == Defaults, "reset defaults restores serialized string");

		var res = CompanionKeys.TryRebind(0, Key.K, out var swapped);
		Check(res == CompanionRebindResult.Applied && swapped == -1 && CompanionKeys.Get(Key.V) == Key.K,
			"single action rebind applies cleanly");

		res = CompanionKeys.TryRebind(0, Key.B, out swapped);
		Check(res == CompanionRebindResult.Swapped && swapped == 1 && CompanionKeys.Get(Key.V) == Key.B && CompanionKeys.Get(Key.B) == Key.K,
			"conflicting key swaps with other action");

		res = CompanionKeys.TryRebind(0, Key.C, out swapped);
		Check(res == CompanionRebindResult.RejectedReservedChord && CompanionKeys.Get(Key.V) == Key.B,
			"single rebind blocks chord keys on non-journal actions");

		res = CompanionKeys.TryRebind(CompanionKeys.JournalIndex, Key.B, out swapped);
		Check(res == CompanionRebindResult.RejectedReservedChord && CompanionKeys.Get(Key.N) == Key.N,
			"journal swap cannot push N onto a non-journal action");

		res = CompanionKeys.TryRebind(CompanionKeys.JournalIndex, Key.M, out swapped);
		Check(res == CompanionRebindResult.Applied && CompanionKeys.Get(Key.N) == Key.M,
			"journal action can rebind to chord key M");

		res = CompanionKeys.TryRebind(0, Key.Escape, out swapped);
		Check(res == CompanionRebindResult.RejectedInvalidKey, "Escape cannot be bound");

		res = CompanionKeys.TryRebind(0, Key.LeftWindows, out swapped);
		Check(res == CompanionRebindResult.RejectedInvalidKey, "LeftWindows cannot be bound");

		// Partial legacy migration keeps valid overrides while resetting only reserved/invalid slots
		Check(CompanionKeys.ConfigurePartial("K,B,H,T,LeftArrow,RightArrow,N,C,R,CapsLock,LeftAlt,F7,F8,F9,F10"),
			"partial migration accepts legacy CSV with one chord-reserved non-journal slot");
		Check(CompanionKeys.GetAt(0) == Key.K && CompanionKeys.GetAt(7) == Key.G,
			"partial migration keeps valid override K and resets reserved slot 7 to default G");

		Check(CompanionKeys.ConfigurePartial("Escape,B,H,T,LeftArrow,RightArrow,V,G,R,CapsLock,LeftAlt,F7,F8,F9,F10"),
			"partial migration keeps valid binding when an invalid slot shares its default");
		var repaired = CompanionKeys.GetAt(0);
		Check(CompanionKeys.GetAt(CompanionKeys.JournalIndex) == Key.V
			&& repaired != Key.None && CompanionKeys.IsBindableKey(repaired)
			&& !CompanionKeys.IsChordReservedKey(repaired) && repaired != Key.V && AllUnique(),
			"partial migration keeps journal V and repairs the invalid slot with an allowed spare key");
		Check(Enumerable.Range(1, CompanionKeys.Count - 1)
			.Where(i => i != CompanionKeys.JournalIndex)
			.All(i => CompanionKeys.GetAt(i) == CompanionKeys.DefaultAt(i)),
			"partial migration leaves unrelated valid bindings untouched");

		Check(!CompanionKeys.ConfigurePartial("not,enough"), "partial migration rejects wrong slot count");
		Check(!CompanionKeys.ConfigurePartial("Bogus,Bogus,Bogus,Bogus,Bogus,Bogus,Bogus,Bogus,Bogus,Bogus,Bogus,Bogus,Bogus,Bogus"),
			"partial migration rejects all-invalid CSV");

		CompanionKeys.ResetDefaults();

		var journalAction = CompanionKeys.Actions[CompanionKeys.JournalIndex];
		Check(!journalAction.EnglishTooltip.Contains("C / Y / M / N")
			&& !journalAction.ChineseTooltip.Contains("C / Y / M / N")
			&& !journalAction.EnglishTooltip.ToLowerInvariant().Contains("cym")
			&& !journalAction.EnglishTooltip.ToLowerInvariant().Contains("cyn")
			&& !journalAction.ChineseTooltip.ToLowerInvariant().Contains("cym")
			&& !journalAction.ChineseTooltip.ToLowerInvariant().Contains("cyn"),
			"travel journal tooltips omit chord hints");

		Check(changeCount >= 4, "BindingsChanged fires on rebind and reset");

		// Verify companion-only gating flags and spoiler-free Chinese labels
		Check(CompanionKeys.Actions[0].CompanionOnly && CompanionKeys.Actions[0].ChineseLabel == "量子态",
			"invisibility is companion-only and labeled Quantum State");
		Check(CompanionKeys.Actions[10].CompanionOnly && CompanionKeys.Actions[11].CompanionOnly,
			"private channel and mode toggle are companion-only");
		Check(!CompanionKeys.Actions[7].CompanionOnly && !CompanionKeys.Actions[8].CompanionOnly
			&& !CompanionKeys.Actions[9].CompanionOnly && !CompanionKeys.Actions[12].CompanionOnly
			&& !CompanionKeys.Actions[13].CompanionOnly,
			"general helmet radio actions remain visible before unlock");
		for (var i = 0; i < CompanionKeys.Count; i++)
		{
			var a = CompanionKeys.Actions[i];
			Check(!a.ChineseLabel.Contains("陪玩") && !a.ChineseTooltip.Contains("陪玩"),
				"no companion wording in keybind " + a.Id);
		}
	}
}
