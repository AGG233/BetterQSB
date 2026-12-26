using System;
using QSB.Inputs;
using UnityEngine.InputSystem;

namespace UnityEngine.InputSystem
{
	public enum Key
	{
		None,
		A, B, C, D, E, F, G, H, I, J, K, L, M, N, O, P, Q, R, S, T, U, V, W, X, Y, Z,
		Escape, LeftArrow, RightArrow, CapsLock, LeftAlt, F7, F8, F9
	}
}

class KeysTest
{
	const string Defaults = "V,B,H,T,LeftArrow,RightArrow,N,G,R,CapsLock,LeftAlt,F7,F8,F9";

	static void Check(bool ok, string name)
	{
		if (!ok) throw new Exception(name);
		Console.WriteLine("PASS " + name);
	}

	static void Main()
	{
		Check(CompanionKeys.Configure(Defaults), "default bindings accepted");
		Check(CompanionKeys.Get(Key.N) == Key.N && CompanionKeys.Get(Key.V) == Key.V, "default mappings applied");
		Check(!CompanionKeys.Configure("V,B,H,T,LeftArrow,RightArrow,N,G,R,CapsLock,LeftAlt,F7,F8"), "wrong count rejected");
		Check(!CompanionKeys.Configure("V,V,H,T,LeftArrow,RightArrow,N,G,R,CapsLock,LeftAlt,F7,F8,F9"), "duplicates rejected");
		Check(!CompanionKeys.Configure("V,B,H,T,LeftArrow,RightArrow,N,G,R,CapsLock,LeftAlt,F7,F8,Bogus"), "unknown key rejected");
		Check(!CompanionKeys.Configure("C,B,H,T,LeftArrow,RightArrow,N,G,R,CapsLock,LeftAlt,F7,F8,F9"),
			"non-journal action cannot bind a chord key");
		Check(!CompanionKeys.Configure("V,N,H,T,LeftArrow,RightArrow,N,G,R,CapsLock,LeftAlt,F7,F8,F9"),
			"cannot bind N to another action");
		Check(CompanionKeys.Get(Key.V) == Key.V && CompanionKeys.Get(Key.N) == Key.N, "rejected config leaves bindings unchanged");
		Check(CompanionKeys.Configure("V,B,H,T,LeftArrow,RightArrow,M,G,R,CapsLock,LeftAlt,F7,F8,F9") && CompanionKeys.Get(Key.N) == Key.M,
			"journal hotkey may still use a guarded chord key");
		Check(CompanionKeys.Configure("A,B,H,T,LeftArrow,RightArrow,N,G,R,CapsLock,LeftAlt,F7,F8,F9") && CompanionKeys.Get(Key.V) == Key.A,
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
