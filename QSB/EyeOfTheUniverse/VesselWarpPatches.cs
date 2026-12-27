using HarmonyLib;
using QSB.Patches;

namespace QSB.EyeOfTheUniverse;

[HarmonyPatch(typeof(VesselWarpController))]
public class VesselWarpPatches : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnClientConnect;

	[HarmonyPrefix]
	[HarmonyPatch(nameof(VesselWarpController.WarpVessel))]
	public static void WarpVessel(VesselWarpController __instance, ref bool debugWarp)
	{
		if (debugWarp || __instance == null)
		{
			return;
		}

		var playerDetector = Locator.GetPlayerDetector();
		var inBridge = __instance._bridgeVolume != null
			&& playerDetector != null
			&& __instance._bridgeVolume.IsTrackingObject(playerDetector);

		if (!inBridge || PlayerState.IsInsideShip() || PlayerState.InDreamWorld())
		{
			debugWarp = true;
		}
	}
}
