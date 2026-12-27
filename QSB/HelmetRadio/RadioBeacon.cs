using Mirror;
using QSB.Companion;
using QSB.Inputs;
using QSB.Player;
using QSB.UI;
using QSB.Utility;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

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

	private static readonly Dictionary<uint, ServerBeacon> Server = new();
	private static readonly Dictionary<uint, ClientBeacon> Beacons = new();
	private static readonly List<Contact> Contacts = new();
	private static readonly List<uint> Keys = new();
	private static readonly List<uint> RecipientIds = new();

	private static BeaconCardUI _regularCard;
	private static BeaconCardUI _overlayCard;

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

	private static readonly Color NormalColor = new(0.92f, 0.94f, 0.96f, 0.96f);
	private static readonly Color HintColor = new(0.68f, 0.73f, 0.78f, 0.94f);
	private static readonly Color SpeakingColor = new(1f, 0.84f, 0.36f, 1f);
	private static readonly Color SosColor = new(1f, 0.38f, 0.32f, 1f);
	private static readonly Color TitleColor = new(1f, 0.86f, 0.66f, 1f);

	private sealed class ContactRowUI
	{
		public GameObject Root;
		public Image ArrowImage;
		public Text NameText;
		public Text StatusText;
		public Image[] SignalBars;
	}

	private sealed class BeaconCardUI
	{
		public GameObject Root;
		public Image AccentBar;
		public Image Border;
		public Text TitleText;
		public OWUIKeyBadge CloseBadge;
		public Text CloseLabel;
		public Text EmptyText;
		public Transform ContactsRoot;
		public readonly List<ContactRowUI> Rows = new();

		public GameObject FooterRow;
		public OWUIKeyBadge SosBadge;
		public Text SosText;
		public GameObject ChargeBarRoot;
		public RectTransform ChargeFill;
	}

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
		DestroyCards();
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
		Keys.Clear();
		RecipientIds.Clear();
		HideCards();
		DestroyCards();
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
		if (id == 0 || RadioSettings.IsPlayerSilent(id) || RadioEnvironment.IsCutOff(id))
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

	private static bool TryGetBearingAngle(PlayerInfo target, out float angle)
	{
		angle = 0f;
		if (target == null || target.Body == null)
		{
			return false;
		}

		var camera = Locator.GetActiveCamera() ?? Locator.GetPlayerCamera();
		if (camera == null)
		{
			return false;
		}

		var to = target.Body.transform.position - camera.transform.position;
		if (to.sqrMagnitude < 0.0001f)
		{
			return false;
		}

		to.Normalize();
		var x = Vector3.Dot(to, camera.transform.right);
		var z = Vector3.Dot(to, camera.transform.forward);
		angle = Mathf.Atan2(x, z) * Mathf.Rad2Deg;
		return true;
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
			// Regular top-left card only shows active SOS distress beacons; speaking indicators live in PlayerBox.
			if (!_overlayOpen && !active) continue;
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

	private void LateUpdate()
	{
		if (!_registered || !NetworkClient.active || HUD.FinaleHud.Suppressed
			|| OWTime.IsPaused()
			|| !GUIMode.AreScreenPromptsVisible()
			|| OWInput.IsInputMode(InputMode.Map | InputMode.Menu | InputMode.KeyboardInput)
			|| CompanionSession.BlockShortcuts)
		{
			HideCards();
			return;
		}

		var now = Time.unscaledTime;
		if (!TryGetLocalReady(out var local, now))
		{
			HideCards();
			return;
		}

		BuildContacts(now);
		var knownOwn = TryGetBeaconState(CompanionSession.LocalId, now, out var ownActive, out _, out var ownCooldown);
		var showRegular = (Contacts.Count > 0 || _holding || (knownOwn && (ownActive || ownCooldown > 0f))) && !_overlayOpen;
		var showOverlay = _overlayOpen && !CompanionSession.FinaleActive && !CompanionSession.BlockShortcuts
			&& !OWTime.IsPaused() && IsScopeInputMode() && IsScopeOverlayAvailable(local);

		if (showRegular)
		{
			if (_regularCard == null || _regularCard.Root == null)
			{
				_regularCard = CreateCard(CommsHudHost.TopLeftColumn, "CommsReadoutCard", isOverlay: false);
			}
			_regularCard.Root.transform.SetAsLastSibling();
			UpdateCard(_regularCard, local, now, isOverlay: false);
		}
		else if (_regularCard != null && _regularCard.Root != null)
		{
			_regularCard.Root.SetActive(false);
		}

		if (showOverlay)
		{
			if (_overlayCard == null || _overlayCard.Root == null)
			{
				_overlayCard = CreateCard(CommsHudHost.TopCenterSlot, "CommsBandOverlayCard", isOverlay: true);
			}
			UpdateCard(_overlayCard, local, now, isOverlay: true);
		}
		else if (_overlayCard != null && _overlayCard.Root != null)
		{
			_overlayCard.Root.SetActive(false);
		}
	}

	private static void HideCards()
	{
		if (_regularCard?.Root != null) _regularCard.Root.SetActive(false);
		if (_overlayCard?.Root != null) _overlayCard.Root.SetActive(false);
	}

	private static void DestroyCards()
	{
		if (_regularCard?.Root != null) UnityEngine.Object.Destroy(_regularCard.Root);
		if (_overlayCard?.Root != null) UnityEngine.Object.Destroy(_overlayCard.Root);
		_regularCard = null;
		_overlayCard = null;
	}

	private static BeaconCardUI CreateCard(Transform parent, string name, bool isOverlay)
	{
		var rect = OWUIFactory.CreateFramedPanel(
			parent,
			name,
			OWUITheme.HudBackground,
			OWUITheme.BorderNormal,
			false,
			out _,
			out var border);

		var hlg = rect.gameObject.AddComponent<HorizontalLayoutGroup>();
		hlg.padding = new RectOffset(0, 16, 0, 0);
		hlg.spacing = 10f;
		hlg.childAlignment = TextAnchor.MiddleLeft;
		hlg.childControlWidth = true;
		hlg.childControlHeight = true;
		hlg.childForceExpandWidth = false;
		hlg.childForceExpandHeight = true;

		var fitter = rect.gameObject.AddComponent<ContentSizeFitter>();
		fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
		fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

		var barRect = OWUIFactory.CreateRect("AccentBar", rect);
		barRect.gameObject.AddComponent<LayoutElement>().preferredWidth = 4f;
		var accent = barRect.gameObject.AddComponent<Image>();
		accent.sprite = OWUIKeyIcons.SolidSprite;
		accent.color = OWUITheme.PrimaryAmber;
		accent.raycastTarget = false;

		var col = OWUIFactory.CreateRect("Content", rect);
		var vlg = col.gameObject.AddComponent<VerticalLayoutGroup>();
		vlg.padding = new RectOffset(0, 0, 10, 10);
		vlg.spacing = 6f;
		vlg.childAlignment = TextAnchor.UpperLeft;
		vlg.childControlWidth = true;
		vlg.childControlHeight = true;
		vlg.childForceExpandWidth = false;
		vlg.childForceExpandHeight = false;

		var headerRow = OWUIFactory.CreateRect("Header", col);
		var headerHlg = headerRow.gameObject.AddComponent<HorizontalLayoutGroup>();
		headerHlg.spacing = 10f;
		headerHlg.childAlignment = TextAnchor.MiddleLeft;
		headerHlg.childControlWidth = true;
		headerHlg.childControlHeight = true;
		headerHlg.childForceExpandWidth = false;
		headerHlg.childForceExpandHeight = false;

		var titleText = OWUIFactory.CreateText(headerRow, "Title", "", isOverlay ? 21 : 19, TitleColor, TextAnchor.MiddleLeft, FontStyle.Bold);
		OWUIKeyBadge closeBadge = null;
		Text closeLabel = null;
		if (isOverlay)
		{
			closeBadge = OWUIFactory.CreateKeyBadge(headerRow, CompanionKeys.Get(Key.R), 20f);
			closeLabel = OWUIFactory.CreateText(headerRow, "CloseHint", "", 16, OWUITheme.MutedText);
		}

		var emptyText = OWUIFactory.CreateText(col, "Empty", "", 18, HintColor);
		emptyText.gameObject.SetActive(false);

		var contactsRoot = OWUIFactory.CreateRect("Contacts", col);
		var contactsVlg = contactsRoot.gameObject.AddComponent<VerticalLayoutGroup>();
		contactsVlg.spacing = 5f;
		contactsVlg.childAlignment = TextAnchor.UpperLeft;
		contactsVlg.childControlWidth = true;
		contactsVlg.childControlHeight = true;
		contactsVlg.childForceExpandWidth = false;
		contactsVlg.childForceExpandHeight = false;

		var footerRow = OWUIFactory.CreateRect("Footer", col);
		var footerHlg = footerRow.gameObject.AddComponent<HorizontalLayoutGroup>();
		footerHlg.spacing = 8f;
		footerHlg.childAlignment = TextAnchor.MiddleLeft;
		footerHlg.childControlWidth = true;
		footerHlg.childControlHeight = true;
		footerHlg.childForceExpandWidth = false;
		footerHlg.childForceExpandHeight = false;

		var sosBadge = OWUIFactory.CreateKeyBadge(footerRow, CompanionKeys.Get(Key.G), 20f);
		var sosText = OWUIFactory.CreateText(footerRow, "SosText", "", 17, HintColor);

		var chargeRoot = OWUIFactory.CreateFramedPanel(footerRow, "ChargeBar", new Color(0.06f, 0.07f, 0.09f, 0.95f), OWUITheme.BorderSubtle, false, out _, out _);
		var chargeLayout = chargeRoot.gameObject.AddComponent<LayoutElement>();
		chargeLayout.preferredWidth = 104f;
		chargeLayout.preferredHeight = 10f;
		var chargeInner = OWUIFactory.CreateRect("Inner", chargeRoot);
		OWUIFactory.Stretch(chargeInner, 1.5f);
		var chargeFillRect = OWUIFactory.CreateRect("Fill", chargeInner);
		chargeFillRect.anchorMin = Vector2.zero;
		chargeFillRect.anchorMax = new Vector2(0f, 1f);
		chargeFillRect.offsetMin = Vector2.zero;
		chargeFillRect.offsetMax = Vector2.zero;
		var chargeFillImg = chargeFillRect.gameObject.AddComponent<Image>();
		chargeFillImg.sprite = OWUIKeyIcons.SolidSprite;
		chargeFillImg.color = SpeakingColor;
		chargeFillImg.raycastTarget = false;

		return new BeaconCardUI
		{
			Root = rect.gameObject,
			AccentBar = accent,
			Border = border,
			TitleText = titleText,
			CloseBadge = closeBadge,
			CloseLabel = closeLabel,
			EmptyText = emptyText,
			ContactsRoot = contactsRoot,
			FooterRow = footerRow.gameObject,
			SosBadge = sosBadge,
			SosText = sosText,
			ChargeBarRoot = chargeRoot.gameObject,
			ChargeFill = chargeFillRect
		};
	}

	private static ContactRowUI CreateContactRow(Transform parent)
	{
		var row = OWUIFactory.CreateRect("ContactRow", parent);
		var hlg = row.gameObject.AddComponent<HorizontalLayoutGroup>();
		hlg.spacing = 9f;
		hlg.childAlignment = TextAnchor.MiddleLeft;
		hlg.childControlWidth = true;
		hlg.childControlHeight = true;
		hlg.childForceExpandWidth = false;
		hlg.childForceExpandHeight = false;

		var arrowBox = OWUIFactory.CreateRect("Bearing", row);
		var arrowLayout = arrowBox.gameObject.AddComponent<LayoutElement>();
		arrowLayout.preferredWidth = 18f;
		arrowLayout.preferredHeight = 18f;
		var arrowImg = arrowBox.gameObject.AddComponent<Image>();
		arrowImg.sprite = OWUIKeyIcons.ArrowUpSprite;
		arrowImg.preserveAspect = true;
		arrowImg.raycastTarget = false;

		var nameText = OWUIFactory.CreateText(row, "Name", "", 18, NormalColor);
		var statusText = OWUIFactory.CreateText(row, "Status", "", 17, SpeakingColor, TextAnchor.MiddleLeft, FontStyle.Bold);

		var barsBox = OWUIFactory.CreateRect("SignalBars", row);
		var barsHlg = barsBox.gameObject.AddComponent<HorizontalLayoutGroup>();
		barsHlg.spacing = 2f;
		barsHlg.childAlignment = TextAnchor.LowerLeft;
		barsHlg.childControlWidth = false;
		barsHlg.childControlHeight = false;
		barsHlg.childForceExpandWidth = false;
		barsHlg.childForceExpandHeight = false;

		var bars = new Image[4];
		for (var i = 0; i < 4; i++)
		{
			var barRect = OWUIFactory.CreateRect("Bar" + i, barsBox);
			barRect.sizeDelta = new Vector2(4f, 6f + i * 3f);
			var barImg = barRect.gameObject.AddComponent<Image>();
			barImg.sprite = OWUIKeyIcons.SolidSprite;
			barImg.raycastTarget = false;
			bars[i] = barImg;
		}

		return new ContactRowUI
		{
			Root = row.gameObject,
			ArrowImage = arrowImg,
			NameText = nameText,
			StatusText = statusText,
			SignalBars = bars
		};
	}

	private static void UpdateCard(BeaconCardUI card, PlayerInfo local, float now, bool isOverlay)
	{
		card.Root.SetActive(true);
		card.TitleText.text = isOverlay
			? T("TRAVELER COMMS BAND", "旅行者通讯频段")
			: T("TRAVELER COMMS", "旅行者通讯");
		OWUIFactory.RefreshTextFont(card.TitleText);

		if (isOverlay && card.CloseBadge != null && card.CloseLabel != null)
		{
			card.CloseBadge.SetKey(CompanionKeys.Get(Key.R));
			card.CloseLabel.text = T("CLOSE", "关闭");
			OWUIFactory.RefreshTextFont(card.CloseLabel);
		}

		var anySos = false;
		while (card.Rows.Count < Contacts.Count)
		{
			card.Rows.Add(CreateContactRow(card.ContactsRoot));
		}

		for (var i = 0; i < card.Rows.Count; i++)
		{
			var row = card.Rows[i];
			if (i >= Contacts.Count)
			{
				row.Root.SetActive(false);
				continue;
			}

			var contact = Contacts[i];
			row.Root.SetActive(true);

			Color color;
			string status;
			if (contact.Active)
			{
				anySos = true;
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
				color = HintColor;
			}

			var angle = 0f;
			var showArrow = (contact.Active || (isOverlay && contact.Speaking))
				&& TryGetBearingAngle(contact.Player, out angle);
			row.ArrowImage.enabled = showArrow;
			if (showArrow)
			{
				row.ArrowImage.color = color;
				row.ArrowImage.rectTransform.localEulerAngles = new Vector3(0f, 0f, -angle);
			}

			row.NameText.text = DisplayName(contact.Player);
			row.NameText.color = NormalColor;
			OWUIFactory.RefreshTextFont(row.NameText);

			row.StatusText.text = status;
			row.StatusText.color = color;
			OWUIFactory.RefreshTextFont(row.StatusText);

			var filled = Mathf.Clamp(Mathf.CeilToInt(Mathf.Clamp01(contact.Strength) * 4f), 0, 4);
			for (var b = 0; b < 4; b++)
			{
				row.SignalBars[b].color = b < filled
					? (contact.Active ? SosColor : OWUITheme.SignalCyan)
					: new Color(0.28f, 0.32f, 0.38f, 0.55f);
			}
		}

		card.ContactsRoot.gameObject.SetActive(Contacts.Count > 0);
		if (isOverlay && Contacts.Count == 0)
		{
			card.EmptyText.gameObject.SetActive(true);
			card.EmptyText.text = T("No contacts", "当前无可用队友");
			OWUIFactory.RefreshTextFont(card.EmptyText);
		}
		else
		{
			card.EmptyText.gameObject.SetActive(false);
		}

		UpdateCardFooter(card, local, now, ref anySos);

		var cardAccent = anySos ? SosColor : OWUITheme.PrimaryAmber;
		card.AccentBar.color = cardAccent;
		card.Border.color = new Color(cardAccent.r, cardAccent.g, cardAccent.b, 0.65f);
	}

	private static void UpdateCardFooter(BeaconCardUI card, PlayerInfo local, float now, ref bool anySos)
	{
		var known = TryGetBeaconState(CompanionSession.LocalId, now, out var active, out var activeRemaining, out var cooldownRemaining);
		var gKey = CompanionKeys.Get(Key.G);
		card.SosBadge.SetKey(gKey);

		if (known && active)
		{
			anySos = true;
			card.FooterRow.SetActive(true);
			card.SosBadge.Root.SetActive(true);
			card.ChargeBarRoot.SetActive(false);
			card.SosText.color = SosColor;
			card.SosText.text = T("SOS ACTIVE", "求救中") + "  " + Mathf.CeilToInt(activeRemaining) + "s · " + T("cancel", "取消");
			OWUIFactory.RefreshTextFont(card.SosText);
			return;
		}

		if (known && cooldownRemaining > 0f)
		{
			card.FooterRow.SetActive(true);
			card.SosBadge.Root.SetActive(false);
			card.ChargeBarRoot.SetActive(false);
			card.SosText.color = HintColor;
			card.SosText.text = T("SOS cooldown", "求救冷却") + "  " + Mathf.CeilToInt(cooldownRemaining) + "s";
			OWUIFactory.RefreshTextFont(card.SosText);
			return;
		}

		if (_holding)
		{
			var elapsed = Mathf.Clamp(now - _holdStart, 0f, HoldSeconds);
			card.FooterRow.SetActive(true);
			card.SosBadge.Root.SetActive(false);
			card.ChargeBarRoot.SetActive(true);
			card.ChargeFill.anchorMax = new Vector2(Mathf.Clamp01(elapsed / HoldSeconds), 1f);
			card.SosText.color = SpeakingColor;
			card.SosText.text = T("SOS charge", "求救蓄力") + "  " + elapsed.ToString("0.0") + "/2.0s";
			OWUIFactory.RefreshTextFont(card.SosText);
			return;
		}

		if (!CanUseDistressInput(local) || local.IsInvisible)
		{
			card.FooterRow.SetActive(false);
			return;
		}

		card.FooterRow.SetActive(true);
		card.SosBadge.Root.SetActive(true);
		card.ChargeBarRoot.SetActive(false);
		card.SosText.color = HintColor;
		card.SosText.text = T("hold 2s  SOS", "长按2秒 求救");
		OWUIFactory.RefreshTextFont(card.SosText);
	}
}
