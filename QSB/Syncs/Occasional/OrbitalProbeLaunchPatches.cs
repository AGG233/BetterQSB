using HarmonyLib;
using QSB.Messaging;
using QSB.Patches;
using QSB.Utility;

namespace QSB.Syncs.Occasional;

[HarmonyPatch(typeof(OrbitalProbeLaunchController))]
public class OrbitalProbeLaunchPatches : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnClientConnect;

	// Vanilla sets _hasLaunchedProbe after calling LaunchProbe, even if a
	// prefix skipped it. Hold the timer itself until the host fires.
	[HarmonyPrefix]
	[HarmonyPatch(nameof(OrbitalProbeLaunchController.FixedUpdate))]
	public static bool WaitForLaunch(OrbitalProbeLaunchController __instance) =>
		QSBCore.IsHost || __instance._hasLaunchedProbe;

	[HarmonyPrefix]
	[HarmonyPatch(nameof(OrbitalProbeLaunchController.LaunchProbe))]
	public static bool LaunchProbe_Prefix() => QSBCore.IsHost || Remote;

	[HarmonyPostfix]
	[HarmonyPatch(nameof(OrbitalProbeLaunchController.LaunchProbe))]
	public static void LaunchProbe_Postfix(OrbitalProbeLaunchController __instance)
	{
		if (!QSBCore.IsHost || __instance == null)
		{
			return;
		}

		var giantsDeep = Locator.GetAstroObject(AstroObject.Name.GiantsDeep);
		if (giantsDeep == null)
		{
			return;
		}

		var cannonRelRot = giantsDeep.transform.ToRelRot(__instance.transform.rotation);
		new OrbitalProbeLaunchMessage(cannonRelRot).Send();

		var cannonBody = __instance.GetAttachedOWRigidbody();
		var probeBody = __instance._probeBody;
		foreach (var sync in OccasionalTransformSync.Instances)
		{
			if (sync != null && (sync.AttachedRigidbody == cannonBody || sync.AttachedRigidbody == probeBody))
			{
				sync.ForceSend();
			}
		}
	}
}
