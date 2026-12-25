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
	}
}
