using Mirror;
using QSB.Companion;
using QSB.Messaging;
using QSB.Player;
using QSB.Spectate;
using QSB.Utility;
using System.Collections.Generic;
using UnityEngine;

namespace QSB.HelmetRadio;

/// <summary>
/// The routing decision for one direction of a voice path. Allowed is the only
/// value the host may use to forward a private voice packet; Spatial means the
/// receiver should play it positionally at the sender's location.
/// </summary>
public struct RadioPath
{
	public bool Allowed;
	public bool Spatial;
	public bool Dream;
	public bool Dead;
	public float Gain;
	public float Interference;
}

/// <summary>
/// Local state sent by a client to the host. The sender's identity is always
/// taken from the connection, never from this message.
/// </summary>
internal struct RadioStateMessage : NetworkMessage
{
	public bool Helmet;
	public bool InShip;
	public bool Dream;
	public bool Dead;
	public bool Bramble;
	public bool GiantsDeep;
	public bool CutOff;
	public uint SpectateTarget;
	public byte DeathKind;
	public float BlackHoleStrength;
	public float ImpactStrength;
	public float NormalDeathStrength;
	public float BrambleStrength;
	public float QuantumWarpStrength;
	public float DreamStrength;
	public float SupernovaStrength;
	public float GiantsDeepStrength;
}

/// <summary>
/// Host-authored snapshot for one player. Every peer needs these values to run
/// the same Evaluate() as the host before playing a received stream.
/// </summary>
internal struct RadioSnapshotMessage : NetworkMessage
{
	public uint Player;
	public bool Helmet;
	public bool InShip;
	public bool Dream;
	public bool Dead;
	public bool Bramble;
	public bool GiantsDeep;
	public bool CutOff;
	public uint SpectateTarget;
	public byte DeathKind;
	public float BlackHoleStrength;
	public float ImpactStrength;
	public float NormalDeathStrength;
	public float BrambleStrength;
	public float QuantumWarpStrength;
	public float DreamStrength;
	public float SupernovaStrength;
	public float GiantsDeepStrength;
}

/// <summary>
/// All helmet-radio routing decisions, plus the synced helmet, spectator and
/// environment state those decisions depend on.
/// </summary>
public class RadioEnvironment : MonoBehaviour, IAddComponentOnStart
{
	private const float SupernovaInterferenceRange = 10000f;
	private const float MaxStaticVolume = 0.55f;
	private const float BlackHoleEffectSeconds = 6f;
	private const float QuantumWarpEffectSeconds = 4f;
	private const float DeathEffectSeconds = 3f;
	private const float StateHeartbeatSeconds = 2f;

	private struct RadioState
	{
		public bool Valid;
		public bool Helmet;
		public bool InShip;
		public bool Dream;
		public bool Dead;
		public bool Bramble;
		public bool GiantsDeep;
		public bool CutOff;
		public uint SpectateTarget;
		public byte DeathKind;
		public float BlackHoleStrength;
		public float ImpactStrength;
		public float NormalDeathStrength;
		public float BrambleStrength;
		public float QuantumWarpStrength;
		public float DreamStrength;
		public float SupernovaStrength;
		public float GiantsDeepStrength;
	}

	public static RadioEnvironment Instance { get; private set; }

	private static readonly Dictionary<uint, RadioState> States = new();
	private static readonly HashSet<uint> ServerKnown = new();
	private static readonly float[] EffectUntil = new float[RadioHabituation.EventCount];

	private static bool _registered;
	private static bool _active;
	private static bool _localCutOff;
	private static float _burstUntil;
	private static byte _lastDeathKind;
	private static int _lastLoop = int.MinValue;
	private static uint _lastLocalId;
	private static bool _hasSentState;
	private static float _lastStateSentTime;
	private static RadioState _lastSentState;

	private AudioSource _staticSource;
	private AudioClip _staticClip;
	private int _staticSceneRevision = int.MinValue;

	private void Awake()
	{
		Instance = this;
		ResetEffectTimers();
	}

	private void OnDestroy()
	{
		if (_registered)
		{
			Unsubscribe();
			_registered = false;
		}

		if (Instance == this)
		{
			Instance = null;
		}
	}

	/// <summary>
	/// Called by the session owner after QSBMessageManager.Init. Safe to call twice.
	/// </summary>
	public static void Register()
	{
		if (_registered)
		{
			RadioHabituation.Register();
			return;
		}

		_registered = true;
		_active = true;
		_lastLoop = int.MinValue;
		_lastDeathKind = 0;
		_localCutOff = false;
		_burstUntil = 0f;
		_hasSentState = false;
		_lastStateSentTime = float.NegativeInfinity;
		_lastLocalId = 0;
		ResetEffectTimers();
		RadioHabituation.Register();

		QSBPlayerManager.OnRemovePlayer += OnRemovePlayer;
		QSBSceneManager.OnPreSceneLoad += OnPreSceneLoad;

		GlobalMessenger.AddListener(OWEvents.PutOnHelmet, OnHelmetChanged);
		GlobalMessenger.AddListener(OWEvents.RemoveHelmet, OnHelmetChanged);
		GlobalMessenger.AddListener("PlayerEnterBlackHole", OnEnterBlackHole);
		GlobalMessenger.AddListener("PlayerEnterBrambleDimension", OnEnterBramble);
		GlobalMessenger.AddListener("PlayerEnterGiantsDeep", OnEnterGiantsDeep);
		GlobalMessenger.AddListener(OWEvents.EnterDreamWorld, OnEnterDreamWorld);
		GlobalMessenger<DeathType>.AddListener("PlayerDeath", OnLocalPlayerDeath);
		GlobalMessenger<OWRigidbody>.AddListener("QuantumMoonChangeState", OnQuantumMoonStateChanged);
		GlobalMessenger.AddListener("WarpPlayer", OnWarpPlayer);

		if (NetworkServer.active)
		{
			NetworkServer.RegisterHandler<RadioStateMessage>((conn, message) => OnServerState(conn, message));
		}

		NetworkClient.RegisterHandler<RadioSnapshotMessage>(message => OnClientSnapshot(message));
	}

	/// <summary>
	/// Called when the network session ends. Habituation counts stay on disk.
	/// </summary>
	public static void ResetSession()
	{
		if (_registered)
		{
			Unsubscribe();
			_registered = false;
		}

		_active = false;
		States.Clear();
		ServerKnown.Clear();
		_hasSentState = false;
		_lastStateSentTime = float.NegativeInfinity;
		_lastSentState = default;
		_lastLocalId = 0;
		_localCutOff = false;
		_burstUntil = 0f;
		_lastDeathKind = 0;
		_lastLoop = int.MinValue;
		ResetEffectTimers();
		RadioHabituation.ResetSession();

		if (Instance != null)
		{
			Instance.StopStatic();
		}
	}

	/// <summary>
	/// Returns whether this player has actually been swallowed by the supernova
	/// in the current loop. Latched even when the game delays the death event.
	/// </summary>
	public static bool IsCutOff(uint id)
	{
		if (id == 0)
		{
			return false;
		}

		if (id == CompanionSession.LocalId)
		{
			return _localCutOff;
		}

		return States.TryGetValue(id, out var state) && state.CutOff;
	}

	/// <summary>
	/// Evaluates a voice path. The host uses this before forwarding to a
	/// listener; the receiver uses it again before playing. Only synced state
	/// and the caller's identity are used, so both ends agree on Allowed.
	/// </summary>
	public static RadioPath Evaluate(uint sender, uint listener, bool privateChannel)
	{
		var blocked = new RadioPath();
		if (sender == 0 || listener == 0 || sender == listener)
		{
			return blocked;
		}

		if (!TryGetState(sender, out var senderState) || !TryGetState(listener, out var listenerState))
		{
			return blocked;
		}

		var effectiveListener = ResolveListenerState(listener, listenerState, out var listenerPositionId);
		if (!TryGetPosition(sender, out var senderPosition)
			|| !TryGetPosition(listenerPositionId, out var listenerPosition)) return blocked;

		var route = RadioRouting.Route(CompanionSession.CanContact(sender, listener),
			IsCutOff(sender) || IsCutOff(listener) || senderState.CutOff || effectiveListener.CutOff,
			privateChannel, privateChannel && CompanionSession.IsCompanion(sender) && CompanionSession.IsCompanion(listener),
			senderState.Helmet || senderState.InShip, effectiveListener.Helmet || effectiveListener.InShip,
			senderState.InShip && effectiveListener.InShip, senderState.Dream || effectiveListener.Dream,
			senderState.Dead || effectiveListener.Dead, Vector3.Distance(senderPosition, listenerPosition));
		if (route == RadioRoute.Blocked) return blocked;
		var spatial = route == RadioRoute.Nearby;

		var gain = 1f;
		var interference = 0f;
		var gainFloor = 0f;

		ApplyEffect(ref gain, ref interference, ref gainFloor,
			Mathf.Max(senderState.BlackHoleStrength, effectiveListener.BlackHoleStrength),
			RadioEvent.BlackHole, 0.75f, 0.35f);
		ApplyEffect(ref gain, ref interference, ref gainFloor,
			Mathf.Max(senderState.ImpactStrength, effectiveListener.ImpactStrength),
			RadioEvent.Impact, 0.70f, 0.35f);
		ApplyEffect(ref gain, ref interference, ref gainFloor,
			Mathf.Max(senderState.NormalDeathStrength, effectiveListener.NormalDeathStrength),
			RadioEvent.NormalDeath, 0.50f, 0.30f);
		ApplyEffect(ref gain, ref interference, ref gainFloor,
			Mathf.Max(senderState.BrambleStrength, effectiveListener.BrambleStrength),
			RadioEvent.Bramble, 0.65f, 0.30f);
		ApplyEffect(ref gain, ref interference, ref gainFloor,
			Mathf.Max(senderState.QuantumWarpStrength, effectiveListener.QuantumWarpStrength),
			RadioEvent.QuantumWarp, 0.60f, 0.30f);
		ApplyEffect(ref gain, ref interference, ref gainFloor,
			Mathf.Max(senderState.DreamStrength, effectiveListener.DreamStrength),
			RadioEvent.Dream, 0.12f, 0.25f);
		ApplyEffect(ref gain, ref interference, ref gainFloor,
			Mathf.Max(senderState.GiantsDeepStrength, effectiveListener.GiantsDeepStrength),
			RadioEvent.GiantsDeep, 0.55f, 0.25f);

		var supernovaStrength = Mathf.Max(senderState.SupernovaStrength, effectiveListener.SupernovaStrength);
		if (supernovaStrength > 0f)
		{
			var senderProximity = senderState.Dream ? 0f : SupernovaInterference(senderPosition);
			var listenerProximity = effectiveListener.Dream ? 0f : SupernovaInterference(listenerPosition);
			var proximity = Mathf.Max(senderProximity, listenerProximity);
			if (proximity > 0f)
			{
				interference = Mathf.Max(interference, proximity * supernovaStrength);
				gain *= 1f - 0.25f * proximity * supernovaStrength;
				gainFloor = Mathf.Max(gainFloor, RadioHabituation.Floor(RadioEvent.Supernova));
			}
		}

		return new RadioPath
		{
			Allowed = true,
			Spatial = spatial,
			Dream = senderState.Dream || effectiveListener.Dream,
			Dead = senderState.Dead || effectiveListener.Dead,
			Gain = Mathf.Clamp(gain, Mathf.Clamp01(gainFloor), 1f),
			Interference = Mathf.Clamp01(interference)
		};
	}

	private void Update()
	{
		if (!_active)
		{
			return;
		}

		if (!QSBSceneManager.IsInUniverse || CompanionSession.LocalId == 0)
		{
			StopStatic();
			return;
		}
		TickLoopAndCutOff();
		TickState();
		TickStatic();
	}

	private static void TickLoopAndCutOff()
	{
		var loop = TimeLoop.GetLoopCount();
		if (_lastLoop != int.MinValue && loop != _lastLoop)
		{
			_localCutOff = false;
			_burstUntil = 0f;
			_lastDeathKind = 0;
			ResetEffectTimers();
			RadioHabituation.OnSceneChanged();
			_hasSentState = false;
		}

		_lastLoop = loop;
		if (_localCutOff || CompanionSession.LocalId == 0)
		{
			return;
		}

		if (IsLocalInsideSupernova())
		{
			LatchCutOff();
		}
	}

	private static bool IsLocalInsideSupernova()
	{
		// The dream body is not in the solar system. The vanilla destruction
		// volume ignores dreamers too, so do not report an engulfment there.
		if (QSBSceneManager.CurrentScene != OWScene.SolarSystem || PlayerState.InDreamWorld())
		{
			return false;
		}

		var sun = Locator.GetSunController();
		if (sun == null || !sun.HasSupernovaStarted())
		{
			return false;
		}

		var body = Locator.GetPlayerBody();
		if (body == null)
		{
			return false;
		}

		var radius = sun.GetSupernovaRadius();
		if (radius <= 0f)
		{
			return false;
		}

		var delta = body.GetPosition() - sun.transform.position;
		return delta.sqrMagnitude <= radius * radius;
	}

	private static void LatchCutOff()
	{
		if (_localCutOff)
		{
			return;
		}

		// Latch from the actual supernova radius/position rather than
		// DeathType.Supernova: on the quantum moon the death event can be
		// delayed long after the radio should already be gone.
		_localCutOff = true;
		_burstUntil = Time.unscaledTime + 1.4f;
		RadioHabituation.Record(RadioEvent.Supernova);
	}

	private static void TickState()
	{
		var localId = CompanionSession.LocalId;
		if (localId == 0 || !NetworkClient.active)
		{
			return;
		}

		if (localId != _lastLocalId)
		{
			_lastLocalId = localId;
			_hasSentState = false;
		}

		var state = BuildLocalState();
		States[localId] = state;

		if (_hasSentState && SameState(state, _lastSentState)
			&& Time.unscaledTime - _lastStateSentTime < StateHeartbeatSeconds)
		{
			return;
		}

		_lastSentState = state;
		_hasSentState = true;
		_lastStateSentTime = Time.unscaledTime;

		if (NetworkServer.active)
		{
			ServerKnown.Add(localId);
			NetworkServer.SendToAll(ToSnapshot(localId, state));
		}
		else
		{
			NetworkClient.Send(ToStateMessage(state));
		}
	}

	private static RadioState BuildLocalState()
	{
		var state = new RadioState { Valid = true };
		var localId = CompanionSession.LocalId;
		PlayerInfo player = null;
		if (localId != 0 && QSBPlayerManager.PlayerExists(localId))
		{
			player = QSBPlayerManager.GetPlayer(localId);
		}

		var suit = Locator.GetPlayerSuit();
		state.Helmet = suit != null && suit.IsWearingHelmet();
		state.InShip = PlayerState.IsInsideShip() || (player != null && player.IsInShip);
		state.Dream = PlayerState.InDreamWorld() || (player != null && player.InDreamWorld);
		state.Dead = PlayerState.IsDead() || (player != null && player.IsDead);
		state.Bramble = PlayerState.InBrambleDimension() || (player != null && player.IsInBramble);
		state.GiantsDeep = PlayerState.InGiantsDeep();
		state.CutOff = _localCutOff;

		var spectate = SpectateManager.Instance;
		state.SpectateTarget = spectate != null && spectate.IsSpectating && spectate.SpectateTarget != null
			? spectate.SpectateTarget.PlayerId
			: 0u;

		var now = Time.unscaledTime;
		var sun = Locator.GetSunController();
		var sunStarted = sun != null && sun.HasSupernovaStarted();
		state.SupernovaStrength = sunStarted || _localCutOff
			? RadioHabituation.Strength(RadioEvent.Supernova)
			: 0f;

		var deathKind = state.Dead ? _lastDeathKind : (byte)0;
		state.DeathKind = deathKind;

		var normalDeath = deathKind == 1 ? RadioHabituation.Strength(RadioEvent.NormalDeath) : 0f;
		var impact = deathKind == 2 ? RadioHabituation.Strength(RadioEvent.Impact) : 0f;
		state.NormalDeathStrength = Mathf.Clamp01(Mathf.Max(normalDeath, ActiveEffectStrength(RadioEvent.NormalDeath, now)));
		state.ImpactStrength = Mathf.Clamp01(Mathf.Max(impact, ActiveEffectStrength(RadioEvent.Impact, now)));
		state.BlackHoleStrength = Mathf.Clamp01(ActiveEffectStrength(RadioEvent.BlackHole, now));
		state.QuantumWarpStrength = Mathf.Clamp01(ActiveEffectStrength(RadioEvent.QuantumWarp, now));
		state.BrambleStrength = state.Bramble ? RadioHabituation.Strength(RadioEvent.Bramble) : 0f;
		state.DreamStrength = state.Dream ? RadioHabituation.Strength(RadioEvent.Dream) : 0f;
		state.GiantsDeepStrength = state.GiantsDeep ? RadioHabituation.Strength(RadioEvent.GiantsDeep) : 0f;
		return state;
	}

	private static float ActiveEffectStrength(RadioEvent radioEvent, float now)
	{
		var index = (int)radioEvent;
		return index >= 0 && index < EffectUntil.Length && now < EffectUntil[index]
			? RadioHabituation.Strength(radioEvent)
			: 0f;
	}

	private static void ApplyEffect(ref float gain, ref float interference, ref float gainFloor,
		float strength, RadioEvent radioEvent, float interferenceAtFull, float gainDuckAtFull)
	{
		strength = Mathf.Clamp01(strength);
		if (strength <= 0f)
		{
			return;
		}

		interference = Mathf.Max(interference, interferenceAtFull * strength);
		gain *= 1f - gainDuckAtFull * strength;
		gainFloor = Mathf.Max(gainFloor, RadioHabituation.Floor(radioEvent));
	}

	private static RadioState ResolveListenerState(uint listener, RadioState state, out uint positionId)
	{
		positionId = listener;
		var target = state.SpectateTarget;
		if (target == 0 || target == listener || !CompanionSession.IsCompanion(listener))
		{
			return state;
		}

		if (TryGetState(target, out var targetState))
		{
			positionId = target;
			return targetState;
		}

		return state;
	}

	private static bool TryGetState(uint id, out RadioState state)
	{
		state = default;
		if (id == 0)
		{
			return false;
		}

		if (id == CompanionSession.LocalId)
		{
			state = BuildLocalState();
			return true;
		}

		if (States.TryGetValue(id, out state))
		{
			state.Valid = true;
			return true;
		}

		if (!QSBPlayerManager.PlayerExists(id))
		{
			return false;
		}

		// Until a peer's first snapshot arrives, fall back to the state QSB
		// already syncs so a joining player is not silently muted forever.
		var player = QSBPlayerManager.GetPlayer(id);
		var helmet = player.HelmetAnimator != null
			&& player.HelmetAnimator.FakeHelmet != null
			&& player.HelmetAnimator.FakeHelmet.gameObject.activeSelf;
		var sun = Locator.GetSunController();
		var sunStarted = sun != null && sun.HasSupernovaStarted();
		state = new RadioState
		{
			Valid = true,
			Helmet = helmet,
			InShip = player.IsInShip,
			Dream = player.InDreamWorld,
			Dead = player.IsDead,
			Bramble = player.IsInBramble,
			DeathKind = player.IsDead ? (byte)1 : (byte)0,
			NormalDeathStrength = player.IsDead ? RadioHabituation.Strength(RadioEvent.NormalDeath) : 0f,
			BrambleStrength = player.IsInBramble ? RadioHabituation.Strength(RadioEvent.Bramble) : 0f,
			DreamStrength = player.InDreamWorld ? RadioHabituation.Strength(RadioEvent.Dream) : 0f,
			SupernovaStrength = sunStarted ? RadioHabituation.Strength(RadioEvent.Supernova) : 0f
		};
		return true;
	}

	private static bool TryGetPosition(uint id, out Vector3 position)
	{
		position = default;
		if (id == 0)
		{
			return false;
		}

		if (id == CompanionSession.LocalId)
		{
			var camera = Locator.GetPlayerCamera();
			if (camera != null)
			{
				position = camera.transform.position;
				return true;
			}

			var body = Locator.GetPlayerBody();
			if (body != null)
			{
				position = body.GetPosition();
				return true;
			}

			return false;
		}

		if (!QSBPlayerManager.PlayerExists(id))
		{
			return false;
		}

		var player = QSBPlayerManager.GetPlayer(id);
		if (player.Camera != null)
		{
			position = player.Camera.transform.position;
			return true;
		}

		if (player.CameraBody != null)
		{
			position = player.CameraBody.transform.position;
			return true;
		}

		if (player.Body != null)
		{
			position = player.Body.transform.position;
			return true;
		}

		if (player.TransformSync != null)
		{
			position = player.TransformSync.transform.position;
			return true;
		}

		return false;
	}

	/// <summary>
	/// Vanilla-style gradual interference around the expanding supernova radius.
	/// Returns 0 outside its 10 km influence and 1 at or inside the radius.
	/// </summary>
	public static float SupernovaInterference(Vector3 position)
	{
		var sun = Locator.GetSunController();
		if (sun == null || !sun.HasSupernovaStarted())
		{
			return 0f;
		}

		var radius = sun.GetSupernovaRadius();
		if (radius <= 0f)
		{
			return 0f;
		}

		var distance = Vector3.Distance(position, sun.transform.position) - radius;
		var t = Mathf.InverseLerp(SupernovaInterferenceRange, 0f, distance);
		return Mathf.Clamp01(t * t);
	}

	private static void OnServerState(NetworkConnectionToClient conn, RadioStateMessage message)
	{
		if (!_active || conn == null || conn.identity == null)
		{
			return;
		}

		var id = conn.identity.netId;
		if (id == 0)
		{
			return;
		}

		var state = Sanitize(FromMessage(message), id);
		RecordLoss(id, state);
		States[id] = state;
		var snapshot = ToSnapshot(id, state);

		if (ServerKnown.Add(id))
		{
			// A late joiner needs everyone else's state before it can Evaluate.
			foreach (var pair in States)
			{
				conn.Send(ToSnapshot(pair.Key, pair.Value));
			}
		}

		NetworkServer.SendToAll(snapshot);
	}

	private static void OnClientSnapshot(RadioSnapshotMessage message)
	{
		if (!_active || message.Player == 0 || NetworkServer.active)
		{
			return;
		}

		// The local client is the source of truth for its own state; the host
		// snapshot might be one reliable-message round trip behind it.
		if (message.Player == CompanionSession.LocalId)
		{
			return;
		}

		var state = FromSnapshot(message);
		RecordLoss(message.Player, state);
		States[message.Player] = state;
	}

	private static void RecordLoss(uint id, RadioState state)
	{
		if (state.CutOff && States.TryGetValue(id, out var old) && !old.CutOff && !old.Dream
			&& !PlayerState.InDreamWorld()
			&& (!HelmetRadioManager.PrivateChannel || CompanionSession.IsCompanion(id))
			&& Evaluate(id, CompanionSession.LocalId, false).Allowed)
		{
			RadioHabituation.Record(RadioEvent.Supernova);
			_burstUntil = Time.unscaledTime + 1.4f;
		}
	}

	private static void OnRemovePlayer(PlayerInfo player)
	{
		if (player == null)
		{
			return;
		}

		States.Remove(player.PlayerId);
		ServerKnown.Remove(player.PlayerId);
		if (player.PlayerId == _lastLocalId)
		{
			_hasSentState = false;
		}
	}

	private static void OnPreSceneLoad(OWScene originalScene, OWScene loadScene)
	{
		// A loop reload is the end of the supernova cutoff. Snapshots are rebuilt
		// from every peer's fresh local state in the new scene.
		States.Clear();
		ServerKnown.Clear();
		_localCutOff = false;
		_burstUntil = 0f;
		_lastDeathKind = 0;
		_hasSentState = false;
		_lastStateSentTime = float.NegativeInfinity;
		ResetEffectTimers();
		RadioHabituation.OnSceneChanged();
	}

	private static void OnHelmetChanged()
	{
		_hasSentState = false;
	}

	private static void OnEnterBlackHole()
	{
		RadioHabituation.Record(RadioEvent.BlackHole);
		SetEffectUntil(RadioEvent.BlackHole, BlackHoleEffectSeconds);
	}

	private static void OnEnterBramble()
	{
		RadioHabituation.Record(RadioEvent.Bramble);
	}

	private static void OnEnterGiantsDeep()
	{
		RadioHabituation.Record(RadioEvent.GiantsDeep);
	}

	private static void OnEnterDreamWorld()
	{
		RadioHabituation.Record(RadioEvent.Dream);
	}

	private static void OnLocalPlayerDeath(DeathType deathType)
	{
		switch (deathType)
		{
			case DeathType.Impact:
				_lastDeathKind = 2;
				RadioHabituation.Record(RadioEvent.Impact);
				SetEffectUntil(RadioEvent.Impact, DeathEffectSeconds);
				break;
			case DeathType.Supernova:
				_lastDeathKind = 0;
				LatchCutOff();
				break;
			case DeathType.TimeLoop:
			case DeathType.Meditation:
			case DeathType.BigBang:
				_lastDeathKind = 0;
				break;
			case DeathType.Dream:
			case DeathType.DreamExplosion:
				_lastDeathKind = 1;
				RadioHabituation.Record(RadioEvent.Dream);
				break;
			default:
				_lastDeathKind = 1;
				RadioHabituation.Record(RadioEvent.NormalDeath);
				SetEffectUntil(RadioEvent.NormalDeath, DeathEffectSeconds);
				break;
		}
	}

	private static void OnQuantumMoonStateChanged(OWRigidbody moonBody)
	{
		if (IsLocalOnQuantumMoon())
		{
			OnLocalQuantumWarp();
		}
	}

	private static void OnWarpPlayer()
	{
		if (IsLocalOnQuantumMoon())
		{
			OnLocalQuantumWarp();
		}
	}

	private static bool IsLocalOnQuantumMoon()
	{
		if (PlayerState.OnQuantumMoon())
		{
			return true;
		}

		var id = CompanionSession.LocalId;
		return id != 0 && QSBPlayerManager.PlayerExists(id) && QSBPlayerManager.GetPlayer(id).IsInMoon;
	}

	private static void OnLocalQuantumWarp()
	{
		RadioHabituation.Record(RadioEvent.QuantumWarp);
		SetEffectUntil(RadioEvent.QuantumWarp, QuantumWarpEffectSeconds);
	}

	private static void SetEffectUntil(RadioEvent radioEvent, float seconds)
	{
		var index = (int)radioEvent;
		if (index >= 0 && index < EffectUntil.Length)
		{
			EffectUntil[index] = Time.unscaledTime + seconds;
		}
	}

	private static void ResetEffectTimers()
	{
		for (var i = 0; i < EffectUntil.Length; i++)
		{
			EffectUntil[i] = float.NegativeInfinity;
		}
	}

	private static RadioState Sanitize(RadioState state, uint id)
	{
		state.Valid = true;
		state.BlackHoleStrength = Clamp01(state.BlackHoleStrength);
		state.ImpactStrength = Clamp01(state.ImpactStrength);
		state.NormalDeathStrength = Clamp01(state.NormalDeathStrength);
		state.BrambleStrength = Clamp01(state.BrambleStrength);
		state.QuantumWarpStrength = Clamp01(state.QuantumWarpStrength);
		state.DreamStrength = Clamp01(state.DreamStrength);
		state.SupernovaStrength = Clamp01(state.SupernovaStrength);
		state.GiantsDeepStrength = Clamp01(state.GiantsDeepStrength);
		if (state.SpectateTarget == id)
		{
			state.SpectateTarget = 0;
		}

		if (state.DeathKind > 2)
		{
			state.DeathKind = 0;
		}

		return state;
	}

	private static float Clamp01(float value)
	{
		return float.IsNaN(value) ? 0f : Mathf.Clamp01(value);
	}

	private static RadioState FromMessage(RadioStateMessage message)
	{
		return new RadioState
		{
			Valid = true,
			Helmet = message.Helmet,
			InShip = message.InShip,
			Dream = message.Dream,
			Dead = message.Dead,
			Bramble = message.Bramble,
			GiantsDeep = message.GiantsDeep,
			CutOff = message.CutOff,
			SpectateTarget = message.SpectateTarget,
			DeathKind = message.DeathKind,
			BlackHoleStrength = message.BlackHoleStrength,
			ImpactStrength = message.ImpactStrength,
			NormalDeathStrength = message.NormalDeathStrength,
			BrambleStrength = message.BrambleStrength,
			QuantumWarpStrength = message.QuantumWarpStrength,
			DreamStrength = message.DreamStrength,
			SupernovaStrength = message.SupernovaStrength,
			GiantsDeepStrength = message.GiantsDeepStrength
		};
	}

	private static RadioStateMessage ToStateMessage(RadioState state)
	{
		return new RadioStateMessage
		{
			Helmet = state.Helmet,
			InShip = state.InShip,
			Dream = state.Dream,
			Dead = state.Dead,
			Bramble = state.Bramble,
			GiantsDeep = state.GiantsDeep,
			CutOff = state.CutOff,
			SpectateTarget = state.SpectateTarget,
			DeathKind = state.DeathKind,
			BlackHoleStrength = state.BlackHoleStrength,
			ImpactStrength = state.ImpactStrength,
			NormalDeathStrength = state.NormalDeathStrength,
			BrambleStrength = state.BrambleStrength,
			QuantumWarpStrength = state.QuantumWarpStrength,
			DreamStrength = state.DreamStrength,
			SupernovaStrength = state.SupernovaStrength,
			GiantsDeepStrength = state.GiantsDeepStrength
		};
	}

	private static RadioSnapshotMessage ToSnapshot(uint id, RadioState state)
	{
		return new RadioSnapshotMessage
		{
			Player = id,
			Helmet = state.Helmet,
			InShip = state.InShip,
			Dream = state.Dream,
			Dead = state.Dead,
			Bramble = state.Bramble,
			GiantsDeep = state.GiantsDeep,
			CutOff = state.CutOff,
			SpectateTarget = state.SpectateTarget,
			DeathKind = state.DeathKind,
			BlackHoleStrength = state.BlackHoleStrength,
			ImpactStrength = state.ImpactStrength,
			NormalDeathStrength = state.NormalDeathStrength,
			BrambleStrength = state.BrambleStrength,
			QuantumWarpStrength = state.QuantumWarpStrength,
			DreamStrength = state.DreamStrength,
			SupernovaStrength = state.SupernovaStrength,
			GiantsDeepStrength = state.GiantsDeepStrength
		};
	}

	private static RadioState FromSnapshot(RadioSnapshotMessage message)
	{
		return new RadioState
		{
			Valid = true,
			Helmet = message.Helmet,
			InShip = message.InShip,
			Dream = message.Dream,
			Dead = message.Dead,
			Bramble = message.Bramble,
			GiantsDeep = message.GiantsDeep,
			CutOff = message.CutOff,
			SpectateTarget = message.SpectateTarget,
			DeathKind = message.DeathKind,
			BlackHoleStrength = message.BlackHoleStrength,
			ImpactStrength = message.ImpactStrength,
			NormalDeathStrength = message.NormalDeathStrength,
			BrambleStrength = message.BrambleStrength,
			QuantumWarpStrength = message.QuantumWarpStrength,
			DreamStrength = message.DreamStrength,
			SupernovaStrength = message.SupernovaStrength,
			GiantsDeepStrength = message.GiantsDeepStrength
		};
	}

	private static bool SameState(RadioState a, RadioState b)
	{
		return a.Helmet == b.Helmet
			&& a.InShip == b.InShip
			&& a.Dream == b.Dream
			&& a.Dead == b.Dead
			&& a.Bramble == b.Bramble
			&& a.GiantsDeep == b.GiantsDeep
			&& a.CutOff == b.CutOff
			&& a.SpectateTarget == b.SpectateTarget
			&& a.DeathKind == b.DeathKind
			&& a.BlackHoleStrength.Equals(b.BlackHoleStrength)
			&& a.ImpactStrength.Equals(b.ImpactStrength)
			&& a.NormalDeathStrength.Equals(b.NormalDeathStrength)
			&& a.BrambleStrength.Equals(b.BrambleStrength)
			&& a.QuantumWarpStrength.Equals(b.QuantumWarpStrength)
			&& a.DreamStrength.Equals(b.DreamStrength)
			&& a.SupernovaStrength.Equals(b.SupernovaStrength)
			&& a.GiantsDeepStrength.Equals(b.GiantsDeepStrength);
	}

	private static void Unsubscribe()
	{
		QSBPlayerManager.OnRemovePlayer -= OnRemovePlayer;
		QSBSceneManager.OnPreSceneLoad -= OnPreSceneLoad;
		GlobalMessenger.RemoveListener(OWEvents.PutOnHelmet, OnHelmetChanged);
		GlobalMessenger.RemoveListener(OWEvents.RemoveHelmet, OnHelmetChanged);
		GlobalMessenger.RemoveListener("PlayerEnterBlackHole", OnEnterBlackHole);
		GlobalMessenger.RemoveListener("PlayerEnterBrambleDimension", OnEnterBramble);
		GlobalMessenger.RemoveListener("PlayerEnterGiantsDeep", OnEnterGiantsDeep);
		GlobalMessenger.RemoveListener(OWEvents.EnterDreamWorld, OnEnterDreamWorld);
		GlobalMessenger<DeathType>.RemoveListener("PlayerDeath", OnLocalPlayerDeath);
		GlobalMessenger<OWRigidbody>.RemoveListener("QuantumMoonChangeState", OnQuantumMoonStateChanged);
		GlobalMessenger.RemoveListener("WarpPlayer", OnWarpPlayer);
	}

	/// <summary>
	/// The swallowed-radio static is driven locally and does not depend on
	/// anybody talking. It only plays existing game audio clips.
	/// </summary>
	private void TickStatic()
	{
		if (!_active)
		{
			StopStatic();
			return;
		}

		EnsureStaticSource();
		var target = ComputeLocalStaticVolume() * RadioSettings.Volume;
		if (target > 0.001f)
		{
			if (_staticClip == null || _staticSceneRevision != QSBSceneManager.SceneRevision)
			{
				_staticClip = null;
				var manager = Locator.GetAudioManager();
				if (manager != null)
				{
					_staticClip = manager.GetSingleAudioClip(AudioType.ToolScopeStatic);
				}

				_staticSceneRevision = QSBSceneManager.SceneRevision;
			}

			if (_staticClip != null && _staticSource != null)
			{
				if (_staticSource.clip != _staticClip)
				{
					_staticSource.clip = _staticClip;
				}

				if (!_staticSource.isPlaying)
				{
					_staticSource.Play();
				}
			}
		}

		if (_staticSource == null)
		{
			return;
		}

		var delta = Mathf.Max(Time.unscaledDeltaTime, Time.deltaTime);
		_staticSource.volume = Mathf.MoveTowards(_staticSource.volume, Mathf.Clamp(target, 0f, MaxStaticVolume), delta * 1.5f);
		if (target <= 0f && _staticSource.volume <= 0.001f && _staticSource.isPlaying)
		{
			_staticSource.Stop();
		}
	}

	private static float ComputeLocalStaticVolume()
	{
		// The dream body is not in the solar system: no supernova static at all.
		if (PlayerState.InDreamWorld())
		{
			return 0f;
		}
		var supernovaStrength = RadioHabituation.Strength(RadioEvent.Supernova);
		var localId = CompanionSession.LocalId;
		if (IsCutOff(localId) || Time.unscaledTime < _burstUntil)
		{
			return 0.62f * supernovaStrength * Mathf.Clamp01((_burstUntil - Time.unscaledTime) * 2f);
		}

		var volume = 0f;
		if (TryGetPosition(localId, out var position))
		{
			var proximity = SupernovaInterference(position);
			if (proximity > 0f)
			{
				volume = Mathf.Max(volume, proximity * supernovaStrength * 0.5f);
			}
		}

		var state = BuildLocalState();
		volume = Mathf.Max(volume, state.BlackHoleStrength * 0.4f);
		volume = Mathf.Max(volume, state.QuantumWarpStrength * 0.35f);
		volume = Mathf.Max(volume, state.BrambleStrength * 0.35f);
		volume = Mathf.Max(volume, state.GiantsDeepStrength * 0.3f);
		volume = Mathf.Max(volume, state.ImpactStrength * 0.35f);
		volume = Mathf.Max(volume, state.NormalDeathStrength * 0.25f);
		return Mathf.Clamp01(volume);
	}

	private void EnsureStaticSource()
	{
		if (_staticSource != null)
		{
			return;
		}

		var go = new GameObject("QSB_RadioStatic");
		go.transform.SetParent(transform, false);
		_staticSource = go.AddComponent<AudioSource>();
		_staticSource.playOnAwake = false;
		_staticSource.loop = true;
		_staticSource.spatialBlend = 0f;
		_staticSource.volume = 0f;
		_staticSource.dopplerLevel = 0f;
	}

	private void StopStatic()
	{
		if (_staticSource != null)
		{
			_staticSource.volume = 0f;
			if (_staticSource.isPlaying)
			{
				_staticSource.Stop();
			}
		}
	}
}
