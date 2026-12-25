using HarmonyLib;
using QSB.DeathSync.Messages;
using QSB.Messaging;
using QSB.QuantumSync;
using QSB.Patches;
using QSB.Player;
using QSB.Spectate;
using QSB.Utility;
using System;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace QSB.DeathSync.Patches;

[HarmonyPatch]
public class DeathPatches : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnClientConnect;

	[HarmonyPrefix]
	[HarmonyPatch(typeof(DeathManager), nameof(DeathManager.KillPlayer))]
	public static bool DeathManager_KillPlayer(DeathType deathType)
	{
		if (deathType is not (DeathType.Supernova or DeathType.TimeLoop)
			|| QSBSceneManager.CurrentScene != OWScene.SolarSystem
			|| !TimeLoop.IsTimeLoopEnabled() || TimeLoopCoreController.ParadoxExists())
		{
			return true;
		}

		return LoopEndManager.Instance == null || !LoopEndManager.Instance.ShouldDeferLoopDeath();
	}

	/// <summary>
	/// don't take damage from impact in ship
	/// </summary>
	[HarmonyPrefix]
	[HarmonyPatch(typeof(PlayerResources), nameof(PlayerResources.OnImpact))]
	public static bool PlayerResources_OnImpact(PlayerResources __instance, ImpactData impact)
	{
		// a quantum warp can drop the player into geometry - the physics engine pushing them back
		// out is not the player's fault, so short warp windows ignore impact damage entirely.
		if (QuantumWarpProtection.IsProtected)
		{
			QuantumWarpProtection.LogIgnoredImpact(impact.speed);
			return false;
		}

		if (QSBCore.ShipDamage)
		{
			return true;
		}

		return !PlayerState.IsInsideShip();
	}

	/// <summary>
	/// don't insta-die from impact in ship
	/// </summary>
	[HarmonyPrefix]
	[HarmonyPatch(typeof(HighSpeedImpactSensor), nameof(HighSpeedImpactSensor.HandlePlayerInsideShip))]
	public static bool HighSpeedImpactSensor_HandlePlayerInsideShip(HighSpeedImpactSensor __instance)
	{
		if (QSBCore.ShipDamage)
		{
			return true;
		}

		var shipCenter = Locator.GetShipTransform().position + Locator.GetShipTransform().up * 2f;
		var distanceFromShip = Vector3.Distance(__instance._body.GetPosition(), shipCenter);
		if (distanceFromShip > 8f)
		{
			__instance._body.SetPosition(shipCenter);
		}

		if (!__instance._dead)
		{
			var a = __instance._body.GetVelocity() - Locator.GetShipBody().GetPointVelocity(__instance._body.GetPosition());
			if (a.sqrMagnitude > __instance._sqrCheckSpeedThreshold)
			{
				__instance._impactSpeed = a.magnitude;
				__instance._body.AddVelocityChange(-a);
			}
		}

		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(DeathManager), nameof(DeathManager.FinishDeathSequence))]
	public static bool DeathManager_FinishDeathSequence(DeathManager __instance)
	{
		SpectateManager.Instance?.StopSpectating();

		// funny moment for eye
		if (QSBSceneManager.CurrentScene != OWScene.SolarSystem)
		{
			return true;
		}

		if (!__instance._isDead)
		{
			if (__instance.CheckShouldWakeInDreamWorld())
			{
				__instance.enabled = true;
				__instance._resurrectAfterDelay = true;
				__instance._resurrectTime = Time.time + 2f;
				return false;
			}

			var localPlayer = QSBPlayerManager.LocalPlayer;
			var isAllowedDeath = RespawnOnDeath.Instance.AllowedDeathTypes.Contains(__instance._deathType);

			// A player who is already waiting for a respawn is not dying "again" for the
			// purpose of the all-dead check. Handle that case before counting deaths so
			// a duplicate death on the last living client cannot end the loop for everyone.
			if (localPlayer.IsDead && !isAllowedDeath)
			{
				if (PlayerAttachWatcher.Current)
				{
					PlayerAttachWatcher.Current.DetachPlayer();
				}

				DebugLog.DebugWrite($"Ignoring duplicate death ({__instance._deathType}) for already dead player.");
				ResetPlayerSafely();
				return false;
			}

			var allOtherPlayersDead = QSBPlayerManager.PlayerList
				.All(x => x.IsLocalPlayer || x.IsDead);

			if (!localPlayer.IsDead && allOtherPlayersDead)
			{
				new EndLoopMessage().Send();
				DebugLog.DebugWrite($"- All players are dead.");
			}
			else if (!isAllowedDeath)
			{
				// detach BEFORE ResetPlayer(): attached, the reset warp is overridden by the attach point and
				// DetachPlayer() then copies its velocity onto the player (anglerfish-dragged ship in Dark Bramble)
				if (PlayerAttachWatcher.Current)
				{
					PlayerAttachWatcher.Current.DetachPlayer();
				}

				// mark ourselves as dead and tell everyone BEFORE the reset: the reset can throw
				// (the sun station case), and a lost death message leaves everyone on the death map
				localPlayer.IsDead = true;
				ResetPlayerSafely();
				new PlayerDeathMessage(__instance._deathType).Send();

				return false;
			}

			__instance._isDead = true;
			GlobalMessenger.FireEvent("DeathSequenceComplete");
			if (PlayerData.GetPersistentCondition("DESTROYED_TIMELINE_LAST_SAVE"))
			{
				PlayerData.SetPersistentCondition("DESTROYED_TIMELINE_LAST_SAVE", false);
			}

			if (__instance._deathType == DeathType.BigBang)
			{
				if (TimeLoopCoreController.ParadoxExists())
				{
					PlayerData.RevertParadoxLoopCountStates();
				}

				LoadManager.LoadScene(OWScene.Credits_Final, LoadManager.FadeType.ToWhite, 1f, true);
				return false;
			}

			if (TimeLoopCoreController.ParadoxExists())
			{
				Locator.GetTimelineObliterationController().BeginTimelineObliteration(TimelineObliterationController.ObliterationType.PARADOX_DEATH, null);
				return false;
			}

			if (TimeLoop.IsTimeFlowing() && TimeLoop.IsTimeLoopEnabled())
			{
				if (__instance._finishedDLC)
				{
					GlobalMessenger.FireEvent("TriggerEndOfDLC");
					return false;
				}
				GlobalMessenger.FireEvent("TriggerFlashback");
				return false;
			}
			else
			{
				if (__instance._deathType == DeathType.Meditation && PlayerState.OnQuantumMoon() && Locator.GetQuantumMoon().GetStateIndex() == 5)
				{
					__instance._timeloopEscapeType = TimeloopEscapeType.Quantum;
					__instance.FinishEscapeTimeLoopSequence();
					return false;
				}
				GlobalMessenger.FireEvent("TriggerDeathOutsideTimeLoop");
			}
		}

		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(PauseMenuManager), nameof(PauseMenuManager.Update))]
	public static bool PauseMenuManager_Update(PauseMenuManager __instance)
	{
		// disable meditate button when in respawn map

		if (__instance._waitingToApplySkipLoopStyle)
		{
			var disableMeditate = PlayerState.IsSleepingAtCampfire() || PlayerState.IsGrabbedByGhost() || QSBPlayerManager.LocalPlayer.IsDead;
			__instance._skipToNextLoopButton.GetComponent<UIStyleApplier>().ChangeState(disableMeditate ? UIElementState.DISABLED : UIElementState.NORMAL, false);
			__instance._waitingToApplySkipLoopStyle = false;
		}

		if (OWInput.IsNewlyPressed(InputLibrary.pause, InputMode.All) && __instance._isOpen && MenuStackManager.SharedInstance.GetMenuCount() == 1)
		{
			__instance._pauseMenu.EnableMenu(false);
		}

		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(PauseMenuManager), nameof(PauseMenuManager.OnActivateMenu))]
	public static bool PauseMenuManager_OnActivateMenu(PauseMenuManager __instance)
	{
		if (__instance._skipToNextLoopButton.activeSelf)
		{
			bool flag = !PlayerState.IsSleepingAtCampfire() && !PlayerState.IsGrabbedByGhost() && !QSBPlayerManager.LocalPlayer.IsDead;
			__instance._endCurrentLoopAction.enabled = flag;
			__instance._skipToNextLoopButton.GetComponent<Selectable>().interactable = flag;
			__instance._skipToNextLoopButton.GetComponent<UIStyleApplier>().SetAutoInputStateChangesEnabled(flag);
			__instance._waitingToApplySkipLoopStyle = true;
		}

		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(DestructionVolume), nameof(DestructionVolume.VanishShip))]
	public static bool DestructionVolume_VanishShip(DestructionVolume __instance, OWRigidbody shipBody, RelativeLocationData entryLocation)
	{
		var cockpitIntact = !shipBody.GetComponent<ShipDamageController>().IsCockpitDetached();
		if (PlayerState.IsInsideShip() || PlayerState.UsingShipComputer() || (cockpitIntact && PlayerState.AtFlightConsole()))
		{
			var autopilot = shipBody.GetComponent<Autopilot>();
			if (autopilot != null && autopilot.IsFlyingToDestination())
			{
				var astroObject = __instance.GetComponentInParent<AstroObject>();
				if (astroObject != null && astroObject.GetAstroObjectType() == AstroObject.Type.Star)
				{
					PlayerData.SetPersistentCondition("AUTOPILOT_INTO_SUN", true);
					MonoBehaviour.print("AUTOPILOT_INTO_SUN");
				}
			}

			Locator.GetDeathManager().KillPlayer(__instance._deathType);
			// detach the player before vanishing so we dont deactivate the player too
			if (PlayerAttachWatcher.Current)
			{
				PlayerAttachWatcher.Current.DetachPlayer();
			}
			// original method returns here. we dont cuz we want to ship to get deactivated even if the player is inside it
		}

		__instance.Vanish(shipBody, entryLocation);
		GlobalMessenger.FireEvent("ShipDestroyed");
		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(DestructionVolume), nameof(DestructionVolume.VanishShipCockpit))]
	public static bool DestructionVolume_VanishShipCockpit(DestructionVolume __instance, OWRigidbody shipCockpitBody, RelativeLocationData entryLocation)
	{
		if (PlayerState.AtFlightConsole())
		{
			Locator.GetDeathManager().KillPlayer(__instance._deathType);
			// detach the player before vanishing so we dont deactivate the player too
			if (PlayerAttachWatcher.Current)
			{
				PlayerAttachWatcher.Current.DetachPlayer();
			}
			// original method returns here. we dont cuz we want to ship cockpit to get deactivated even if the player is inside it
		}
		__instance.Vanish(shipCockpitBody, entryLocation);
		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(typeof(DestructionVolume), nameof(DestructionVolume.VanishNomaiShuttle))]
	public static bool DestructionVolume_VanishNomaiShuttle(DestructionVolume __instance, OWRigidbody shuttleBody, RelativeLocationData entryLocation)
	{
		if (shuttleBody.GetComponentInChildren<NomaiShuttleController>().IsPlayerInside())
		{
			Locator.GetDeathManager().KillPlayer(__instance._deathType);
			// original method returns here. we dont cuz we want to nomai shuttle to get deactivated even if the player is inside it
		}
		__instance.Vanish(shuttleBody, entryLocation);
		return false;
	}

	/// <summary>
	/// RespawnOnDeath.ResetPlayer() is allowed to fail - a throw must not cost us the death bookkeeping,
	/// or the session waits for a death that never gets reported. see the sun station case.
	/// </summary>
	private static void ResetPlayerSafely()
	{
		try
		{
			RespawnOnDeath.Instance.ResetPlayer();
		}
		catch (Exception ex)
		{
			DebugLog.ToConsole(
				$"Error - RespawnOnDeath.ResetPlayer() threw {ex.GetType().Name}, continuing anyway (the player stays marked as dead).\n{ex}",
				OWML.Common.MessageType.Error);
		}
	}
}
