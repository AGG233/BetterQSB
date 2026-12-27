using Mirror;
using QSB.Companion;
using QSB.Inputs;
using QSB.Player;
using QSB.Spectate;
using QSB.UI;
using QSB.Utility;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace QSB.HelmetRadio;

/// <summary>Client-to-host voice upload. The sender is always the connection identity, never this payload.</summary>
internal struct RadioVoiceUpload : NetworkMessage
{
	public ushort Sequence;
	public bool Private;
	public byte[] Payload;
}

/// <summary>Host-to-client voice relay, sent only to listeners Evaluate() allows.</summary>
internal struct RadioVoiceRelay : NetworkMessage
{
	public uint Sender;
	public ushort Sequence;
	public bool Private;
	public byte[] Payload;
}

/// <summary>
/// Real-time helmet radio: 48 kHz mono capture with pluggable denoising (Off / Spectral C# /
/// RNNoise / DeepFilterNet3 / PureVox), HPF + hum suppression + anti-aliasing decimation to
/// 16 kHz 320-sample frames, neural/SNR VAD with 200 ms pre-buffer and 400 ms tail,
/// voice-only AGC, soft limiter, local mic loopback monitor, CapsLock push-to-talk,
/// LeftAlt private channel, host-side routed relays, and local playback through <see cref="VoicePlayback"/>.
/// </summary>
public class HelmetRadioManager : MonoBehaviour, IAddComponentOnStart
{
	private const int CaptureRate = VoiceInputProcessor.CaptureRate; // 48000 Hz
	private const int FrameSamples = VoicePlayback.FrameSamples;     // 320 @ 16 kHz (20 ms)
	private const int PrebufferFrames = 10; // 200 ms at 20 ms per frame
	private const int TailFrames = 20; // 400 ms
	private const float AltTapSeconds = 0.25f;
	private const float RateCapacity = 60f;
	private const float RatePerSecond = 55f;
	private const float SpeakingIndicatorSeconds = 0.08f;
	private const float VoiceNoiseDecaySeconds = 0.42f;
	private const float MaxTestRecordSeconds = 5f;
	private const int MaxTestRecordSamples = CaptureRate * 5; // 5 s @ 48 kHz mono (~960 KB)

	private static HelmetRadioManager _instance;
	private static bool _playerHook;
	private static bool _deathHook;
	private static bool _menuOpen;
	private static bool _hasSavedCursor;
	private static CursorLockMode _savedCursorLock;
	private static bool _savedCursorVisible;
	private static bool _pushedInputMode;
	private static GameObject _savedSelectedObj;
	private static bool _pauseLocked;
	private static readonly Dictionary<uint, float> _lastSpoke = new();
	private static readonly Dictionary<uint, VoicePlayback> _playbacks = new();
	private static readonly Dictionary<uint, SequenceWindow> _hostDedup = new();
	private static readonly Dictionary<uint, TokenBucket> _hostRates = new();
	private static readonly Dictionary<uint, SequenceWindow> _clientDedup = new();
	private static readonly Dictionary<uint, TokenBucket> _clientRates = new();

	// Capture & 48 kHz preprocessing state (main thread only).
	private VoiceInputProcessor _inputProcessor;
	private readonly VoiceReferenceBuffer _referenceBuffer = new();
	private Func<float[], bool> _readReferenceFrame;
	private Action<float[], bool, float> _onProcessedFrame;
	private (float Now, Keyboard Keyboard, bool Controls, bool Relaxed) _captureContext;
	private VoiceAudioListenerTap _listenerTap;
	private AudioListener _tappedListener;
	private VoicePlayback _monitorPlayback;
	private bool _monitorActive;
	private float[] _testRecordBuffer48k;
	private int _testRecordCount;
	private bool _testRecording;
	private bool _pendingAutoPlayTest;
	private bool _testProcessing;
	private volatile int _testProcessGen;
	private static readonly object OfflineProcessing = new();
	private float[] _testProcessResult;
	private bool _testProcessResultRaw;
	private int _testProcessResultGen = -1;
	private readonly object _testProcessLock = new();
	private float[] _testPlaybackBuffer16k;
	private int _testPlaybackCursor;
	private bool _testPlaying;
	private bool _testPlayingRaw;
	private readonly float[] _testPlaybackFrame = new float[FrameSamples];
	private AudioClip _micClip;
	private string _activeDevice;
	private bool _captureActive;
	private float _suppressUntil;
	private float _captureGraceUntil;
	private float _nextMicAttempt;
	private float _nextDeviceRefresh;
	private string[] _devices = Array.Empty<string>();
	private int _clipChannels;
	private int _clipFreq;
	private int _readPos;
	private readonly List<float> _resampleSource = new();
	private double _resamplePhase;
	private readonly float[][] _prebuffer = new float[PrebufferFrames][];
	private int _prebufferHead;
	private int _prebufferCount;
	private bool _voiceActive;
	private int _tailFramesLeft;
	private float _inputLevel;
	private float _currentThreshold = 0.009f;
	private float _voiceNoiseLevel;
	private float _lastVoiceNoiseAt = -1000f;
	private ushort _sendSeq;
	private float _sendBudget = RateCapacity;
	private float _lastBudgetTime;
	private float _lastSentAt = -1000f;

	// Session / input state.
	private bool _connected;
	private bool _privateLocked;
	private bool _privateActive;
	private bool _altDown;
	private bool _altSuppressed;
	private float _altDownTime;

	internal static byte MicrophoneState => !RadioAvailable ? (byte)0 : RadioSettings.Muted ? (byte)2 :
		Capturing ? (byte)1 : (byte)3;
	private float _muteReminderAt;
	public static bool MenuOpen => _menuOpen;
	public static bool RadioAvailable => _instance != null && _instance._connected;
	public static bool PrivateChannel => _instance != null && _instance._privateActive;
	public static bool Transmitting => _instance != null && Time.unscaledTime - _instance._lastSentAt < SpeakingIndicatorSeconds;
	public static bool Capturing => _instance != null && _instance._captureActive;
	public static float InputLevel => _instance != null ? _instance._inputLevel : 0f;
	public static float CurrentThreshold => _instance != null ? _instance._currentThreshold : 0f;
	public static string ActiveDenoiserName => _instance?._inputProcessor?.ActiveBackendName ?? "Off";
	public static string[] Devices => _instance != null ? _instance._devices : Array.Empty<string>();
	public static bool IsRecordingTest => _instance != null && _instance._testRecording;
	public static bool IsProcessingTest => _instance != null && _instance._testProcessing;
	public static bool IsProcessingTestRaw => _instance != null && _instance._testProcessing && _instance._testPlayingRaw;
	public static float RecordedTestSeconds => _instance != null ? _instance._testRecordCount / (float)CaptureRate : 0f;
	public static bool HasRecordedTest => _instance != null && _instance._testRecordCount >= CaptureRate / 4;
	public static bool IsPlayingTest => _instance != null && _instance._testPlaying;
	public static bool IsPlayingTestRaw => _instance != null && _instance._testPlaying && _instance._testPlayingRaw;
	public static float TestPlaybackProgress
	{
		get
		{
			if (_instance == null || !_instance._testPlaying || _instance._testPlaybackBuffer16k == null
				|| _instance._testPlaybackBuffer16k.Length == 0) return 0f;
			return Mathf.Clamp01(_instance._testPlaybackCursor / (float)_instance._testPlaybackBuffer16k.Length);
		}
	}

	/// <summary>
	/// Recent local speaking loudness (decays over ~0.4s after stopping) used by the
	/// Dark Bramble unsuited Anglerfish acoustic attraction mechanic.
	/// </summary>
	public static float LocalVoiceNoiseLevel
	{
		get
		{
			if (_instance == null || RadioSettings.Muted || !_instance._captureActive || OWTime.IsPaused()) return 0f;
			var age = Time.unscaledTime - _instance._lastVoiceNoiseAt;
			if (age < 0f || age >= VoiceNoiseDecaySeconds) return 0f;
			return _instance._voiceNoiseLevel * (1f - age / VoiceNoiseDecaySeconds);
		}
	}

	public static float LastSpoke(uint id)
	{
		return id != 0 && _lastSpoke.TryGetValue(id, out var time) ? time : float.NegativeInfinity;
	}

	/// <summary>
	/// Returns a normalized 0..1 speaking loudness level for the given player (local or remote),
	/// used by the embedded teammate HUD volume indicator.
	/// </summary>
	public static float GetSpeakingLevel(uint playerId)
	{
		if (!RadioAvailable || playerId == 0 || RadioEnvironment.IsCutOff(CompanionSession.LocalId))
		{
			return 0f;
		}

		if (playerId == CompanionSession.LocalId)
		{
			if (RadioSettings.Muted || !Transmitting)
			{
				return 0f;
			}
			return _instance._inputLevel < .006f ? 0 : NormalizeVoiceLevel(_instance._inputLevel);
		}

		if (RadioSettings.IsPlayerSilent(playerId) || RadioEnvironment.IsCutOff(playerId))
		{
			return 0f;
		}

		if (_playbacks.TryGetValue(playerId, out var playback) && playback != null)
		{
			return playback.PrivateChannel != PrivateChannel || playback.OutputLevel < .006f ? 0 : NormalizeVoiceLevel(playback.OutputLevel);
		}

		return 0f;
	}

	private static float NormalizeVoiceLevel(float rms)
	{
		if (rms < 0.002f)
		{
			return 0f;
		}

		var db = 20f * Mathf.Log10(rms);
		return Mathf.Clamp01((db + 48f) / 36f);
	}

	public static void Register()
	{
		RadioSettings.EnsureLoaded();
		NetworkServer.UnregisterHandler<RadioVoiceUpload>();
		NetworkClient.UnregisterHandler<RadioVoiceRelay>();
		NetworkServer.RegisterHandler<RadioVoiceUpload>(OnServerUpload);
		NetworkClient.RegisterHandler<RadioVoiceRelay>(OnClientRelay);
		if (!_playerHook)
		{
			QSBPlayerManager.OnRemovePlayer += OnRemovePlayer;
			_playerHook = true;
		}
		if (!_deathHook)
		{
			GlobalMessenger<DeathType>.AddListener("PlayerDeath", OnPlayerDeath);
			_deathHook = true;
		}
	}

	public static void ResetSession()
	{
		CloseMenuInternal(true, true);
		RadioSettings.HideHud();
		CommsHudHost.Reset();
		RadioSettings.ClearPlayerMutes();
		if (_playerHook)
		{
			QSBPlayerManager.OnRemovePlayer -= OnRemovePlayer;
			_playerHook = false;
		}
		if (_deathHook)
		{
			GlobalMessenger<DeathType>.RemoveListener("PlayerDeath", OnPlayerDeath);
			_deathHook = false;
		}

		ReleaseAllPlaybacks();
		_lastSpoke.Clear();
		_hostDedup.Clear();
		_hostRates.Clear();
		_clientDedup.Clear();
		_clientRates.Clear();

		if (_instance != null)
		{
			_instance.ReleaseReferenceTap();
			_instance.ReleaseCapture();
			_instance.ReleaseMonitor();
			_instance._connected = false;
			_instance._sendSeq = 0;
			_instance._sendBudget = RateCapacity;
			_instance._lastBudgetTime = Time.unscaledTime;
			_instance._lastSentAt = -1000f;
			_instance._inputLevel = 0f;
			_instance._voiceNoiseLevel = 0f;
			_instance._lastVoiceNoiseAt = -1000f;
			_instance._inputProcessor?.ResetNoiseTracking();
			_instance.ResetChannelState();
			_instance.ResetCaptureBuffers();
		}

		RadioSettings.Save();
	}

	public static void OpenSettings()
	{
		OpenMenu();
	}

	public static void CloseSettings()
	{
		CloseMenuInternal(true, true);
	}

	public static void ToggleRecordTest()
	{
		if (_instance == null || !_menuOpen) return;
		if (_instance._testRecording)
		{
			_instance.FinishRecordTest(autoPlay: true);
		}
		else
		{
			_instance.StartRecordTest();
		}
	}

	public static void PlayRecordedTest(bool raw)
	{
		if (_instance == null || !_menuOpen || !HasRecordedTest || _instance._testProcessing) return;
		if (_instance._testRecording) _instance.FinishRecordTest(autoPlay: false);

		if (_instance._testPlaying && _instance._testPlayingRaw == raw)
		{
			_instance.StopRecordedPlaybackInternal();
			return;
		}

		_instance.StartRecordedPlayback(raw);
	}

	public static void StopRecordedPlayback()
	{
		_instance?.StopRecordedPlaybackInternal();
	}

	private void Awake()
	{
		_instance = this;
		_readReferenceFrame = _referenceBuffer.ReadFrame16k;
		_onProcessedFrame = OnProcessedFrame16k;
		RadioSettings.EnsureLoaded();
		_inputProcessor = new VoiceInputProcessor();
		_inputProcessor.SetMode(RadioSettings.Denoiser);
		QSBSceneManager.OnPreSceneLoad += OnPreSceneLoad;
	}

	private void OnDestroy()
	{
		QSBSceneManager.OnPreSceneLoad -= OnPreSceneLoad;
		if (_playerHook)
		{
			QSBPlayerManager.OnRemovePlayer -= OnRemovePlayer;
			_playerHook = false;
		}
		if (_deathHook)
		{
			GlobalMessenger<DeathType>.RemoveListener("PlayerDeath", OnPlayerDeath);
			_deathHook = false;
		}
		ReleaseReferenceTap();
		ReleaseCapture();
		ReleaseMonitor();
		_inputProcessor?.Dispose();
		_inputProcessor = null;
		CloseMenuInternal(true, true);
		RadioSettings.DestroyUI();
		CommsHudHost.Reset();
		foreach (var playback in _playbacks.Values)
		{
			if (playback != null)
			{
				playback.ReleaseNow();
				Destroy(playback.gameObject);
			}
		}

		_playbacks.Clear();
		if (_instance == this) _instance = null;
	}

	private static void OnPreSceneLoad(OWScene originalScene, OWScene loadScene)
	{
		if (_menuOpen || _pauseLocked || _pushedInputMode || _hasSavedCursor || _savedSelectedObj != null)
		{
			CloseMenuInternal(restoreInput: false, save: true);
		}
	}

	private static void OnPlayerDeath(DeathType deathType)
	{
		if (_menuOpen)
		{
			CloseMenuInternal(restoreInput: OWInput.GetInputMode() == InputMode.KeyboardInput, save: true);
		}
	}

	private void OnApplicationQuit()
	{
		ReleaseCapture();
		ReleaseMonitor();
		_inputProcessor?.Dispose();
		_inputProcessor = null;
		RadioSettings.Save();
	}

	private void OnApplicationFocus(bool focus)
	{
		if (!focus)
		{
			ReleaseCapture();
			StopMonitor();
			_altDown = false;
			_altSuppressed = true;
			_altDownTime = 0f;
		}
	}

	private void Update()
	{
		RadioSettings.EnsureLoaded();
		_inputProcessor?.SetMode(RadioSettings.Denoiser);
		UpdateReferenceListenerTap(
			QSBSceneManager.CurrentScene != OWScene.None
			&& IsConnected()
			&& RadioEnvironment.IsVoiceScene(QSBSceneManager.CurrentScene)
			&& !_testPlaying
			&& RadioSettings.MonitorMode == MicMonitorMode.Off
			&& _inputProcessor?.UsesEchoReference == true);

		var keyboard = Keyboard.current;
		var now = Time.unscaledTime;
		var deltaTime = Time.unscaledDeltaTime;
		var scene = QSBSceneManager.CurrentScene;
		var connected = IsConnected() && RadioEnvironment.IsVoiceScene(scene);

		if (connected != _connected)
		{
			_connected = connected;
			if (!connected)
			{
				RadioSettings.HideHud();
				ReleaseAllPlaybacks();
				ResetChannelState();
				ResetCaptureBuffers();
				if (!_menuOpen)
				{
					StopMonitor();
					ReleaseCapture();
					_inputLevel = 0f;
				}
			}
		}

		if (!connected)
		{
			RadioSettings.HideHud();
			if (!_menuOpen)
			{
				ReleaseCapture();
				StopMonitor();
				_inputLevel = Mathf.MoveTowards(_inputLevel, 0f, deltaTime * 2f);
				return;
			}

			// Local-only settings & mic test mode (e.g. Title Screen or Pause Menu -> Mod Options).
			if (now >= _nextDeviceRefresh) RefreshDevices(now);
			if (IsCloseMenuPressed(keyboard))
			{
				CloseMenuInternal(true, true);
				return;
			}

			UpdateCapture(now, deltaTime, keyboard, controls: false, inCredits: false, inFlashback: false, localTestOnly: true);
			TickTestPlayback();
			if (!_testPlaying && RadioSettings.MonitorMode == MicMonitorMode.Off)
			{
				StopMonitor();
			}
			RadioSettings.TickPanel();
			return;
		}

		if ((_menuOpen || !RadioSettings.Muted) && now >= _nextDeviceRefresh)
		{
			RefreshDevices(now);
		}

		var menuClosedThisFrame = false;
		if (_menuOpen)
		{
			var closePressed = CompanionSession.FinaleActive || IsCloseMenuPressed(keyboard);
			if (closePressed)
			{
				CloseMenuInternal(true, true);
				menuClosedThisFrame = true;
			}
		}

		var inCredits = RadioEnvironment.IsCreditsScene(scene);
		var inFlashback = RadioEnvironment.LocalInFlashback;
		var watchingWhileDead = SpectateManager.Instance?.IsRespawnSpectating == true;
		var controls = !_menuOpen && CanUseShortcuts(keyboard, inCredits || inFlashback
			|| (watchingWhileDead && OWInput.GetInputMode() == InputMode.None)
			|| TriggerSync.WorldObjects.QSBInflationTrigger.Current?.Cinematic == true);
		if (controls && keyboard != null)
		{
			if (RadioSettings.Muted && keyboard[CompanionKeys.Get(Key.CapsLock)].wasPressedThisFrame && now >= _muteReminderAt)
			{
				_muteReminderAt = now + 3;
				HUD.FinaleHud.RemindMuted();
			}
			if (keyboard[CompanionKeys.Get(Key.F9)].wasPressedThisFrame && !menuClosedThisFrame
				&& !CompanionSession.FinaleActive && !watchingWhileDead)
			{
				OpenMenu();
				controls = false;
			}
			else if (keyboard[CompanionKeys.Get(Key.F8)].wasPressedThisFrame)
			{
				RadioSettings.ToggleMuted();
			}
		}

		if (CompanionSession.Enabled) UpdatePrivateChannel(keyboard, controls);
		else if (_privateActive)
		{
			ResetChannelState();
			OnChannelChanged();
			if (!RadioSettings.Muted) RadioSettings.ToggleMuted();
		}

		UpdateCapture(now, deltaTime, keyboard, controls, inCredits, inFlashback, localTestOnly: _menuOpen);
		TickTestPlayback();
		UpdatePlaybacks(now);

		if (!_menuOpen || (!_testPlaying && RadioSettings.MonitorMode == MicMonitorMode.Off))
		{
			StopMonitor();
		}

		if (_menuOpen)
		{
			RadioSettings.TickPanel();
		}
		else if (inCredits || HUD.FinaleHud.Suppressed)
		{
			RadioSettings.HideHud();
		}
		else
		{
			RadioSettings.TickHud();
		}
	}

	private static bool IsConnected()
	{
		return QSBCore.IsInMultiplayer && NetworkClient.active && NetworkClient.connection != null
			&& CompanionSession.LocalId != 0;
	}

	private static bool CanUseShortcuts(Keyboard keyboard, bool relaxedInputMode)
	{
		if (keyboard == null || !Application.isFocused || CompanionSession.LocalId == 0)
		{
			return false;
		}

		if (QSB.TravelJournal.TravelJournalManager.IsOpen || OWTime.IsPaused() || OWInput.IsChangePending())
		{
			return false;
		}

		if (relaxedInputMode)
		{
			return !OWInput.IsInputMode(InputMode.KeyboardInput | InputMode.Rebinding);
		}

		return !OWInput.IsInputMode(InputMode.None | InputMode.Menu | InputMode.Map | InputMode.KeyboardInput
			| InputMode.Dialogue | InputMode.ShipComputer | InputMode.Rebinding);
	}

	#region Settings menu

	private static bool IsCloseMenuPressed(Keyboard keyboard)
	{
		if (keyboard != null && (keyboard[Key.Escape].wasPressedThisFrame
			|| keyboard[CompanionKeys.Get(Key.F9)].wasPressedThisFrame))
		{
			return true;
		}

		if (OWInput.IsNewlyPressed(InputLibrary.cancel, InputMode.All))
		{
			return true;
		}

		var gamepad = Gamepad.current;
		return gamepad != null && gamepad.buttonEast.wasPressedThisFrame;
	}

	private static void OpenMenu()
	{
		if (_menuOpen) return;

		_menuOpen = true;
		_savedCursorLock = Cursor.lockState;
		_savedCursorVisible = Cursor.visible;
		_hasSavedCursor = true;
		_savedSelectedObj = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
		Cursor.lockState = CursorLockMode.None;
		Cursor.visible = true;
		if (!_pauseLocked && QSBSceneManager.IsInUniverse && !OWTime.IsPaused())
		{
			try
			{
				var listener = Locator.GetPauseCommandListener();
				if (listener != null)
				{
					listener.AddPauseCommandLock();
					_pauseLocked = true;
				}
			}
			catch
			{
			}
		}

		var stack = OWInput.GetInputModeStack();
		var alreadyKeyboard = OWInput.IsInputMode(InputMode.KeyboardInput)
			|| (stack != null && stack.Length > 0 && stack[0] == InputMode.KeyboardInput);
		if (!alreadyKeyboard)
		{
			OWInput.ChangeInputMode(InputMode.KeyboardInput);
			_pushedInputMode = true;
		}

		OWUITheme.PlayOpenMenu();
		RadioSettings.HideHud();
		RadioSettings.ShowPanel();
	}

	private static void CloseMenuInternal(bool restoreInput, bool save)
	{
		var wasOpen = _menuOpen;
		if (_menuOpen)
		{
			_menuOpen = false;
			OWUITheme.PlayCloseMenu();
		}

		RadioSettings.SetMonitorMode(MicMonitorMode.Off);
		_instance?.ClearTestRecordingAndPlayback();
		_instance?.StopMonitor();
		RadioSettings.HidePanel();

		if (save) RadioSettings.Save();

		if (_pauseLocked)
		{
			_pauseLocked = false;
			try
			{
				Locator.GetPauseCommandListener()?.RemovePauseCommandLock();
			}
			catch
			{
			}
		}

		if (_pushedInputMode)
		{
			_pushedInputMode = false;
			if (restoreInput)
			{
				InputLibrary.cancel?.BlockNextRelease();
				InputLibrary.setDefaults?.BlockNextRelease();
				InputLibrary.cancel?.ConsumeInput();
				InputLibrary.escape?.ConsumeInput();
				var stack = OWInput.GetInputModeStack();
				var topIsKeyboard = OWInput.IsInputMode(InputMode.KeyboardInput)
					|| (stack != null && stack.Length > 0 && stack[0] == InputMode.KeyboardInput);
				if (topIsKeyboard)
				{
					OWInput.RestorePreviousInputs();
				}
			}
		}

		var savedSelected = _savedSelectedObj;
		_savedSelectedObj = null;
		if (restoreInput && savedSelected != null && savedSelected.activeInHierarchy && EventSystem.current != null)
		{
			EventSystem.current.SetSelectedGameObject(savedSelected);
		}

		if (_hasSavedCursor)
		{
			if (restoreInput)
			{
				Cursor.lockState = _savedCursorLock;
				Cursor.visible = _savedCursorVisible;
			}
			_hasSavedCursor = false;
		}
		else if (wasOpen && restoreInput)
		{
			Cursor.visible = false;
		}
	}

	#endregion

	#region Private channel

	private void UpdatePrivateChannel(Keyboard keyboard, bool controls)
	{
		var altKey = CompanionKeys.Get(Key.LeftAlt);
		var altPhysicallyDown = keyboard != null && keyboard[altKey].isPressed;
		if (!controls)
		{
			_altSuppressed = !Application.isFocused || altPhysicallyDown;
			_altDown = false;
			_altDownTime = 0f;
		}
		else if (altPhysicallyDown)
		{
			if (!_altDown)
			{
				_altDown = true;
				_altDownTime = _altSuppressed ? -1000f : Time.unscaledTime;
				_altSuppressed = false;
			}
		}
		else
		{
			_altSuppressed = false;
			if (_altDown)
			{
				var held = Time.unscaledTime - _altDownTime;
				_altDown = false;
				if (held >= 0f && held < AltTapSeconds)
				{
					_privateLocked = !_privateLocked;
				}
			}
		}

		var nowPrivate = _privateLocked || (controls && _altDown);
		if (nowPrivate != _privateActive)
		{
			_privateActive = nowPrivate;
			OnChannelChanged();
		}
	}

	private void OnChannelChanged()
	{
		ResetCaptureBuffers();
		VoiceCodec.Reset();
		_suppressUntil = Time.unscaledTime + .12f;
		if (_captureActive)
		{
			try { _readPos = Mathf.Max(0, Microphone.GetPosition(_activeDevice)); }
			catch (Exception) { ReleaseCapture(); }
		}
		ReleaseAllPlaybacks();
		_clientDedup.Clear();
		_clientRates.Clear();
		_lastSentAt = -1000f;
	}

	private void ResetChannelState()
	{
		_privateLocked = false;
		_privateActive = false;
		_altDown = false;
		_altSuppressed = false;
		_altDownTime = 0f;
	}

	#endregion

	#region Capture, preprocessing, VAD, monitor and transmit

	private void RefreshDevices(float now)
	{
		_nextDeviceRefresh = now + 0.5f;
		try { _devices = Microphone.devices ?? Array.Empty<string>(); }
		catch (Exception) { _devices = Array.Empty<string>(); }

		if (_devices.Length == 0) return;

		var configured = RadioSettings.DeviceName;
		if (!string.IsNullOrEmpty(configured) && Array.IndexOf(_devices, configured) < 0)
		{
			RadioSettings.SetDevice(string.Empty);
		}
	}

	private string ResolveDevice()
	{
		if (_devices.Length == 0) return null;
		var configured = RadioSettings.DeviceName;
		if (!string.IsNullOrEmpty(configured) && Array.IndexOf(_devices, configured) >= 0)
		{
			return configured;
		}
		return _devices[0];
	}

	private void UpdateCapture(float now, float deltaTime, Keyboard keyboard, bool controls, bool inCredits, bool inFlashback, bool localTestOnly)
	{
		var id = CompanionSession.LocalId;
		if (!Application.isFocused)
		{
			if (_captureActive) ReleaseCapture();
			return;
		}

		// Allow local capture inside settings panel even when muted or not in multiplayer,
		// so players can test their microphone and compare noise suppression before unmuting.
		if (!localTestOnly && (RadioSettings.Muted || !CompanionSession.CanContact(id, id)))
		{
			if (_captureActive) ReleaseCapture();
			return;
		}

		if (_captureActive)
		{
			var desired = ResolveDevice();
			if (desired == null || desired != _activeDevice)
			{
				ReleaseCapture();
			}
		}

		if (!_captureActive)
		{
			if (now < _nextMicAttempt)
			{
				_inputLevel = Mathf.MoveTowards(_inputLevel, 0f, deltaTime * 2f);
				return;
			}

			var device = ResolveDevice();
			if (device == null || !StartCapture(device, now))
			{
				_nextMicAttempt = now + 2f;
				_inputLevel = Mathf.MoveTowards(_inputLevel, 0f, deltaTime * 2f);
				return;
			}
		}

		if (!Microphone.IsRecording(_activeDevice))
		{
			if (now > _captureGraceUntil)
			{
				ReleaseCapture();
				_nextMicAttempt = now + 1.5f;
				_inputLevel = Mathf.MoveTowards(_inputLevel, 0f, deltaTime * 2f);
			}
			return;
		}

		ReadCapture(now, keyboard, controls, inCredits, inFlashback);
	}

	private bool StartCapture(string device, float now)
	{
		AudioClip clip = null;
		try
		{
			// Request 48 kHz so native AI denoisers (PureVox / DeepFilterNet3 / RNNoise) run at native rate.
			clip = Microphone.Start(device, true, 1, CaptureRate);
		}
		catch (Exception)
		{
			clip = null;
		}

		if (clip == null || clip.frequency <= 0 || clip.channels <= 0)
		{
			if (clip != null)
			{
				try { Microphone.End(device); } catch (Exception) { }
				Destroy(clip);
			}
			// Fallback to 16 kHz if an exotic driver rejects 48 kHz.
			try { clip = Microphone.Start(device, true, 1, VoicePlayback.SampleRate); }
			catch (Exception) { clip = null; }
		}

		if (clip == null || clip.frequency <= 0 || clip.channels <= 0)
		{
			if (clip != null)
			{
				try { Microphone.End(device); } catch (Exception) { }
				Destroy(clip);
			}
			return false;
		}

		_micClip = clip;
		_activeDevice = device;
		_clipChannels = clip.channels;
		_clipFreq = clip.frequency;
		_readPos = 0;
		ResetCaptureBuffers();
		_inputLevel = 0f;
		_captureActive = true;
		_captureGraceUntil = now + 0.5f;
		_nextMicAttempt = 0f;
		return true;
	}

	private void ReleaseCapture()
	{
		if (!_captureActive && _micClip == null && string.IsNullOrEmpty(_activeDevice))
		{
			return;
		}

		if (_captureActive) VoiceCodec.Reset();
		if (!string.IsNullOrEmpty(_activeDevice))
		{
			try { Microphone.End(_activeDevice); } catch (Exception) { }
		}

		_activeDevice = null;
		if (_micClip != null)
		{
			Destroy(_micClip);
			_micClip = null;
		}

		_captureActive = false;
		_clipChannels = 0;
		_clipFreq = 0;
		_readPos = 0;
		ResetCaptureBuffers();
		_inputLevel = 0f;
		_voiceNoiseLevel = 0f;
	}

	private void ResetCaptureBuffers()
	{
		_resampleSource.Clear();
		_resamplePhase = 0;
		ResetVoiceTracking();
		_captureContext = default;
		_inputProcessor?.Reset();
		_currentThreshold = _inputProcessor?.CurrentThreshold ?? 0.009f;
	}

	private void ReadCapture(float now, Keyboard keyboard, bool controls, bool inCredits, bool inFlashback)
	{
		if (_micClip == null || !_captureActive) return;

		var clipSamples = _micClip.samples;
		if (clipSamples <= 0) return;

		int pos;
		try { pos = Microphone.GetPosition(_activeDevice); }
		catch (Exception) { return; }

		if (pos < 0) return;
		if (pos >= clipSamples) pos %= clipSamples;

		var available = pos - _readPos;
		if (available < 0) available += clipSamples;
		if (available <= 0) return;
		if (available >= clipSamples) available = clipSamples - 1;

		var maxRead = Mathf.Max(_clipFreq / 5, VoiceInputProcessor.Hop48k);
		if (available > maxRead)
		{
			var skip = available - maxRead;
			_readPos = (_readPos + skip) % clipSamples;
			available = maxRead;
		}

		// Frame callbacks run synchronously for both segments of this microphone read.
		_captureContext = (now, keyboard, controls, inCredits || inFlashback);
		var first = Mathf.Min(available, clipSamples - _readPos);
		ReadClipSegment(_readPos, first);
		var rest = available - first;
		if (rest > 0)
		{
			ReadClipSegment(0, rest);
		}

		_readPos = (_readPos + available) % clipSamples;
	}

	private void ReadClipSegment(int offset, int count)
	{
		if (count <= 0) return;
		var channels = _clipChannels;
		if (channels <= 0) return;

		var data = new float[count * channels];
		bool read;
		try { read = _micClip.GetData(data, offset); }
		catch (Exception) { read = false; }
		if (!read) return;

		if (channels == 1 && _clipFreq == CaptureRate)
		{
			for (var i = 0; i < count; i++)
			{
				PushSample48k(data[i]);
			}
			return;
		}

		for (var i = 0; i < count; i++)
		{
			float mono;
			if (channels == 1)
			{
				mono = data[i];
			}
			else
			{
				var sum = 0f;
				var baseIndex = i * channels;
				for (var c = 0; c < channels; c++) sum += data[baseIndex + c];
				mono = sum / channels;
			}

			if (_clipFreq == CaptureRate)
			{
				PushSample48k(mono);
			}
			else
			{
				_resampleSource.Add(mono);
			}
		}

		if (_clipFreq != CaptureRate)
		{
			DrainResamplerTo48k();
		}
	}

	private void DrainResamplerTo48k()
	{
		var step = (double)_clipFreq / CaptureRate;
		while (_resamplePhase + 1.0 < _resampleSource.Count)
		{
			var index = (int)_resamplePhase;
			var frac = (float)(_resamplePhase - index);
			var a = _resampleSource[index];
			var b = _resampleSource[index + 1];
			PushSample48k(a + (b - a) * frac);
			_resamplePhase += step;
		}

		var drop = (int)_resamplePhase;
		if (drop > 0)
		{
			drop = Mathf.Min(drop, _resampleSource.Count);
			_resampleSource.RemoveRange(0, drop);
			_resamplePhase -= drop;
		}
	}

	private void PushSample48k(float sample)
	{
		if (_testRecording && _testRecordBuffer48k != null)
		{
			if (_testRecordCount < MaxTestRecordSamples)
			{
				_testRecordBuffer48k[_testRecordCount++] = sample;
			}
			if (_testRecordCount >= MaxTestRecordSamples)
			{
				_testRecording = false;
				_pendingAutoPlayTest = true;
			}
		}

		if (_inputProcessor == null || _testProcessing) return;
		_inputProcessor.PushSample48k(
			sample,
			RadioSettings.Gain,
			RadioSettings.Threshold,
			RadioSettings.AutoGain,
			_onProcessedFrame,
			_readReferenceFrame);
	}

	private bool _wasPtt;
	private int _pttTailFramesLeft;

	private void ReleaseReferenceTap()
	{
		if (_listenerTap != null)
		{
			_listenerTap.Configure(_referenceBuffer, false, AudioSettings.outputSampleRate);
		}
		_tappedListener = null;
		_listenerTap = null;
		_referenceBuffer?.Reset();
	}

	private void UpdateReferenceListenerTap(bool active)
	{
		if (!active)
		{
			if (_listenerTap != null)
			{
				_listenerTap.Configure(_referenceBuffer, false, AudioSettings.outputSampleRate);
			}
			return;
		}

		var currentListener = _tappedListener;
		if (currentListener == null || !currentListener.isActiveAndEnabled)
		{
			AudioListener activeListener = null;
			var listeners = FindObjectsOfType<AudioListener>();
			for (var i = 0; i < listeners.Length; i++)
			{
				if (listeners[i] != null && listeners[i].isActiveAndEnabled)
				{
					activeListener = listeners[i];
					break;
				}
			}
			if (activeListener != null && activeListener != _tappedListener)
			{
				if (_listenerTap != null)
				{
					_listenerTap.Configure(_referenceBuffer, false, AudioSettings.outputSampleRate);
				}
				_tappedListener = activeListener;
				_listenerTap = activeListener.GetComponent<VoiceAudioListenerTap>()
					?? activeListener.gameObject.AddComponent<VoiceAudioListenerTap>();
				_referenceBuffer.Reset();
			}
		}

		if (_listenerTap != null)
		{
			_listenerTap.Configure(_referenceBuffer, true, AudioSettings.outputSampleRate);
		}
	}

	private void OnProcessedFrame16k(float[] frame, bool speechDetected, float postRms)
	{
		var (now, keyboard, controls, relaxed) = _captureContext;
		_inputLevel = _inputProcessor.InputLevel;
		_currentThreshold = _inputProcessor.CurrentThreshold;

		var muted = RadioSettings.Muted;
		if (_menuOpen && !_testRecording && !_testPlaying && !_testProcessing)
		{
			var mon = RadioSettings.MonitorMode;
			if (mon == MicMonitorMode.Denoised)
			{
				var pb = EnsureMonitorPlayback();
				if (pb != null)
				{
					_monitorActive = true;
					pb.PushLocalMonitorFrame(frame, RadioSettings.Volume);
				}
			}
			else if (mon == MicMonitorMode.Raw && _inputProcessor != null)
			{
				var pb = EnsureMonitorPlayback();
				if (pb != null)
				{
					_monitorActive = true;
					pb.PushLocalMonitorFrame(_inputProcessor.LatestRawFrame16k, RadioSettings.Volume);
				}
			}
		}

		// Never transmit over the network or alert Anglerfish while testing inside settings or disconnected.
		if (_menuOpen || !_connected)
		{
			ResetVoiceTracking();
			return;
		}

		var ptt = controls && keyboard != null && keyboard[CompanionKeys.Get(Key.CapsLock)].isPressed;

		// Allow speaking during Gameplay, Spectating/Dead, Flashback rewind, and End Credits!
		var inputBlocked = relaxed
			? OWInput.IsInputMode(InputMode.KeyboardInput | InputMode.Rebinding)
			: OWInput.IsInputMode(InputMode.KeyboardInput | InputMode.Menu);
		var autoVad = !RadioSettings.PushOnly && !_menuOpen && Application.isFocused
			&& !OWTime.IsPaused()
			&& !inputBlocked
			&& !QSB.TravelJournal.TravelJournalManager.IsOpen;

		// Record local speech loudness for the Dark Bramble unsuited Anglerfish mechanic
		// only when actually transmitting voice (respecting mute, pause, and PTT mode).
		if (!muted && !OWTime.IsPaused() && (ptt || (autoVad && speechDetected)))
		{
			_voiceNoiseLevel = Mathf.Max(_voiceNoiseLevel * 0.65f, postRms);
			_lastVoiceNoiseAt = now;
		}

		if (muted || RadioEnvironment.IsCutOff(CompanionSession.LocalId) || now < _suppressUntil || (!controls && _altSuppressed))
		{
			ResetVoiceTracking();
			return;
		}

		if (ptt)
		{
			if (!_wasPtt)
			{
				// Drop stale pre-PTT VAD prebuffer so releasing PTT never replays earlier audio.
				_prebufferCount = 0;
				_prebufferHead = 0;
			}
			_wasPtt = true;
			_pttTailFramesLeft = 2; // Drain ~40 ms 16 kHz pipeline tail on key release.
			SendFrame(frame, now);
			return;
		}

		if (_wasPtt)
		{
			_wasPtt = false;
		}

		if (!controls || OWTime.IsPaused() || QSB.TravelJournal.TravelJournalManager.IsOpen)
		{
			ResetVoiceTracking();
			return;
		}

		if (_pttTailFramesLeft > 0)
		{
			_pttTailFramesLeft--;
			SendFrame(frame, now);
			return;
		}

		if (!autoVad)
		{
			ResetVoiceTracking();
			return;
		}

		if (speechDetected)
		{
			if (!_voiceActive) StartVoice(now);
			_tailFramesLeft = TailFrames;
			SendFrame(frame, now);
			return;
		}

		if (_voiceActive)
		{
			if (_tailFramesLeft > 0)
			{
				_tailFramesLeft--;
				SendFrame(frame, now);
				if (_tailFramesLeft == 0) _voiceActive = false;
			}
			else
			{
				_voiceActive = false;
			}
			return;
		}

		AddPrebufferFrame(frame);
	}

	private VoicePlayback EnsureMonitorPlayback()
	{
		if (_monitorPlayback != null) return _monitorPlayback;
		var go = new GameObject("QSB_RadioMicMonitor", typeof(AudioSource));
		go.transform.SetParent(transform, false);
		_monitorPlayback = go.AddComponent<VoicePlayback>();
		_monitorPlayback.Init(0u, false);
		return _monitorPlayback;
	}

	private void StopMonitor()
	{
		if (!_monitorActive) return;
		_monitorActive = false;
		if (_monitorPlayback != null) _monitorPlayback.StopAndClear();
	}

	private void ReleaseMonitor()
	{
		ClearTestRecordingAndPlayback();
		_monitorActive = false;
		if (_monitorPlayback != null)
		{
			_monitorPlayback.ReleaseNow();
			Destroy(_monitorPlayback.gameObject);
			_monitorPlayback = null;
		}
	}

	private void StartRecordTest()
	{
		StopRecordedPlaybackInternal();
		StopMonitor();
		_pendingAutoPlayTest = false;
		_testRecordBuffer48k ??= new float[MaxTestRecordSamples];
		_testRecordCount = 0;
		_testRecording = true;
	}

	private void FinishRecordTest(bool autoPlay)
	{
		_testRecording = false;
		_pendingAutoPlayTest = false;
		if (autoPlay && _testRecordCount >= CaptureRate / 4)
		{
			StartRecordedPlayback(raw: false);
		}
	}

	private void StartRecordedPlayback(bool raw)
	{
		if (_testRecordBuffer48k == null || _testRecordCount < CaptureRate / 4) return;
		StopMonitor();

		var count = _testRecordCount;
		var snapshot = new float[count];
		Array.Copy(_testRecordBuffer48k, 0, snapshot, 0, count);
		var mode = RadioSettings.Denoiser;
		var gain = RadioSettings.Gain;
		var threshold = RadioSettings.Threshold;
		var autoGain = RadioSettings.AutoGain;

		var gen = ++_testProcessGen;
		lock (_testProcessLock)
		{
			_testProcessResult = null;
			_testProcessResultGen = -1;
		}

		_pendingAutoPlayTest = false;
		_testProcessing = true;
		_testPlaying = false;
		_testPlaybackCursor = 0;
		_testPlaybackBuffer16k = null;
		_testPlayingRaw = raw;

		Task.Run(() =>
		{
			float[] processed;
			try
			{
				lock (OfflineProcessing)
				{
					if (gen != _testProcessGen) return;
					processed = VoiceInputProcessor.ProcessRecordingOffline(
						snapshot, count, mode, gain, threshold, autoGain,
						bypassAll: raw, cancelled: () => gen != _testProcessGen);
				}
			}
			catch (Exception)
			{
				processed = Array.Empty<float>();
			}

			lock (_testProcessLock)
			{
				if (gen == _testProcessGen)
				{
					_testProcessResult = processed;
					_testProcessResultRaw = raw;
					_testProcessResultGen = gen;
				}
			}
		});
	}

	private void TickTestPlayback()
	{
		if (_pendingAutoPlayTest)
		{
			_pendingAutoPlayTest = false;
			if (_menuOpen && !_testRecording && _testRecordCount >= CaptureRate / 4)
			{
				StartRecordedPlayback(raw: false);
			}
		}

		if (_testProcessing)
		{
			float[] ready = null;
			var readyRaw = false;
			var completed = false;
			lock (_testProcessLock)
			{
				if (_testProcessResultGen == _testProcessGen)
				{
					ready = _testProcessResult;
					readyRaw = _testProcessResultRaw;
					_testProcessResult = null;
					completed = true;
				}
			}

			if (completed)
			{
				_testProcessing = false;
				if (_menuOpen && !_testRecording && ready != null && ready.Length >= FrameSamples)
				{
					_testPlaybackBuffer16k = ready;
					_testPlaybackCursor = 0;
					_testPlayingRaw = readyRaw;
					_testPlaying = true;
				}
			}
		}

		if (!_testPlaying || _testPlaybackBuffer16k == null) return;
		var pb = EnsureMonitorPlayback();
		if (pb == null)
		{
			StopRecordedPlaybackInternal();
			return;
		}

		// Keep ~100 ms (5 frames = 1600 samples) buffered smoothly in the monitor ring.
		while (_testPlaybackCursor < _testPlaybackBuffer16k.Length && pb.MonitorBufferedSamples < 1600)
		{
			var remain = _testPlaybackBuffer16k.Length - _testPlaybackCursor;
			var take = Mathf.Min(FrameSamples, remain);
			Array.Copy(_testPlaybackBuffer16k, _testPlaybackCursor, _testPlaybackFrame, 0, take);
			if (take < FrameSamples)
			{
				Array.Clear(_testPlaybackFrame, take, FrameSamples - take);
			}
			_monitorActive = true;
			pb.PushLocalMonitorFrame(_testPlaybackFrame, RadioSettings.Volume);
			_testPlaybackCursor += take;
		}

		if (_testPlaybackCursor >= _testPlaybackBuffer16k.Length && pb.IsMonitorRingEmpty)
		{
			StopRecordedPlaybackInternal();
		}
	}

	private void StopRecordedPlaybackInternal()
	{
		_testProcessGen++;
		lock (_testProcessLock)
		{
			_testProcessResult = null;
			_testProcessResultGen = -1;
		}
		_pendingAutoPlayTest = false;
		_testProcessing = false;
		_testPlaying = false;
		_testPlaybackCursor = 0;
		_testPlaybackBuffer16k = null;
		if (RadioSettings.MonitorMode == MicMonitorMode.Off)
		{
			StopMonitor();
		}
	}

	private void ClearTestRecordingAndPlayback()
	{
		_testProcessGen++;
		lock (_testProcessLock)
		{
			_testProcessResult = null;
			_testProcessResultGen = -1;
		}
		_testRecording = false;
		_pendingAutoPlayTest = false;
		_testProcessing = false;
		_testRecordCount = 0;
		_testRecordBuffer48k = null;
		_testPlaying = false;
		_testPlaybackCursor = 0;
		_testPlaybackBuffer16k = null;
	}

	private void AddPrebufferFrame(float[] frame)
	{
		var slot = _prebuffer[_prebufferHead];
		if (slot == null)
		{
			slot = new float[FrameSamples];
			_prebuffer[_prebufferHead] = slot;
		}

		Array.Copy(frame, slot, FrameSamples);
		_prebufferHead = (_prebufferHead + 1) % PrebufferFrames;
		if (_prebufferCount < PrebufferFrames) _prebufferCount++;
	}

	private void StartVoice(float now)
	{
		var start = (_prebufferHead - _prebufferCount + PrebufferFrames) % PrebufferFrames;
		for (var i = 0; i < _prebufferCount; i++)
		{
			var slot = _prebuffer[(start + i) % PrebufferFrames];
			if (slot != null) SendFrame(slot, now);
		}

		_prebufferCount = 0;
		_prebufferHead = 0;
		_voiceActive = true;
		_tailFramesLeft = TailFrames;
	}

	private void ResetVoiceTracking()
	{
		_prebufferCount = 0;
		_prebufferHead = 0;
		_voiceActive = false;
		_tailFramesLeft = 0;
		_wasPtt = false;
		_pttTailFramesLeft = 0;
	}

	private void RefillSendBudget(float now)
	{
		var delta = now - _lastBudgetTime;
		if (delta < 0f || delta > 0.5f) delta = 0.02f;
		_lastBudgetTime = now;
		_sendBudget = Mathf.Min(RateCapacity, _sendBudget + delta * RatePerSecond);
	}

	private void SendFrame(float[] frame, float now)
	{
		if (!NetworkClient.active || NetworkClient.connection == null) return;

		RefillSendBudget(now);
		if (_sendBudget < 1f) return;

		byte[] payload;
		try { payload = VoiceCodec.Encode(frame); }
		catch (Exception) { return; }

		if (payload == null || payload.Length == 0 || payload.Length > VoicePlayback.MaxPayloadBytes) return;

		_sendBudget -= 1f;
		var sequence = _sendSeq;
		_sendSeq = unchecked((ushort)(_sendSeq + 1));
		NetworkClient.Send(new RadioVoiceUpload
		{
			Sequence = sequence,
			Private = _privateActive,
			Payload = payload
		}, Channels.Unreliable);
		_lastSentAt = now;
	}

	#endregion

	#region Mirror relay and playback

	private static bool ValidPayload(byte[] payload) =>
		payload != null && payload.Length > 0 && payload.Length <= VoicePlayback.MaxPayloadBytes;

	private static void OnServerUpload(NetworkConnectionToClient conn, RadioVoiceUpload message)
	{
		if (!NetworkServer.active || conn == null || conn.identity == null) return;

		var sender = conn.identity.netId;
		if (sender == 0 || !ValidPayload(message.Payload)) return;
		if (!AllowRate(_hostRates, sender) || !AcceptSequence(_hostDedup, sender, message.Sequence)) return;

		foreach (var pair in NetworkServer.connections)
		{
			var target = pair.Value;
			if (target == null || target == conn || target.identity == null) continue;

			var listener = target.identity.netId;
			if (listener == 0 || listener == sender) continue;

			if (!RadioEnvironment.Evaluate(sender, listener, message.Private).Allowed) continue;

			target.Send(new RadioVoiceRelay
			{
				Sender = sender,
				Sequence = message.Sequence,
				Private = message.Private,
				Payload = message.Payload
			}, Channels.Unreliable);
		}
	}

	private static void OnClientRelay(RadioVoiceRelay message)
	{
		if (!NetworkClient.active) return;

		var localId = CompanionSession.LocalId;
		var sender = message.Sender;
		if (localId == 0 || sender == 0 || sender == localId || !ValidPayload(message.Payload)) return;
		if (!AllowRate(_clientRates, sender) || !AcceptSequence(_clientDedup, sender, message.Sequence)) return;
		if (!RadioEnvironment.IsVoiceScene(QSBSceneManager.CurrentScene)
			|| message.Private != (_instance != null && _instance._privateActive)) return;
		if (RadioSettings.IsPlayerSilent(sender)) return;
		if (!RadioEnvironment.Evaluate(sender, localId, message.Private).Allowed) return;

		var playback = GetOrCreatePlayback(sender, message.Private);
		if (playback == null) return;

		var now = Time.unscaledTime;
		playback.Enqueue(message.Sequence, message.Payload, now);
		if (!message.Private) _lastSpoke[sender] = now;
	}

	private static VoicePlayback GetOrCreatePlayback(uint sender, bool privateChannel)
	{
		if (_playbacks.TryGetValue(sender, out var existing) && existing != null)
		{
			if (existing.PrivateChannel == privateChannel) return existing;
			existing.ReleaseNow();
			Destroy(existing.gameObject);
			_playbacks.Remove(sender);
		}

		if (_instance == null) return null;

		var go = new GameObject("QSB_RadioVoice", typeof(AudioSource));
		go.transform.SetParent(_instance.transform, false);
		var playback = go.AddComponent<VoicePlayback>();
		playback.Init(sender, privateChannel);
		_playbacks[sender] = playback;
		return playback;
	}

	private void UpdatePlaybacks(float now)
	{
		if (_playbacks.Count == 0) return;

		var localId = CompanionSession.LocalId;
		if (localId == 0) return;

		var masterVolume = RadioSettings.Volume;
		var effectStrength = RadioSettings.EffectStrength;
		List<uint> remove = null;
		foreach (var pair in _playbacks)
		{
			var sender = pair.Key;
			var playback = pair.Value;
			if (playback == null)
			{
				(remove ??= new List<uint>()).Add(sender);
				continue;
			}

			if (!QSBPlayerManager.PlayerExists(sender) || RadioSettings.IsPlayerSilent(sender)
				|| playback.PrivateChannel != _privateActive)
			{
				playback.ReleaseNow();
				Destroy(playback.gameObject);
				(remove ??= new List<uint>()).Add(sender);
				continue;
			}

			var path = RadioEnvironment.Evaluate(sender, localId, playback.PrivateChannel);
			if (!path.Allowed)
			{
				playback.StopAndClear();
				continue;
			}

			playback.SetPath(path, masterVolume * RadioSettings.PlayerGain(sender), effectStrength, GetPlayerPosition(sender));
			playback.Tick(now);
		}

		if (remove != null)
		{
			foreach (var id in remove) _playbacks.Remove(id);
		}
	}

	private static Vector3 GetPlayerPosition(uint playerId)
	{
		if (!QSBPlayerManager.PlayerExists(playerId)) return Vector3.zero;
		var player = QSBPlayerManager.GetPlayer(playerId);
		if (player == null) return Vector3.zero;
		if (player.Camera != null) return player.Camera.transform.position;
		if (player.Body != null) return player.Body.transform.position;
		return player.TransformSync != null ? player.TransformSync.transform.position : Vector3.zero;
	}

	private static void ReleaseAllPlaybacks()
	{
		foreach (var playback in _playbacks.Values)
		{
			if (playback != null)
			{
				playback.ReleaseNow();
				Destroy(playback.gameObject);
			}
		}
		_playbacks.Clear();
	}

	private static void OnRemovePlayer(PlayerInfo player)
	{
		if (player == null) return;
		var id = player.PlayerId;
		RadioSettings.RemovePlayer(id, player.Name);
		_lastSpoke.Remove(id);
		_hostDedup.Remove(id);
		_hostRates.Remove(id);
		_clientDedup.Remove(id);
		_clientRates.Remove(id);
		if (_playbacks.TryGetValue(id, out var playback))
		{
			if (playback != null)
			{
				playback.ReleaseNow();
				Destroy(playback.gameObject);
			}
			_playbacks.Remove(id);
		}
	}

	private static bool AllowRate(Dictionary<uint, TokenBucket> buckets, uint id)
	{
		var now = Time.unscaledTime;
		if (!buckets.TryGetValue(id, out var bucket))
		{
			bucket = new TokenBucket { Tokens = RateCapacity, LastTime = now };
			buckets[id] = bucket;
		}

		var delta = Mathf.Clamp(now - bucket.LastTime, 0f, 0.25f);
		bucket.LastTime = now;
		bucket.Tokens = Mathf.Min(RateCapacity, bucket.Tokens + delta * RatePerSecond);
		if (bucket.Tokens < 1f) return false;
		bucket.Tokens -= 1f;
		return true;
	}

	private static bool AcceptSequence(Dictionary<uint, SequenceWindow> windows, uint id, ushort sequence)
	{
		if (!windows.TryGetValue(id, out var window))
		{
			window = new SequenceWindow();
			windows[id] = window;
		}
		return window.Accept(sequence);
	}

	private sealed class TokenBucket
	{
		public float Tokens;
		public float LastTime;
	}

	private sealed class SequenceWindow
	{
		private bool _initialized;
		private ushort _newest;
		private ulong _seen;

		public bool Accept(ushort sequence)
		{
			if (!_initialized)
			{
				_initialized = true;
				_newest = sequence;
				_seen = 1UL;
				return true;
			}

			var diff = unchecked((short)(sequence - _newest));
			if (diff > 0)
			{
				_seen = diff >= 64 ? 1UL : (_seen << diff) | 1UL;
				_newest = sequence;
				return true;
			}

			var back = -diff;
			if (back >= 64) return false;
			var bit = 1UL << back;
			if ((_seen & bit) != 0UL) return false;
			_seen |= bit;
			return true;
		}
	}

	#endregion
}
