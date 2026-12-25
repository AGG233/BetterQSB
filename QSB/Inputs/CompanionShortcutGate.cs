using UnityEngine;

namespace QSB.Inputs;

internal static class CompanionShortcutGate
{
	public static bool Allows(InputMode mode, bool spectating) =>
		spectating || mode == InputMode.Character;
}
