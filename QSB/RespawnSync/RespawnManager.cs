using Mirror;
using QSB.ClientServerStateSync;
using QSB.DeathSync.Messages;
using QSB.Messaging;
using QSB.Patches;
using QSB.Player;
using QSB.Player.TransformSync;
using QSB.RespawnSync.Messages;
using QSB.Utility;
using QSB.ShipSync.TransformSync;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace QSB.RespawnSync;

public class RespawnManager : MonoBehaviour, IAddComponentOnStart
{
	public static RespawnManager Instance;

	public bool RespawnNeeded => _playersPendingRespawn.Count != 0;

	private readonly List<PlayerInfo> _playersPendingRespawn = new();
	private NotificationData _previousNotification;
	private GameObject _owRecoveryPoint;
	private GameObject _qsbRecoveryPoint;

	private void Awake()
	{
		Instance = this;
		QSBSceneManager.OnSceneLoaded += (_, newScene, inUniverse) =>
		{
			if (!inUniverse)
			{
				return;
			}

			var revision = QSBSceneManager.SceneRevision;
			Delay.RunWhen(
				() => QSBSceneManager.SceneRevision != revision || !QSBCore.IsInMultiplayer
					|| (Locator.GetMarkerManager() != null && PlayerTransformSync.LocalInstance != null),
				() =>
				{
					if (QSBSceneManager.SceneRevision != revision || !QSBCore.IsInMultiplayer)
					{
						return;
					}

					Init(newScene, true, true);
				});
		};
		QSBNetworkManager.singleton.OnClientConnected += OnConnected;
		QSBNetworkManager.singleton.OnClientDisconnected += OnDisconnected;

		QSBPlayerManager.OnRemovePlayer += player =>
		{
			_playersPendingRespawn.Remove(player);
		};
	}

	private void OnConnected()
	{
		if (!QSBSceneManager.IsInUniverse)
		{
			return;
		}

		var revision = QSBSceneManager.SceneRevision;
		var scene = QSBSceneManager.CurrentScene;
		Delay.RunWhen(
			() => QSBSceneManager.SceneRevision != revision || !QSBCore.IsInMultiplayer
				|| (Locator.GetMarkerManager() != null && PlayerTransformSync.LocalInstance != null),
			() =>
			{
				if (QSBSceneManager.SceneRevision != revision || !QSBCore.IsInMultiplayer)
				{
					return;
				}

				Init(scene, true);
			});
	}

	private void OnDisconnected(TransportError error, string reason)
	{
		if (_owRecoveryPoint != null)
		{
			_owRecoveryPoint.SetActive(true);
		}
		if (_qsbRecoveryPoint != null)
		{
			_qsbRecoveryPoint.SetActive(false);
		}
	}

	private void Init(OWScene newScene, bool inUniverse, bool fromSceneLoad = false)
	{
		if (!QSBCore.IsInMultiplayer)
		{
			return;
		}

		if (PlayerTransformSync.LocalInstance == null)
		{
			DebugLog.ToConsole($"Error - Tried to init when PlayerTransformSync.LocalInstance was null!", OWML.Common.MessageType.Error);
			return;
		}

		QSBPatchManager.DoUnpatchType(QSBPatchTypes.RespawnTime);
		QSBPlayerManager.PlayerList.ForEach(x => x.IsDead = false);
		QSBPlayerManager.ShowAllPlayers();
		QSBPlayerManager.LocalPlayer.UpdateStatesFromObjects();
		_playersPendingRespawn.Clear();

		if (fromSceneLoad)
		{
			// dying inside a bramble dimension skips the "exit bramble dimension" event, so the
			// flag would otherwise stay set after the loop restarts and hide that player's name
			// (and map marker) forever.
			QSBPlayerManager.PlayerList.ForEach(x => x.IsInBramble = false);
		}

		if (newScene != OWScene.SolarSystem)
		{
			return;
		}

		if (_owRecoveryPoint == null)
		{
			_owRecoveryPoint = Locator.GetShipTransform()?.Find("Module_Supplies/Systems_Supplies/PlayerRecoveryPoint")?.gameObject
				?? GameObject.Find("Systems_Supplies/PlayerRecoveryPoint");
		}

		if (_owRecoveryPoint == null)
		{
			DebugLog.ToConsole($"Error - Couldn't find the ship's PlayerRecoveryPoint!", OWML.Common.MessageType.Error);
			return;
		}

		_owRecoveryPoint.SetActive(false);

		var Systems_Supplies = _owRecoveryPoint.gameObject.transform.parent;

		if (_qsbRecoveryPoint == null)
		{
			_qsbRecoveryPoint = new GameObject("QSBPlayerRecoveryPoint");
			_qsbRecoveryPoint.SetActive(false);
			_qsbRecoveryPoint.transform.parent = Systems_Supplies;
			_qsbRecoveryPoint.transform.localPosition = new Vector3(2.46f, 1.957f, 1.156f);
			_qsbRecoveryPoint.transform.localRotation = Quaternion.Euler(0, 6.460001f, 0f);
			_qsbRecoveryPoint.layer = 21;

			var boxCollider = _qsbRecoveryPoint.AddComponent<BoxCollider>();
			boxCollider.isTrigger = true;
			boxCollider.size = new Vector3(1.3f, 1.01f, 0.47f);

			var multiInteract = _qsbRecoveryPoint.AddComponent<MultiInteractReceiver>();
			multiInteract._usableInShip = true;
			multiInteract._interactRange = 1.5f;

			_qsbRecoveryPoint.AddComponent<ShipRecoveryPoint>();
			_qsbRecoveryPoint.AddComponent<RespawnHUDMarker>();
		}

		_qsbRecoveryPoint.SetActive(true);
	}

	public void TriggerRespawnMap()
	{
		var pauseListener = Locator.GetPauseCommandListener();
		if (pauseListener != null && pauseListener._pauseCommandLockCount > 0)
		{
			pauseListener.RemovePauseCommandLock();
		}
		QSBPatchManager.DoPatchType(QSBPatchTypes.RespawnTime);
		Delay.RunNextFrame(() =>
		{
			if (QSBPlayerManager.LocalPlayer?.IsDead == true && QSBSceneManager.CurrentScene == OWScene.SolarSystem)
			{
				GlobalMessenger.FireEvent("TriggerObservatoryMap");
			}
		});
	}

	public void Respawn()
	{
		QSBPatchManager.DoUnpatchType(QSBPatchTypes.RespawnTime);

		var playerSpawner = FindObjectOfType<PlayerSpawner>();
		// GetSpawnPoint(Ship) selects the ship-body spawn point while IsInsideShip() is true.
		// Respawn always moves the player, so always use the player spawn point at the ship.
		var spawn = playerSpawner._spawnList?.FirstOrDefault(spawnPoint =>
			spawnPoint != null
			&& spawnPoint.GetSpawnLocation() == SpawnLocation.Ship
			&& !spawnPoint.IsShipSpawn());
		if (spawn != null)
		{
			var player = Locator.GetPlayerBody();
			player.WarpToPositionRotation(spawn.transform.position, spawn.transform.rotation);
			player.SetVelocity(Locator.GetShipBody().GetPointVelocity(player.GetPosition()));
			if (ShipTransformSync.LocalInstance != null)
			{
				ShipTransformSync.LocalInstance.OnPlayerRespawnedInShip();
			}

			spawn.AddObjectToTriggerVolumes(Locator.GetPlayerDetector().gameObject);
			spawn.AddObjectToTriggerVolumes(Locator.GetPlayerCamera().GetComponentInChildren<FluidDetector>().gameObject);
			spawn.OnSpawnPlayer();
		}

		var mapController = Locator.GetMapController();
		if (mapController != null && mapController._isMapMode) mapController.ExitMapView();

		var cameraEffectController = Locator.GetPlayerCamera().GetComponent<PlayerCameraEffectController>();
		cameraEffectController.OpenEyes(1f);

		OWInput.ChangeInputMode(InputMode.Character);

		var mixer = Locator.GetAudioMixer();
		mixer._deathMixed = false;
		mixer._nonEndTimesVolume.FadeTo(1, 0.5f);
		mixer._endTimesVolume.FadeTo(1, 0.5f);
		mixer.UnmixMap();
	}

	public void SyncDeadPlayer(PlayerInfo player)
	{
		if (player == null || player.TransformSync == null || !QSBPlayerManager.PlayerList.Contains(player)
			|| player.State != ClientState.DeadInSolarSystem)
		{
			return;
		}

		if (!player.IsDead)
		{
			player.Die();
		}

		if (!_playersPendingRespawn.Contains(player))
		{
			_playersPendingRespawn.Add(player);
		}
		if (QSBPlayerManager.PlayerList.Count > 0
			&& QSBPlayerManager.PlayerList.All(x => x.IsDead))
		{
			new EndLoopMessage().Send();
		}
	}

	public void OnPlayerDeath(PlayerInfo player)
	{
		player.Die();

		if (_playersPendingRespawn.Contains(player))
		{
			DebugLog.ToConsole($"Warning - Received death message for player who is already in _playersPendingRespawn!", OWML.Common.MessageType.Warning);
		}
		else
		{
			_playersPendingRespawn.Add(player);
		}

		var deadPlayersCount = QSBPlayerManager.PlayerList.Count(x => x.IsDead);

		if (deadPlayersCount == QSBPlayerManager.PlayerList.Count)
		{
			new EndLoopMessage().Send();
			return;
		}
	}

	public void OnPlayerRespawn(PlayerInfo player)
	{
		if (player == null)
		{
			return;
		}

		_playersPendingRespawn.Remove(player);
		player.Revive();
	}

	public void RespawnSomePlayer()
	{
		_playersPendingRespawn.RemoveAll(player => !player.IsDead || player.TransformSync == null
			|| !QSBPlayerManager.PlayerList.Contains(player));
		if (!RespawnNeeded)
		{
			return;
		}

		var playerToRespawn = _playersPendingRespawn[0];
		new PlayerRespawnMessage(playerToRespawn.PlayerId).Send();
	}
}
