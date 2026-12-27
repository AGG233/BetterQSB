using HarmonyLib;
using QSB.Messaging;
using QSB.Patches;
using QSB.Player;
using QSB.QuantumSync.Messages;
using QSB.QuantumSync.WorldObjects;
using QSB.Spectate;
using QSB.WorldSync;
using System.Linq;

namespace QSB.QuantumSync.Patches.Common;

[HarmonyPatch(typeof(QuantumObject))]
public class QuantumObjectPatches : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnClientConnect;

	[HarmonyPrefix]
	[HarmonyPatch(nameof(QuantumObject.OnSwitchActiveCamera))]
	public static bool OnSwitchActiveCamera(QuantumObject __instance, OWCamera __0) =>
		!SpectateManager.IsSpectateSwitch(__0)
		&& !(QSBWorldSync.AllObjectsReady && QuantumManager.IsVisibleToOtherPlayers(__instance));

	[HarmonyPrefix]
	[HarmonyPatch(nameof(QuantumObject.IsLockedByPlayerContact))]
	public static bool IsLockedByPlayerContact(out bool __result, QuantumObject __instance)
	{
		// note: an invisible player still physically stands on the object (and still
		// rides it when it moves) - entanglement itself is NOT filtered here.
		// what is filtered is whether their presence counts as "lock": an invisible
		// player has no flashlight, so only real illumination can lock the object.
		var playersEntangled = QuantumManager.GetEntangledPlayers(__instance);
		__result = playersEntangled.Count() != 0
			&& (__instance.IsIlluminated()
				|| playersEntangled.Any(x => PlayerInterference.CanInfluenceWorld(x) && x.FlashlightActive));
		return false;
	}

	[HarmonyPostfix]
	[HarmonyPatch(nameof(QuantumObject.SetIsQuantum))]
	public static void SetIsQuantum(QuantumObject __instance)
	{
		if (!Remote && QSBWorldSync.AllObjectsReady
			&& __instance.TryGetWorldObject<IQSBQuantumObject>(out var worldObject))
		{
			// non-owners should still be able to set it quantum
			// ie the eye reibeck building if a non owner walks over to it
			worldObject.SendMessage(new SetIsQuantumMessage(__instance.IsQuantum()));
		}
	}

	[HarmonyPrefix]
	[HarmonyPatch(nameof(QuantumObject.OnProbeSnapshot))]
	public static bool OnProbeSnapshot()
	{
		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(nameof(QuantumObject.OnProbeSnapshotRemoved))]
	public static bool OnProbeSnapshotRemoved()
	{
		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(nameof(QuantumObject.IsLockedByProbeSnapshot))]
	public static bool IsLockedByProbeSnapshot(QuantumObject __instance, ref bool __result)
	{
		if (!QSBWorldSync.AllObjectsReady || !__instance.TryGetWorldObject<IQSBQuantumObject>(out var worldObject))
		{
			return true;
		}

		// TODO: this should just be equal to _visibleinprobesnapshot. check if theyre in sync and just go back to using that like we did before
		var visibleToProbePlayers = worldObject.GetVisibleToProbePlayers();
		__result = visibleToProbePlayers.Any(x => !x.IsDeadOrAwaitingRespawn);
		return false;
	}
}
