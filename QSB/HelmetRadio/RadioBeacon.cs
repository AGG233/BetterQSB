using Mirror;
using QSB.Companion;
using QSB.Inputs;
using QSB.Player;
using QSB.Utility;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace QSB.HelmetRadio;

public struct RadioBeaconRequestMessage : NetworkMessage
{
	public byte Action;
}

public struct RadioBeaconStateMessage : NetworkMessage
{
	public uint PlayerId;
	public uint Revision;
	public byte Active;
	public float Remaining;
	public float Cooldown;
}

/// <summary>
/// Traveler comms band for the signalscope and the public voice / distress HUD.
/// Only the host forwards beacon states, and only to listeners that can currently
/// contact the sender. No world positions are ever sent over the network.
/// </summary>
public class RadioBeacon : MonoBehaviour, IAddComponentOnStart
{
	private const byte RequestSnapshot = 0;
	private const byte RequestStart = 1;
	private const byte RequestCancel = 2;
	private const byte RequestReset = 3;

	private const float SpeakingWindow = 1.5f;
	private const float HoldSeconds = 2f;
	private const float ActiveSeconds = 60f;
	private const float CooldownSeconds = 30f;
	private const float SnapshotRetryDelay = 0.75f;
	private const int SnapshotAttempts = 3;
	private const float RadioReadoutOffset = 66f;

	private sealed class ServerBeacon
	{
		public bool Active;
		public float EndsAt;
		public float CooldownUntil;
		public uint Revision;
		public readonly HashSet<uint> Recipients = new();
	}

	private sealed class ClientBeacon
	{
		public uint Revision;
		public float ActiveUntil;
		public float CooldownUntil;
	}

	private struct Contact
	{
		public PlayerInfo Player;
		public bool Speaking;
		public bool Active;
		public float Remaining;
		public float Strength;
	}

	private struct PanelLine
	{
		public string Text;
		public Color Color;
		public bool Title;
	}

	private static readonly Dictionary<uint, ServerBeacon> Server = new();
	private static readonly Dictionary<uint, ClientBeacon> Beacons = new();
	private static readonly List<Contact> Contacts = new();
	private static readonly List<PanelLine> Lines = new();
	private static readonly List<uint> Keys = new();
	private static readonly List<uint> RecipientIds = new();

	private static bool _registered;
	private static bool _pendingWorldReset;
	private static bool _pendingRespawnReset;
	private static uint _nextRevision;
	private static int _lastLoop;
	private static OWScene _lastScene;

	private static bool _overlayOpen;
	private static float _snapshotAt;
	private static int _snapshotAttempts;
	private static bool _wasLocalAlive;
	private static bool _localDied;

	private static bool _holding;
	private static float _holdStart;
	private static bool _holdSent;

	private static GUIStyle _bodyStyle;
	private static GUIStyle _titleStyle;

	private static readonly Color NormalColor = new(0.92f, 0.94f, 0.96f, 0.96f);
	private static readonly Color HintColor = new(0.68f, 0.73f, 0.78f, 0.94f);
	private static readonly Color SpeakingColor = new(1f, 0.84f, 0.36f, 1f);
	private static readonly Color SosColor = new(1f, 0.38f, 0.32f, 1f);
	private static readonly Color TitleColor = new(1f, 0.86f, 0.66f, 1f);

	private void Awake()
	{
		QSBPlayerManager.OnRemovePlayer += OnPlayerRemoved;
		GlobalMessenger<int>.AddListener("StartOfTimeLoop", OnStartOfTimeLoop);
		GlobalMessenger.AddListener("ResetSimulation", OnSimulationReset);
		GlobalMessenger.AddListener("RestartTimeLoop", OnSimulationReset);
		GlobalMessenger.AddListener("PlayerResurrection", OnPlayerResurrection);
	}

	private void OnDestroy()
	{
		QSBPlayerManager.OnRemovePlayer -= OnPlayerRemoved;
		GlobalMessenger<int>.RemoveListener("StartOfTimeLoop", OnStartOfTimeLoop);
		GlobalMessenger.RemoveListener("ResetSimulation", OnSimulationReset);
		GlobalMessenger.RemoveListener("RestartTimeLoop", OnSimulationReset);
		GlobalMessenger.RemoveListener("PlayerResurrection", OnPlayerResurrection);
	}

	public static void Register()
	{
		ResetSession();
		NetworkServer.RegisterHandler<RadioBeaconRequestMessage>(OnServerRequest);
		NetworkClient.RegisterHandler<RadioBeaconStateMessage>(OnClientState);
		_registered = true;
		_lastLoop = TimeLoop.GetLoopCount();
		_lastScene = QSBSceneManager.CurrentScene;
		_wasLocalAlive = IsLocalAliveNow();
		_snapshotAt = Time.unscaledTime + 0.25f;
	}

	public static void ResetSession()
	{
		if (_registered)
		{
			NetworkServer.UnregisterHandler<RadioBeaconRequestMessage>();
			NetworkClient.UnregisterHandler<RadioBeaconStateMessage>();
			_registered = false;
		}

		Server.Clear();
		Beacons.Clear();
		Contacts.Clear();
		Lines.Clear();
		Keys.Clear();
		RecipientIds.Clear();
		_pendingWorldReset = false;
		_pendingRespawnReset = false;
		_nextRevision = 0;
		_overlayOpen = false;
		_snapshotAt = 0f;
		_snapshotAttempts = 0;
		_wasLocalAlive = false;
		_localDied = false;
		_holding = false;
		_holdStart = 0f;
		_holdSent = false;
	}

	private static void OnStartOfTimeLoop(int loopCount)
	{
		if (_registered)
		{
			_pendingWorldReset = true;
		}
	}

	private static void OnSimulationReset()
	{
		if (_registered)
		{
			_pendingWorldReset = true;
		}
	}

	private static void OnPlayerResurrection()
	{
		if (_registered)
		{
			_pendingRespawnReset = true;
		}
	}

	private static void OnPlayerRemoved(PlayerInfo player)
	{
		if (!_registered || player == null)
		{
			return;
		}

		var id = player.PlayerId;
		if (id == 0)
		{
			return;
		}

		var now = Time.unscaledTime;
		if (NetworkServer.active && Server.TryGetValue(id, out var entry))
		{
			if (entry.Active)
			{
				EndServerBeacon(id, entry, now, 0f, NextRevision());
			}
			else
			{
				Server.Remove(id);
			}
		}

		if (NetworkServer.active)
		{
			foreach (var other in Server.Values)
			{
				other.Recipients.Remove(id);
			}
		}

		Beacons.Remove(id);
		if (id == CompanionSession.LocalId)
		{
			Beacons.Clear();
			_overlayOpen = false;
			_holding = false;
			_holdSent = false;
		}
	}

	private void Update()
	{
		if (!_registered)
		{
			return;
		}

		var now = Time.unscaledTime;
		CheckWorldReset(now);
		if (!_registered)
		{
			return;
		}

		if (NetworkServer.active)
		{
			UpdateServer(now);
		}

		if (NetworkClient.active)
		{
			UpdateClient(now);
		}
	}

	private static void CheckWorldReset(float now)
	{
		var loop = TimeLoop.GetLoopCount();
		var scene = QSBSceneManager.CurrentScene;
		var changed = _pendingWorldReset || loop != _lastLoop || scene != _lastScene;
		_pendingWorldReset = false;
		if (!changed)
		{
			return;
		}

		_lastLoop = loop;
		_lastScene = scene;
		ResetWorld(now);
	}

	private static void ResetWorld(float now)
	{
		if (NetworkServer.active)
		{
			ClearAllServerBeacons(now);
		}
		else
		{
			Server.Clear();
		}

		Beacons.Clear();
		_overlayOpen = false;
		_holding = false;
		_holdSent = false;
		_localDied = false;
		_pendingRespawnReset = false;
		_wasLocalAlive = IsLocalAliveNow();
		_snapshotAttempts = 0;
		_snapshotAt = now + 0.35f;
	}

	private static void UpdateServer(float now)
	{
		if (!NetworkServer.active)
		{
			return;
		}

		if (CompanionSession.FinaleActive)
		{
			ClearAllServerBeacons(now);
			return;
		}

		Keys.Clear();
		foreach (var id in Server.Keys)
		{
			Keys.Add(id);
		}

		foreach (var id in Keys)
		{
			if (!Server.TryGetValue(id, out var entry))
			{
				continue;
			}

			if (!entry.Active)
			{
				if (now >= entry.CooldownUntil)
				{
					Server.Remove(id);
				}
				else if (!CanSenderHoldBeacon(id))
				{
					Server.Remove(id);
					SendState(id, new RadioBeaconStateMessage
					{
						PlayerId = id,
						Revision = NextRevision(),
						Active = 0,
						Remaining = 0f,
						Cooldown = 0f
					});
				}
				continue;
			}

			if (!CanSenderHoldBeacon(id))
			{
				EndServerBeacon(id, entry, now, 0f, NextRevision());
				continue;
			}

			if (now >= entry.EndsAt)
			{
				var cooldown = Mathf.Max(0f, entry.EndsAt + CooldownSeconds - now);
				EndServerBeacon(id, entry, now, cooldown, NextRevision());
				continue;
			}

			SyncActiveRecipients(id, entry, now);
		}
	}

	private static void ClearAllServerBeacons(float now)
	{
		if (Server.Count == 0)
		{
			return;
		}

		Keys.Clear();
		foreach (var id in Server.Keys)
		{
			Keys.Add(id);
		}

		foreach (var id in Keys)
		{
			if (!Server.TryGetValue(id, out var entry))
			{
				continue;
			}

			EndServerBeacon(id, entry, now, 0f, NextRevision());
		}
	}

	private static void EndServerBeacon(uint senderId, ServerBeacon entry, float now, float cooldown, uint revision)
	{
		entry.Active = false;
		entry.EndsAt = 0f;
		entry.CooldownUntil = cooldown > 0f ? now + cooldown : 0f;
		entry.Revision = revision;

		RecipientIds.Clear();
		foreach (var id in entry.Recipients)
		{
			RecipientIds.Add(id);
		}
		entry.Recipients.Clear();
		if (!RecipientIds.Contains(senderId))
		{
			RecipientIds.Add(senderId);
		}

		var msg = new RadioBeaconStateMessage
		{
			PlayerId = senderId,
			Revision = revision,
			Active = 0,
			Remaining = 0f,
			Cooldown = cooldown > 0f ? cooldown : 0f
		};

		foreach (var id in RecipientIds)
		{
			SendState(id, msg);
		}

		if (entry.CooldownUntil <= now)
		{
			Server.Remove(senderId);
		}
	}

	private static void SyncActiveRecipients(uint senderId, ServerBeacon entry, float now)
	{
		if (!entry.Active)
		{
			return;
		}

		// A listener that stopped being reachable must be re-added (and receive
		// the remaining time) if the channel opens again while the beacon is live.
		RecipientIds.Clear();
		foreach (var id in entry.Recipients)
		{
			RecipientIds.Add(id);
		}
		foreach (var id in RecipientIds)
		{
			if (id != senderId && !CanReceiveFrom(senderId, id))
			{
				entry.Recipients.Remove(id);
			}
		}

		var remaining = Mathf.Max(0f, entry.EndsAt - now);
		var msg = new RadioBeaconStateMessage
		{
			PlayerId = senderId,
			Revision = entry.Revision,
			Active = 1,
			Remaining = remaining,
			Cooldown = 0f
		};

		if (entry.Recipients.Add(senderId))
		{
			SendState(senderId, msg);
		}

		foreach (var pair in NetworkServer.connections)
		{
			var conn = pair.Value;
			if (conn == null || conn.identity == null)
			{
				continue;
			}

			var target = conn.identity.netId;
			if (target == senderId || entry.Recipients.Contains(target))
			{
				continue;
			}

			if (!CanReceiveFrom(senderId, target))
			{
				continue;
			}

			entry.Recipients.Add(target);
			conn.Send(msg);
		}
	}

	private static void OnServerRequest(NetworkConnectionToClient conn, RadioBeaconRequestMessage request)
	{
		if (!_registered || !NetworkServer.active || conn == null || conn.identity == null)
		{
			return;
		}

		// The connection identity, not a field supplied by the sender, is the
		// authoritative player id for every host decision and forwarded state.
		var senderId = conn.identity.netId;
		if (senderId == 0)
		{
			return;
		}

		var now = Time.unscaledTime;
		switch (request.Action)
		{
			case RequestStart:
				HandleServerStart(senderId, now);
				break;
			case RequestCancel:
				HandleServerCancel(senderId, now);
				break;
			case RequestReset:
				HandleServerReset(senderId, now);
				break;
			case RequestSnapshot:
				SendSnapshot(conn, senderId, now);
				break;
		}
	}

	private static void HandleServerStart(uint senderId, float now)
	{
		if (!CanSenderHoldBeacon(senderId))
		{
			SendSelfState(senderId, now);
			return;
		}

		Server.TryGetValue(senderId, out var entry);
		if (entry != null && entry.Active)
		{
			SyncActiveRecipients(senderId, entry, now);
			return;
		}

		if (entry != null && now < entry.CooldownUntil)
		{
			SendSelfState(senderId, now);
			return;
		}

		if (entry == null)
		{
			entry = new ServerBeacon();
			Server[senderId] = entry;
		}

		entry.Active = true;
		entry.EndsAt = now + ActiveSeconds;
		entry.CooldownUntil = 0f;
		entry.Revision = NextRevision();
		entry.Recipients.Clear();
		SyncActiveRecipients(senderId, entry, now);
	}

	private static void HandleServerCancel(uint senderId, float now)
	{
		if (Server.TryGetValue(senderId, out var entry) && entry.Active)
		{
			EndServerBeacon(senderId, entry, now, CooldownSeconds, NextRevision());
		}
		else
		{
			SendSelfState(senderId, now);
		}
	}

	private static void HandleServerReset(uint senderId, float now)
	{
		if (Server.TryGetValue(senderId, out var entry))
		{
			if (entry.Active)
			{
				EndServerBeacon(senderId, entry, now, 0f, NextRevision());
			}
			else
			{
				Server.Remove(senderId);
				SendSelfState(senderId, now);
			}
		}
		else
		{
			SendSelfState(senderId, now);
		}
	}

	private static void SendSnapshot(NetworkConnectionToClient conn, uint requesterId, float now)
	{
		foreach (var pair in Server)
		{
			var senderId = pair.Key;
			var entry = pair.Value;
			if (!entry.Active || !CanSenderHoldBeacon(senderId))
			{
				continue;
			}

			var remaining = entry.EndsAt - now;
			if (remaining <= 0f)
			{
				continue;
			}

			if (senderId != requesterId && !CanReceiveFrom(senderId, requesterId))
			{
				continue;
			}

			entry.Recipients.Add(requesterId);
			conn.Send(new RadioBeaconStateMessage
			{
				PlayerId = senderId,
				Revision = entry.Revision,
				Active = 1,
				Remaining = remaining,
				Cooldown = 0f
			});
		}

		if (Server.TryGetValue(requesterId, out var own) && !own.Active && own.CooldownUntil > now)
		{
			conn.Send(new RadioBeaconStateMessage
			{
				PlayerId = requesterId,
				Revision = own.Revision,
				Active = 0,
				Remaining = 0f,
				Cooldown = own.CooldownUntil - now
			});
		}
	}

	private static void SendSelfState(uint senderId, float now)
	{
		Server.TryGetValue(senderId, out var entry);
		var revision = entry?.Revision ?? NextRevision();
		var msg = new RadioBeaconStateMessage
		{
			PlayerId = senderId,
			Revision = revision,
			Active = (byte)(entry != null && entry.Active ? 1 : 0),
			Remaining = entry != null && entry.Active ? Mathf.Max(0f, entry.EndsAt - now) : 0f,
			Cooldown = entry != null && !entry.Active ? Mathf.Max(0f, entry.CooldownUntil - now) : 0f
		};
		SendState(senderId, msg);
	}

	private static void UpdateClient(float now)
	{
		CleanupClientStates(now);

		var localAlive = IsLocalAliveNow();
		if (_pendingRespawnReset)
		{
			_pendingRespawnReset = false;
			_localDied = false;
			ResetLocalAfterRespawn(now);
			_wasLocalAlive = localAlive;
		}
		else if (_wasLocalAlive && !localAlive)
		{
			_localDied = true;
			OnLocalDeath();
		}
		else if (!_wasLocalAlive && localAlive && _localDied)
		{
			_localDied = false;
			ResetLocalAfterRespawn(now);
		}
		_wasLocalAlive = localAlive;

		if (!TryGetLocalReady(out var local, now))
		{
			_overlayOpen = false;
			_holding = false;
			_holdSent = false;
			return;
		}

		if (CompanionSession.LocalId != 0 && _snapshotAttempts < SnapshotAttempts && now >= _snapshotAt)
		{
			SendRequest(RequestSnapshot);
			_snapshotAttempts++;
			_snapshotAt = now + SnapshotRetryDelay;
		}

		UpdateScopeOverlay(now, local);
		UpdateDistressInput(now, local);
	}

	private static void CleanupClientStates(float now)
	{
		var localId = CompanionSession.LocalId;
		Keys.Clear();
		foreach (var id in Beacons.Keys)
		{
			Keys.Add(id);
		}

		foreach (var id in Keys)
		{
			if (!Beacons.TryGetValue(id, out var state))
			{
				continue;
			}

			var active = state.ActiveUntil > now;
			var cooling = !active && state.CooldownUntil > now;
			if (!active && !cooling)
			{
				Beacons.Remove(id);
				continue;
			}

			if (id != localId && FindPlayer(id) == null)
			{
				Beacons.Remove(id);
			}
		}
	}

	private static void OnLocalDeath()
	{
		_holding = false;
		_holdSent = false;
		_overlayOpen = false;
	}

	private static void ResetLocalAfterRespawn(float now)
	{
		var localId = CompanionSession.LocalId;
		if (localId != 0)
		{
			Beacons.Remove(localId);
		}

		_holding = false;
		_holdSent = false;
		_overlayOpen = false;

		if (localId != 0)
		{
			SendRequest(RequestReset);
		}

		_snapshotAttempts = 0;
		_snapshotAt = now + 0.25f;
	}

	private static void UpdateScopeOverlay(float now, PlayerInfo local)
	{
		var scopeAvailable = IsScopeOverlayAvailable(local);
		if (!scopeAvailable || CompanionSession.FinaleActive)
		{
			_overlayOpen = false;
		}

		if (!scopeAvailable || CompanionSession.BlockShortcuts || OWTime.IsPaused()
			|| OWInput.IsChangePending() || !Application.isFocused)
		{
			return;
		}

		if (!IsScopeInputMode() || Keyboard.current == null
			|| !Keyboard.current[CompanionKeys.Get(Key.R)].wasPressedThisFrame)
		{
			return;
		}

		_overlayOpen = !_overlayOpen;
	}

	private static void UpdateDistressInput(float now, PlayerInfo local)
	{
		var stateKnown = TryGetBeaconState(CompanionSession.LocalId, now, out var active, out _, out var cooldown);
		var keyboard = Keyboard.current;
		var key = CompanionKeys.Get(Key.G);
		var pressed = keyboard != null && keyboard[key].wasPressedThisFrame;
		var held = keyboard != null && keyboard[key].isPressed;
		var canUseInput = CanUseDistressInput(local);

		if (stateKnown && active)
		{
			_holding = false;
			_holdSent = false;
			if (pressed && canUseInput)
			{
				SendRequest(RequestCancel);
			}
			return;
		}

		if (!canUseInput || local.IsInvisible || (stateKnown && cooldown > 0f))
		{
			_holding = false;
			_holdSent = false;
			return;
		}

		if (!held)
		{
			_holding = false;
			_holdSent = false;
			return;
		}

		if (!_holding)
		{
			_holding = true;
			_holdStart = now;
			_holdSent = false;
		}

		if (!_holdSent && now - _holdStart >= HoldSeconds)
		{
			if (SendRequest(RequestStart))
			{
				_holdSent = true;
			}
			else
			{
				_holding = false;
				_holdSent = false;
			}
		}
	}

	private static void OnClientState(RadioBeaconStateMessage msg)
	{
		if (!_registered || msg.PlayerId == 0)
		{
			return;
		}

		var now = Time.unscaledTime;
		if (!Beacons.TryGetValue(msg.PlayerId, out var state))
		{
			state = new ClientBeacon();
			Beacons[msg.PlayerId] = state;
		}
		else if (msg.Revision != 0 && state.Revision != 0 && msg.Revision < state.Revision)
		{
			return;
		}

		if (msg.Revision != 0)
		{
			state.Revision = msg.Revision;
		}

		if (msg.Active != 0)
		{
			var remaining = Mathf.Clamp(msg.Remaining, 0f, ActiveSeconds);
			if (remaining <= 0f)
			{
				Beacons.Remove(msg.PlayerId);
				return;
			}

			state.ActiveUntil = now + remaining;
			state.CooldownUntil = 0f;
			return;
		}

		state.ActiveUntil = 0f;
		var cooldown = Mathf.Clamp(msg.Cooldown, 0f, CooldownSeconds);
		if (cooldown <= 0f)
		{
			Beacons.Remove(msg.PlayerId);
			return;
		}

		state.CooldownUntil = now + cooldown;
	}

	private static bool TryGetBeaconState(uint id, float now, out bool active, out float activeRemaining, out float cooldownRemaining)
	{
		active = false;
		activeRemaining = 0f;
		cooldownRemaining = 0f;
		if (id == 0 || !Beacons.TryGetValue(id, out var state))
		{
			return false;
		}

		active = state.ActiveUntil > now;
		activeRemaining = active ? state.ActiveUntil - now : 0f;
		cooldownRemaining = !active && state.CooldownUntil > now ? state.CooldownUntil - now : 0f;
		return active || cooldownRemaining > 0f;
	}

	private static bool IsLocalActive(float now) =>
		CompanionSession.LocalId != 0 && TryGetBeaconState(CompanionSession.LocalId, now, out var active, out _, out _) && active;

	private static bool IsLocalAliveNow()
	{
		var localId = CompanionSession.LocalId;
		if (localId == 0)
		{
			return false;
		}

		var player = FindPlayer(localId);
		return player != null && !player.IsDeadOrAwaitingRespawn && !PlayerState.IsDead();
	}

	private static bool TryGetLocalReady(out PlayerInfo local, float now)
	{
		local = null;
		if (!_registered || !NetworkClient.active)
		{
			return false;
		}

		var localId = CompanionSession.LocalId;
		if (localId == 0)
		{
			return false;
		}

		local = FindPlayer(localId);
		if (local == null || !local.IsReady || local.IsDeadOrAwaitingRespawn || PlayerState.IsDead())
		{
			local = null;
			return false;
		}

		if (RadioEnvironment.IsCutOff(localId))
		{
			local = null;
			return false;
		}

		return true;
	}

	private static bool CanUseDistressInput(PlayerInfo local) =>
		local != null && TryGetLocalReady(out _, Time.unscaledTime)
		&& CompanionSession.CanType && !CompanionSession.BlockShortcuts && !CompanionSession.FinaleActive;

	private static bool CanSenderHoldBeacon(uint id)
	{
		if (id == 0)
		{
			return false;
		}

		if (CompanionSession.FinaleActive || RadioEnvironment.IsCutOff(id))
		{
			return false;
		}

		var player = FindPlayer(id);
		return player != null && player.IsReady && !player.IsDeadOrAwaitingRespawn && !player.IsInvisible;
	}

	private static bool CanReceiveFrom(uint senderId, uint recipientId)
	{
		if (senderId == recipientId)
		{
			return true;
		}

		if (recipientId == 0)
		{
			return false;
		}

		var recipient = FindPlayer(recipientId);
		if (recipient == null || !recipient.IsReady || recipient.IsDeadOrAwaitingRespawn)
		{
			return false;
		}

		if (!CanSenderHoldBeacon(senderId) || RadioEnvironment.IsCutOff(recipientId)
			|| !CompanionSession.CanContact(senderId, recipientId))
		{
			return false;
		}

		var path = RadioEnvironment.Evaluate(senderId, recipientId, false);
		return path.Allowed;
	}

	private static bool CanObservePeer(PlayerInfo peer, out float strength)
	{
		strength = 0f;
		if (peer == null)
		{
			return false;
		}

		var localId = CompanionSession.LocalId;
		var id = peer.PlayerId;
		if (id == 0 || id == localId)
		{
			return false;
		}

		if (!peer.IsReady || peer.IsDeadOrAwaitingRespawn || peer.IsInvisible)
		{
			return false;
		}

		if (RadioEnvironment.IsCutOff(id) || !CompanionSession.CanContact(id, localId))
		{
			return false;
		}

		var path = RadioEnvironment.Evaluate(id, localId, false);
		if (!path.Allowed)
		{
			return false;
		}

		var interference = float.IsNaN(path.Interference) ? 1f : path.Interference;
		strength = Mathf.Clamp01(1f - interference);
		return true;
	}

	private static bool IsSpeaking(uint id, float now)
	{
		if (id == 0 || RadioEnvironment.IsCutOff(id))
		{
			return false;
		}

		var last = HelmetRadioManager.LastSpoke(id);
		return last > 0f && now >= last && now - last <= SpeakingWindow;
	}

	private static bool IsScopeInputMode() =>
		OWInput.IsInputMode(InputMode.Character | InputMode.ShipCockpit | InputMode.ScopeZoom)
		&& !OWInput.IsInputMode(InputMode.Menu | InputMode.Map | InputMode.KeyboardInput | InputMode.None);

	private static bool IsScopeOverlayAvailable(PlayerInfo local)
	{
		if (local == null || CompanionSession.FinaleActive)
		{
			return false;
		}

		var swapper = Locator.GetToolModeSwapper();
		if (swapper == null)
		{
			return false;
		}

		var scope = swapper.GetSignalScope();
		return scope != null && scope.IsEquipped() && !scope.IsPuttingAway();
	}

	private static PlayerInfo FindPlayer(uint id)
	{
		if (id is 0 or uint.MaxValue)
		{
			return null;
		}

		var players = QSBPlayerManager.PlayerList;
		for (var i = 0; i < players.Count; i++)
		{
			var player = players[i];
			if (player != null && player.PlayerId == id)
			{
				return player;
			}
		}
		return null;
	}

	private static NetworkConnectionToClient FindConnection(uint playerId)
	{
		if (playerId == 0)
		{
			return null;
		}

		foreach (var pair in NetworkServer.connections)
		{
			var conn = pair.Value;
			if (conn != null && conn.identity != null && conn.identity.netId == playerId)
			{
				return conn;
			}
		}

		if (NetworkServer.localConnection != null && CompanionSession.LocalId == playerId)
		{
			return NetworkServer.localConnection;
		}

		return null;
	}

	private static void SendState(uint playerId, RadioBeaconStateMessage msg)
	{
		var conn = FindConnection(playerId);
		if (conn != null)
		{
			conn.Send(msg);
		}
	}

	private static bool SendRequest(byte action)
	{
		if (!_registered || !NetworkClient.active || CompanionSession.LocalId == 0)
		{
			return false;
		}

		NetworkClient.Send(new RadioBeaconRequestMessage { Action = action });
		return true;
	}

	private static uint NextRevision()
	{
		_nextRevision++;
		if (_nextRevision == 0)
		{
			_nextRevision = 1;
		}
		return _nextRevision;
	}

	private static string T(string english, string chinese) =>
		CompanionSession.Chinese ? chinese : english;

	private static string KeyName(Key key) => CompanionKeys.Get(key).ToString();

	private static string DisplayName(PlayerInfo player)
	{
		var name = player?.Name;
		if (string.IsNullOrWhiteSpace(name))
		{
			return T("Player", "玩家") + " " + player.PlayerId;
		}

		name = name.Replace('\n', ' ').Replace('\r', ' ').Trim();
		if (name.Length > 24)
		{
			name = name.Substring(0, 24) + "..";
		}
		return name;
	}

	private static string SignalBars(float strength)
	{
		var filled = Mathf.Clamp(Mathf.CeilToInt(Mathf.Clamp01(strength) * 4f), 0, 4);
		return "[" + new string('#', filled) + new string('-', 4 - filled) + "]";
	}

	private static string BearingArrow(PlayerInfo target)
	{
		if (target == null || target.Body == null)
		{
			return "  ";
		}

		var camera = Locator.GetActiveCamera() ?? Locator.GetPlayerCamera();
		if (camera == null && Locator.GetActiveCamera() != null)
		{
			camera = Locator.GetActiveCamera();
		}
		if (camera == null)
		{
			return "  ";
		}

		var to = target.Body.transform.position - camera.transform.position;
		if (to.sqrMagnitude < 0.0001f)
		{
			return "  ";
		}

		to.Normalize();
		var x = Vector3.Dot(to, camera.transform.right);
		var z = Vector3.Dot(to, camera.transform.forward);
		var angle = Mathf.Atan2(x, z) * Mathf.Rad2Deg;
		var octant = Mathf.RoundToInt(angle / 45f);
		var index = ((octant % 8) + 8) % 8;
		return index switch
		{
			0 => "↑",
			1 => "↗",
			2 => "→",
			3 => "↘",
			4 => "↓",
			5 => "↙",
			6 => "←",
			_ => "↖"
		};
	}

	private static void BuildContacts(float now)
	{
		Contacts.Clear();
		var players = QSBPlayerManager.PlayerList;
		for (var i = 0; i < players.Count; i++)
		{
			var player = players[i];
			if (!CanObservePeer(player, out var strength))
			{
				continue;
			}

			var hasBeacon = TryGetBeaconState(player.PlayerId, now, out var active, out var remaining, out _);
			var speaking = IsSpeaking(player.PlayerId, now);
			if (!_overlayOpen && !speaking && !active) continue;
			Contacts.Add(new Contact
			{
				Player = player,
				Speaking = speaking,
				Active = hasBeacon && active,
				Remaining = remaining,
				Strength = strength
			});
		}
	}

	private static void AddContactRows(bool locateSpeaking)
	{
		foreach (var contact in Contacts)
		{
			var arrow = contact.Active || (locateSpeaking && contact.Speaking) ? BearingArrow(contact.Player) : "  ";
			var name = DisplayName(contact.Player);
			var bars = SignalBars(contact.Strength);
			string status;
			Color color;
			if (contact.Active)
			{
				status = T("SOS", "求救") + " " + Mathf.CeilToInt(contact.Remaining) + "s";
				if (contact.Speaking)
				{
					status += " / " + T("SPEAKING", "讲话中");
				}
				color = SosColor;
			}
			else if (contact.Speaking)
			{
				status = T("SPEAKING", "讲话中");
				color = SpeakingColor;
			}
			else
			{
				status = T("QUIET", "静默");
				color = NormalColor;
			}

			Lines.Add(new PanelLine
			{
				Text = arrow + " " + name + "  " + status + "  " + bars,
				Color = color
			});
		}
	}

	private static void AppendSosStatus()
	{
		var now = Time.unscaledTime;
		var known = TryGetBeaconState(CompanionSession.LocalId, now, out var active, out var activeRemaining, out var cooldownRemaining);
		if (known && active)
		{
			Lines.Add(new PanelLine
			{
				Text = T("SOS ACTIVE", "求救中") + "  " + Mathf.CeilToInt(activeRemaining) + "s   "
					+ T("[" + KeyName(Key.G) + "] cancel", "[" + KeyName(Key.G) + "] 取消"),
				Color = SosColor
			});
			return;
		}

		if (known && cooldownRemaining > 0f)
		{
			Lines.Add(new PanelLine
			{
				Text = T("SOS cooldown", "求救冷却") + "  " + Mathf.CeilToInt(cooldownRemaining) + "s",
				Color = HintColor
			});
			return;
		}

		if (_holding)
		{
			var elapsed = Mathf.Clamp(now - _holdStart, 0f, HoldSeconds);
			Lines.Add(new PanelLine
			{
				Text = T("SOS charge", "求救蓄力") + "  " + elapsed.ToString("0.0") + "/2.0s",
				Color = SpeakingColor
			});
			return;
		}

		if (!TryGetLocalReady(out var local, now) || !CanUseDistressInput(local) || local.IsInvisible)
		{
			return;
		}

		Lines.Add(new PanelLine
		{
			Text = T("[" + KeyName(Key.G) + "] hold 2s  SOS", "[" + KeyName(Key.G) + "] 长按2秒 求救"),
			Color = HintColor
		});
	}

	private void OnGUI()
	{
		if (Event.current.type != EventType.Repaint)
		{
			return;
		}

		if (!_registered || !NetworkClient.active)
		{
			return;
		}

		if (OWInput.IsInputMode(InputMode.Map | InputMode.Menu)
			|| CompanionSession.BlockShortcuts)
		{
			return;
		}

		var now = Time.unscaledTime;
		if (!TryGetLocalReady(out var local, now))
		{
			return;
		}

		BuildContacts(now);
		var knownOwn = TryGetBeaconState(CompanionSession.LocalId, now, out var ownActive, out _, out var ownCooldown);
		var showRegular = Contacts.Count > 0 || _holding || (knownOwn && (ownActive || ownCooldown > 0f));
		if (showRegular && !_overlayOpen)
		{
			Lines.Clear();
			Lines.Add(new PanelLine { Text = T("TRAVELER COMMS", "旅行者通讯"), Color = TitleColor, Title = true });
			AddContactRows(false);
			AppendSosStatus();
			DrawPanel(Lines, false, RadioReadoutOffset);
		}

		if (_overlayOpen && !CompanionSession.FinaleActive && !CompanionSession.BlockShortcuts
			&& !OWTime.IsPaused() && IsScopeInputMode() && IsScopeOverlayAvailable(local))
		{
			Lines.Clear();
			Lines.Add(new PanelLine
			{
				Text = T("TRAVELER COMMS BAND   [" + KeyName(Key.R) + "] CLOSE",
					"旅行者通讯频段   [" + KeyName(Key.R) + "] 关闭"),
				Color = TitleColor,
				Title = true
			});
			if (Contacts.Count == 0)
			{
				Lines.Add(new PanelLine { Text = T("No contacts", "当前无可用队友"), Color = HintColor });
			}
			else
			{
				AddContactRows(true);
			}
			AppendSosStatus();
			DrawPanel(Lines, true, RadioReadoutOffset);
		}
	}

	private static GUIStyle Style(ref GUIStyle style, int fontSize, bool bold)
	{
		if (style == null)
		{
			style = new GUIStyle(GUI.skin.label);
		}

		var dynamicFont = TextTranslation.GetFont(true);
		style.font = dynamicFont != null ? dynamicFont : GUI.skin.font;
		style.fontSize = fontSize;
		style.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
		style.richText = false;
		style.wordWrap = false;
		style.alignment = TextAnchor.MiddleLeft;
		style.clipping = TextClipping.Overflow;
		return style;
	}

	private static void DrawPanel(List<PanelLine> lines, bool centered, float topOffset = 0f)
	{
		if (lines.Count == 0)
		{
			return;
		}

		var fontSize = Mathf.Clamp(Mathf.RoundToInt(Screen.height / 64f), 14, 30);
		var titleSize = fontSize + Mathf.Max(2, fontSize / 8);
		var body = Style(ref _bodyStyle, fontSize, false);
		var title = Style(ref _titleStyle, titleSize, true);
		var pad = Mathf.Max(6f, fontSize * 0.5f);
		var gap = Mathf.Max(1f, fontSize * 0.12f);
		var maxText = 0f;
		var contentHeight = 0f;
		foreach (var line in lines)
		{
			var style = line.Title ? title : body;
			var size = style.CalcSize(new GUIContent(line.Text));
			maxText = Mathf.Max(maxText, size.x);
			contentHeight += size.y + gap;
		}

		var margin = Mathf.Max(10f, Screen.width * 0.012f);
		var width = Mathf.Min(maxText + pad * 2f, Screen.width - margin * 2f);
		var height = contentHeight - gap + pad * 2f;
		var x = centered ? (Screen.width - width) * 0.5f : margin;
		var y = margin + topOffset;

		var previousColor = GUI.color;
		GUI.color = new Color(0f, 0f, 0f, 0.56f);
		GUI.DrawTexture(new Rect(x, y, width, height), Texture2D.whiteTexture);
		GUI.color = previousColor;

		var lineY = y + pad;
		foreach (var line in lines)
		{
			var style = line.Title ? title : body;
			var size = style.CalcSize(new GUIContent(line.Text));
			style.normal.textColor = line.Color;
			GUI.Label(new Rect(x + pad, lineY, width - pad * 2f, size.y), line.Text, style);
			lineY += size.y + gap;
		}
	}
}
