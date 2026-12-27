using HarmonyLib;
using QSB.EchoesOfTheEye.Ghosts.Actions;
using QSB.EchoesOfTheEye.Ghosts.Messages;
using QSB.EchoesOfTheEye.Ghosts.WorldObjects;
using QSB.Messaging;
using QSB.Patches;
using QSB.Player;
using QSB.Utility;
using QSB.WorldSync;
using UnityEngine;

namespace QSB.EchoesOfTheEye.Ghosts.Patches;

public class GhostZone2DirectorPatches : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnClientConnect;

	[HarmonyPostfix]
	[HarmonyPatch(typeof(GhostZone2Director), nameof(GhostZone2Director.Awake))]
	public static void Awake(GhostZone2Director __instance)
	{
		QSBGhostZone2Director.ResetElevatorStatus(__instance);
	}

	[HarmonyReversePatch]
	[HarmonyPatch(typeof(GhostDirector), nameof(GhostDirector.OnDestroy))]
	public static void GhostDirector_OnDestroy_Stub(object instance) { }

	[HarmonyPrefix]
	[HarmonyPatch(typeof(GhostZone2Director), nameof(GhostZone2Director.OnDestroy))]
	public static bool OnDestroy(GhostZone2Director __instance)
	{
		QSBGhostZone2Director.ElevatorsStatus = null;

		if (!QSBWorldSync.AllObjectsReady)
		{
			return true;
		}

		GhostDirector_OnDestroy_Stub(__instance);

		if (__instance._lightsProjector != null)
		{
			__instance._lightsProjector.OnProjectorExtinguished -= __instance.OnLightsExtinguished;
		}
		if (__instance._undergroundVolume != null)
		{
			__instance._undergroundVolume.OnEntry -= __instance.OnEnterUnderground;
			__instance._undergroundVolume.OnExit -= __instance.OnExitUnderground;
		}
		if (__instance._raftDockVolume != null)
		{
			__instance._raftDockVolume.OnEntry -= __instance.OnEnterRaftZone;
			__instance._raftDockVolume.OnExit -= __instance.OnExitRaftZone;
		}
		if (__instance._upperTowerEscapeVolume != null)
		{
			__instance._upperTowerEscapeVolume.OnEntry -= __instance.OnEscapingToTower;
		}
		GlobalMessenger.RemoveListener("ExitDreamWorld", __instance.OnLeavingDreamworld);
		if (__instance._finalTotem != null)
		{
			__instance._finalTotem.OnRinging -= __instance.OnAlarmRinging;
		}
		if (__instance._cityGhosts != null)
		{
			for (int i = 0; i < __instance._cityGhosts.Length; i++)
			{
				var brain = __instance._cityGhosts[i]?.GetWorldObject<QSBGhostBrain>();
				if (brain != null)
				{
					brain.OnIdentifyIntruder -= GhostManager.CustomOnCityGhostsIdentifiedIntruder;
				}
			}
		}

		if (__instance._ghostTutorialArrival != null)
		{
			__instance._ghostTutorialArrival.OnEntry -= __instance.OnStartGhostTutorial;
		}

		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(GhostZone2Director), nameof(GhostZone2Director.Update))]
	public static bool Update(GhostZone2Director __instance)
	{
		if (!QSBWorldSync.AllObjectsReady)
		{
			return true;
		}

		if (__instance._lightsProjectorExtinguished && __instance._ghostsAreAwake && !__instance._ghostsAlerted && Time.time >= __instance._ghostAlertTime)
		{
			__instance._ghostHowlAudioSource.PlayOneShot(AudioType.Ghost_SomeoneIsInHereHowl, 1f);
			__instance._ghostsAlerted = true;
		}

		if (__instance._lightsProjectorExtinguished && __instance._playerIdentifiedOnRaftDock
			&& __instance._cityGhosts.Length > 1 && __instance._raftProjector != null
			&& (__instance._cityGhosts[1].GetCurrentActionName() == GhostAction.Name.Stalk
				|| __instance._cityGhosts[1].GetCurrentActionName() == GhostAction.Name.Chase))
		{
			__instance._raftProjector.SetLit(false);
		}

		if (!QSBCore.IsHost)
		{
			return false;
		}

		if (__instance._lightsProjectorExtinguished && QSBGhostZone2Director.ElevatorsStatus != null)
		{
			for (var i = 0; i < QSBGhostZone2Director.ElevatorsStatus.Length; i++)
			{
				if (QSBGhostZone2Director.ElevatorsStatus[i].elevatorAction == null)
				{
					continue;
				}
				if (!QSBGhostZone2Director.ElevatorsStatus[i].activated && QSBGhostZone2Director.ElevatorsStatus[i].elevatorAction.reachedEndOfPath)
				{
					QSBGhostZone2Director.ElevatorsStatus[i].ghostController.SetNodeMap(QSBGhostZone2Director.ElevatorsStatus[i].elevatorPair.nodeMap);
					QSBGhostZone2Director.ElevatorsStatus[i].elevatorPair.elevator.topLight.FadeTo(1f, 0.2f);
					QSBGhostZone2Director.ElevatorsStatus[i].elevatorPair.elevator.GoToDestination(0);
					QSBGhostZone2Director.ElevatorsStatus[i].activated = true;
					new Zone2ElevatorStateMessage(i, Zone2ElevatorState.GoToUndercity).Send();
				}

				if (!QSBGhostZone2Director.ElevatorsStatus[i].lightsDeactivated && QSBGhostZone2Director.ElevatorsStatus[i].activated && QSBGhostZone2Director.ElevatorsStatus[i].elevatorPair.elevator.isAtBottom)
				{
					QSBGhostZone2Director.ElevatorsStatus[i].lightsDeactivated = true;
					QSBGhostZone2Director.ElevatorsStatus[i].elevatorPair.elevator.topLight.FadeTo(0f, 0.2f);
					if (QSBGhostZone2Director.ElevatorsStatus[i].elevatorPair.cityDestination)
					{
						QSBGhostZone2Director.ElevatorsStatus[i].ghostController.SetNodeMap(__instance._cityNodeMap);
					}
					else
					{
						QSBGhostZone2Director.ElevatorsStatus[i].ghostController.SetNodeMap(__instance._undercityNodeMap);
					}

					if (i == 1 && QSBGhostZone2Director.ElevatorsStatus[i].ghostController != null && __instance._teleportNode != null)
					{
						QSBGhostZone2Director.ElevatorsStatus[i].ghostController.gameObject.GetComponent<Transform>().position = __instance._teleportNode.position;
					}

					QSBGhostZone2Director.ElevatorsStatus[i].elevatorAction.UseElevator();
					QSBGhostZone2Director.ElevatorsStatus[i].timeSinceArrival = Time.time;
					new Zone2ElevatorStateMessage(i, Zone2ElevatorState.ReachedUndercity).Send();
				}

				if (QSBGhostZone2Director.ElevatorsStatus[i].lightsDeactivated && QSBGhostZone2Director.ElevatorsStatus[i].activated && !QSBGhostZone2Director.ElevatorsStatus[i].deactivated && Time.time >= QSBGhostZone2Director.ElevatorsStatus[i].timeSinceArrival + 2f)
				{
					QSBGhostZone2Director.ElevatorsStatus[i].elevatorPair.elevator.GoToDestination(1);
					QSBGhostZone2Director.ElevatorsStatus[i].deactivated = true;
					new Zone2ElevatorStateMessage(i, Zone2ElevatorState.ReturnToCity).Send();
				}
			}
		}

		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(GhostZone2Director), nameof(GhostZone2Director.OnStartGhostTutorial))]
	public static bool OnStartGhostTutorial(GhostZone2Director __instance, GameObject hitObj)
	{
		if (!QSBWorldSync.AllObjectsReady)
		{
			return true;
		}
		if (hitObj == null || __instance._ghostTutorialElevator == null)
		{
			return false;
		}

		if (__instance._lightsProjectorExtinguished
			&& hitObj.CompareTag("PlayerDetector")
			&& !__instance._ghostTutorialElevator.isAtTop
			&& !__instance._ghostTutorialElevator.isMoving)
		{
			if (!QSBCore.IsHost)
			{
				new Zone2ElevatorStateMessage(-1, Zone2ElevatorState.TutorialElevator) { To = 0 }.Send();
				return false;
			}
			__instance._ghostTutorialElevator.GoToDestination(1);
			new Zone2ElevatorStateMessage(-1, Zone2ElevatorState.TutorialElevator).Send();
			if (__instance._cityGhosts != null)
			{
				for (var i = 0; i < __instance._cityGhosts.Length; i++)
				{
					__instance._cityGhosts[i]?.EscalateThreatAwareness(GhostData.ThreatAwareness.IntruderConfirmed);
				}
			}
		}

		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(GhostZone2Director), nameof(GhostZone2Director.OnLightsExtinguished))]
	public static bool OnLightsExtinguished(GhostZone2Director __instance)
	{
		if (!QSBWorldSync.AllObjectsReady)
		{
			return true;
		}

		if (!QSBCore.IsHost)
		{
			return false;
		}

		DebugLog.DebugWrite($"LIGHTS EXTINGUISHED");
		__instance._lightsProjectorExtinguished = true;
		__instance.WakeGhosts();

		QSBGhostZone2Director.ResetElevatorStatus(__instance);

		DebugLog.DebugWrite($"ESCALATE THREAT AWARENESS");
		for (var i = 0; i < __instance._directedGhosts.Length; i++)
		{
			__instance._directedGhosts[i].EscalateThreatAwareness(GhostData.ThreatAwareness.SomeoneIsInHere);
			__instance._directedGhosts[i].GetWorldObject<QSBGhostBrain>().GetEffects().CancelStompyFootsteps();
		}

		DebugLog.DebugWrite($"SETUP ELEVATOR STATUS");
		for (var j = 0; j < QSBGhostZone2Director.ElevatorsStatus.Length; j++)
		{
			DebugLog.DebugWrite($"[{j}]");
			DebugLog.DebugWrite($"- fade light down");
			QSBGhostZone2Director.ElevatorsStatus[j].elevatorPair.elevator.topLight.FadeTo(0f, 0.2f);
			DebugLog.DebugWrite($"- get action");
			QSBGhostZone2Director.ElevatorsStatus[j].elevatorAction = __instance._elevators[j].ghost?.GetWorldObject<QSBGhostBrain>()?.GetAction(GhostAction.Name.ElevatorWalk) as QSBElevatorWalkAction;
			DebugLog.DebugWrite($"- CallToUseElevator on action");
			QSBGhostZone2Director.ElevatorsStatus[j].elevatorAction?.CallToUseElevator();
			DebugLog.DebugWrite($"- get ghost controller");
			QSBGhostZone2Director.ElevatorsStatus[j].ghostController = QSBGhostZone2Director.ElevatorsStatus[j].elevatorPair.ghost.GetComponent<GhostController>();
		}

		new Zone2ElevatorStateMessage(-1, Zone2ElevatorState.LightsExtinguished).Send();

		__instance._ghostAlertTime = Time.time + 2f;

		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(GhostZone2Director), nameof(GhostZone2Director.OnAlarmRinging))]
	public static bool OnAlarmRinging(GhostZone2Director __instance)
	{
		if (!QSBWorldSync.AllObjectsReady)
		{
			return true;
		}
		if (!QSBCore.IsHost || __instance._undergroundGhosts == null || __instance._finalTotem == null)
		{
			return false;
		}

		var totemPos = __instance._finalTotem.transform.position;
		var closestPlayer = QSBPlayerManager.GetClosestPlayerToWorldPoint(totemPos, true);
		if (closestPlayer == null)
		{
			return false;
		}

		foreach (var ghost in __instance._undergroundGhosts)
		{
			var qsbGhost = ghost?.GetWorldObject<QSBGhostBrain>();
			if (qsbGhost?._data?.players != null && qsbGhost._data.players.TryGetValue(closestPlayer, out var playerData))
			{
				qsbGhost.HintPlayerLocation(totemPos, 0, playerData);
			}
		}

		return false;
	}
}
