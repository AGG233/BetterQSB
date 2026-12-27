using HarmonyLib;
using QSB.Patches;
using QSB.TriggerSync.WorldObjects;
#pragma warning disable CS0162 // The performance switch is a compile-time constant.

namespace QSB.EyeOfTheUniverse.MultiplayerFinale;

// The vanilla conversation (including its final condition changes) runs first.
[HarmonyPatch(typeof(TravelerEyeController), nameof(TravelerEyeController.OnEndConversation))]
public sealed class FormationPatches : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnClientConnect;

	[HarmonyPostfix]
	private static void Invite(TravelerEyeController __instance)
	{
		if (!QSBInflationTrigger.EnablePlayerPerformance) return;
		QSBInflationTrigger.Current?.Invite(__instance);
	}
}
