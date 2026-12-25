using OWML.Common;
using QSB.Localization;
using QSB.Messaging;
using QSB.Player;
using QSB.Player.Messages;
using QSB.Player.TransformSync;
using QSB.RespawnSync;
using QSB.ShipSync;
using QSB.Utility;
using QSB.WorldSync;
using System;
using System.Linq;
using UnityEngine;

namespace QSB.DeathSync;

public class RespawnOnDeath : MonoBehaviour
{
	public static RespawnOnDeath Instance;

	public readonly DeathType[] AllowedDeathTypes =
	{
		DeathType.BigBang,
		DeathType.Supernova,
		DeathType.TimeLoop
	};

	private SpawnPoint _playerSpawnPoint;
	private PlayerSpawner _playerSpawner;
	private FluidDetector _fluidDetector;
	private PlayerResources _playerResources;
	private PlayerSpacesuit _spaceSuit;
	private SuitPickupVolume[] _suitPickupVolumes;
	private Vector3 _deathPositionRelative;
	private GUIStyle _deadTextStyle;

	public Transform DeathClosestAstroObject { get; private set; }
	public Vector3 DeathPositionWorld
		=> DeathClosestAstroObject == null
			? Vector3.zero
			: DeathClosestAstroObject.TransformPoint(_deathPositionRelative);
	public Vector3 DeathPlayerUpVector { get; private set; }
	public Vector3 DeathPlayerForwardVector { get; private set; }

	public void Awake() => Instance = this;

	public void Init()
	{
		DebugLog.DebugWrite($"INIT");
		var playerTransform = Locator.GetPlayerTransform();
		_playerResources = playerTransform.GetComponent<PlayerResources>();
		_spaceSuit = Locator.GetPlayerSuit();
		_playerSpawner = FindObjectOfType<PlayerSpawner>();
		_suitPickupVolumes = FindObjectsOfType<SuitPickupVolume>();
		_fluidDetector = Locator.GetPlayerCamera().GetComponentInChildren<FluidDetector>();
		_playerSpawnPoint = GetSpawnPoint();
		_deadTextStyle = new();
		_deadTextStyle.font = (Font)Resources.Load(@"fonts\english - latin\SpaceMono-Regular_Dynamic");
		_deadTextStyle.alignment = TextAnchor.MiddleCenter;
		_deadTextStyle.normal.textColor = Color.white;
		_deadTextStyle.fontSize = 20;
	}

	public void ResetPlayer()
	{
		DebugLog.DebugWrite($"RESET PLAYER");
		if (_playerSpawnPoint == null)
		{
			DebugLog.ToConsole("Warning - _playerSpawnPoint is null!", MessageType.Warning);
			Init();
		}

		Try("trigger the respawn map", () => RespawnManager.Instance.TriggerRespawnMap());
		Try("set up the death positions", SetupDeathPositions);

		// do some exit dream world stuff since real deaths dont do that
		if (PlayerState.InDreamWorld())
		{
			Try("reset the dream world state", ResetPlayerDreamworld);
		}

		Try("reset the cloak", ResetCloak);
		Try("reset the player components", ResetPlayerComponents);
		Try("reset the canvases", ResetCanvases);

		Try("reset the audio mixer", () =>
		{
			var mixer = Locator.GetAudioMixer();
			//mixer._deathMixed = false;
			//mixer._nonEndTimesVolume.FadeTo(1, 0.5f);
			mixer._endTimesVolume.FadeTo(1, 0.5f);
			mixer.MixMap();
		});

		// the important part - get the player back to the spawn point even if some cleanup step above failed
		Try("warp back to the spawn point", () =>
		{
			var playerBody = Locator.GetPlayerBody();
			playerBody.WarpToPositionRotation(_playerSpawnPoint.transform.position, _playerSpawnPoint.transform.rotation);
			playerBody.SetVelocity(_playerSpawnPoint.GetPointVelocity());
			_playerSpawnPoint.AddObjectToTriggerVolumes(Locator.GetPlayerDetector().gameObject);
			_playerSpawnPoint.AddObjectToTriggerVolumes(_fluidDetector.gameObject);
			_playerSpawnPoint.OnSpawnPlayer();
		});

		// dying inside a bramble dimension doesn't reliably fire the "exit bramble dimension"
		// event, and the flag hides that player's name/map marker. we're back at timber hearth
		// at this point, so just tell everyone.
		Try("clear the bramble flag", () => new EnterLeaveMessage(EnterLeaveType.ExitBramble).Send());

		Try("refill the player resources", () =>
		{
			_playerResources._isSuffocating = false;
			_playerResources.DebugRefillResources();
		});
		// death by oxygen turns this off, so we gotta enable it again
		Delay.RunNextFrame(() => _playerResources.enabled = true);

		Try("reset the suit state", ResetSuitState);

		Try("turn off the flashlight", () => QSBPlayerManager.LocalPlayer.LocalFlashlight.TurnOff(false));
	}

	/// <summary>
	/// every step of the reset is allowed to fail on its own - aborting halfway (what a single throw used
	/// to do) means no respawn at all.
	/// </summary>
	private static void Try(string what, Action action)
	{
		try
		{
			action();
		}
		catch (Exception ex)
		{
			DebugLog.ToConsole($"Error - ResetPlayer(): couldn't {what} ({ex.GetType().Name}), continuing.\n{ex}", MessageType.Error);
		}
	}

	private void SetupDeathPositions()
	{
		var inSpace = PlayerTransformSync.LocalInstance.SectorDetector.SectorList.Count == 0;

		if (inSpace)
		{
			DeathClosestAstroObject = Locator.GetAstroObject(AstroObject.Name.Sun).transform;
		}
		else
		{
			var allAstroobjects = QSBWorldSync.GetUnityObjects<AstroObject>().Where(x => x.GetAstroObjectName() != AstroObject.Name.None && x.GetAstroObjectType() != AstroObject.Type.Satellite);
			var closest = allAstroobjects.MinBy(x => Vector3.SqrMagnitude(x.transform.position));
			DeathClosestAstroObject = closest.transform;
		}

		var deathPosition = Locator.GetPlayerTransform().position;
		_deathPositionRelative = DeathClosestAstroObject.InverseTransformPoint(deathPosition);
		DeathPlayerUpVector = Locator.GetPlayerTransform().up;
		DeathPlayerForwardVector = Locator.GetPlayerTransform().forward;
	}

	private void ResetPlayerDreamworld()
	{
		var __instance = Locator.GetDreamWorldController();

		if (__instance == null)
		{
			DebugLog.ToConsole("Warning - ResetPlayerDreamworld: DreamWorldController was null.", MessageType.Warning);
			return;
		}

		var wakeType = DreamWakeType.Default; // TODO maybe get actual death type? idk

		try
		{
			Try("set the dream wake type", () => __instance._wakeType = wakeType);
			Try("check dream completion", () =>
			{
				__instance.CheckDreamZone2Completion();
				__instance.CheckSleepWakeDieAchievement(wakeType);
			});
			Try("release dream controls", () =>
			{
				__instance._activeGhostGrabController?.ReleasePlayer();
				__instance._activeZoomPoint?.CancelZoom();
			});
			Try("return inside lantern bounds", () =>
			{
				if (__instance._outsideLanternBounds)
				{
					__instance.EnterLanternBounds();
				}
			});
			Try("leave the dream camera", () =>
			{
				__instance._simulationCamera.OnExitDreamWorld();
				SunLightController.UnregisterSunOverrider(__instance);
				if (__instance._proxyShadowLight != null)
				{
					__instance._proxyShadowLight.enabled = true;
				}
			});
			Try("clear dream flags", () =>
			{
				__instance._insideDream = false;
				__instance._waitingToLightLantern = false;
			});
			Try("exit the player lantern", () => __instance._playerLantern.OnExitDreamWorld());
			Try("remove the player from dream sectors", RemovePlayerFromAllSectors);
			Try("close the dream campsite", () =>
			{
				__instance._dreamArrivalPoint.OnExitDreamWorld();
				if (__instance._dreamCampfire != null)
				{
					__instance._dreamCampfire.OnDreamCampfireExtinguished -= __instance.OnDreamCampfireExtinguished;
					__instance._dreamCampfire = null;
				}
			});
			Try("extinguish the dream raft", __instance.ExtinguishDreamRaft);
			Try("unmix dream audio", () =>
			{
				Locator.GetAudioMixer().UnmixDreamWorld();
				Locator.GetAudioMixer().UnmixSleepAtCampfire(1f);
			});
			Try("disable ambient light renderer", () =>
			{
				if (__instance._playerCamAmbientLightRenderer != null)
				{
					__instance._playerCamAmbientLightRenderer.enabled = false;
				}
			});
			Try("restore the player camera", () =>
			{
				__instance._playerCamera.cullingMask |= 1 << LayerMask.NameToLayer("Sun");
				__instance._playerCamera.farClipPlane = __instance._prevPlayerCameraFarPlaneDist;
				__instance._prevPlayerCameraFarPlaneDist = 0f;
				__instance._playerCamera.mainCamera.backgroundColor = Color.black;
				__instance._playerCamera.planetaryFog.enabled = true;
				__instance._playerCamera.postProcessingSettings.screenSpaceReflectionAvailable = false;
				__instance._playerCamera.postProcessingSettings.ambientOcclusionAvailable = true;
			});
		}
		finally
		{
			// Always tell the rest of the game that we left the dream world, even if a
			// cleanup step above failed.
			Try("fire ExitDreamWorld", () => GlobalMessenger.FireEvent("ExitDreamWorld"));
		}
	}

	private void ResetCanvases()
	{
		foreach (var item in QSBWorldSync.GetUnityObjects<ScreenPromptList>())
		{
			item.OnPlayerResurrection();
		}

		foreach (var item in QSBWorldSync.GetUnityObjects<ThrustAndAttitudeIndicator>())
		{
			item.enabled = true;
		}

		foreach (var item in QSBWorldSync.GetUnityObjects<HUDCanvas>())
		{
			item.enabled = true;
		}

		foreach (var item in QSBWorldSync.GetUnityObjects<ReferenceFrameGUI>())
		{
			item.enabled = true;
			item._activeCam = Locator.GetMapController()._mapCamera;
			item._isMapView = true;
		}

		foreach (var item in QSBWorldSync.GetUnityObjects<AutopilotGUI>())
		{
			item.enabled = true;
		}
	}

	private void ResetSuitState()
	{
		_spaceSuit.RemoveSuit(true);

		foreach (var pickupVolume in _suitPickupVolumes)
		{
			if (!pickupVolume._containsSuit && pickupVolume._allowSuitReturn)
			{
				pickupVolume._containsSuit = true;
				pickupVolume._interactVolume.ChangePrompt(UITextType.SuitUpPrompt, pickupVolume._pickupSuitCommandIndex);
				pickupVolume._suitGeometry.SetActive(true);
				pickupVolume._suitOWCollider.SetActivation(true);
				foreach (var geo in pickupVolume._toolGeometry)
				{
					geo.SetActive(true);
				}
			}
		}
	}

	private void ResetCloak()
	{
		if (!QSBCore.DLCInstalled)
		{
			return;
		}

		var cloak = Locator.GetCloakFieldController();
		// visible stranger disables cloak
		if (cloak)
		{
			cloak._playerInsideCloak = false;
			cloak._playerCloakFactor = 0f;
			cloak._worldFadeFactor = 0f;
			cloak._interiorRevealFactor = 0f;
			cloak._rendererFade = 1;
			cloak.OnPlayerExit.Invoke();
		}
		GlobalMessenger.FireEvent("ExitCloak");
	}

	private void ResetPlayerComponents()
	{
		var sectorList = PlayerTransformSync.LocalInstance?.SectorDetector?.SectorList;
		if (sectorList != null && sectorList.All(x => x.Type != Sector.Name.TimberHearth))
		{
			// Spooky scary legacy code?
			// Original comment was "stops sectors from breaking when you die on TH??"
			// I think dying on TH used to break all the sectors. Something about you not technically re-entering TH when dying inside it.
			// I commented out these lines, and everything seemed fine. But I'm not gonna touch them just in case. :P
			Try("remove the player from sectors", RemovePlayerFromAllSectors);
			Try("deactivate audio volumes", () => Locator.GetPlayerCameraDetector().GetComponent<AudioDetector>().DeactivateAllVolumes(0f));
		}

		// These two flags decide whether vanilla lets us respawn or end the loop. Set
		// them before any best-effort cleanup so a cleanup exception can never skip them.
		PlayerState._isDead = false;
		var deathManager = Locator.GetDeathManager();
		if (deathManager != null)
		{
			deathManager._isDying = false;
		}

		Try("restore the player controller", () => Locator.GetPlayerController().OnPlayerResurrection());
		Try("enable breathing audio", () => QSBWorldSync.GetUnityObject<PlayerBreathingAudio>().enabled = true);
		Try("restore the player camera effect", () => Locator.GetPlayerCamera().GetComponent<PlayerCameraEffectController>().OnPlayerResurrection());
		Try("restore player audio", () => Locator.GetPlayerAudioController().OnPlayerResurrection());
		Try("restore the visor effect", () =>
		{
			var visorEffect = QSBWorldSync.GetUnityObject<VisorEffectController>();
			visorEffect._cracked = false;
			visorEffect._crackStartTime = 0f;
			visorEffect._crackEffectRenderer.enabled = false;
			visorEffect._crackEffectRenderer.material.SetFloat(visorEffect._propID_Cutoff, 1f);
		});
	}

	/// <summary>
	/// vanilla PlayerSectorDetector.RemoveFromAllSectors() NREs when a sector's trigger volume is already gone
	/// (dying on the sun station) and loops forever when a volume no longer tracks us, so do the same work here
	/// one sector at a time and clean up by hand whatever the volumes do not take care of.
	/// </summary>
	private static void RemovePlayerFromAllSectors()
	{
		var detector = Locator.GetPlayerSectorDetector();

		// private in the game assembly, but the reference assembly is publicized - like other QSB accesses
		var sectors = detector._sectorList;

		// destroyed sectors are dropped by index: RemoveSector() compares through UnityEngine.Object equality
		var destroyedSectors = 0;
		for (var i = sectors.Count - 1; i >= 0; i--)
		{
			if (sectors[i] == null)
			{
				sectors.RemoveAt(i);
				destroyedSectors++;
			}
		}

		if (destroyedSectors > 0)
		{
			DebugLog.DebugWrite($"Dropped {destroyedSectors} destroyed sector(s) while resetting the player.");
		}

		foreach (var sector in sectors.ToArray())
		{
			var countBefore = sectors.Count;

			// normal path: the exit event removes us from the list and tells QSB's sector mirror
			try
			{
				var volume = sector.GetTriggerVolume();
				if (volume != null)
				{
					volume.RemoveObjectFromVolume(detector.gameObject);
				}
			}
			catch (Exception ex)
			{
				DebugLog.ToConsole(
					$"Warning - Couldn't remove the player from sector {sector.name} through its trigger volume ({ex.GetType().Name}), doing it manually.",
					MessageType.Warning);
			}

			if (sectors.Count != countBefore)
			{
				continue;
			}

			// no trigger volume anymore, or its volume stopped tracking us - clean both sides by hand
			DebugLog.DebugWrite($"Sector {sector.name} did not remove the player by itself, doing it manually.");
			try
			{
				sector.RemoveOccupant(detector);
			}
			catch (Exception ex)
			{
				DebugLog.ToConsole(
					$"Warning - Couldn't call RemoveOccupant on sector {sector.name} ({ex.GetType().Name}), continuing.",
					MessageType.Warning);
			}

			try
			{
				detector.RemoveSector(sector);
			}
			catch (Exception ex)
			{
				DebugLog.ToConsole(
					$"Warning - Couldn't call RemoveSector on sector {sector.name} ({ex.GetType().Name}), removing it from the list directly.",
					MessageType.Warning);
				try
				{
					sectors.Remove(sector);
				}
				catch
				{
					// Never let a cleanup failure escape the death reset.
				}
			}
		}
	}

	private SpawnPoint GetSpawnPoint()
	{
		var spawnList = _playerSpawner._spawnList;
		if (spawnList == null)
		{
			DebugLog.ToConsole($"Warning - _spawnList was null for player spawner!", MessageType.Warning);
			return null;
		}

		return spawnList.FirstOrDefault(spawnPoint =>
			spawnPoint.GetSpawnLocation() == SpawnLocation.TimberHearth
			&& spawnPoint.IsShipSpawn() == false);
	}

	void OnGUI()
	{
		if (PlayerTransformSync.LocalInstance == null || ShipManager.Instance.ShipCockpitUI == null)
		{
			return;
		}

		if (QSBPlayerManager.LocalPlayer.IsDead)
		{
			GUI.contentColor = Color.white;

			var width = 200;
			var height = 100;

			// it is good day to be not dead

			var secondText = ShipManager.Instance.IsShipWrecked
				? string.Format(QSBLocalization.Current.WaitingForAllToDie, QSBPlayerManager.PlayerList.Count(x => !x.IsDead))
				: QSBLocalization.Current.WaitingForRespawn;

			GUI.Label(
				new Rect((Screen.width / 2) - (width / 2), (Screen.height / 2) - (height / 2) + (height * 2), width, height),
				$"{QSBLocalization.Current.YouAreDead}\n{secondText}",
				_deadTextStyle);
		}
	}
}
