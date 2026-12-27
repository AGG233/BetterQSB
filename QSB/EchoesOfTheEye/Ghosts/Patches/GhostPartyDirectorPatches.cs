using GhostEnums;
using HarmonyLib;
using QSB.EchoesOfTheEye.Ghosts.WorldObjects;
using QSB.Patches;
using QSB.Utility;
using QSB.WorldSync;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace QSB.EchoesOfTheEye.Ghosts.Patches;

[HarmonyPatch(typeof(GhostPartyDirector))]
public class GhostPartyDirectorPatches : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnClientConnect;

	[HarmonyPrefix]
	[HarmonyPatch(nameof(GhostPartyDirector.UnlockGhostForAmbush))]
	public static bool UnlockGhostForAmbush(GhostPartyDirector __instance, bool firstAmbush)
	{
		if (!QSBWorldSync.AllObjectsReady)
		{
			return true;
		}

		if (!QSBCore.IsHost)
		{
			return false;
		}

		if (__instance._ghostsWaitingToAmbush.Count == 0)
		{
			return false;
		}

		var index = Random.Range(0, __instance._ghostsWaitingToAmbush.Count);
		DebugLog.DebugWrite($"Unlocking ghost {index} for ambush.");
		var ghost = __instance._ghostsWaitingToAmbush[index].GetWorldObject<QSBGhostBrain>();
		var activePlayers = ghost._data.ActivePlayers;
		if (activePlayers.Any())
		{
			var closest = activePlayers.MinBy(x => x.playerLocation.distance);
			ghost.HintPlayerLocation(closest.player);
		}
		if (ghost.GetAction(GhostAction.Name.PartyHouse) is QSBPartyHouseAction action)
		{
			action.AllowChasePlayer();
		}
		if (firstAmbush)
		{
			ghost.GetEffects().GetWorldObject<QSBGhostEffects>().PlayVoiceAudioNear(global::AudioType.Ghost_Stalk, 1f);
		}

		__instance._ghostsWaitingToAmbush.QuickRemoveAt(index);

		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(nameof(GhostPartyDirector.OnEnterAmbushTrigger))]
	public static bool OnEnterAmbushTrigger(GhostPartyDirector __instance, GameObject hitObj)
	{
		if (!QSBWorldSync.AllObjectsReady)
		{
			return true;
		}

		if (__instance._ambushTriggered)
		{
			return false;
		}

		DebugLog.DebugWrite($"OnEnterAmbushTrigger");

		if (hitObj.CompareTag("PlayerDetector"))
		{
			__instance._ambushTriggeredThisLoop = true;
			__instance._ambushTriggered = true;
			__instance._waitingToAmbushInitial = true;
			__instance._ambushTriggerTime = Time.time + (__instance._ambushTriggeredThisLoop ? __instance._secondaryAmbushDelay : __instance._initialAmbushDelay);
			if (QSBCore.IsHost)
			{
				if (__instance._fireplaceGhost.GetWorldObject<QSBGhostBrain>().GetAction(GhostAction.Name.PartyHouse) is QSBPartyHouseAction fireplaceAction)
				{
					fireplaceAction.LookAtPlayer(0f, TurnSpeed.MEDIUM);
				}
				for (int i = 0; i < __instance._ambushGhosts.Length; i++)
				{
					float delay = (float)i;
					if (__instance._ambushGhosts[i].GetWorldObject<QSBGhostBrain>().GetAction(GhostAction.Name.PartyHouse) is QSBPartyHouseAction ambushAction)
					{
						ambushAction.LookAtPlayer(delay, TurnSpeed.SLOWEST);
					}
				}
			}
		}

		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(nameof(GhostPartyDirector.OnEnterSector))]
	public static bool OnEnterSector(GhostPartyDirector __instance, SectorDetector detector)
	{
		if (!QSBWorldSync.AllObjectsReady)
		{
			return true;
		}

		if (__instance._connectedDreamCampfire != null && __instance._connectedDreamCampfire.GetState() == Campfire.State.UNLIT)
		{
			return false;
		}

		if (detector.GetOccupantType() == DynamicOccupant.Player)
		{
			__instance._partyMusicController.FadeIn(3f);
			if (QSBCore.IsHost)
			{
				__instance._ghostsWaitingToAmbush.Clear();
				__instance._ghostsWaitingToAmbush.AddRange(__instance._ambushGhosts);
				for (int i = 0; i < __instance._directedGhosts.Length; i++)
				{
					if (__instance._directedGhosts[i].GetWorldObject<QSBGhostBrain>().GetAction(GhostAction.Name.PartyHouse) is QSBPartyHouseAction action)
					{
						action.ResetAllowChasePlayer();
					}
				}
			}
		}

		return false;
	}
}
