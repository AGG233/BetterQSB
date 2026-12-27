using HarmonyLib;
using QSB.Patches;

namespace QSB.EchoesOfTheEye.Ghosts.Patches;

[HarmonyPatch(typeof(GhostGrabController))]
public class GhostGrabPatches : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnClientConnect;

	[HarmonyPrefix]
	[HarmonyPatch(nameof(GhostGrabController.OnStartLiftPlayer))]
	public static bool OnStartLiftPlayer(GhostGrabController __instance)
	{
		return __instance._playerAttached;
	}

	[HarmonyPrefix]
	[HarmonyPatch(nameof(GhostGrabController.OnExtinguishPlayerLantern))]
	public static bool OnExtinguishPlayerLantern(GhostGrabController __instance)
	{
		return __instance._playerAttached;
	}

	[HarmonyPrefix]
	[HarmonyPatch(nameof(GhostGrabController.OnSnapPlayerNeck))]
	public static bool OnSnapPlayerNeck(GhostGrabController __instance)
	{
		return __instance._playerAttached;
	}
}
