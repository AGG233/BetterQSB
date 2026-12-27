using OWML.Common;
using QSB.Animation.Player;
using QSB.API.Messages;
using QSB.Audio;
using QSB.ClientServerStateSync;
using QSB.EchoesOfTheEye.DreamWorld.Messages;
using QSB.HUD;
using QSB.Messaging;
using QSB.ModelShip;
using QSB.Patches;
using QSB.Player.Messages;
using QSB.Player.TransformSync;
using QSB.QuantumSync;
using QSB.QuantumSync.WorldObjects;
using QSB.RespawnSync;
using QSB.ShipSync;
using QSB.WorldSync;
using QSB.Tools;
using QSB.Utility;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace QSB.Player;

public partial class PlayerInfo
{
	/// <summary>
	/// the player transform sync's net id
	/// </summary>
	public uint PlayerId { get; }
	public string Name { get; set; }
	public PlayerHUDMarker HudMarker { get; set; }
	public PlayerMapMarker MapMarker { get; set; }
	public PlayerBox HUDBox { get; set; }
	public Transform MinimapPlayerMarker { get; set; }
	public PlayerTransformSync TransformSync { get; }
	public ClientState State { get; set; }
	public EyeState EyeState { get; set; }
	public bool IsDead { get; set; }
	// Late joiners receive the client state without the earlier death event.
	internal bool IsDeadOrAwaitingRespawn => IsDead || State == ClientState.DeadInSolarSystem;
	public bool IsReady { get; set; }
	public bool IsInMoon { get; set; }
	internal bool IsAttached { get; set; }
	public bool IsInShrine { get; set; }
	public bool IsInEyeShuttle { get; set; }
	public bool IsInShip { get; set; }
	public bool IsInCloak { get; set; }
	/// <summary>
	/// Hide the remote model and suppress quantum observation and personal lights.
	/// see <see cref="PlayerInterference"/> for the actual filtering.
	/// </summary>
	public bool IsInvisible => ManualInvisible || SignalLost;
	internal bool ManualInvisible { get; private set; }
	internal bool SignalLost { get; private set; }
	public bool IsInBramble { get; set; }
	public IQSBQuantumObject EntangledObject { get; set; }
	public QSBPlayerAudioController AudioController { get; set; }
	public bool IsLocalPlayer => TransformSync.isLocalPlayer; // if TransformSync is ever null, i give permission for nebula to make fun of me about it for the rest of time - johncorby
	public ThrusterLightTracker ThrusterLightTracker;
	public bool FlyingShip => ShipManager.Instance.CurrentFlyer == PlayerId;
	public bool FlyingModelShip => ModelShipManager.Instance.CurrentFlyer == PlayerId;
	public RemotePlayerRulesetDetector RulesetDetector { get; set; }
	public bool OnSolanumsWildRide { get; set; }

	public PlayerInfo(PlayerTransformSync transformSync)
	{
		PlayerId = transformSync.netId;
		TransformSync = transformSync;
		AnimationSync = transformSync.GetComponent<AnimationSync>();
	}

	/// <summary>
	/// called on player transform sync uninit.
	/// (BOTH local and non-local)
	/// </summary>
	public void Reset()
	{
		if (AnimationSync != null)
		{
			AnimationSync.Reset();
		}

		InformationRevision++;
		_remoteStateRevision++;
		EyeState = default;
		IsDead = default;
		IsReady = default;
		IsInMoon = default;
		IsAttached = false;
		IsInShrine = default;
		IsInEyeShuttle = default;
		IsInShip = default;
		IsInCloak = default;
		IsInBramble = default;
		RestorePersonalLights();
		ManualInvisible = false;
		SignalLost = false;
		_sceneVisible = true;
		EntangledObject = default;

		CurrentCharacterDialogueTree = default;

		InDreamWorld = default;
		AssignedSimulationLantern = default;

		Campfire = default;
		HeldItem = default;
		FlashlightActive = default;
		SuitedUp = default;
		LocalProbeLauncherEquipped = default;
		SignalscopeEquipped = default;
		TranslatorEquipped = default;
		ProbeActive = default;
		ProbeLauncherEquipped = default;
		IsTranslating = default;
	}

	public void UpdateObjectsFromStates()
	{
		// the QSB tool objects only exist on remote bodies - every lookup here can
		// legitimately return null (the local player has none), so never let that throw.
		// invisible players never show a flashlight - neither to other players, nor to the world
		FlashLight?.UpdateState(FlashlightActive && Visible && !IsInvisible);
		Translator?.ChangeEquipState(TranslatorEquipped);
		ProbeLauncherTool?.ChangeEquipState(LocalProbeLauncherEquipped);
		Signalscope?.ChangeEquipState(SignalscopeEquipped);
		AnimationSync?.SetSuitState(SuitedUp);
	}

	public void UpdateStatesFromObjects()
	{
		var flashlight = Locator.GetFlashlight();
		FlashlightActive = flashlight != null && flashlight._flashlightOn;

		var suit = Locator.GetPlayerSuit();
		SuitedUp = (suit != null && suit.IsWearingSuit())
			|| QSBSceneManager.CurrentScene == OWScene.EyeOfTheUniverse;

		new PlayerInformationMessage().Send();
	}

	private QSBTool GetToolByType(ToolType type)
	{
		if (CameraBody == null)
		{
			DebugLog.ToConsole($"Warning - Tried to GetToolByType({type}) on player {PlayerId}, but CameraBody was null.", MessageType.Warning);
			return null;
		}

		var tools = CameraBody.GetComponentsInChildren<QSBTool>();

		if (tools == null || tools.Length == 0)
		{
			DebugLog.ToConsole($"Warning - Couldn't find any QSBTools for player {PlayerId}.", MessageType.Warning);
			return null;
		}

		var tool = tools.FirstOrDefault(x => x.Type == type);

		if (tool == null)
		{
			DebugLog.ToConsole($"Warning - No tool found on player {PlayerId} matching ToolType {type}.", MessageType.Warning);
		}

		return tool;
	}

	// Story sequences, death fades and manual invisibility have independent lifetimes.
	private bool _sceneVisible = true;

	internal void HideMinimapMarker()
	{
		if (MinimapPlayerMarker != null)
		{
			MinimapPlayerMarker.GetComponent<MeshRenderer>().enabled = false;
		}
	}

	public void SetInvisible(bool invisible)
	{
		var wasInvisible = IsInvisible;
		ManualInvisible = invisible;
		RefreshInvisibility(wasInvisible);
	}

	// Signal loss follows this observer's finale. It must survive state resyncs
	// and must never be sent as a player's manual mode.
	internal void SetSignalLost(bool lost)
	{
		var wasInvisible = IsInvisible;
		SignalLost = lost;
		RefreshInvisibility(wasInvisible);
	}

	private void RefreshInvisibility(bool wasInvisible)
	{
		if (IsInvisible == wasInvisible)
		{
			return;
		}

		if (IsInvisible)
		{
			HideMinimapMarker();
			HidePersonalLights();
		}
		else
		{
			RestorePersonalLights();
		}

		if (!IsLocalPlayer)
		{
			ApplyInvisibility();
			DreamWorldFakePlayer.SetInvisible(this, IsInvisible);
		}
	}

	internal void ApplyInvisibility()
	{
		if (_ditheringAnimator != null)
		{
			_ditheringAnimator.SetInvisible(IsInvisible);
			FlashLight?.UpdateState(Visible && FlashlightActive);
		}
	}

	public void SetVisible(bool visible, float seconds = 0)
	{
		_sceneVisible = visible;
		RefreshVisibility(seconds);
	}

	internal void RefreshVisibility(float seconds = 0)
	{
		if (IsLocalPlayer || !_ditheringAnimator)
		{
			return;
		}

		var visible = _sceneVisible && !IsDead;
		_ditheringAnimator.SetVisible(visible, seconds);
		FlashLight?.UpdateState(visible && !IsInvisible && FlashlightActive);
	}

	internal int InformationRevision;
	private int _remoteStateRevision;

	internal void SyncRemoteState(ClientState state)
	{
		var scene = QSBSceneManager.SceneRevision;
		var revision = ++_remoteStateRevision;
		State = state;
		if (state != ClientState.DeadInSolarSystem)
		{
			if (IsDead)
			{
				RespawnManager.Instance?.OnPlayerRespawn(this);
			}
			return;
		}

		// A player can leave, revive or change scenes before the join finishes.
		bool Stale() => scene != QSBSceneManager.SceneRevision
			|| revision != _remoteStateRevision || TransformSync == null
			|| State != ClientState.DeadInSolarSystem || !QSBPlayerManager.PlayerList.Contains(this);
		Delay.RunWhen(() => Stale() || QSBWorldSync.AllObjectsReady, () =>
		{
			if (!Stale())
			{
				RespawnManager.Instance?.SyncDeadPlayer(this);
			}
		});
	}

	public void Die()
	{
		IsDead = true;
		IsInMoon = false;
		IsAttached = false;
		IsInShrine = false;
		HideMinimapMarker();
		QuantumManager.OnRemoveProbeSnapshot(this);
		RefreshVisibility(1);
	}

	public void Revive()
	{
		_remoteStateRevision++;
		if (!IsLocalPlayer && State == ClientState.DeadInSolarSystem)
		{
			State = ClientState.AliveInSolarSystem;
		}
		IsDead = false;
		RefreshVisibility(1);
	}

	// internal for RequestStateResyncMessage
	internal readonly Dictionary<string, object> _customData = new();

	public void SetCustomData<T>(string key, T data)
	{
		_customData[key] = data;

		if (!QSBPatch.Remote && typeof(T).IsSerializable)
		{
			new AddonCustomDataSyncMessage(PlayerId, key, data).Send();
		}
	}

	public T GetCustomData<T>(string key)
	{
		if (!_customData.TryGetValue(key, out var value))
		{
			return default;
		}

		return (T)value;
	}

	public override string ToString() => $"{PlayerId}:{GetType().Name} ({Name})";
}
