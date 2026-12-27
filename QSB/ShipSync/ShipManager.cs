using Cysharp.Threading.Tasks;
using Mirror;
using OWML.Common;
using QSB.Messaging;
using QSB.Player;
using QSB.ShipSync.Messages;
using QSB.ShipSync.TransformSync;
using QSB.ShipSync.WorldObjects;
using QSB.Utility;
using QSB.WorldSync;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace QSB.ShipSync;

public class ShipManager : WorldObjectManager
{
	public override WorldObjectScene WorldObjectScene => WorldObjectScene.SolarSystem;

	public static ShipManager Instance;

	public ShipThrusterAudio ShipThrusterAudio;
	public InteractZone HatchInteractZone;
	public HatchController HatchController;
	public ShipTractorBeamSwitch ShipTractorBeam;
	public ShipCockpitController CockpitController;
	public ShipElectricalComponent ShipElectricalComponent;
	public ShipCockpitUI ShipCockpitUI;
	private GameObject _shipCustomAttach;

	/// <summary>
	/// PlayerID of the person who is flying the ship. If no one is flying, this is <see cref="uint.MaxValue"/>.
	/// </summary>
	public uint CurrentFlyer
	{
		get => _currentFlyer;
		set
		{
			if (_currentFlyer != uint.MaxValue && value != uint.MaxValue)
			{
				DebugLog.ToConsole($"Warning - Trying to set current flyer while someone is still flying? Current:{_currentFlyer}, New:{value}", MessageType.Warning);
			}

			_currentFlyer = value;
		}
	}
	public bool IsShipWrecked => _shipDestroyed || ShipCockpitUI._shipDamageCtrlr.IsDestroyed();

	private readonly List<PlayerInfo> _playersInShip = new();

	private uint _currentFlyer = uint.MaxValue;
	private bool _shipDestroyed;
	private bool _remoteLandingCamOn;

	public void Start()
	{
		Instance = this;
		QSBPlayerManager.OnRemovePlayer += OnRemovePlayer;
		QSBSceneManager.OnPreSceneLoad += OnPreSceneLoad;
		GlobalMessenger.AddListener("ShipDestroyed", OnShipDestroyed);
	}

	public void OnDestroy()
	{
		QSBPlayerManager.OnRemovePlayer -= OnRemovePlayer;
		QSBSceneManager.OnPreSceneLoad -= OnPreSceneLoad;
		GlobalMessenger.RemoveListener("ShipDestroyed", OnShipDestroyed);
	}

	private void OnPreSceneLoad(OWScene oldScene, OWScene newScene)
	{
		_currentFlyer = uint.MaxValue;
		_remoteLandingCamOn = false;
		_playersInShip.Clear();
		CockpitController = null;
		ShipCockpitUI = null;
		ShipThrusterAudio = null;
		HatchInteractZone = null;
		HatchController = null;
		ShipTractorBeam = null;
		ShipElectricalComponent = null;
	}

	private void OnShipDestroyed()
	{
		_shipDestroyed = true;
	}

	private void OnRemovePlayer(PlayerInfo player)
	{
		if (player == null)
		{
			return;
		}
		if (player.PlayerId == CurrentFlyer)
		{
			if (_remoteLandingCamOn)
			{
				UpdateLandingCamera(false);
			}
			_currentFlyer = uint.MaxValue;
			if (QSBCore.IsHost && QSBSceneManager.CurrentScene == OWScene.SolarSystem)
			{
				// Release cockpit authority/interaction without playing unbuckle audio on the host.
				new FlyShipMessage(false).Send();
			}
		}

		_playersInShip.Remove(player);
		UpdateElectricalComponent();
	}

	public override async UniTask BuildWorldObjects(OWScene scene, CancellationToken ct)
	{
		_shipDestroyed = false;

		var shipBody = Locator.GetShipBody();
		if (shipBody == null)
		{
			DebugLog.ToConsole($"Error - Couldn't find ship!", MessageType.Error);
			return;
		}

		HatchController = shipBody.GetComponentInChildren<HatchController>();
		if (HatchController == null)
		{
			DebugLog.ToConsole($"Error - Couldn't find hatch controller!", MessageType.Error);
			return;
		}

		ShipThrusterAudio = QSBWorldSync.GetUnityObject<ShipThrusterAudio>();
		HatchInteractZone = HatchController.GetComponent<InteractZone>();
		ShipTractorBeam = QSBWorldSync.GetUnityObject<ShipTractorBeamSwitch>();
		CockpitController = QSBWorldSync.GetUnityObject<ShipCockpitController>();
		ShipElectricalComponent = QSBWorldSync.GetUnityObject<ShipElectricalComponent>();
		ShipCockpitUI = QSBWorldSync.GetUnityObject<ShipCockpitUI>();

		var sphereShape = HatchController.GetComponent<SphereShape>();
		sphereShape.radius = 2.5f;
		sphereShape.center = new Vector3(0, 0, 1);

		if (QSBCore.IsHost)
		{
			if (QSBPlayerManager.LocalPlayer.TransformSync == null)
			{
				DebugLog.ToConsole($"Error - Tried to spawn ship, but LocalPlayer's TransformSync is null!", MessageType.Error);
			}

			Instantiate(QSBNetworkManager.singleton.ShipPrefab).SpawnWithServerOwnership();
		}

		QSBWorldSync.Init<QSBShipComponent, ShipComponent>();
		QSBWorldSync.Init<QSBShipHull, ShipHull>();

		_shipCustomAttach = new GameObject(nameof(ShipCustomAttach));
		_shipCustomAttach.transform.SetParent(shipBody.transform, false);
		_shipCustomAttach.AddComponent<ShipCustomAttach>();

		QSBWorldSync.Init<QSBShipLight, ShipLight>(new[]
		{
			CockpitController._headlight,
			CockpitController._landingLight,
			ShipCockpitUI._altimeterLight,
			ShipCockpitUI._landingCamScreenLight,
			ShipCockpitUI._minimapLight,
			ShipCockpitUI._minimapNorthPoleLight,
			ShipCockpitUI._minimapProbeLight,
			ShipCockpitUI._minimapShipLight,
			ShipCockpitUI._minimapSouthPoleLight,
			ShipCockpitUI._probeLauncherScreenLight,
			ShipCockpitUI._sigScopeScreenLight
		});

		QSBWorldSync.Init<QSBShipDetachableModule, ShipDetachableModule>();
		QSBWorldSync.Init<QSBShipDetachableLeg, ShipDetachableLeg>();

		// Make sure all relevant audio sources are 3D
		QSBWorldSync.GetUnityObject<ShipThrusterAudio>()._ignitionSource.spatialBlend = 1f;
		QSBWorldSync.GetUnityObject<ShipThrusterAudio>()._rotationalSource.spatialBlend = 1f;
	}

	public override void UnbuildWorldObjects()
	{
		if (QSBCore.IsHost)
		{
			if (ShipTransformSync.LocalInstance != null)
			{
				if (ShipTransformSync.LocalInstance.gameObject == null)
				{
					DebugLog.ToConsole($"Warning - ShipTransformSync's LocalInstance is not null, but it's gameobject is null!", MessageType.Warning);
					return;
				}

				NetworkServer.Destroy(ShipTransformSync.LocalInstance.gameObject);
			}
		}

		Destroy(_shipCustomAttach);
	}

	public void AddPlayerToShip(PlayerInfo player)
	{
		player.IsInShip = true;
		_playersInShip.Add(player);
		UpdateElectricalComponent();
	}

	public void RemovePlayerFromShip(PlayerInfo player)
	{
		player.IsInShip = false;
		_playersInShip.Remove(player);
		UpdateElectricalComponent();
	}

	private void UpdateElectricalComponent()
	{
		if (ShipElectricalComponent == null)
		{
			return;
		}

		var electricalSystem = ShipElectricalComponent._electricalSystem;
		var damaged = ShipElectricalComponent._damaged;

		if (_playersInShip.Count == 0)
		{
			if (!damaged)
			{
				electricalSystem.SetPowered(false);
			}
		}
		else
		{
			if (!damaged)
			{
				electricalSystem.SetPowered(true);
			}
		}
	}

	public void UpdateSignalscope(bool equipped)
	{
		ShipCockpitUI._displaySignalscopeScreen = equipped;
		ShipCockpitUI._shipAudioController.PlaySigScopeSlide();
	}

	public void UpdateProbeLauncher(bool equipped)
	{
		ShipCockpitUI._displayProbeLauncherScreen = equipped;
		ShipCockpitUI._shipAudioController.PlayProbeScreenMotor();
	}

	public void UpdateLandingCamera(bool on)
	{
		if (on)
		{
			EnterLandingView();
			return;
		}

		ExitLandingView();
	}

	private void EnterLandingView()
	{
		_remoteLandingCamOn = true;
		var cockpit = CockpitController;
		if (cockpit == null)
		{
			return;
		}
		if (cockpit._landingCam != null && cockpit._landingCam.mode == LandingCamera.Mode.Double)
		{
			cockpit._landingCam.enabled = true;
		}

		var audio = cockpit._shipAudioController;
		if (audio == null)
		{
			return;
		}
		if (cockpit._landingCamComponent != null && cockpit._landingCamComponent.isDamaged)
		{
			audio.PlayLandingCamOn(AudioType.ShipCockpitLandingCamStatic_LP);
			audio.PlayLandingCamStatic(0.25f);
			return;
		}

		audio.PlayLandingCamOn(AudioType.ShipCockpitLandingCamAmbient_LP);
		audio.PlayLandingCamAmbient(0.25f);
	}

	private void ExitLandingView()
	{
		var wasOn = _remoteLandingCamOn;
		_remoteLandingCamOn = false;
		var cockpit = CockpitController;
		if (cockpit == null)
		{
			return;
		}
		if (cockpit._landingCam != null)
		{
			cockpit._landingCam.enabled = false;
		}
		if (wasOn && cockpit._shipAudioController != null)
		{
			cockpit._shipAudioController.PlayLandingCamOff();
		}
	}
}
