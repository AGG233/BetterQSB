using System;
using QSB.Inputs;

namespace UnityEngine
{
	public enum InputMode
	{
		Character = 1,
		Dialogue = 4,
		ShipComputer = 8,
		Map = 0x10,
		Menu = 0x40,
		KeyboardInput = 0x8000,
		None = 0x10000
	}
}

class ShortcutTest
{
	static void Check(bool ok, string name)
	{
		if (!ok) throw new Exception(name);
		Console.WriteLine("PASS " + name);
	}

	static void Main()
	{
		Check(CompanionShortcutGate.Allows(UnityEngine.InputMode.Character, false), "character mode allows shortcuts");
		Check(!CompanionShortcutGate.Allows(UnityEngine.InputMode.Dialogue, false), "dialogue blocks shortcuts");
		Check(!CompanionShortcutGate.Allows(UnityEngine.InputMode.ShipComputer, false), "ship computer blocks shortcuts");
		Check(!CompanionShortcutGate.Allows(UnityEngine.InputMode.Menu, false), "menu blocks shortcuts");
		Check(!CompanionShortcutGate.Allows(UnityEngine.InputMode.None, false), "none blocks shortcuts");
		Check(CompanionShortcutGate.Allows(UnityEngine.InputMode.Dialogue, true), "spectating still allows its keys");
	}
}
