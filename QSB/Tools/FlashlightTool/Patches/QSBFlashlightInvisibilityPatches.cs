using HarmonyLib;
using QSB.Patches;
using QSB.Player;

namespace QSB.Tools.FlashlightTool.Patches;

/// <summary>
/// invisible players cannot use their flashlight. <br/>
/// the flashlight is a player-owned light source, which is exactly what the mechanisms and the
/// quantum illumination check react to, so it must stay off while invisible.
/// </summary>
[HarmonyPatch(typeof(Flashlight))]
public class QSBFlashlightInvisibilityPatches : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnClientConnect;

	[HarmonyPrefix]
	[HarmonyPatch(nameof(Flashlight.TurnOn))]
	public static bool TurnOn()
	{
		// blocking turn-on means the "TurnOnFlashlight" event never fires, so the
		// PlayerFlashlightMessage is never sent either - no remote player can be lit
		// by the flashlight of someone who isnt there.
		return !QSBInvisibility.IsInvisible;
	}
}
