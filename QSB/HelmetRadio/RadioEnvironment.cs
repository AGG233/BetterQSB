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
	public byte Mic;
	public bool CutOff;
	public bool Credits;
	public bool Underwater;
	public bool SupernovaGhost;
	public uint SpectateTarget;
	public byte DeathKind;
	public float BlackHoleStrength;
	public float WhiteHoleStrength;
	public float SunStrength;
	public float ImpactStrength;
	public float NormalDeathStrength;
	public float BrambleStrength;
	public float QuantumWarpStrength;
	public float DreamStrength;
	public float SupernovaStrength;
	public float GiantsDeepStrength;
	public float GiantsDeepStormStrength;
	public float MemoryRewindStrength;
	public float MemoryRewindProgress;
	public float DeathBurstStrength;
	public float SupernovaGhostGain;
	public float WakeUpRecovery;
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
	public byte Mic;
	public bool CutOff;
	public bool Credits;
	public bool Underwater;
	public bool SupernovaGhost;
	public uint SpectateTarget;
	public byte DeathKind;
	public float BlackHoleStrength;
	public float WhiteHoleStrength;
	public float SunStrength;
	public float ImpactStrength;
	public float NormalDeathStrength;
	public float BrambleStrength;
	public float QuantumWarpStrength;
	public float DreamStrength;
	public float SupernovaStrength;
	public float GiantsDeepStrength;
	public float GiantsDeepStormStrength;
	public float MemoryRewindStrength;
	public float MemoryRewindProgress;
	public float DeathBurstStrength;
	public float SupernovaGhostGain;
	public float WakeUpRecovery;
}

/// <summary>
/// All helmet-radio routing decisions, plus synced helmet, spectator, celestial-body
/// proximity, death/time-loop flashback, and end-credits state.
/// </summary>
public class RadioEnvironment : MonoBehaviour, IAddComponentOnStart
{
	private const float SupernovaInterferenceRange = 10000f;
	private const float MaxStaticVolume = 0.48f;
	private const float BlackHoleTransitSeconds = 4.5f;
	private const float QuantumWarpEffectSeconds = 3.2f;
	private const float DeathBurstSeconds = 1.6f;
	private const float SupernovaBurstSeconds = 1.5f;
	private const float StateHeartbeatSeconds = 1.0f;
	private const float ContinuousSyncInterval = 0.12f;

	// Celestial body proximity ranges (in Outer Wilds meters).
	private const float BlackHoleOuterRange = 270f;
	private const float BlackHoleInnerRange = 42f;
	private const float AtpBlackHoleOuterRange = 42f;
	private const float AtpBlackHoleInnerRange = 6f;
	private const float WhiteHoleOuterRange = 310f;
	private const float WhiteHoleInnerRange = 55f;
	private const float SunCoronaOuterAltitude = 1000f;
	private const float SunCoronaInnerAltitude = 55f;
	private const float GiantsDeepAtmoRadius = 920f;
	private const float GiantsDeepOceanRadius = 500f;
	private const float GiantsDeepCoreOuter = 185f;
	private const float GiantsDeepCoreInner = 75f;
	private const float TornadoInfluenceRange = 120f;

	private struct RadioState
	{
		public bool Valid;
		public bool Helmet;
		public bool InShip;
		public bool Dream;
		public bool Dead;
		public bool Bramble;
		public bool GiantsDeep;
		public byte Mic;
		public bool CutOff;
		public bool Credits;
		public bool Underwater;
		public bool SupernovaGhost;
		public uint SpectateTarget;
		public byte DeathKind;
		public float BlackHoleStrength;
		public float WhiteHoleStrength;
		public float SunStrength;
		public float ImpactStrength;
		public float NormalDeathStrength;
		public float BrambleStrength;
		public float QuantumWarpStrength;
		public float DreamStrength;
		public float SupernovaStrength;
		public float GiantsDeepStrength;
		public float GiantsDeepStormStrength;
		public float MemoryRewindStrength;
		public float MemoryRewindProgress;
		public float DeathBurstStrength;
		public float SupernovaGhostGain;
		public float WakeUpRecovery;
	}

	public static RadioEnvironment Instance { get; private set; }

	private static readonly Dictionary<uint, RadioState> States = new();
	private static readonly HashSet<uint> ServerKnown = new();
	private static readonly float[] EffectUntil = new float[RadioHabituation.EventCount];

	private static bool _registered;
	private static bool _active;
	private static bool _localSupernovaSwallowed;
	private static bool _previousLoopSupernova;
	private static float _supernovaBurstUntil;
	private static float _deathBurstUntil;
	private static float _wakeUpStart;
	private static float _wakeUpEnd;
	private static bool _flashbackActive;
	private static float _flashbackStartTime;
	private static float _flashbackExpectedDuration = 10f;
	private static bool _memoryUplinkActive;
	private static float _memoryUplinkStartTime;
	private static byte _lastDeathKind;
	private static int _lastLoop = int.MinValue;
	private static uint _lastLocalId;
	private static bool _hasSentState;
	private static float _lastStateSentTime;
	private static RadioState _lastSentState;

	// Cached scene geometry references (refreshed once per post-load revision).
	private static int _postLoadRevision;
	private static bool _sceneLoading;
	private static int _cachedSceneRev = int.MinValue;
	private static Transform _cachedBlackHole;
	private static Transform _cachedWhiteHole;
	private static Transform _cachedGiantsDeep;
	private static TimeLoopBlackHoleVolume _cachedAtpBlackHole;
	private static TornadoController[] _cachedTornadoes;
	private static bool _wasNearBlackHole;

	private AudioSource _staticSource;
	private AudioClip _staticClip;
	private int _staticSceneRevision = int.MinValue;

	public static bool IsCreditsScene(OWScene scene) =>
		scene is OWScene.Credits_Fast or OWScene.Credits_Final or OWScene.PostCreditsScene;

	public static bool IsVoiceScene(OWScene scene) =>
		scene.IsUniverseScene() || IsCreditsScene(scene);

	public static bool LocalInFlashback => _flashbackActive || _memoryUplinkActive;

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
		_localSupernovaSwallowed = false;
		_previousLoopSupernova = false;
		_supernovaBurstUntil = 0f;
		_deathBurstUntil = 0f;
		_wakeUpStart = 0f;
		_wakeUpEnd = 0f;
		_flashbackActive = false;
		_memoryUplinkActive = false;
		_hasSentState = false;
		_lastStateSentTime = float.NegativeInfinity;
		_lastLocalId = 0;
		_cachedSceneRev = int.MinValue;
		_sceneLoading = false;
		_wasNearBlackHole = false;
		ResetEffectTimers();
		RadioHabituation.Register();

		QSBPlayerManager.OnRemovePlayer += OnRemovePlayer;
		QSBSceneManager.OnPreSceneLoad += OnPreSceneLoad;
		QSBSceneManager.OnPostSceneLoad += OnPostSceneLoad;

		GlobalMessenger.AddListener(OWEvents.PutOnHelmet, OnHelmetChanged);
		GlobalMessenger.AddListener(OWEvents.RemoveHelmet, OnHelmetChanged);
		GlobalMessenger.AddListener("PlayerEnterBlackHole", OnEnterBlackHole);
		GlobalMessenger.AddListener("PlayerEnterBrambleDimension", OnEnterBramble);
		GlobalMessenger.AddListener("PlayerEnterGiantsDeep", OnEnterGiantsDeep);
		GlobalMessenger.AddListener(OWEvents.EnterDreamWorld, OnEnterDreamWorld);
		GlobalMessenger<DeathType>.AddListener("PlayerDeath", OnLocalPlayerDeath);
		GlobalMessenger<OWRigidbody>.AddListener("QuantumMoonChangeState", OnQuantumMoonStateChanged);
		GlobalMessenger.AddListener("WarpPlayer", OnWarpPlayer);
		GlobalMessenger.AddListener("TriggerFlashback", OnFlashbackStarted);
		GlobalMessenger.AddListener("FlashbackStart", OnFlashbackStarted);
		GlobalMessenger.AddListener("TriggerMemoryUplink", OnMemoryUplinkStarted);
		GlobalMessenger.AddListener("MemoryUplinkComplete", OnMemoryUplinkComplete);
		GlobalMessenger<int>.AddListener("StartOfTimeLoop", OnStartOfTimeLoop);

		if (NetworkServer.active)
		{
			NetworkServer.RegisterHandler<RadioStateMessage>((conn, message) => OnServerState(conn, message));
		}

		NetworkClient.RegisterHandler<RadioSnapshotMessage>(message => OnClientSnapshot(message));
	}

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
		_localSupernovaSwallowed = false;
		_previousLoopSupernova = false;
		_supernovaBurstUntil = 0f;
		_deathBurstUntil = 0f;
		_wakeUpStart = 0f;
		_wakeUpEnd = 0f;
		_flashbackActive = false;
		_memoryUplinkActive = false;
		_lastDeathKind = 0;
		_lastLoop = int.MinValue;
		_cachedSceneRev = int.MinValue;
		_wasNearBlackHole = false;
		ClearSceneCache();
		ResetEffectTimers();
		RadioHabituation.ResetSession();

		if (Instance != null)
		{
			Instance.StopStatic();
		}
	}

	internal static byte Microphone(uint id) => States.TryGetValue(id, out var state) ? state.Mic : (byte)0;

	public static bool IsCutOff(uint id) => !IsCreditsScene(QSBSceneManager.CurrentScene)
		&& States.TryGetValue(id, out var state) && state.CutOff && !state.Credits;

	internal static bool Interference(uint id) => States.TryGetValue(id, out var state)
		&& !state.Credits && (state.SupernovaGhost ? state.DeathBurstStrength > 0f
			: state.SupernovaStrength > .4f || state.BlackHoleStrength > .5f || state.WhiteHoleStrength > .5f);

	/// <summary>
	/// Evaluates a voice path. Both host and receiver execute the same logic on synced state.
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

		// End credits & post-credits: clear, distortion-free 2D voice for everyone.
		if (senderState.Credits || effectiveListener.Credits)
		{
			if (!CompanionSession.CanContact(sender, listener))
			{
				return blocked;
			}
			if (privateChannel && !(CompanionSession.IsCompanion(sender) && CompanionSession.IsCompanion(listener)))
			{
				return blocked;
			}

			return new RadioPath
			{
				Allowed = true,
				Spatial = false,
				HelmetComms = false,
				Credits = true,
				Gain = 1f
			};
		}

		if (QSBSceneManager.CurrentScene == OWScene.EyeOfTheUniverse)
		{
			if (privateChannel && !(CompanionSession.IsCompanion(sender) && CompanionSession.IsCompanion(listener))) return blocked;
			var finale = TriggerSync.WorldObjects.QSBInflationTrigger.Current;
			return new RadioPath
			{
				Allowed = true,
				Dream = finale?.Cinematic == true,
				Gain = finale?.VoiceGain ?? 1f
			};
		}

		var inRewind = senderState.MemoryRewindStrength > 0.01f || effectiveListener.MemoryRewindStrength > 0.01f;
		var isDead = senderState.Dead || effectiveListener.Dead || senderState.SupernovaGhost || effectiveListener.SupernovaGhost;

		float distance;
		if (TryGetPosition(sender, out var senderPosition)
			&& TryGetPosition(listenerPositionId, out var listenerPosition))
		{
			distance = Vector3.Distance(senderPosition, listenerPosition);
		}
		else if (isDead || inRewind || privateChannel || senderState.Dream || effectiveListener.Dream)
		{
			// During Flashback/death camera teardown or dream transitions, bodies may not exist.
			senderPosition = Vector3.zero;
			listenerPosition = Vector3.zero;
			distance = 0f;
		}
		else
		{
			return blocked;
		}

		var route = RadioRouting.Route(
			CompanionSession.CanContact(sender, listener),
			senderState.CutOff || listenerState.CutOff || effectiveListener.CutOff,
			privateChannel,
			privateChannel && CompanionSession.IsCompanion(sender) && CompanionSession.IsCompanion(listener),
			senderState.Helmet || senderState.InShip || inRewind,
			effectiveListener.Helmet || effectiveListener.InShip || inRewind,
			senderState.InShip && effectiveListener.InShip,
			senderState.Dream || effectiveListener.Dream,
			isDead || inRewind,
			distance);
		if (route == RadioRoute.Blocked) return blocked;
		var spatial = route == RadioRoute.Nearby;

		var gain = 1f;
		var interference = 0f;

		// Distinct continuous physical/celestial acoustic dimensions.
		var blackHole = Mathf.Max(senderState.BlackHoleStrength, effectiveListener.BlackHoleStrength);
		var whiteHole = Mathf.Max(senderState.WhiteHoleStrength, effectiveListener.WhiteHoleStrength);
		var sunCorona = Mathf.Max(senderState.SunStrength, effectiveListener.SunStrength);
		var gdAtmo = Mathf.Max(senderState.GiantsDeepStrength, effectiveListener.GiantsDeepStrength);
		var gdWater = (senderState.Underwater || effectiveListener.Underwater) ? 1f : 0f;
		var gdStorm = Mathf.Max(senderState.GiantsDeepStormStrength, effectiveListener.GiantsDeepStormStrength);
		var bramble = Mathf.Max(senderState.BrambleStrength, effectiveListener.BrambleStrength);
		var quantum = Mathf.Max(senderState.QuantumWarpStrength, effectiveListener.QuantumWarpStrength);
		var memoryRewind = Mathf.Max(senderState.MemoryRewindStrength, effectiveListener.MemoryRewindStrength);
		var memoryProg = Mathf.Max(senderState.MemoryRewindProgress, effectiveListener.MemoryRewindProgress);
		var deathBurst = Mathf.Max(senderState.DeathBurstStrength, effectiveListener.DeathBurstStrength);
		var wakeUp = Mathf.Max(senderState.WakeUpRecovery, effectiveListener.WakeUpRecovery);

		// Moderate RF interference for electromagnetic/dimensional events (rendered smoothly, no silence chopping).
		interference = Mathf.Max(interference, sunCorona * 0.45f);
		interference = Mathf.Max(interference, bramble * 0.25f);
		interference = Mathf.Max(interference, quantum * 0.55f);
		interference = Mathf.Max(interference, deathBurst * 0.85f);

		var supernovaStrength = Mathf.Max(senderState.SupernovaStrength, effectiveListener.SupernovaStrength);
		if (supernovaStrength > 0f && !inRewind && !isDead)
		{
			var senderProx = (!senderState.Dream && TryGetPosition(sender, out var sp)) ? SupernovaInterference(sp) : 0f;
			var listenerProx = (!effectiveListener.Dream && TryGetPosition(listenerPositionId, out var lp)) ? SupernovaInterference(lp) : 0f;
			var proximity = Mathf.Max(senderProx, listenerProx);
			if (proximity > 0f)
			{
				sunCorona = Mathf.Max(sunCorona, proximity * 0.9f);
				interference = Mathf.Max(interference, proximity * supernovaStrength * 0.85f);
				gain *= 1f - 0.12f * proximity * supernovaStrength;
			}
		}

		// Supernova afterlife habituation volume: very quiet on early loops, returning to normal with experience.
		var snGhost = senderState.SupernovaGhost || effectiveListener.SupernovaGhost;
		if (snGhost && memoryRewind < 0.05f)
		{
			var snGain = 1f;
			if (senderState.SupernovaGhost) snGain = Mathf.Min(snGain, Mathf.Clamp(senderState.SupernovaGhostGain, 0.18f, 1f));
			if (effectiveListener.SupernovaGhost) snGain = Mathf.Min(snGain, Mathf.Clamp(effectiveListener.SupernovaGhostGain, 0.18f, 1f));
			gain *= snGain;
		}
		else if (wakeUp > 0.01f)
		{
			// Brief pull-back from stunned dream awakening on the first few loops after a supernova.
			var snGain = Mathf.Clamp(Mathf.Min(
				senderState.WakeUpRecovery > 0.01f ? senderState.SupernovaGhostGain : 1f,
				effectiveListener.WakeUpRecovery > 0.01f ? effectiveListener.SupernovaGhostGain : 1f), 0.22f, 1f);
			gain *= Mathf.Lerp(1f, snGain, wakeUp * 0.75f);
		}

		// Slight volume warmth adjustments for extreme environments while preserving intelligibility.
		gain *= 1f - 0.08f * gdAtmo - 0.10f * gdWater - 0.10f * blackHole;

		var helmetComms = !spatial && !isDead && !inRewind
			&& (senderState.Helmet || effectiveListener.Helmet);

		return new RadioPath
		{
			Allowed = true,
			Spatial = spatial,
			HelmetComms = helmetComms,
			Dream = senderState.Dream || effectiveListener.Dream,
			Dead = isDead && memoryRewind < 0.15f,
			Credits = false,
			Gain = Mathf.Clamp(gain, 0.18f, 1f),
			Interference = Mathf.Clamp01(interference),
			BlackHole = Mathf.Clamp01(blackHole),
			WhiteHole = Mathf.Clamp01(whiteHole),
			SunCorona = Mathf.Clamp01(sunCorona),
			GiantsDeepAtmo = Mathf.Clamp01(gdAtmo),
			GiantsDeepWater = Mathf.Clamp01(gdWater),
			GiantsDeepStorm = Mathf.Clamp01(gdStorm),
			Bramble = Mathf.Clamp01(bramble),
			QuantumWarp = Mathf.Clamp01(quantum),
			MemoryRewind = Mathf.Clamp01(memoryRewind),
			MemoryRewindProgress = Mathf.Clamp01(memoryProg),
			DeathBurst = Mathf.Clamp01(deathBurst),
			WakeUpRecovery = Mathf.Clamp01(wakeUp)
		};
	}

	private void Update()
	{
		if (!_active)
		{
			return;
		}

		var scene = QSBSceneManager.CurrentScene;
		if (!IsVoiceScene(scene) || CompanionSession.LocalId == 0)
		{
			StopStatic();
			return;
		}

		if (scene.IsUniverseScene())
		{
			EnsureSceneCache();
			TickLoopAndSupernova();
		}

		TickState();
		TickStatic();
	}

	private static void EnsureSceneCache()
	{
		if (_sceneLoading)
		{
			return;
		}

		var rev = _postLoadRevision;
		if (_cachedSceneRev == rev)
		{
			return;
		}

		_cachedSceneRev = rev;
		ClearSceneCache();

		var bh = Locator.GetAstroObject(AstroObject.Name.BrittleHollow);
		if (bh != null)
		{
			var bhVol = bh.GetComponentInChildren<BlackHoleVolume>();
			_cachedBlackHole = bhVol != null ? bhVol.transform : bh.transform;
		}

		var wh = Locator.GetAstroObject(AstroObject.Name.WhiteHole);
		if (wh != null)
		{
			var whVol = wh.GetComponentInChildren<WhiteHoleVolume>();
			_cachedWhiteHole = whVol != null ? whVol.transform : wh.transform;
		}

		var gd = Locator.GetAstroObject(AstroObject.Name.GiantsDeep);
		if (gd != null)
		{
			_cachedGiantsDeep = gd.transform;
			_cachedTornadoes = gd.GetComponentsInChildren<TornadoController>(true);
		}

		var ashTwin = Locator.GetAstroObject(AstroObject.Name.TowerTwin);
		if (ashTwin != null)
		{
			_cachedAtpBlackHole = ashTwin.GetComponentInChildren<TimeLoopBlackHoleVolume>(true);
		}
	}

	private static void ClearSceneCache()
	{
		_cachedBlackHole = null;
		_cachedWhiteHole = null;
		_cachedGiantsDeep = null;
		_cachedAtpBlackHole = null;
		_cachedTornadoes = null;
	}

	private static void TickLoopAndSupernova()
	{
		if (_sceneLoading)
		{
			return;
		}

		var loop = TimeLoop.GetLoopCount();
		if (_lastLoop != int.MinValue && loop != _lastLoop)
		{
			BeginNewLoopState();
		}

		_lastLoop = loop;

		// Detect ship / shuttle black-hole warp (vanilla VanishShip does not fire PlayerEnterBlackHole).
		if (QSBSceneManager.CurrentScene == OWScene.SolarSystem && TryGetPosition(CompanionSession.LocalId, out var pos))
		{
			var nearBh = _cachedBlackHole != null && Vector3.Distance(pos, _cachedBlackHole.position) < 95f;
			var nearWh = _cachedWhiteHole != null && Vector3.Distance(pos, _cachedWhiteHole.position) < 160f;
			if (_wasNearBlackHole && nearWh)
			{
				OnEnterBlackHole();
				_wasNearBlackHole = false;
			}
			else if (nearBh)
			{
				_wasNearBlackHole = true;
			}
			else if (_cachedBlackHole == null || Vector3.Distance(pos, _cachedBlackHole.position) > 220f)
			{
				_wasNearBlackHole = false;
			}
		}

		if (!_localSupernovaSwallowed && CompanionSession.LocalId != 0 && IsLocalInsideSupernova())
		{
			LatchSupernovaEngulfment();
		}
	}

	private static void BeginNewLoopState()
	{
		var wasSupernova = _localSupernovaSwallowed || _previousLoopSupernova;
		_localSupernovaSwallowed = false;
		_previousLoopSupernova = false;
		_supernovaBurstUntil = 0f;
		_deathBurstUntil = 0f;
		_flashbackActive = false;
		_memoryUplinkActive = false;
		_lastDeathKind = 0;
		_wasNearBlackHole = false;
		ResetEffectTimers();
		RadioHabituation.OnSceneChanged();
		_hasSentState = false;

		if (wasSupernova)
		{
			var shock = RadioHabituation.Attenuation(RadioEvent.Supernova);
			var dur = Mathf.Lerp(0.45f, 2.6f, Mathf.Clamp01((shock - 0.20f) / 0.80f));
			_wakeUpStart = Time.unscaledTime;
			_wakeUpEnd = _wakeUpStart + dur;
		}
	}

	private static bool IsLocalInsideSupernova()
	{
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

	private static void LatchSupernovaEngulfment()
	{
		if (_localSupernovaSwallowed)
		{
			return;
		}

		_localSupernovaSwallowed = true;
		_previousLoopSupernova = true;
		_lastDeathKind = 3;
		_supernovaBurstUntil = Time.unscaledTime + SupernovaBurstSeconds;
		_deathBurstUntil = _supernovaBurstUntil;
		RadioHabituation.Record(RadioEvent.Supernova);
		_hasSentState = false;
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

		var now = Time.unscaledTime;
		var elapsed = now - _lastStateSentTime;
		if (_hasSentState)
		{
			var sameFlags = SameDiscreteFlags(state, _lastSentState);
			var sameFloats = SameContinuousValues(state, _lastSentState);
			if (sameFlags && sameFloats && elapsed < StateHeartbeatSeconds)
			{
				return;
			}
			// Throttle continuous distance updates to ~8 Hz while sending discrete state transitions immediately.
			if (sameFlags && elapsed < ContinuousSyncInterval)
			{
				return;
			}
		}

		_lastSentState = state;
		_hasSentState = true;
		_lastStateSentTime = now;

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
		var state = new RadioState { Valid = true, Mic = HelmetRadioManager.MicrophoneState };
		var scene = QSBSceneManager.CurrentScene;
		if (IsCreditsScene(scene))
		{
			state.Credits = true;
			state.SupernovaGhostGain = 1f;
			return state;
		}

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
		state.Dead = PlayerState.IsDead() || (player != null && player.IsDead) || _localSupernovaSwallowed;
		state.Bramble = PlayerState.InBrambleDimension() || (player != null && player.IsInBramble);
		state.GiantsDeep = PlayerState.InGiantsDeep();
		state.Underwater = PlayerState.IsCameraUnderwater();
		// The burst fades into quiet two-way speech until wake-up.
		state.CutOff = false;
		state.SupernovaGhost = _localSupernovaSwallowed;
		state.SupernovaGhostGain = RadioHabituation.SupernovaGhostVolume();

		var spectate = SpectateManager.Instance;
		state.SpectateTarget = spectate != null && spectate.IsSpectating && spectate.SpectateTarget != null
			? spectate.SpectateTarget.PlayerId
			: 0u;

		var now = Time.unscaledTime;
		var sun = Locator.GetSunController();
		var sunStarted = sun != null && sun.HasSupernovaStarted();
		state.SupernovaStrength = sunStarted || _localSupernovaSwallowed
			? RadioHabituation.Strength(RadioEvent.Supernova)
			: 0f;

		var deathKind = state.Dead ? _lastDeathKind : (byte)0;
		state.DeathKind = deathKind;

		// Wake-up pull-back right after a supernova loop reset.
		if (now < _wakeUpEnd && _wakeUpEnd > _wakeUpStart)
		{
			state.WakeUpRecovery = Mathf.Clamp01((_wakeUpEnd - now) / (_wakeUpEnd - _wakeUpStart));
		}

		// Death transition burst (1.5s for supernova, 1.6s for violent/normal death).
		if (now < _deathBurstUntil)
		{
			var dur = _localSupernovaSwallowed ? SupernovaBurstSeconds : DeathBurstSeconds;
			state.DeathBurstStrength = Mathf.Clamp01((_deathBurstUntil - now) / dur);
		}

		// Non-supernova ATP TimeLoop Flashback / Memory Uplink crystalline accelerating rewind!
		if ((_flashbackActive && !_localSupernovaSwallowed) || _memoryUplinkActive)
		{
			var start = _flashbackActive ? _flashbackStartTime : _memoryUplinkStartTime;
			var expected = _flashbackActive ? _flashbackExpectedDuration : 10f;
			var prog = Mathf.Clamp01((now - start) / Mathf.Max(2f, expected));
			state.MemoryRewindStrength = RadioHabituation.ProximityStrength(RadioEvent.TimeLoopRewind);
			state.MemoryRewindProgress = prog;
		}
		else if (_lastDeathKind == 4 && state.Dead)
		{
			state.MemoryRewindStrength = RadioHabituation.ProximityStrength(RadioEvent.TimeLoopRewind);
			state.MemoryRewindProgress = 0.25f;
		}

		state.NormalDeathStrength = deathKind == 1 ? RadioHabituation.Strength(RadioEvent.NormalDeath) : 0f;
		state.ImpactStrength = deathKind == 2 ? RadioHabituation.Strength(RadioEvent.Impact) : 0f;
		state.QuantumWarpStrength = Mathf.Clamp01(ActiveEffectStrength(RadioEvent.QuantumWarp, now));
		state.BrambleStrength = state.Bramble ? RadioHabituation.ProximityStrength(RadioEvent.Bramble) : 0f;
		state.DreamStrength = state.Dream ? RadioHabituation.ProximityStrength(RadioEvent.Dream) : 0f;

		// Continuous celestial-body spatial proximity effects (disabled in DreamWorld / Flashback).
		var bhTransit = ActiveEffectDecay(RadioEvent.BlackHole, BlackHoleTransitSeconds, now);
		var bhProx = 0f;
		var whProx = 0f;
		var sunProx = 0f;
		var gdAtmo = 0f;
		var gdStorm = 0f;

		if (scene == OWScene.SolarSystem && !state.Dream && !_flashbackActive && !state.Dead
			&& TryGetPosition(localId, out var pos))
		{
			bhProx = ComputeBlackHoleProximity(pos);
			if (bhProx > 0.35f) RadioHabituation.Record(RadioEvent.BlackHole);

			whProx = ComputeWhiteHoleProximity(pos);
			if (whProx > 0.35f) RadioHabituation.Record(RadioEvent.WhiteHole);

			sunProx = ComputeSunCoronaProximity(pos, sun);
			if (sunProx > 0.35f) RadioHabituation.Record(RadioEvent.Sun);

			if (state.GiantsDeep)
			{
				ComputeGiantsDeepLayers(pos, state.Underwater, out gdAtmo, out gdStorm);
			}
		}

		state.BlackHoleStrength = Mathf.Clamp01(Mathf.Max(bhTransit, bhProx * RadioHabituation.ProximityStrength(RadioEvent.BlackHole)));
		state.WhiteHoleStrength = Mathf.Clamp01(whProx * RadioHabituation.ProximityStrength(RadioEvent.WhiteHole));
		state.SunStrength = Mathf.Clamp01(sunProx * RadioHabituation.ProximityStrength(RadioEvent.Sun));
		state.GiantsDeepStrength = Mathf.Clamp01(gdAtmo * RadioHabituation.ProximityStrength(RadioEvent.GiantsDeep));
		state.GiantsDeepStormStrength = Mathf.Clamp01(gdStorm * RadioHabituation.ProximityStrength(RadioEvent.GiantsDeep));
		return state;
	}

	private static float ComputeBlackHoleProximity(Vector3 pos)
	{
		var best = 0f;
		if (_cachedBlackHole != null)
		{
			var d = Vector3.Distance(pos, _cachedBlackHole.position);
			best = Mathf.Max(best, ProximityCurve(d, BlackHoleOuterRange, BlackHoleInnerRange));
		}

		if (_cachedAtpBlackHole != null && _cachedAtpBlackHole.enabled && _cachedAtpBlackHole.gameObject.activeInHierarchy)
		{
			var d = Vector3.Distance(pos, _cachedAtpBlackHole.transform.position);
			best = Mathf.Max(best, ProximityCurve(d, AtpBlackHoleOuterRange, AtpBlackHoleInnerRange));
		}

		return best;
	}

	private static float ComputeWhiteHoleProximity(Vector3 pos)
	{
		if (_cachedWhiteHole == null) return 0f;
		var d = Vector3.Distance(pos, _cachedWhiteHole.position);
		return ProximityCurve(d, WhiteHoleOuterRange, WhiteHoleInnerRange);
	}

	private static float ComputeSunCoronaProximity(Vector3 pos, SunController sun)
	{
		if (sun == null) return 0f;
		var surfaceRadius = sun.GetSurfaceRadius();
		if (surfaceRadius <= 10f) return 0f;
		var altitude = Vector3.Distance(pos, sun.transform.position) - surfaceRadius;
		return ProximityCurve(altitude, SunCoronaOuterAltitude, SunCoronaInnerAltitude);
	}

	private static void ComputeGiantsDeepLayers(Vector3 pos, bool underwater, out float atmo, out float storm)
	{
		atmo = 0.55f;
		storm = 0f;
		if (_cachedGiantsDeep == null) return;

		var dist = Vector3.Distance(pos, _cachedGiantsDeep.position);
		var depthT = Mathf.InverseLerp(GiantsDeepAtmoRadius, GiantsDeepOceanRadius, dist);
		atmo = Mathf.Lerp(0.30f, 0.85f, depthT);

		// Deep-sea electric coral barrier / core proximity.
		if (dist < GiantsDeepCoreOuter)
		{
			storm = Mathf.Max(storm, ProximityCurve(dist, GiantsDeepCoreOuter, GiantsDeepCoreInner));
		}

		// Surface tornado proximity swirl.
		if (!underwater && _cachedTornadoes != null)
		{
			for (var i = 0; i < _cachedTornadoes.Length; i++)
			{
				var tornado = _cachedTornadoes[i];
				if (tornado == null || tornado._tornadoRoot == null || !tornado._tornadoRoot.activeInHierarchy) continue;

				float td;
				if (tornado._bottomBone != null && tornado._topBone != null)
				{
					td = DistancePointToSegment(pos, tornado._bottomBone.position, tornado._topBone.position);
				}
				else if (tornado._midBone != null)
				{
					td = Vector3.Distance(pos, tornado._midBone.position);
				}
				else
				{
					continue;
				}

				if (td < TornadoInfluenceRange)
				{
					var tt = Mathf.InverseLerp(TornadoInfluenceRange, 22f, td);
					storm = Mathf.Max(storm, tt * tt);
				}
			}
		}
	}

	private static float DistancePointToSegment(Vector3 p, Vector3 a, Vector3 b)
	{
		var ab = b - a;
		var sqrLen = ab.sqrMagnitude;
		if (sqrLen < 1e-6f)
		{
			return Vector3.Distance(p, a);
		}

		var t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / sqrLen);
		return Vector3.Distance(p, a + ab * t);
	}

	/// <summary>Smooth non-linear proximity curve: 0 at outerRange, 1 at innerRange.</summary>
	public static float ProximityCurve(float distance, float outerRange, float innerRange)
	{
		var t = Mathf.InverseLerp(outerRange, innerRange, distance);
		return Mathf.Clamp01(t * t * 0.80f + t * 0.20f);
	}

	private static float ActiveEffectStrength(RadioEvent radioEvent, float now)
	{
		var index = (int)radioEvent;
		return index >= 0 && index < EffectUntil.Length && now < EffectUntil[index]
			? RadioHabituation.Strength(radioEvent)
			: 0f;
	}

	private static float ActiveEffectDecay(RadioEvent radioEvent, float duration, float now)
	{
		var index = (int)radioEvent;
		if (index < 0 || index >= EffectUntil.Length || now >= EffectUntil[index]) return 0f;
		var remaining = Mathf.Clamp01((EffectUntil[index] - now) / Mathf.Max(0.1f, duration));
		return remaining * RadioHabituation.ProximityStrength(radioEvent);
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
			// Keep listener's own Dead/SupernovaGhost/MemoryRewind/Credits state while adopting target's world environment.
			targetState.Dead = state.Dead || targetState.Dead;
			targetState.SupernovaGhost = state.SupernovaGhost || targetState.SupernovaGhost;
			targetState.SupernovaGhostGain = Mathf.Min(
				state.SupernovaGhost ? state.SupernovaGhostGain : 1f,
				targetState.SupernovaGhost ? targetState.SupernovaGhostGain : 1f);
			targetState.MemoryRewindStrength = Mathf.Max(state.MemoryRewindStrength, targetState.MemoryRewindStrength);
			targetState.MemoryRewindProgress = Mathf.Max(state.MemoryRewindProgress, targetState.MemoryRewindProgress);
			targetState.Credits = state.Credits || targetState.Credits;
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
			Credits = IsCreditsScene(QSBSceneManager.CurrentScene),
			DeathKind = player.IsDead ? (byte)1 : (byte)0,
			NormalDeathStrength = player.IsDead ? RadioHabituation.Strength(RadioEvent.NormalDeath) : 0f,
			BrambleStrength = player.IsInBramble ? RadioHabituation.ProximityStrength(RadioEvent.Bramble) : 0f,
			DreamStrength = player.InDreamWorld ? RadioHabituation.ProximityStrength(RadioEvent.Dream) : 0f,
			SupernovaStrength = sunStarted ? RadioHabituation.Strength(RadioEvent.Supernova) : 0f,
			SupernovaGhostGain = 1f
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
		RecordSupernovaPeerLoss(id, state);
		States[id] = state;
		var snapshot = ToSnapshot(id, state);

		if (ServerKnown.Add(id))
		{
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

		if (message.Player == CompanionSession.LocalId)
		{
			return;
		}

		var state = FromSnapshot(message);
		RecordSupernovaPeerLoss(message.Player, state);
		States[message.Player] = state;
	}

	private static void RecordSupernovaPeerLoss(uint id, RadioState state)
	{
		if (state.SupernovaGhost && States.TryGetValue(id, out var old) && !old.SupernovaGhost && !old.Dream
			&& !PlayerState.InDreamWorld()
			&& (!HelmetRadioManager.PrivateChannel || CompanionSession.IsCompanion(id)))
		{
			_supernovaBurstUntil = Mathf.Max(_supernovaBurstUntil, Time.unscaledTime + SupernovaBurstSeconds);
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
		// Async scene reload runs for several seconds while the old scene (e.g. Memory
		// Flashback / Time Loop rewind) is still active. Defer state/cache clearing until
		// OnPostSceneLoad so flashback effects stay active and stale objects aren't re-cached.
		_sceneLoading = true;
	}

	private static void OnPostSceneLoad(OWScene originalScene, OWScene loadScene)
	{
		_sceneLoading = false;
		_postLoadRevision++;
		var keepWakeUp = originalScene == OWScene.SolarSystem
			&& loadScene == OWScene.SolarSystem
			&& (_localSupernovaSwallowed || _previousLoopSupernova);
		States.Clear();
		ServerKnown.Clear();
		_previousLoopSupernova = keepWakeUp;
		_localSupernovaSwallowed = false;
		_lastLoop = TimeLoop.GetLoopCount();
		_supernovaBurstUntil = 0f;
		_deathBurstUntil = 0f;
		_flashbackActive = false;
		_memoryUplinkActive = false;
		_lastDeathKind = 0;
		_hasSentState = false;
		_lastStateSentTime = float.NegativeInfinity;
		_cachedSceneRev = int.MinValue;
		_wasNearBlackHole = false;
		ClearSceneCache();
		ResetEffectTimers();
		RadioHabituation.OnSceneChanged();
	}

	private static void OnStartOfTimeLoop(int loopCount)
	{
		if (_previousLoopSupernova)
		{
			_previousLoopSupernova = false;
			var shock = RadioHabituation.Attenuation(RadioEvent.Supernova);
			var dur = Mathf.Lerp(0.45f, 2.6f, Mathf.Clamp01((shock - 0.20f) / 0.80f));
			_wakeUpStart = Time.unscaledTime;
			_wakeUpEnd = _wakeUpStart + dur;
			_hasSentState = false;
		}
	}

	private static void OnHelmetChanged() => _hasSentState = false;

	private static void OnEnterBlackHole()
	{
		RadioHabituation.Record(RadioEvent.BlackHole);
		SetEffectUntil(RadioEvent.BlackHole, BlackHoleTransitSeconds);
		_hasSentState = false;
	}

	private static void OnEnterBramble() => RadioHabituation.Record(RadioEvent.Bramble);
	private static void OnEnterGiantsDeep() => RadioHabituation.Record(RadioEvent.GiantsDeep);
	private static void OnEnterDreamWorld() => RadioHabituation.Record(RadioEvent.Dream);

	private static void OnFlashbackStarted()
	{
		_flashbackActive = true;
		_flashbackStartTime = Time.unscaledTime;
		_flashbackExpectedDuration = 10.5f;
		if (!_localSupernovaSwallowed)
		{
			RadioHabituation.Record(RadioEvent.TimeLoopRewind);
		}
		_hasSentState = false;
	}

	private static void OnMemoryUplinkStarted()
	{
		_memoryUplinkActive = true;
		_memoryUplinkStartTime = Time.unscaledTime;
		_hasSentState = false;
	}

	private static void OnMemoryUplinkComplete()
	{
		_memoryUplinkActive = false;
		_hasSentState = false;
	}

	private static void OnLocalPlayerDeath(DeathType deathType)
	{
		switch (deathType)
		{
			case DeathType.Supernova:
				LatchSupernovaEngulfment();
				break;
			case DeathType.TimeLoop:
			case DeathType.Meditation:
				// Entered time loop WITHOUT supernova engulfment -> Nomai memory rewind.
				if (!_localSupernovaSwallowed)
				{
					_lastDeathKind = 4;
					_flashbackActive = true;
					_flashbackStartTime = Time.unscaledTime;
					_flashbackExpectedDuration = 11f;
					RadioHabituation.Record(RadioEvent.TimeLoopRewind);
				}
				break;
			case DeathType.BigBang:
				_lastDeathKind = 0;
				break;
			case DeathType.Impact:
			case DeathType.Crushed:
			case DeathType.CrushedByElevator:
			case DeathType.Digestion:
				_lastDeathKind = 2;
				_deathBurstUntil = Time.unscaledTime + DeathBurstSeconds;
				RadioHabituation.Record(RadioEvent.Impact);
				SetEffectUntil(RadioEvent.Impact, DeathBurstSeconds);
				break;
			case DeathType.Dream:
			case DeathType.DreamExplosion:
				_lastDeathKind = 1;
				_deathBurstUntil = Time.unscaledTime + 1.1f;
				RadioHabituation.Record(RadioEvent.Dream);
				break;
			default:
				_lastDeathKind = 1;
				_deathBurstUntil = Time.unscaledTime + 1.2f;
				RadioHabituation.Record(RadioEvent.NormalDeath);
				SetEffectUntil(RadioEvent.NormalDeath, DeathBurstSeconds);
				break;
		}
		_hasSentState = false;
	}

	private static void OnQuantumMoonStateChanged(OWRigidbody moonBody)
	{
		if (IsLocalOnQuantumMoon()) OnLocalQuantumWarp();
	}

	private static void OnWarpPlayer()
	{
		if (IsLocalOnQuantumMoon()) OnLocalQuantumWarp();
	}

	private static bool IsLocalOnQuantumMoon()
	{
		if (PlayerState.OnQuantumMoon()) return true;
		var id = CompanionSession.LocalId;
		return id != 0 && QSBPlayerManager.PlayerExists(id) && QSBPlayerManager.GetPlayer(id).IsInMoon;
	}

	private static void OnLocalQuantumWarp()
	{
		RadioHabituation.Record(RadioEvent.QuantumWarp);
		SetEffectUntil(RadioEvent.QuantumWarp, QuantumWarpEffectSeconds);
		_hasSentState = false;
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
		state.WhiteHoleStrength = Clamp01(state.WhiteHoleStrength);
		state.SunStrength = Clamp01(state.SunStrength);
		state.ImpactStrength = Clamp01(state.ImpactStrength);
		state.NormalDeathStrength = Clamp01(state.NormalDeathStrength);
		state.BrambleStrength = Clamp01(state.BrambleStrength);
		state.QuantumWarpStrength = Clamp01(state.QuantumWarpStrength);
		state.DreamStrength = Clamp01(state.DreamStrength);
		state.SupernovaStrength = Clamp01(state.SupernovaStrength);
		state.GiantsDeepStrength = Clamp01(state.GiantsDeepStrength);
		state.GiantsDeepStormStrength = Clamp01(state.GiantsDeepStormStrength);
		state.MemoryRewindStrength = Clamp01(state.MemoryRewindStrength);
		state.MemoryRewindProgress = Clamp01(state.MemoryRewindProgress);
		state.DeathBurstStrength = Clamp01(state.DeathBurstStrength);
		state.SupernovaGhostGain = float.IsNaN(state.SupernovaGhostGain) ? 1f : Mathf.Clamp(state.SupernovaGhostGain, 0.18f, 1f);
		state.WakeUpRecovery = Clamp01(state.WakeUpRecovery);
		if (state.SpectateTarget == id) state.SpectateTarget = 0;
		if (state.DeathKind > 4) state.DeathKind = 0;
		return state;
	}

	private static float Clamp01(float value) => float.IsNaN(value) ? 0f : Mathf.Clamp01(value);

	private static RadioState FromMessage(RadioStateMessage m) => new()
	{
		Valid = true,
		Helmet = m.Helmet,
		InShip = m.InShip,
		Dream = m.Dream,
		Dead = m.Dead,
		Bramble = m.Bramble,
		GiantsDeep = m.GiantsDeep,
		Mic = m.Mic,
		CutOff = RadioRouting.IsCutOff(m.CutOff, m.SupernovaGhost),
		Credits = m.Credits,
		Underwater = m.Underwater,
		SupernovaGhost = m.SupernovaGhost,
		SpectateTarget = m.SpectateTarget,
		DeathKind = m.DeathKind,
		BlackHoleStrength = m.BlackHoleStrength,
		WhiteHoleStrength = m.WhiteHoleStrength,
		SunStrength = m.SunStrength,
		ImpactStrength = m.ImpactStrength,
		NormalDeathStrength = m.NormalDeathStrength,
		BrambleStrength = m.BrambleStrength,
		QuantumWarpStrength = m.QuantumWarpStrength,
		DreamStrength = m.DreamStrength,
		SupernovaStrength = m.SupernovaStrength,
		GiantsDeepStrength = m.GiantsDeepStrength,
		GiantsDeepStormStrength = m.GiantsDeepStormStrength,
		MemoryRewindStrength = m.MemoryRewindStrength,
		MemoryRewindProgress = m.MemoryRewindProgress,
		DeathBurstStrength = m.DeathBurstStrength,
		SupernovaGhostGain = m.SupernovaGhostGain,
		WakeUpRecovery = m.WakeUpRecovery
	};

	private static RadioStateMessage ToStateMessage(RadioState s) => new()
	{
		Helmet = s.Helmet,
		InShip = s.InShip,
		Dream = s.Dream,
		Dead = s.Dead,
		Bramble = s.Bramble,
		GiantsDeep = s.GiantsDeep,
		Mic = s.Mic,
		CutOff = s.CutOff,
		Credits = s.Credits,
		Underwater = s.Underwater,
		SupernovaGhost = s.SupernovaGhost,
		SpectateTarget = s.SpectateTarget,
		DeathKind = s.DeathKind,
		BlackHoleStrength = s.BlackHoleStrength,
		WhiteHoleStrength = s.WhiteHoleStrength,
		SunStrength = s.SunStrength,
		ImpactStrength = s.ImpactStrength,
		NormalDeathStrength = s.NormalDeathStrength,
		BrambleStrength = s.BrambleStrength,
		QuantumWarpStrength = s.QuantumWarpStrength,
		DreamStrength = s.DreamStrength,
		SupernovaStrength = s.SupernovaStrength,
		GiantsDeepStrength = s.GiantsDeepStrength,
		GiantsDeepStormStrength = s.GiantsDeepStormStrength,
		MemoryRewindStrength = s.MemoryRewindStrength,
		MemoryRewindProgress = s.MemoryRewindProgress,
		DeathBurstStrength = s.DeathBurstStrength,
		SupernovaGhostGain = s.SupernovaGhostGain,
		WakeUpRecovery = s.WakeUpRecovery
	};

	private static RadioSnapshotMessage ToSnapshot(uint id, RadioState s) => new()
	{
		Player = id,
		Helmet = s.Helmet,
		InShip = s.InShip,
		Dream = s.Dream,
		Dead = s.Dead,
		Bramble = s.Bramble,
		GiantsDeep = s.GiantsDeep,
		Mic = s.Mic,
		CutOff = s.CutOff,
		Credits = s.Credits,
		Underwater = s.Underwater,
		SupernovaGhost = s.SupernovaGhost,
		SpectateTarget = s.SpectateTarget,
		DeathKind = s.DeathKind,
		BlackHoleStrength = s.BlackHoleStrength,
		WhiteHoleStrength = s.WhiteHoleStrength,
		SunStrength = s.SunStrength,
		ImpactStrength = s.ImpactStrength,
		NormalDeathStrength = s.NormalDeathStrength,
		BrambleStrength = s.BrambleStrength,
		QuantumWarpStrength = s.QuantumWarpStrength,
		DreamStrength = s.DreamStrength,
		SupernovaStrength = s.SupernovaStrength,
		GiantsDeepStrength = s.GiantsDeepStrength,
		GiantsDeepStormStrength = s.GiantsDeepStormStrength,
		MemoryRewindStrength = s.MemoryRewindStrength,
		MemoryRewindProgress = s.MemoryRewindProgress,
		DeathBurstStrength = s.DeathBurstStrength,
		SupernovaGhostGain = s.SupernovaGhostGain,
		WakeUpRecovery = s.WakeUpRecovery
	};

	private static RadioState FromSnapshot(RadioSnapshotMessage m) => new()
	{
		Valid = true,
		Helmet = m.Helmet,
		InShip = m.InShip,
		Dream = m.Dream,
		Dead = m.Dead,
		Bramble = m.Bramble,
		GiantsDeep = m.GiantsDeep,
		Mic = m.Mic,
		CutOff = RadioRouting.IsCutOff(m.CutOff, m.SupernovaGhost),
		Credits = m.Credits,
		Underwater = m.Underwater,
		SupernovaGhost = m.SupernovaGhost,
		SpectateTarget = m.SpectateTarget,
		DeathKind = m.DeathKind,
		BlackHoleStrength = m.BlackHoleStrength,
		WhiteHoleStrength = m.WhiteHoleStrength,
		SunStrength = m.SunStrength,
		ImpactStrength = m.ImpactStrength,
		NormalDeathStrength = m.NormalDeathStrength,
		BrambleStrength = m.BrambleStrength,
		QuantumWarpStrength = m.QuantumWarpStrength,
		DreamStrength = m.DreamStrength,
		SupernovaStrength = m.SupernovaStrength,
		GiantsDeepStrength = m.GiantsDeepStrength,
		GiantsDeepStormStrength = m.GiantsDeepStormStrength,
		MemoryRewindStrength = m.MemoryRewindStrength,
		MemoryRewindProgress = m.MemoryRewindProgress,
		DeathBurstStrength = m.DeathBurstStrength,
		SupernovaGhostGain = m.SupernovaGhostGain,
		WakeUpRecovery = m.WakeUpRecovery
	};

	private static bool SameDiscreteFlags(RadioState a, RadioState b) =>
		a.Helmet == b.Helmet
		&& a.InShip == b.InShip
		&& a.Dream == b.Dream
		&& a.Dead == b.Dead
		&& a.Bramble == b.Bramble
		&& a.GiantsDeep == b.GiantsDeep
		&& a.Mic == b.Mic
		&& a.CutOff == b.CutOff
		&& a.Credits == b.Credits
		&& a.Underwater == b.Underwater
		&& a.SupernovaGhost == b.SupernovaGhost
		&& a.SpectateTarget == b.SpectateTarget
		&& a.DeathKind == b.DeathKind;

	private static bool SameContinuousValues(RadioState a, RadioState b) =>
		Close(a.BlackHoleStrength, b.BlackHoleStrength)
		&& Close(a.WhiteHoleStrength, b.WhiteHoleStrength)
		&& Close(a.SunStrength, b.SunStrength)
		&& Close(a.ImpactStrength, b.ImpactStrength)
		&& Close(a.NormalDeathStrength, b.NormalDeathStrength)
		&& Close(a.BrambleStrength, b.BrambleStrength)
		&& Close(a.QuantumWarpStrength, b.QuantumWarpStrength)
		&& Close(a.DreamStrength, b.DreamStrength)
		&& Close(a.SupernovaStrength, b.SupernovaStrength)
		&& Close(a.GiantsDeepStrength, b.GiantsDeepStrength)
		&& Close(a.GiantsDeepStormStrength, b.GiantsDeepStormStrength)
		&& Close(a.MemoryRewindStrength, b.MemoryRewindStrength)
		&& Close(a.MemoryRewindProgress, b.MemoryRewindProgress)
		&& Close(a.DeathBurstStrength, b.DeathBurstStrength)
		&& Close(a.SupernovaGhostGain, b.SupernovaGhostGain)
		&& Close(a.WakeUpRecovery, b.WakeUpRecovery);

	private static bool Close(float a, float b) => Mathf.Abs(a - b) < 0.025f;

	private static void Unsubscribe()
	{
		QSBPlayerManager.OnRemovePlayer -= OnRemovePlayer;
		QSBSceneManager.OnPreSceneLoad -= OnPreSceneLoad;
		QSBSceneManager.OnPostSceneLoad -= OnPostSceneLoad;
		GlobalMessenger.RemoveListener(OWEvents.PutOnHelmet, OnHelmetChanged);
		GlobalMessenger.RemoveListener(OWEvents.RemoveHelmet, OnHelmetChanged);
		GlobalMessenger.RemoveListener("PlayerEnterBlackHole", OnEnterBlackHole);
		GlobalMessenger.RemoveListener("PlayerEnterBrambleDimension", OnEnterBramble);
		GlobalMessenger.RemoveListener("PlayerEnterGiantsDeep", OnEnterGiantsDeep);
		GlobalMessenger.RemoveListener(OWEvents.EnterDreamWorld, OnEnterDreamWorld);
		GlobalMessenger<DeathType>.RemoveListener("PlayerDeath", OnLocalPlayerDeath);
		GlobalMessenger<OWRigidbody>.RemoveListener("QuantumMoonChangeState", OnQuantumMoonStateChanged);
		GlobalMessenger.RemoveListener("WarpPlayer", OnWarpPlayer);
		GlobalMessenger.RemoveListener("TriggerFlashback", OnFlashbackStarted);
		GlobalMessenger.RemoveListener("FlashbackStart", OnFlashbackStarted);
		GlobalMessenger.RemoveListener("TriggerMemoryUplink", OnMemoryUplinkStarted);
		GlobalMessenger.RemoveListener("MemoryUplinkComplete", OnMemoryUplinkComplete);
		GlobalMessenger<int>.RemoveListener("StartOfTimeLoop", OnStartOfTimeLoop);
	}

	/// <summary>
	/// Subtle local static bed for intense electromagnetic bursts (supernova surge,
	/// sun corona, quantum warp). Giant's Deep no longer blasts constant TV static.
	/// </summary>
	private void TickStatic()
	{
		if (!_active || IsCreditsScene(QSBSceneManager.CurrentScene))
		{
			StopStatic();
			return;
		}

		EnsureStaticSource();
		var effectScale = RadioSettings.EffectStrength;
		var target = ComputeLocalStaticVolume() * RadioSettings.Volume * effectScale;
		if (target > 0.002f)
		{
			if (_staticClip == null || _staticSceneRevision != _postLoadRevision)
			{
				_staticClip = null;
				var manager = Locator.GetAudioManager();
				if (manager != null)
				{
					_staticClip = manager.GetSingleAudioClip(AudioType.ToolScopeStatic);
				}

				_staticSceneRevision = _postLoadRevision;
			}

			if (_staticClip != null && _staticSource != null)
			{
				if (_staticSource.clip != _staticClip) _staticSource.clip = _staticClip;
				if (!_staticSource.isPlaying) _staticSource.Play();
			}
		}

		if (_staticSource == null) return;

		var delta = Mathf.Max(Time.unscaledDeltaTime, Time.deltaTime);
		_staticSource.volume = Mathf.MoveTowards(_staticSource.volume, Mathf.Clamp(target, 0f, MaxStaticVolume), delta * 1.8f);
		if (target <= 0.001f && _staticSource.volume <= 0.001f && _staticSource.isPlaying)
		{
			_staticSource.Stop();
		}
	}

	private static float ComputeLocalStaticVolume()
	{
		if (PlayerState.InDreamWorld() || _flashbackActive || _memoryUplinkActive)
		{
			return 0f;
		}

		var now = Time.unscaledTime;
		if (now < _supernovaBurstUntil)
		{
			var env = Mathf.Clamp01((_supernovaBurstUntil - now) / SupernovaBurstSeconds);
			return 0.52f * env;
		}

		var volume = 0f;
		var localId = CompanionSession.LocalId;
		if (TryGetPosition(localId, out var position))
		{
			var proximity = SupernovaInterference(position);
			if (proximity > 0f)
			{
				volume = Mathf.Max(volume, proximity * 0.32f);
			}
		}

		var state = BuildLocalState();
		volume = Mathf.Max(volume, state.SunStrength * 0.16f);
		volume = Mathf.Max(volume, state.QuantumWarpStrength * 0.18f);
		volume = Mathf.Max(volume, state.DeathBurstStrength * 0.25f);
		// Keep Giant's Deep static barely audible (only in intense storm/electric core), never intrusive hiss.
		volume = Mathf.Max(volume, state.GiantsDeepStormStrength * 0.08f);
		return Mathf.Clamp01(volume);
	}

	private void EnsureStaticSource()
	{
		if (_staticSource != null) return;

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
			if (_staticSource.isPlaying) _staticSource.Stop();
		}
	}
}
