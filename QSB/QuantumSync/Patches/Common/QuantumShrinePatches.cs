using HarmonyLib;
using QSB.Messaging;
using QSB.Patches;
using QSB.Player;
using QSB.QuantumSync.Messages;
using QSB.QuantumSync.Patches.Server;
using QSB.QuantumSync.WorldObjects;
using QSB.WorldSync;
using System.Linq;

namespace QSB.QuantumSync.Patches.Common;

[HarmonyPatch(typeof(QuantumShrine))]
public class QuantumShrinePatches : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnClientConnect;

	[HarmonyPrefix]
	[HarmonyPatch(nameof(QuantumShrine.IsPlayerInDarkness))]
	public static bool IsPlayerInDarkness(QuantumShrine __instance, out bool __result)
	{
		foreach (var lamp in __instance._lamps)
		{
			if (lamp.intensity > 0f)
			{
				__result = false;
				return false;
			}
		}

		var moon = Locator.GetQuantumMoon();
		var playersInMoon = QSBPlayerManager.PlayerList
			.Where(x => (moon != null ? ServerQuantumMoonPatches.IsPlayerInMoon(moon, x) : (!x.IsDeadOrAwaitingRespawn && x.IsInMoon)) && PlayerInterference.CanInfluenceWorld(x))
			.ToList();

		if (playersInMoon.Any(player => !(moon != null ? ServerQuantumMoonPatches.IsPlayerInShrine(moon, player) : (!player.IsDeadOrAwaitingRespawn && player.IsInShrine))))
		{
			__result = false;
			return false;
		}

		if (playersInMoon.Any(player => player.FlashLight != null && player.FlashLight.FlashlightOn))
		{
			__result = false;
			return false;
		}

		if (playersInMoon.Count == 0)
		{
			__result = false;
			return false;
		}

		if (PlayerInterference.LocalPlayerCanInfluenceWorld()
			&& QSBPlayerManager.LocalPlayer != null
			&& QSBPlayerManager.LocalPlayer.IsInShrine
			&& PlayerState.IsFlashlightOn())
		{
			__result = false;
			return false;
		}

		var (_, probes) = QSBPlayerManager.GetPlayerProbes();
		var shape = __instance._triggerVolume.GetShape();
		__result = __instance._gate.GetOpenFraction() == 0f
			&& !(PlayerInterference.LocalPlayerCanInfluenceWorld() && __instance._isProbeInside)
			&& !probes.Any(probe => probe.IsLaunched() && shape != null && shape.PointInside(probe.transform.position))
			&& !playersInMoon.Any(player => player.ThrusterLightTracker != null && player.ThrusterLightTracker.GetLightRange() > 0f);
		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(nameof(QuantumShrine.ChangeQuantumState))]
	public static bool ChangeQuantumState(QuantumShrine __instance)
	{
		var shrineWorldObject = __instance.GetWorldObject<QSBSocketedQuantumObject>();
		var isInControl = shrineWorldObject.ControllingPlayer == QSBPlayerManager.LocalPlayerId;
		return isInControl;
	}

	/// <summary>
	/// the shrine rotates by 120 degrees after its base ChangeQuantumState has already moved it to
	/// the new socket. send the socket change here so the other clients receive the final rotation
	/// instead of having to recompute it from an interpolated remote body position, which could pick
	/// a different 120 degree step and leave the local player outside the shrine afterwards.
	/// </summary>
	[HarmonyPostfix]
	[HarmonyPatch(nameof(QuantumShrine.ChangeQuantumState))]
	public static void ChangeQuantumStatePostfix(QuantumShrine __instance, bool __result)
	{
		if (!__result || !QSBWorldSync.AllObjectsReady)
		{
			return;
		}

		var shrineWorldObject = __instance.GetWorldObject<QSBSocketedQuantumObject>();
		if (shrineWorldObject == null || shrineWorldObject.ControllingPlayer != QSBPlayerManager.LocalPlayerId)
		{
			return;
		}

		var socket = __instance.GetCurrentSocket();
		if (socket == null)
		{
			return;
		}

		var socketWorldObject = socket.GetWorldObject<QSBQuantumSocket>();
		if (socketWorldObject == null)
		{
			return;
		}

		shrineWorldObject.SendMessage(new SocketStateChangeMessage(socketWorldObject.ObjectId, __instance.transform.localRotation));
	}
}
