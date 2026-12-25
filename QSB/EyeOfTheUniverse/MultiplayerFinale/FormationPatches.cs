using HarmonyLib;
using QSB.Patches;
using QSB.TriggerSync.WorldObjects;
using UnityEngine;

namespace QSB.EyeOfTheUniverse.MultiplayerFinale;

[HarmonyPatch(typeof(CosmicInflationController))]
public sealed class FormationPatches : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnClientConnect;

	[HarmonyPrefix, HarmonyPatch(nameof(CosmicInflationController.FinishFormation))]
	private static bool Defer(CosmicInflationController __instance)
	{
		var current = QSBInflationTrigger.Current;
		return current == null || current.TriggerOwner != __instance || !current.DeferFormation();
	}

	[HarmonyPostfix, HarmonyPatch(nameof(CosmicInflationController.UpdateFormation))]
	private static void HideEarlySphere(CosmicInflationController __instance)
	{
		var current = QSBInflationTrigger.Current;
		if (current != null && current.TriggerOwner == __instance && current.HideSphere)
		{
			__instance._possibilitySphereRoot.localScale = Vector3.zero;
			foreach (var renderer in __instance._smokeStreamRenderers) renderer.SetActivation(false);
		}
	}
}
