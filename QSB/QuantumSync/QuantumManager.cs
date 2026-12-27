using Cysharp.Threading.Tasks;
using OWML.Common;
using QSB.Messaging;
using QSB.Player;
using QSB.QuantumSync.Messages;
using QSB.QuantumSync.WorldObjects;
using QSB.ShipSync;
using QSB.Spectate;
using QSB.Utility;
using QSB.WorldSync;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using UnityEngine;

namespace QSB.QuantumSync;

public class QuantumManager : WorldObjectManager
{
	public override WorldObjectScene WorldObjectScene => WorldObjectScene.Both;

	public static QuantumShrine Shrine { get; private set; }

	public void Awake() => QSBPlayerManager.OnRemovePlayer += PlayerLeave;

	public override async UniTask BuildWorldObjects(OWScene scene, CancellationToken ct)
	{
		DebugLog.DebugWrite("Building quantum objects...", MessageType.Info);
		QSBWorldSync.Init<QSBQuantumState, QuantumState>();
		QSBWorldSync.Init<QSBSocketedQuantumObject, SocketedQuantumObject>();
		QSBWorldSync.Init<QSBMultiStateQuantumObject, MultiStateQuantumObject>();
		QSBWorldSync.Init<QSBQuantumSocket, QuantumSocket>();
		QSBWorldSync.Init<QSBQuantumShuffleObject, QuantumShuffleObject>();
		QSBWorldSync.Init<QSBQuantumMoon, QuantumMoon>();
		QSBWorldSync.Init<QSBEyeProxyQuantumMoon, EyeProxyQuantumMoon>();
		QSBWorldSync.Init<QSBQuantumSkeletonTower, QuantumSkeletonTower>();
		if (scene == OWScene.SolarSystem)
		{
			Shrine = QSBWorldSync.GetUnityObject<QuantumShrine>();
		}
	}

	public void PlayerLeave(PlayerInfo player)
	{
		OnRemoveProbeSnapshot(player);
		if (!QSBCore.IsHost)
		{
			return;
		}

		foreach (var obj in QSBWorldSync.GetWorldObjects<IQSBQuantumObject>())
		{
			if (obj.ControllingPlayer == player.PlayerId)
			{
				obj.SendMessage(new QuantumOwnershipMessage(obj.IsEnabled ? QSBPlayerManager.LocalPlayerId : 0u, forceTakeover: true));
			}
		}
	}

	public void OnRenderObject()
	{
		if (!QSBCore.DebugSettings.DrawLines)
		{
			return;
		}

		if (Shrine != null)
		{
			Popcron.Gizmos.Sphere(Shrine.transform.position, 10f, Color.magenta);
		}
	}

	/// <summary>
	/// true when this tracker decides the visibility of a quantum object.
	/// <para/>
	/// invisible players are only removed from quantum observation - every other mechanism
	/// (mask zone, skeleton tower, sarcophagus, eye mirror, prisoner dialogue...) must keep
	/// reacting to them, because the player is still standing there.
	/// <para/>
	/// the nearest <see cref="VisibilityObject"/> decides: trackers always live under the object
	/// they belong to, so a quantum object's own trackers are filtered while the trackers of a
	/// visibility object nested inside it are not.
	/// </summary>
	public static bool IsQuantumVisibilityTracker(VisibilityTracker tracker)
	{
		if (tracker == null)
		{
			return false;
		}

		var visibilityObject = tracker.GetComponentInParent<VisibilityObject>();

		// the skeleton tower is a quantum object, but its observation is a player-detection
		// mechanism (the skeletons point at you, the trackers activate when you look at it).
		// an invisible player has to keep driving it, otherwise the sequence jams waiting
		// for a look that is never registered.
		if (visibilityObject is QuantumSkeletonTower)
		{
			return false;
		}

		return visibilityObject is QuantumObject;
	}

	private static bool IsLandingCameraUsable(LandingCamera landingCam, ShipCameraComponent landingCamComponent)
	{
		return landingCam != null
			&& landingCam.enabled
			&& landingCam.owCamera != null
			&& landingCam.owCamera.enabled
			&& (landingCamComponent == null || !landingCamComponent.isDamaged);
	}

	public static OWCamera GetPlayerCamera(PlayerInfo player)
	{
		if (player == null)
		{
			return null;
		}

		var shipManager = ShipManager.Instance;
		if (player.PlayerId == QSBPlayerManager.LocalPlayerId)
		{
			if (SpectateManager.Instance?.IsSpectating == true)
			{
				return player.Camera;
			}

			var activeCamera = Locator.GetActiveCamera();
			if (activeCamera != null && activeCamera.GetComponent<LandingCamera>() != null)
			{
				var cockpit = shipManager != null ? shipManager.CockpitController : null;
				var landingCam = activeCamera.GetComponent<LandingCamera>();
				var landingCamComponent = cockpit != null ? cockpit._landingCamComponent : null;
				return IsLandingCameraUsable(landingCam, landingCamComponent) ? activeCamera : player.Camera;
			}

			return IsPlayerViewCamera(activeCamera) ? activeCamera : player.Camera;
		}

		if (shipManager != null && player.PlayerId == shipManager.CurrentFlyer)
		{
			var cockpit = shipManager.CockpitController;
			var landingCam = cockpit != null ? cockpit._landingCam : null;
			var landingCamComponent = cockpit != null ? cockpit._landingCamComponent : null;
			if (IsLandingCameraUsable(landingCam, landingCamComponent))
			{
				return landingCam.owCamera;
			}
		}

		return player.Camera;
	}

	/// <summary>
	/// Only the real player view, a probe camera or a landing camera observes the world.
	/// Map, dialogue, cutscene and other UI cameras fall back to the player camera.
	/// </summary>
	private static bool IsPlayerViewCamera(OWCamera camera)
	{
		if (camera == null)
		{
			return false;
		}

		return camera == Locator.GetPlayerCamera()
			|| camera.GetComponent<ProbeCamera>() != null
			|| camera.GetComponent<LandingCamera>() != null;
	}

	public static (bool FoundPlayers, List<PlayerInfo> PlayersWhoCanSee) IsVisibleUsingCameraFrustum(ShapeVisibilityTracker tracker, bool ignoreLocalCamera)
	{
		if (!QSBWorldSync.AllObjectsReady)
		{
			return (false, new List<PlayerInfo>());
		}

		var excludeInvisible = IsQuantumVisibilityTracker(tracker);
		var playersWithCameras = QSBPlayerManager.GetPlayersWithCameras(!ignoreLocalCamera, excludeInvisible);
		if (playersWithCameras.Count == 0)
		{
			// an invisible player is not a player with a camera as far as quantum objects are
			// concerned, so "nobody is looking" is the expected answer, not an error.
			if (!excludeInvisible)
			{
				DebugLog.ToConsole($"Warning - Could not find any players with cameras!", MessageType.Warning);
			}

			return (false, new List<PlayerInfo>());
		}

		if (!tracker.gameObject.activeInHierarchy)
		{
			return (false, new List<PlayerInfo>());
		}

		var playersWhoCanSee = new List<PlayerInfo>();
		var foundPlayers = false;
		foreach (var player in playersWithCameras)
		{
			var camera = GetPlayerCamera(player);
			if (camera == null)
			{
				DebugLog.ToConsole($"Warning - Camera is null for id:{player}!", MessageType.Warning);
				continue;
			}

			var isInFrustum = tracker.IsInFrustum(camera.GetFrustumPlanes());
			if (isInFrustum)
			{
				playersWhoCanSee.Add(player);
				foundPlayers = true;
			}
		}

		return (foundPlayers, playersWhoCanSee);
	}

	public static bool IsVisible(ShapeVisibilityTracker tracker, bool ignoreLocalCamera)
	{
		if (tracker == null || !tracker.gameObject.activeInHierarchy)
		{
			return false;
		}

		var (foundPlayers, playersWhoCanSee) = IsVisibleUsingCameraFrustum(tracker, ignoreLocalCamera);
		return foundPlayers && playersWhoCanSee.Any(x =>
		{
			var camera = GetPlayerCamera(x);
			return camera != null
				&& camera.mainCamera != null
				&& VisibilityOccluder.CanYouSee(tracker, camera.mainCamera.transform.position);
		});
	}

	public static bool IsVisibleToOtherPlayers(QuantumObject obj)
	{
		if (!QSBWorldSync.AllObjectsReady || obj == null || obj._visibilityTrackers == null)
		{
			return false;
		}

		foreach (var tracker in obj._visibilityTrackers)
		{
			if (tracker == null || !tracker.gameObject.activeInHierarchy)
			{
				continue;
			}

			if (tracker is ShapeVisibilityTracker shapeTracker)
			{
				if (IsVisible(shapeTracker, ignoreLocalCamera: true))
				{
					return true;
				}
			}
			else if (tracker is RendererVisibilityTracker rendererTracker)
			{
				var players = QSBPlayerManager.GetPlayersWithCameras(
					includeLocalCamera: false,
					excludeInvisible: IsQuantumVisibilityTracker(rendererTracker));
				if (players.Any(x =>
				{
					var camera = GetPlayerCamera(x);
					return camera != null
						&& rendererTracker._renderer != null
						&& GeometryUtility.TestPlanesAABB(camera.GetFrustumPlanes(), rendererTracker._renderer.bounds)
						&& (!rendererTracker._checkFrustumOcclusion || !rendererTracker.IsOccludedFromPosition(camera.transform.position));
				}))
				{
					return true;
				}
			}
		}

		return false;
	}

	public static IEnumerable<PlayerInfo> GetEntangledPlayers(QuantumObject obj)
	{
		if (!QSBWorldSync.AllObjectsReady || obj == null || !obj.TryGetWorldObject<IQSBQuantumObject>(out var worldObj))
		{
			return Enumerable.Empty<PlayerInfo>();
		}

		return QSBPlayerManager.PlayerList.Where(x => x.EntangledObject == worldObj);
	}

	public static void OnTakeProbeSnapshot(PlayerInfo player, ProbeCamera.ID cameraId)
	{
		if (player == null || player.IsDeadOrAwaitingRespawn)
		{
			return;
		}

		foreach (var quantumObject in QSBWorldSync.GetWorldObjects<IQSBQuantumObject>())
		{
			if (quantumObject.ControllingPlayer == QSBPlayerManager.LocalPlayerId || quantumObject.HostControls)
			{
				quantumObject.OnTakeProbeSnapshot(player, cameraId);
			}
		}
	}

	// Clear even on former owners. Reacquiring ownership must not revive an old photo.
	public static void OnRemoveProbeSnapshot(PlayerInfo player)
	{
		foreach (var quantumObject in QSBWorldSync.GetWorldObjects<IQSBQuantumObject>())
		{
			if (quantumObject.GetVisibleToProbePlayers().Contains(player) && quantumObject.GetVisibilityObject() != null)
			{
				quantumObject.OnRemoveProbeSnapshot(player);
			}
		}
	}
}
