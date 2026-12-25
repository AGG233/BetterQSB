using QSB.Companion;
using QSB.Inputs;
using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace QSB.Companion
{
	static class CompanionSession
	{
		public static bool CanType = true, BlockShortcuts, Chinese = true;
		public static int Activations;
		public static void SetEnabled(bool value) { if (value) Activations++; }
	}
}
namespace QSB.Player
{
	static class PlayerStatusHUD { public static void Notify(string text) { } }
}
namespace UnityEngine
{
	static class Time { public static float unscaledTime; }
	static class PlayerPrefs
	{
		static int _value;
		public static int GetInt(string name) => _value;
		public static void SetInt(string name, int value) => _value=value;
	}
}
namespace UnityEngine.InputSystem
{
	class Button { public bool isPressed; }
	class Keyboard
	{
		public static Keyboard current = new();
		public Button cKey = new(), yKey = new(), nKey = new(), mKey = new();
	}
}
class ChordTest
{
	static void Input(string keys, float delta)
	{
		var k = Keyboard.current;
		k.cKey.isPressed = keys.Contains("c");
		k.yKey.isPressed = keys.Contains("y");
		k.nKey.isPressed = keys.Contains("n");
		k.mKey.isPressed = keys.Contains("m");
		Time.unscaledTime += delta;
		CompanionCode.Update();
	}
	static void Check(bool ok, string name)
	{
		if (!ok) throw new Exception(name);
		Console.WriteLine("PASS " + name);
	}
	static void Main()
	{
		Input("c",0); Input("y",.2f); Input("m",.2f);
		Input("cym",0); Input("cym",.43f); Input("",0);
		Check(!CompanionCode.Unlocked,"sequential keys and short chord rejected");
		CompanionSession.CanType=false;
		Input("cyn",0); Input("cyn",1);
		CompanionSession.CanType=true; CompanionSession.BlockShortcuts=true;
		Input("cyn",1); Input("cyn",1);
		Check(!CompanionCode.Unlocked,"typing and modal chord rejected");
		CompanionSession.BlockShortcuts=false;
		Input("cyn",0); Input("cyn",.51f);
		Check(CompanionCode.Unlocked && CompanionSession.Activations==1, "CYN activates");
		Input("cyn",.7f); Input("cy",0); Input("cym",0); Input("cym",1);
		Check(CompanionSession.Activations==1, "latch until release");
		Input("",0); Input("cym",0); Input("cym",.51f);
		Check(CompanionSession.Activations==2 && CompanionCode.SuppressMap, "CYM activates and suppresses map");
	}
}
