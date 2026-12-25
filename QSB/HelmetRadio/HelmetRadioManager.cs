using Mirror;
using QSB.Companion;
using QSB.Inputs;
using QSB.Player;
using QSB.Spectate;
using QSB.UI;
using QSB.Utility;
using System;
using System.Collections.Generic;
using UnityEngine;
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
/// Real-time helmet radio: 16 kHz mono capture in 320-sample frames, adaptive VAD with a
/// 200 ms pre-buffer and 400 ms tail, CapsLock push-to-talk, LeftAlt private channel,
/// host-side routed relays, and local playback through <see cref="VoicePlayback"/>.
/// </summary>
public class HelmetRadioManager : MonoBehaviour, IAddComponentOnStart
{
	private const int SampleRate = VoicePlayback.SampleRate;
	private const int FrameSamples = VoicePlayback.FrameSamples;
	private const int PrebufferFrames = 10; // 200 ms at 20 ms per frame
	private const int TailFrames = 20; // 400 ms
	private const float AltTapSeconds = 0.25f;
	private const float RateCapacity = 60f;
	private const float RatePerSecond = 55f;
	private const float SpeakingIndicatorSeconds = 0.08f;

	private static HelmetRadioManager _instance;
	private static bool _playerHook;
	private static bool _menuOpen;
	private static bool _hasSavedCursor;
	private static CursorLockMode _savedCursorLock;
	private static bool _savedCursorVisible;
	private static bool _hasSavedInput;
	private static InputMode _savedInputMode;
	private static bool _pauseLocked;
	private static readonly Dictionary<uint, float> _lastSpoke = new();
	private static readonly Dictionary<uint, VoicePlayback> _playbacks = new();
	private static readonly Dictionary<uint, SequenceWindow> _hostDedup = new();
	private static readonly Dictionary<uint, TokenBucket> _hostRates = new();
	private static readonly Dictionary<uint, SequenceWindow> _clientDedup = new();
	private static readonly Dictionary<uint, TokenBucket> _clientRates = new();

	// Capture state (main thread only).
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
	private readonly float[] _frameBuffer = new float[FrameSamples];
	private int _frameFill;
	private readonly float[][] _prebuffer = new float[PrebufferFrames][];
	private int _prebufferHead;
	private int _prebufferCount;
	private bool _voiceActive;
	private int _tailFramesLeft;
	private float _noiseFloor = 0.003f;
	private float _currentThreshold = 0.0105f;
	private float _inputLevel;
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

	public static bool MenuOpen => _menuOpen;
	public static bool RadioAvailable => _instance != null && _instance._connected;
	public static bool PrivateChannel => _instance != null && _instance._privateActive;
	public static bool Transmitting => _instance != null && Time.unscaledTime - _instance._lastSentAt < SpeakingIndicatorSeconds;
	public static bool Capturing => _instance != null && _instance._captureActive;
	public static float InputLevel => _instance != null ? _instance._inputLevel : 0f;
	public static float CurrentThreshold => _instance != null ? _instance._currentThreshold : 0f;
	public static string[] Devices => _instance != null ? _instance._devices : Array.Empty<string>();

	/// <summary>
	/// Time.unscaledTime of the most recently received public voice packet from this sender,
	/// or negative infinity if that player has not been heard on the public channel.
	/// </summary>
	public static float LastSpoke(uint id)
	{
		return id != 0 && _lastSpoke.TryGetValue(id, out var time) ? time : float.NegativeInfinity;
	}

	/// <summary>Registers Mirror handlers for the radio. Safe to call again for each session.</summary>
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
	}

	/// <summary>Releases every radio resource: microphone, playback sources, buffers and timers.</summary>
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

		ReleaseAllPlaybacks();
		_lastSpoke.Clear();
		_hostDedup.Clear();
		_hostRates.Clear();
		_clientDedup.Clear();
		_clientRates.Clear();

		if (_instance != null)
		{
			_instance.ReleaseCapture();
			_instance._connected = false;
			_instance._sendSeq = 0;
			_instance._sendBudget = RateCapacity;
			_instance._lastBudgetTime = Time.unscaledTime;
			_instance._lastSentAt = -1000f;
			_instance._noiseFloor = 0.003f;
			_instance._currentThreshold = 0.0105f;
			_instance._inputLevel = 0f;
			_instance.ResetChannelState();
			_instance.ResetCaptureBuffers();
		}

		RadioSettings.Save();
	}

	public static void CloseSettings()
	{
		CloseMenuInternal(true, true);
	}

	private void Awake()
	{
		_instance = this;
		RadioSettings.EnsureLoaded();
	}

	private void OnDestroy()
	{
		ReleaseCapture();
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
		if (_instance == this)
		{
			_instance = null;
		}
	}

	private void OnApplicationQuit()
	{
		ReleaseCapture();
		RadioSettings.Save();
	}

	private void OnApplicationFocus(bool focus)
	{
		if (!focus)
		{
			ReleaseCapture();
			_altDown = false;
			_altSuppressed = true;
			_altDownTime = 0f;
		}
	}

	private void Update()
	{
		RadioSettings.EnsureLoaded();
		var keyboard = Keyboard.current;
		var now = Time.unscaledTime;
		var deltaTime = Time.unscaledDeltaTime;
		var connected = IsConnected() && QSBSceneManager.IsInUniverse;

		if (connected != _connected)
		{
			_connected = connected;
			if (!connected)
			{
				CloseMenuInternal(true, true);
				RadioSettings.HideHud();
				ReleaseAllPlaybacks();
				ResetChannelState();
				ResetCaptureBuffers();
				ReleaseCapture();
				_inputLevel = 0f;
			}
		}

		if (!connected)
		{
			RadioSettings.HideHud();
			ReleaseCapture();
			_inputLevel = Mathf.MoveTowards(_inputLevel, 0f, deltaTime * 2f);
			return;
		}

		if (!RadioSettings.Muted && now >= _nextDeviceRefresh)
		{
			RefreshDevices(now);
		}

		var menuClosedThisFrame = false;
		if (_menuOpen)
		{
			var closePressed = CompanionSession.FinaleActive || keyboard != null
				&& (keyboard[Key.Escape].wasPressedThisFrame
					|| keyboard[CompanionKeys.Get(Key.F9)].wasPressedThisFrame);
			if (closePressed)
			{
				CloseMenuInternal(true, true);
				menuClosedThisFrame = true;
			}
		}

		var controls = !_menuOpen && CanUseShortcuts(keyboard);
		if (controls && keyboard != null)
		{
			if (keyboard[CompanionKeys.Get(Key.F9)].wasPressedThisFrame && !menuClosedThisFrame && !CompanionSession.FinaleActive)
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
			// Never fall back to broadcasting a private conversation.
			if (!RadioSettings.Muted) RadioSettings.ToggleMuted();
		}
		UpdateCapture(now, deltaTime, keyboard, controls);
		UpdatePlaybacks(now);

		if (_menuOpen)
		{
			RadioSettings.TickPanel();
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

	private static bool CanUseShortcuts(Keyboard keyboard)
	{
		if (keyboard == null || !Application.isFocused || CompanionSession.LocalId == 0)
		{
			return false;
		}

		if (QSB.TravelJournal.TravelJournalManager.IsOpen || OWTime.IsPaused() || OWInput.IsChangePending())
		{
			return false;
		}

		return !OWInput.IsInputMode(InputMode.None | InputMode.Menu | InputMode.Map | InputMode.KeyboardInput
			| InputMode.Dialogue | InputMode.ShipComputer | InputMode.Rebinding);
	}

	private static bool Spectating()
	{
		var spectate = SpectateManager.Instance;
		return spectate != null && spectate.IsSpectating;
	}

	#region Settings menu

	private static void OpenMenu()
	{
		if (_menuOpen)
		{
			return;
		}

		_menuOpen = true;
		_savedCursorLock = Cursor.lockState;
		_savedCursorVisible = Cursor.visible;
		_hasSavedCursor = true;
		_savedInputMode = OWInput.GetInputMode();
		_hasSavedInput = true;
		Cursor.lockState = CursorLockMode.None;
		Cursor.visible = true;
		if (!_pauseLocked)
		{
			try
			{
				Locator.GetPauseCommandListener()?.AddPauseCommandLock();
				_pauseLocked = true;
			}
			catch
			{
			}
		}
		if (!OWInput.IsInputMode(InputMode.KeyboardInput))
		{
			OWInput.ChangeInputMode(InputMode.KeyboardInput);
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

		RadioSettings.HidePanel();

		if (save)
		{
			RadioSettings.Save();
		}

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

		if (_hasSavedInput)
		{
			if (restoreInput)
			{
				OWInput.ChangeInputMode(_savedInputMode);
			}

			_hasSavedInput = false;
		}

		if (_hasSavedCursor)
		{
			Cursor.lockState = _savedCursorLock;
			Cursor.visible = _savedCursorVisible;
			_hasSavedCursor = false;
		}
		else if (wasOpen)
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
		VoiceCodec.Reset();
		_suppressUntil = Time.unscaledTime + .12f;
		if (_captureActive)
		{
			try { _readPos = Mathf.Max(0, Microphone.GetPosition(_activeDevice)); }
			catch (Exception) { ReleaseCapture(); }
		}
		ReleaseAllPlaybacks();
		ResetCaptureBuffers();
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

	#region Capture, VAD and transmit

	private void RefreshDevices(float now)
	{
		_nextDeviceRefresh = now + 0.5f;
		try
		{
			_devices = Microphone.devices ?? Array.Empty<string>();
		}
		catch (Exception)
		{
			_devices = Array.Empty<string>();
		}

		if (_devices.Length == 0)
		{
			return;
		}

		var configured = RadioSettings.DeviceName;
		if (!string.IsNullOrEmpty(configured) && Array.IndexOf(_devices, configured) < 0)
		{
			RadioSettings.SetDevice(string.Empty);
		}
	}

	private string ResolveDevice()
	{
		if (_devices.Length == 0)
		{
			return null;
		}

		var configured = RadioSettings.DeviceName;
		if (!string.IsNullOrEmpty(configured) && Array.IndexOf(_devices, configured) >= 0)
		{
			return configured;
		}

		return _devices[0];
	}

	private void UpdateCapture(float now, float deltaTime, Keyboard keyboard, bool controls)
	{
		var id = CompanionSession.LocalId;
		if (!Application.isFocused || RadioSettings.Muted || RadioEnvironment.IsCutOff(id)
			|| !CompanionSession.CanContact(id, id))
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

		ReadCapture(now, deltaTime, keyboard, controls);
	}

	private bool StartCapture(string device, float now)
	{
		AudioClip clip;
		try
		{
			clip = Microphone.Start(device, true, 1, SampleRate);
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

			return false;
		}

		_micClip = clip;
		_activeDevice = device;
		_clipChannels = clip.channels;
		_clipFreq = clip.frequency;
		_readPos = 0;
		_frameFill = 0;
		_resampleSource.Clear();
		_resamplePhase = 0;
		_prebufferCount = 0;
		_prebufferHead = 0;
		_voiceActive = false;
		_tailFramesLeft = 0;
		_inputLevel = 0f;
		_captureActive = true;
		_captureGraceUntil = now + 0.5f;
		_nextMicAttempt = 0f;
		return true;
	}

	private void ReleaseCapture()
	{
		if (_captureActive) VoiceCodec.Reset();
		if (!string.IsNullOrEmpty(_activeDevice))
		{
			try
			{
				// IsRecording can still be false during startup on a slow device.
				Microphone.End(_activeDevice);
			}
			catch (Exception)
			{
				// Releasing a device that disappeared must never throw into the game loop.
			}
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
		_frameFill = 0;
		_resampleSource.Clear();
		_resamplePhase = 0;
		_prebufferCount = 0;
		_prebufferHead = 0;
		_voiceActive = false;
		_tailFramesLeft = 0;
		_inputLevel = 0f;
	}

	private void ResetCaptureBuffers()
	{
		_frameFill = 0;
		_resampleSource.Clear();
		_resamplePhase = 0;
		_prebufferCount = 0;
		_prebufferHead = 0;
		_voiceActive = false;
		_tailFramesLeft = 0;
	}

	private void ReadCapture(float now, float deltaTime, Keyboard keyboard, bool controls)
	{
		if (_micClip == null || !_captureActive)
		{
			return;
		}

		var clipSamples = _micClip.samples;
		if (clipSamples <= 0)
		{
			return;
		}

		int pos;
		try
		{
			pos = Microphone.GetPosition(_activeDevice);
		}
		catch (Exception)
		{
			return;
		}

		if (pos < 0)
		{
			return;
		}

		if (pos >= clipSamples)
		{
			pos %= clipSamples;
		}

		var available = pos - _readPos;
		if (available < 0)
		{
			available += clipSamples;
		}

		if (available <= 0)
		{
			return;
		}

		if (available >= clipSamples)
		{
			available = clipSamples - 1;
		}

		// Bound work per frame and drop stale samples after a hitch instead of sending a burst.
		var maxRead = Mathf.Max(_clipFreq / 5, FrameSamples);
		if (available > maxRead)
		{
			var skip = available - maxRead;
			_readPos = (_readPos + skip) % clipSamples;
			available = maxRead;
		}

		var first = Mathf.Min(available, clipSamples - _readPos);
		ReadClipSegment(_readPos, first, now, deltaTime, keyboard, controls);
		var rest = available - first;
		if (rest > 0)
		{
			ReadClipSegment(0, rest, now, deltaTime, keyboard, controls);
		}

		_readPos = (_readPos + available) % clipSamples;
	}

	private void ReadClipSegment(int offset, int count, float now, float deltaTime, Keyboard keyboard, bool controls)
	{
		if (count <= 0)
		{
			return;
		}

		var channels = _clipChannels;
		if (channels <= 0)
		{
			return;
		}

		var data = new float[count * channels];
		bool read;
		try
		{
			read = _micClip.GetData(data, offset);
		}
		catch (Exception)
		{
			read = false;
		}

		if (!read)
		{
			return;
		}

		if (channels == 1 && _clipFreq == SampleRate)
		{
			for (var i = 0; i < count; i++)
			{
				AddFrameSample(data[i], now, deltaTime, keyboard, controls);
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
				for (var c = 0; c < channels; c++)
				{
					sum += data[baseIndex + c];
				}

				mono = sum / channels;
			}

			if (_clipFreq == SampleRate)
			{
				AddFrameSample(mono, now, deltaTime, keyboard, controls);
			}
			else
			{
				_resampleSource.Add(mono);
			}
		}

		if (_clipFreq != SampleRate)
		{
			DrainResampler(now, deltaTime, keyboard, controls);
		}
	}

	private void DrainResampler(float now, float deltaTime, Keyboard keyboard, bool controls)
	{
		var step = (double)_clipFreq / SampleRate;
		while (_resamplePhase + 1.0 < _resampleSource.Count)
		{
			var index = (int)_resamplePhase;
			var frac = (float)(_resamplePhase - index);
			var a = _resampleSource[index];
			var b = _resampleSource[index + 1];
			AddFrameSample(a + (b - a) * frac, now, deltaTime, keyboard, controls);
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

	private void AddFrameSample(float sample, float now, float deltaTime, Keyboard keyboard, bool controls)
	{
		_frameBuffer[_frameFill++] = sample;
		if (_frameFill >= FrameSamples)
		{
			_frameFill = 0;
			ProcessFrame(_frameBuffer, now, deltaTime, keyboard, controls);
		}
	}

	private void ProcessFrame(float[] frame, float now, float deltaTime, Keyboard keyboard, bool controls)
	{
		var gain = RadioSettings.Gain;
		var sum = 0f;
		for (var i = 0; i < FrameSamples; i++)
		{
			var value = frame[i] * gain;
			if (value > 1f)
			{
				value = 1f;
			}
			else if (value < -1f)
			{
				value = -1f;
			}

			frame[i] = value;
			sum += value * value;
		}

		var rms = Mathf.Sqrt(sum / FrameSamples);
		_inputLevel = Mathf.Lerp(_inputLevel, rms, 0.35f);
		UpdateThreshold(rms);

		var muted = RadioSettings.Muted;
		var ptt = controls && keyboard != null && keyboard[CompanionKeys.Get(Key.CapsLock)].isPressed;
		var autoVad = !RadioSettings.PushOnly && !_menuOpen && Application.isFocused
			&& !OWTime.IsPaused() && (!Spectating() || _privateActive)
			&& !OWInput.IsInputMode(InputMode.KeyboardInput | InputMode.Menu)
			&& !QSB.TravelJournal.TravelJournalManager.IsOpen;

		if (muted || now < _suppressUntil || (!controls && _altSuppressed))
		{
			ResetVoiceTracking();
			return;
		}

		if (ptt)
		{
			ResetVoiceTracking();
			SendFrame(frame, now);
			return;
		}

		if (!autoVad)
		{
			ResetVoiceTracking();
			return;
		}

		var threshold = _currentThreshold;
		if (rms >= threshold)
		{
			if (!_voiceActive)
			{
				StartVoice(now);
			}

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
				if (_tailFramesLeft == 0)
				{
					_voiceActive = false;
				}
			}
			else
			{
				_voiceActive = false;
			}

			return;
		}

		AddPrebufferFrame(frame);
	}

	private void UpdateThreshold(float rms)
	{
		var manual = RadioSettings.Threshold;
		if (manual > 0f)
		{
			_currentThreshold = manual;
			return;
		}

		var autoThreshold = Mathf.Clamp(_noiseFloor * 3f + 0.0015f, 0.0025f, 0.08f);
		if (rms < autoThreshold)
		{
			_noiseFloor = Mathf.Clamp(_noiseFloor * 0.98f + rms * 0.02f, 0.0005f, 0.05f);
		}
		else
		{
			// Very slow upward drift keeps a changing noise floor from latching the gate open.
			_noiseFloor = Mathf.Min(0.05f, _noiseFloor + 0.000005f);
		}

		_currentThreshold = Mathf.Clamp(_noiseFloor * 3f + 0.0015f, 0.0025f, 0.08f);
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
		if (_prebufferCount < PrebufferFrames)
		{
			_prebufferCount++;
		}
	}

	private void StartVoice(float now)
	{
		var start = (_prebufferHead - _prebufferCount + PrebufferFrames) % PrebufferFrames;
		for (var i = 0; i < _prebufferCount; i++)
		{
			var slot = _prebuffer[(start + i) % PrebufferFrames];
			if (slot != null)
			{
				SendFrame(slot, now);
			}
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
	}

	private void RefillSendBudget(float now)
	{
		var delta = now - _lastBudgetTime;
		if (delta < 0f || delta > 0.5f)
		{
			delta = 0.02f;
		}

		_lastBudgetTime = now;
		_sendBudget = Mathf.Min(RateCapacity, _sendBudget + delta * RatePerSecond);
	}

	private void SendFrame(float[] frame, float now)
	{
		if (!NetworkClient.active || NetworkClient.connection == null)
		{
			return;
		}

		RefillSendBudget(now);
		if (_sendBudget < 1f)
		{
			return;
		}

		byte[] payload;
		try
		{
			payload = VoiceCodec.Encode(frame);
		}
		catch (Exception)
		{
			return;
		}

		if (payload == null || payload.Length == 0 || payload.Length > VoicePlayback.MaxPayloadBytes)
		{
			return;
		}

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

	private static bool ValidPayload(byte[] payload)
	{
		return payload != null && payload.Length > 0 && payload.Length <= VoicePlayback.MaxPayloadBytes;
	}

	private static void OnServerUpload(NetworkConnectionToClient conn, RadioVoiceUpload message)
	{
		if (!NetworkServer.active || conn == null || conn.identity == null)
		{
			return;
		}

		var sender = conn.identity.netId;
		if (sender == 0 || !ValidPayload(message.Payload))
		{
			return;
		}

		if (!AllowRate(_hostRates, sender) || !AcceptSequence(_hostDedup, sender, message.Sequence))
		{
			return;
		}

		foreach (var pair in NetworkServer.connections)
		{
			var target = pair.Value;
			if (target == null || target == conn || target.identity == null)
			{
				continue;
			}

			var listener = target.identity.netId;
			if (listener == 0 || listener == sender)
			{
				continue;
			}

			if (!RadioEnvironment.Evaluate(sender, listener, message.Private).Allowed)
			{
				continue;
			}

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
		if (!NetworkClient.active)
		{
			return;
		}

		var localId = CompanionSession.LocalId;
		var sender = message.Sender;
		if (localId == 0 || sender == 0 || sender == localId || !ValidPayload(message.Payload))
		{
			return;
		}

		if (!AllowRate(_clientRates, sender) || !AcceptSequence(_clientDedup, sender, message.Sequence))
		{
			return;
		}

		if (!QSBSceneManager.IsInUniverse || message.Private != (_instance != null && _instance._privateActive))
		{
			return;
		}

		if (RadioSettings.IsPlayerMuted(sender))
		{
			return;
		}

		if (!RadioEnvironment.Evaluate(sender, localId, message.Private).Allowed)
		{
			return;
		}

		var playback = GetOrCreatePlayback(sender, message.Private);
		if (playback == null)
		{
			return;
		}

		var now = Time.unscaledTime;
		playback.Enqueue(message.Sequence, message.Payload, now);
		if (!message.Private)
		{
			_lastSpoke[sender] = now;
		}
	}

	private static VoicePlayback GetOrCreatePlayback(uint sender, bool privateChannel)
	{
		if (_playbacks.TryGetValue(sender, out var existing) && existing != null)
		{
			if (existing.PrivateChannel == privateChannel)
			{
				return existing;
			}

			existing.ReleaseNow();
			Destroy(existing.gameObject);
			_playbacks.Remove(sender);
		}

		if (_instance == null)
		{
			return null;
		}

		var go = new GameObject("QSB_RadioVoice", typeof(AudioSource));
		go.transform.SetParent(_instance.transform, false);
		var playback = go.AddComponent<VoicePlayback>();
		playback.Init(sender, privateChannel);
		_playbacks[sender] = playback;
		return playback;
	}

	private void UpdatePlaybacks(float now)
	{
		if (_playbacks.Count == 0)
		{
			return;
		}

		var localId = CompanionSession.LocalId;
		if (localId == 0)
		{
			return;
		}

		var masterVolume = RadioSettings.Volume;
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

			if (!QSBPlayerManager.PlayerExists(sender) || RadioSettings.IsPlayerMuted(sender)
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

			playback.SetPath(true, path.Spatial, path.Gain * masterVolume, path.Interference, path.Dream, path.Dead,
				GetPlayerPosition(sender));
			playback.Tick(now);
		}

		if (remove != null)
		{
			foreach (var id in remove)
			{
				_playbacks.Remove(id);
			}
		}
	}

	private static Vector3 GetPlayerPosition(uint playerId)
	{
		if (!QSBPlayerManager.PlayerExists(playerId))
		{
			return Vector3.zero;
		}

		var player = QSBPlayerManager.GetPlayer(playerId);
		if (player == null)
		{
			return Vector3.zero;
		}

		if (player.Camera != null)
		{
			return player.Camera.transform.position;
		}

		if (player.Body != null)
		{
			return player.Body.transform.position;
		}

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
		if (player == null)
		{
			return;
		}

		var id = player.PlayerId;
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
		if (bucket.Tokens < 1f)
		{
			return false;
		}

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

	/// <summary>Sliding 64-packet duplicate filter that also tolerates packet reordering and ushort wrap.</summary>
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
			if (back >= 64)
			{
				return false;
			}

			var bit = 1UL << back;
			if ((_seen & bit) != 0UL)
			{
				return false;
			}

			_seen |= bit;
			return true;
		}
	}

	#endregion
}
