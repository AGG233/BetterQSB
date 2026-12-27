using HarmonyLib;
using QSB.Messaging;
using QSB.Patches;
using QSB.Player;
using QSB.QuantumSync.Messages;
using QSB.QuantumSync.Patches.Common;
using QSB.Utility;
using System.Linq;
using OWML.Common;
using UnityEngine;

namespace QSB.QuantumSync.Patches.Server;

[HarmonyPatch(typeof(QuantumMoon))]
public class ServerQuantumMoonPatches : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnServerClientConnect;

	internal static bool IsPlayerInMoon(QuantumMoon moon, PlayerInfo player) =>
		player != null
		&& !player.IsDeadOrAwaitingRespawn
		&& (player.IsLocalPlayer ? moon._isPlayerInside : player.IsInMoon);

	internal static bool IsPlayerInShrine(QuantumMoon moon, PlayerInfo player) =>
		player != null
		&& !player.IsDeadOrAwaitingRespawn
		&& (player.IsLocalPlayer ? moon.IsPlayerInsideShrine() : player.IsInShrine);

	internal static bool AnyOtherLivingPlayerInMoon(QuantumMoon moon, uint excludePlayerId) =>
		QSBPlayerManager.PlayerList.Any(x => x.PlayerId != excludePlayerId && IsPlayerInMoon(moon, x));

	public static bool RequestSixthLocationVortexExit(QuantumMoon moon, uint requesterId)
	{
		if (!QSBCore.IsHost || moon == null || moon._stateIndex != 5 || moon._hasSunCollapsed || moon.IsLockedByProbeSnapshot())
		{
			return false;
		}

		if (AnyOtherLivingPlayerInMoon(moon, requesterId))
		{
			return false;
		}

		moon._lastCollapseTime = 0f;
		moon._collapseToIndex = 1;
		var transit = MoonTransit.For(moon);
		transit.PivotPlayer = requesterId;
		try { return moon.Collapse(true); }
		finally
		{
			transit.PivotPlayer = 0;
			moon._collapseToIndex = -1;
		}
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(QuantumMoon), nameof(QuantumMoon.ChangeQuantumState))]
	public static bool ChangeQuantumState(QuantumMoon __instance, bool skipInstantVisibilityCheck, out bool __result)
	{
		var foundNewPosition = false;
		var isSixthLocationVortexExit = __instance._stateIndex == 5 && __instance._collapseToIndex == 1;

		// invisible players do not take part in quantum observation, including the moon/shrine checks
		var transit = MoonTransit.For(__instance);
		var excludedPlayer = transit.Exiting != 0 ? transit.Exiting : transit.Entering;
		// A player leaving the fog is no longer in the moon, even if their exit
		// notice has not reached the host yet.
		var playersInQuantumMoon = QSBPlayerManager.PlayerList.Where(x =>
			(transit.Exiting == 0 || x.PlayerId != transit.Exiting)
			&& IsPlayerInMoon(__instance, x) && PlayerInterference.CanInfluenceWorld(x));
		var shrineLit = QuantumManager.Shrine != null && QuantumManager.Shrine.IsPlayerInDarkness();
		var playersInQuantumShrine = QSBPlayerManager.PlayerList.Where(x =>
			(transit.Exiting == 0 || x.PlayerId != transit.Exiting)
			&& IsPlayerInShrine(__instance, x) && PlayerInterference.CanInfluenceWorld(x));

		if (isSixthLocationVortexExit)
		{
			if (__instance._hasSunCollapsed || __instance.IsLockedByProbeSnapshot())
			{
				__instance._collapseToIndex = -1;
				__result = false;
				return false;
			}
		}
		else
		{
			// If any of the players in the moon are not in the shrine
			if (playersInQuantumMoon.Any(x => !IsPlayerInShrine(__instance, x)))
			{
				__result = false;
				return false;
			}
		}

		// If any of the players outside the shrine can see the moon.
		// At the Sixth Location (10 km away and hidden via _deactivateAtEye), camera frustum checks
		// from outside players only produce false positives, so skip this for vortex exits.
		if (!isSixthLocationVortexExit && QuantumMoonPatches.HasOutsideObserver(__instance, excludedPlayer))
		{
			__result = false;
			return false;
		}

		// If there are players in the shrine and the shrine is not lit
		if (!isSixthLocationVortexExit && playersInQuantumShrine.Count() != 0 && !shrineLit)
		{
			__result = false;
			return false;
		}

		var anyPlayerInQM = playersInQuantumMoon.Any();

		if (anyPlayerInQM && __instance._hasSunCollapsed)
		{
			if (isSixthLocationVortexExit)
			{
				__instance._collapseToIndex = -1;
			}

			__result = false;
			return false;
		}

		if (!isSixthLocationVortexExit && Time.time - __instance._playerWarpTime < 1f)
		{
			__result = false;
			return false;
		}

		// Base code has a check here, but it's broken and does nothing.
		// if (this._stateIndex == 5 && this._isPlayerInside && !this.IsPlayerEntangled())
		// QuantumMoon overrides IsPlayerEntangled() to just return _isPlayerInside.

		for (var i = 0; i < 10; i++)
		{
			FindStateAndOrbit(__instance, out var stateIndex, out var orbitIndex);

			GetTargetPosition(__instance, stateIndex, orbitIndex, out var orbitRadius, out var bodyToOrbit, out var targetPosition, out var onUnitSphere);

			if (!Physics.CheckSphere(targetPosition, __instance._sphereCheckRadius, OWLayerMask.physicalMask) || __instance._collapseToIndex != -1)
			{
				__instance._visibilityTracker.transform.position = targetPosition;
				if (!Physics.autoSyncTransforms)
				{
					Physics.SyncTransforms();
				}

				var canMove = isSixthLocationVortexExit
					? (!QuantumManager.IsVisibleToOtherPlayers(__instance) || i == 9)
					: (skipInstantVisibilityCheck
						? !QuantumMoonPatches.HasOutsideObserver(__instance, excludedPlayer)
						: (anyPlayerInQM || !__instance.CheckVisibilityInstantly()));
				if (canMove)
				{
					MoveMoon(__instance, targetPosition, bodyToOrbit, stateIndex, onUnitSphere, ref foundNewPosition);
					break;
				}

				__instance._visibilityTracker.transform.localPosition = Vector3.zero;
			}
			else
			{
				DebugLog.ToConsole("Quantum moon orbit position occupied! Aborting collapse.", MessageType.Error);
			}
		}

		if (foundNewPosition)
		{
			DealWithNewPosition(__instance);
			__result = true;
			return false;
		}

		if (isSixthLocationVortexExit)
		{
			__instance._collapseToIndex = -1;
		}

		__result = false;
		return false;
	}

	private static void GetTargetPosition(QuantumMoon __instance, int stateIndex, int orbitIndex, out float orbitRadius, out OWRigidbody bodyToOrbit, out Vector3 targetPosition, out Vector3 onUnitSphere)
	{
		orbitRadius = (orbitIndex != -1)
			? __instance._orbits[orbitIndex].GetOrbitRadius()
			: 10000f;

		bodyToOrbit = (orbitIndex != -1)
			? __instance._orbits[orbitIndex].GetAttachedOWRigidbody()
			: Locator.GetAstroObject(AstroObject.Name.Sun).GetOWRigidbody();

		onUnitSphere = UnityEngine.Random.onUnitSphere;

		if (stateIndex == 5)
		{
			onUnitSphere.y = 0f;
			onUnitSphere.Normalize();
		}

		targetPosition = (onUnitSphere * orbitRadius) + bodyToOrbit.GetWorldCenterOfMass();
	}

	private static void FindStateAndOrbit(QuantumMoon __instance, out int stateIndex, out int orbitIndex)
	{
		stateIndex = (__instance._collapseToIndex != -1)
			? __instance._collapseToIndex
			: __instance.GetRandomStateIndex();
		orbitIndex = -1;

		for (var j = 0; j < __instance._orbits.Length; j++)
		{
			if (__instance._orbits[j].GetStateIndex() == stateIndex)
			{
				orbitIndex = j;
				break;
			}
		}

		if (orbitIndex == -1)
		{
			DebugLog.ToConsole("QUANTUM MOON FAILED TO FIND ORBIT FOR STATE " + stateIndex, MessageType.Error);
		}
	}

	private static void MoveMoon(QuantumMoon __instance, Vector3 targetPosition, OWRigidbody bodyToOrbit, int stateIndex, Vector3 onUnitSphere, ref bool foundNewPosition)
	{
		__instance._moonBody.transform.position = targetPosition;
		if (!Physics.autoSyncTransforms)
		{
			Physics.SyncTransforms();
		}

		__instance._visibilityTracker.transform.localPosition = Vector3.zero;
		__instance._constantForceDetector.AddConstantVolume(bodyToOrbit.GetAttachedGravityVolume(), true, true);
		var bodyVelocity = bodyToOrbit.GetVelocity();

		if (__instance._useInitialMotion)
		{
			var component = bodyToOrbit.GetComponent<InitialMotion>();
			bodyVelocity = (component != null)
				? component.GetInitVelocity()
				: Vector3.zero;
			__instance._useInitialMotion = false;
		}

		var orbitAngle = Random.Range(0, 360);
		__instance._moonBody.SetVelocity(OWPhysics.CalculateOrbitVelocity(bodyToOrbit, __instance._moonBody, orbitAngle) + bodyVelocity);
		__instance._useInitialMotion = false;
		__instance._lastStateIndex = __instance._stateIndex;
		__instance._stateIndex = stateIndex;
		__instance._collapseToIndex = -1;
		foundNewPosition = true;

		for (var k = 0; k < __instance._stateSkipCounts.Length; k++)
		{
			__instance._stateSkipCounts[k] = (k == __instance._stateIndex)
				? 0
				: (__instance._stateSkipCounts[k] + 1);
		}

		var transit = MoonTransit.For(__instance);
		transit.Advance();
		new MoonStateChangeMessage(stateIndex, onUnitSphere, orbitAngle, transit.PivotPlayer).Send();
	}

	private static void DealWithNewPosition(QuantumMoon __instance)
	{
		if (__instance._isPlayerInside)
		{
			__instance.SetSurfaceState(__instance._stateIndex);
		}
		else
		{
			__instance.SetSurfaceState(-1);
			__instance._quantumSignal.SetSignalActivation(__instance._stateIndex != 5);
		}

		__instance._referenceFrameVolume.gameObject.SetActive(__instance._stateIndex != 5);
		__instance._moonBody.SetIsTargetable(__instance._stateIndex != 5);

		for (var l = 0; l < __instance._deactivateAtEye.Length; l++)
		{
			__instance._deactivateAtEye[l].SetActive(__instance._stateIndex != 5);
		}

		GlobalMessenger<OWRigidbody>.FireEvent("QuantumMoonChangeState", __instance._moonBody);
	}
}
