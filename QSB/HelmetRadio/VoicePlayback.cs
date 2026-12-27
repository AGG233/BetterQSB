using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace QSB.HelmetRadio;

/// <summary>
/// Multi-dimensional routing & acoustic parameters for one direction of a voice path.
/// </summary>
public struct RadioPath
{
	public bool Allowed;
	public bool Spatial;
	public bool HelmetComms;
	public bool Dream;
	public bool Dead;
	public bool Credits;
	public float Gain;
	public float Interference;
	public float BlackHole;
	public float WhiteHole;
	public float SunCorona;
	public float GiantsDeepAtmo;
	public float GiantsDeepWater;
	public float GiantsDeepStorm;
	public float Bramble;
	public float QuantumWarp;
	public float MemoryRewind;
	public float MemoryRewindProgress;
	public float DeathBurst;
	public float WakeUpRecovery;
}

/// <summary>
/// One received voice stream (or local mic loopback monitor). Network packets are ordered,
/// de-duplicated, and recovered with Opus in-band FEC / native PLC into a 16 kHz PCM ring;
/// the audio callback resamples to output rate and applies multi-dimensional continuous
/// environmental acoustics (black-hole redshift, white-hole blueshift, sun corona, Giant's
/// Deep atmosphere/underwater/storm, ATP memory rewind, afterlife ghost echo) without ever
/// chopping speech into random silent cutouts.
/// </summary>
public class VoicePlayback : MonoBehaviour
{
	public const int SampleRate = 16000;
	public const int FrameSamples = 320;
	public const float FrameSeconds = 0.02f;
	public const float JitterDelay = 0.08f;
	public const int MaxPayloadBytes = 160;

	private const int RingCapacity = 4096;
	private const int RingMask = RingCapacity - 1;
	private const int MaxIncomingFrames = 32;
	private const int MaxConcealFrames = 8;
	private const int PlaybackTargetSamples = 3 * FrameSamples; // 60 ms cushion on top of 80 ms jitter delay
	private const int PlcWaitSamples = FrameSamples;
	private const float IdleTimeout = 0.14f;

	internal uint Sender { get; private set; }
	internal bool PrivateChannel { get; private set; }

	private struct IncomingFrame
	{
		public ushort Sequence;
		public byte[] Payload;
	}

	private readonly List<IncomingFrame> _incoming = new(MaxIncomingFrames);
	private readonly VoiceCodec.Receiver _decoder = new();
	private readonly float[] _decodeBuffer = new float[FrameSamples];
	private readonly float[] _lastFrame = new float[FrameSamples];
	private readonly float[] _plcFrame = new float[FrameSamples];
	private readonly float[] _ring = new float[RingCapacity];

	private AudioSource _source;
	private AudioClip _silenceClip;
	private bool _initialized;
	private bool _started;
	private bool _hasNext;
	private bool _hasLastFrame;
	private bool _needsReset = true;
	private ushort _nextSeq;
	private float _playStartTime;
	private float _lastPacketTime;
	private float _concealDecay = 1f;
	private int _writeIndex;
	private int _readIndex;
	private int _resetReadTarget;
	private int _resetEpoch;
	private int _audioResetEpoch;

	// Shared between main thread and audio thread.
	private DspState _dspState;
	private DspState _audioDsp;
	private volatile bool _dropOutput = true;
	private volatile float _outputLevel;
	private volatile float _targetGain;
	private volatile float _targetEffectScale = 1f;
	private volatile float _targetHelmet;
	private volatile float _targetInterference;
	private volatile float _targetDream;
	private volatile float _targetDead;
	private volatile float _targetCredits;
	private volatile float _targetBlackHole;
	private volatile float _targetWhiteHole;
	private volatile float _targetSunCorona;
	private volatile float _targetGdAtmo;
	private volatile float _targetGdWater;
	private volatile float _targetGdStorm;
	private volatile float _targetBramble;
	private volatile float _targetQuantum;
	private volatile float _targetMemRewind;
	private volatile float _targetMemProg;
	private volatile float _targetDeathBurst;
	private volatile float _targetWakeUp;

	// Published sample rate / step mirrors (kept for test reflection) and audio-thread resampler state.
	private int _dspRate = 48000;
	private double _resampleStep = 1.0 / 3.0;
	private double _resampleFrac;
	private float _resampleCur;
	private float _resampleNext;
	private bool _resampleHaveCur;
	private bool _resampleHaveNext;

	// Smoothed parameters (audio thread only).
	private float _gainCur;
	private float _effectCur = 1f;
	private float _helmetCur;
	private float _interfCur;
	private float _dreamCur;
	private float _deadCur;
	private float _creditsCur;
	private float _bhCur;
	private float _whCur;
	private float _sunCur;
	private float _gdAtmoCur;
	private float _gdWaterCur;
	private float _gdStormCur;
	private float _brambleCur;
	private float _quantumCur;
	private float _memRewCur;
	private float _memProgCur;
	private float _burstCur;
	private float _wakeUpCur;

	// Audio-thread phase / filter / dynamics scalars.
	private float _pitchPhase;
	private float _lfoPhase;
	private float _ripplePhase;
	private float _humPhase;
	private uint _noiseSeed = 0x9E3779B9u;
	private float _hpPrevIn;
	private float _hpPrevOut;
	private float _lpState1;
	private float _lpState2;
	private float _rfNoiseLp;
	private float _compEnv;
	private float _limEnv;
	private float _wetCur;

	/// <summary>
	/// Self-contained sample-rate-dependent DSP buffers, masks, coefficients, and delay indices.
	/// Allocated on the main thread and published atomically via Volatile.Write so OnAudioFilterRead
	/// never observes mismatched buffer lengths, masks, or indices during sample-rate changes.
	/// </summary>
	private sealed class DspState
	{
		public readonly int Rate;
		public readonly float InvRate;
		public readonly double ResampleStep;
		public readonly float CompAttack;
		public readonly float CompRelease;
		public readonly float ParamSmooth;
		public readonly float GainSmooth;
		public readonly float LimRelease;

		public readonly float[] PitchBuf;
		public readonly int PitchMask;
		public readonly float PitchWindowSamples;
		public int PitchWrite;

		public readonly float[] ModBuf;
		public readonly int ModMask;
		public int ModWrite;

		public readonly float[] Comb0, Comb1, Comb2, Comb3;
		public readonly float[] Ap0, Ap1;
		public float CombDamp0, CombDamp1, CombDamp2, CombDamp3;
		public int CombIdx0, CombIdx1, CombIdx2, CombIdx3;
		public int ApIdx0, ApIdx1;

		public DspState(int rate)
		{
			Rate = rate;
			InvRate = 1f / rate;
			ResampleStep = (double)SampleRate / rate;
			CompAttack = 1f - (float)Math.Exp(-1.0 / (0.005 * rate));
			CompRelease = 1f - (float)Math.Exp(-1.0 / (0.085 * rate));
			ParamSmooth = 1f - (float)Math.Exp(-1.0 / (0.060 * rate));
			GainSmooth = 1f - (float)Math.Exp(-1.0 / (0.018 * rate));
			LimRelease = (float)Math.Exp(-1.0 / (0.120 * rate));

			var pitchSize = NextPow2(Math.Max(2048, (int)(rate * 0.085f)));
			PitchBuf = new float[pitchSize];
			PitchMask = pitchSize - 1;
			PitchWindowSamples = Math.Max(512f, rate * 0.044f); // 44 ms granular window

			var modSize = NextPow2(Math.Max(1024, (int)(rate * 0.045f)));
			ModBuf = new float[modSize];
			ModMask = modSize - 1;

			Comb0 = new float[Math.Max(1, (int)(rate * 0.0297f))];
			Comb1 = new float[Math.Max(1, (int)(rate * 0.0371f))];
			Comb2 = new float[Math.Max(1, (int)(rate * 0.0411f))];
			Comb3 = new float[Math.Max(1, (int)(rate * 0.0437f))];
			Ap0 = new float[Math.Max(1, (int)(rate * 0.0050f))];
			Ap1 = new float[Math.Max(1, (int)(rate * 0.0017f))];
		}

		public void ResetBuffers()
		{
			PitchWrite = 0;
			ModWrite = 0;
			CombDamp0 = CombDamp1 = CombDamp2 = CombDamp3 = 0f;
			CombIdx0 = CombIdx1 = CombIdx2 = CombIdx3 = 0;
			ApIdx0 = ApIdx1 = 0;
			Array.Clear(PitchBuf, 0, PitchBuf.Length);
			Array.Clear(ModBuf, 0, ModBuf.Length);
			Array.Clear(Comb0, 0, Comb0.Length);
			Array.Clear(Comb1, 0, Comb1.Length);
			Array.Clear(Comb2, 0, Comb2.Length);
			Array.Clear(Comb3, 0, Comb3.Length);
			Array.Clear(Ap0, 0, Ap0.Length);
			Array.Clear(Ap1, 0, Ap1.Length);
		}
	}

	internal void Init(uint sender, bool privateChannel)
	{
		if (_initialized) return;

		Sender = sender;
		PrivateChannel = privateChannel;
		_initialized = true;
		gameObject.name = "QSB_RadioVoice_" + sender + (privateChannel ? "_private" : "_public");
		_source = GetComponent<AudioSource>();
		if (_source == null) _source = gameObject.AddComponent<AudioSource>();

		_silenceClip = AudioClip.Create("QSB_RadioSilence", FrameSamples, 1, SampleRate, false);
		_silenceClip.SetData(new float[FrameSamples], 0);
		_source.clip = _silenceClip;
		_source.loop = true;
		_source.playOnAwake = false;
		_source.volume = 1f;
		_source.spatialBlend = 0f;
		_source.dopplerLevel = 0f;
		_source.spread = 0f;
		_source.priority = 64;
		_source.rolloffMode = AudioRolloffMode.Linear;
		_source.minDistance = 1.5f;
		_source.maxDistance = 40f;
		_source.bypassEffects = false;
		_source.bypassListenerEffects = true;
		_source.bypassReverbZones = true;

		var rate = AudioSettings.outputSampleRate;
		if (rate <= 0) rate = 48000;
		_dspRate = rate;
		AllocateDsp(rate);
	}

	/// <summary>Legacy overload retained for test/caller compatibility.</summary>
	internal void SetPath(bool allowed, bool spatial, float gain, float interference, bool dream, bool dead, Vector3 worldPosition)
	{
		SetPath(new RadioPath
		{
			Allowed = allowed,
			Spatial = spatial,
			HelmetComms = !spatial && !dead,
			Dream = dream,
			Dead = dead,
			Gain = gain,
			Interference = interference
		}, 1f, 1f, worldPosition);
	}

	/// <summary>Applies the full multi-dimensional acoustic path for this frame.</summary>
	internal void SetPath(RadioPath path, float masterVolume, float effectStrength, Vector3 worldPosition)
	{
		if (!path.Allowed)
		{
			StopAndClear();
			return;
		}

		if (!_initialized) return;

		var blend = path.Spatial ? 1f : 0f;
		if (!Mathf.Approximately(_source.spatialBlend, blend))
		{
			_source.spatialBlend = blend;
		}

		if (path.Spatial)
		{
			transform.position = worldPosition;
		}

		_targetGain = Mathf.Clamp(path.Gain * masterVolume, 0f, 4f);
		_targetEffectScale = path.Credits ? 0f : Mathf.Clamp01(effectStrength);
		_targetHelmet = path.HelmetComms ? 1f : 0f;
		_targetInterference = Mathf.Clamp01(path.Interference);
		_targetDream = path.Dream ? 1f : 0f;
		_targetDead = path.Dead ? 1f : 0f;
		_targetCredits = path.Credits ? 1f : 0f;
		_targetBlackHole = Mathf.Clamp01(path.BlackHole);
		_targetWhiteHole = Mathf.Clamp01(path.WhiteHole);
		_targetSunCorona = Mathf.Clamp01(path.SunCorona);
		_targetGdAtmo = Mathf.Clamp01(path.GiantsDeepAtmo);
		_targetGdWater = Mathf.Clamp01(path.GiantsDeepWater);
		_targetGdStorm = Mathf.Clamp01(path.GiantsDeepStorm);
		_targetBramble = Mathf.Clamp01(path.Bramble);
		_targetQuantum = Mathf.Clamp01(path.QuantumWarp);
		_targetMemRewind = Mathf.Clamp01(path.MemoryRewind);
		_targetMemProg = Mathf.Clamp01(path.MemoryRewindProgress);
		_targetDeathBurst = Mathf.Clamp01(path.DeathBurst);
		_targetWakeUp = Mathf.Clamp01(path.WakeUpRecovery);
	}

	/// <summary>Directly writes one processed 16 kHz 320-sample frame for local mic loopback testing.</summary>
	internal void PushLocalMonitorFrame(float[] frame16k, float masterVolume)
	{
		if (!_initialized || frame16k == null || frame16k.Length < FrameSamples) return;

		_targetGain = Mathf.Clamp(masterVolume, 0f, 2f);
		_targetEffectScale = 0f;
		_targetCredits = 1f;
		_source.spatialBlend = 0f;
		EnsureSourcePlaying();
		if (FreeSamples() >= FrameSamples)
		{
			WriteFrame(frame16k);
		}
	}

	internal int MonitorBufferedSamples => BufferedSamples();
	internal bool IsMonitorRingEmpty => IsRingEmpty();
	internal float OutputLevel => _dropOutput ? 0f : _outputLevel;

	/// <summary>Queues one validated, non-duplicate voice packet.</summary>
	internal void Enqueue(ushort sequence, byte[] payload, float now)
	{
		if (!_initialized || payload == null || payload.Length == 0 || payload.Length > MaxPayloadBytes)
		{
			return;
		}

		if (!_started || (_incoming.Count == 0 && IsRingEmpty()))
		{
			_started = true;
			_hasNext = true;
			_nextSeq = sequence;
			_playStartTime = now + JitterDelay;
			_lastPacketTime = now;
			_concealDecay = 1f;
			_hasLastFrame = false;
		}
		else if (_hasNext && SeqDiff(sequence, _nextSeq) < 0)
		{
			var back = SeqDiff(sequence, _nextSeq);
			if (now < _playStartTime && back >= -MaxIncomingFrames)
			{
				_nextSeq = sequence;
			}
			else
			{
				return;
			}
		}

		for (var i = 0; i < _incoming.Count; i++)
		{
			if (_incoming[i].Sequence == sequence) return;
		}

		if (_incoming.Count >= MaxIncomingFrames) return;

		_incoming.Add(new IncomingFrame { Sequence = sequence, Payload = payload });
		_lastPacketTime = now;
	}

	internal void Tick(float now)
	{
		if (!_initialized || !_started) return;
		if (now < _playStartTime) return;

		if (_incoming.Count == 0 && IsRingEmpty() && now - _lastPacketTime > IdleTimeout)
		{
			StopAndClear();
			return;
		}

		EnsureSourcePlaying();
		PruneLate();

		var guard = 0;
		while (BufferedSamples() < PlaybackTargetSamples && FreeSamples() >= FrameSamples && guard++ < 12)
		{
			var found = -1;
			var bestDiff = int.MaxValue;
			var bestIndex = -1;
			for (var i = 0; i < _incoming.Count; i++)
			{
				var diff = SeqDiff(_incoming[i].Sequence, _nextSeq);
				if (diff == 0)
				{
					found = i;
					break;
				}

				if (diff > 0 && diff < bestDiff)
				{
					bestDiff = diff;
					bestIndex = i;
				}
			}

			if (found >= 0)
			{
				var frame = _incoming[found];
				_incoming.RemoveAt(found);
				PruneLate();
				if (_decoder.Decode(frame.Payload, _decodeBuffer))
				{
					Array.Copy(_decodeBuffer, _lastFrame, FrameSamples);
					_hasLastFrame = true;
					_concealDecay = 1f;
					if (!WriteFrame(_lastFrame)) break;
				}
				else if (!WritePlcFrame(null))
				{
					break;
				}

				_nextSeq = unchecked((ushort)(_nextSeq + 1));
				continue;
			}

			if (bestIndex >= 0)
			{
				if (bestDiff > MaxConcealFrames)
				{
					_nextSeq = _incoming[bestIndex].Sequence;
					_hasLastFrame = false;
					_concealDecay = 1f;
					continue;
				}

				if (BufferedSamples() > PlcWaitSamples) break;

				var fecNext = bestDiff == 1 ? _incoming[bestIndex].Payload : null;
				if (!WritePlcFrame(fecNext)) break;

				_nextSeq = unchecked((ushort)(_nextSeq + 1));
				continue;
			}

			break;
		}
	}

	internal void StopAndClear()
	{
		if (!_initialized) return;
		if (_dropOutput && !_started && _incoming.Count == 0 && _needsReset && (_source == null || !_source.isPlaying))
		{
			return;
		}

		_dropOutput = true;
		_outputLevel = 0f;
		if (_source != null && _source.isPlaying) _source.Stop();

		_incoming.Clear();
		_started = false;
		_hasNext = false;
		_hasLastFrame = false;
		_nextSeq = 0;
		_playStartTime = 0f;
		_lastPacketTime = 0f;
		_concealDecay = 1f;
		_needsReset = true;
	}

	internal void ReleaseNow()
	{
		_dropOutput = true;
		_outputLevel = 0f;
		if (_source != null && _source.isPlaying) _source.Stop();

		_incoming.Clear();
		_started = false;
		_initialized = false;
	}

	private void OnDestroy()
	{
		_dropOutput = true;
		_outputLevel = 0f;
		if (_source != null && _source.isPlaying) _source.Stop();
		if (_silenceClip != null)
		{
			Destroy(_silenceClip);
			_silenceClip = null;
		}

		_incoming.Clear();
		_initialized = false;
	}

	private static int SeqDiff(ushort a, ushort b) => unchecked((short)(a - b));
	private int EffectiveReadIndex()
	{
		var read = Volatile.Read(ref _readIndex);
		var target = Volatile.Read(ref _resetReadTarget);
		return unchecked(target - read) > 0 ? target : read;
	}
	private bool IsRingEmpty() => _writeIndex == EffectiveReadIndex();
	private int FreeSamples() => RingCapacity - (_writeIndex - Volatile.Read(ref _readIndex));
	private int BufferedSamples() => _writeIndex - EffectiveReadIndex();

	private void PruneLate()
	{
		for (var i = _incoming.Count - 1; i >= 0; i--)
		{
			if (SeqDiff(_incoming[i].Sequence, _nextSeq) < 0) _incoming.RemoveAt(i);
		}
	}

	private bool WriteFrame(float[] frame)
	{
		if (FreeSamples() < FrameSamples) return false;
		var write = _writeIndex;
		for (var i = 0; i < FrameSamples; i++)
		{
			_ring[(write + i) & RingMask] = frame[i];
		}

		Volatile.Write(ref _writeIndex, write + FrameSamples);
		return true;
	}

	private bool WritePlcFrame(byte[] nextPacketForFec)
	{
		// Prefer Opus in-band FEC if the immediate next packet already arrived;
		// otherwise use Opus native PLC for natural pitch-coherent concealment.
		if (nextPacketForFec != null && _decoder.DecodeFec(nextPacketForFec, _plcFrame))
		{
			Array.Copy(_plcFrame, _lastFrame, FrameSamples);
			_hasLastFrame = true;
			_concealDecay = 1f;
			return WriteFrame(_plcFrame);
		}

		if (_decoder.DecodePlc(_plcFrame))
		{
			_concealDecay *= 0.85f;
			if (_concealDecay < 0.99f)
			{
				for (var i = 0; i < FrameSamples; i++) _plcFrame[i] *= _concealDecay;
			}
			return WriteFrame(_plcFrame);
		}

		if (_hasLastFrame)
		{
			_concealDecay *= 0.45f;
			for (var i = 0; i < FrameSamples; i++) _plcFrame[i] = _lastFrame[i] * _concealDecay;
		}
		else
		{
			Array.Clear(_plcFrame, 0, FrameSamples);
		}

		return WriteFrame(_plcFrame);
	}

	private void EnsureSourcePlaying()
	{
		if (_source == null) return;

		var rate = AudioSettings.outputSampleRate;
		var rateChanged = rate > 0 && rate != _dspRate;
		if (_source.isPlaying && !rateChanged) return;

		if (rateChanged)
		{
			if (_source.isPlaying) _source.Stop();
			AllocateDsp(rate);
		}

		if (_needsReset)
		{
			Volatile.Write(ref _resetReadTarget, _writeIndex);
			Interlocked.Increment(ref _resetEpoch);
			_needsReset = false;
		}

		_source.clip = _silenceClip;
		_dropOutput = false;
		_source.Play();
	}

	private void AllocateDsp(int rate)
	{
		var nextState = new DspState(rate);
		_dspRate = rate;
		_resampleStep = nextState.ResampleStep;
		Volatile.Write(ref _dspState, nextState);
	}

	private static int NextPow2(int v)
	{
		var p = 1;
		while (p < v) p <<= 1;
		return p;
	}

	private void ResetAudioThreadState(DspState dsp)
	{
		_resampleFrac = 0d;
		_resampleCur = 0f;
		_resampleNext = 0f;
		_resampleHaveCur = false;
		_resampleHaveNext = false;
		_hpPrevIn = 0f;
		_hpPrevOut = 0f;
		_lpState1 = 0f;
		_lpState2 = 0f;
		_rfNoiseLp = 0f;
		_compEnv = 0f;
		_limEnv = 0f;
		_gainCur = 0f;
		_effectCur = _targetEffectScale;
		_helmetCur = 0f;
		_interfCur = 0f;
		_dreamCur = 0f;
		_deadCur = 0f;
		_creditsCur = 0f;
		_bhCur = 0f;
		_whCur = 0f;
		_sunCur = 0f;
		_gdAtmoCur = 0f;
		_gdWaterCur = 0f;
		_gdStormCur = 0f;
		_brambleCur = 0f;
		_quantumCur = 0f;
		_memRewCur = 0f;
		_memProgCur = 0f;
		_burstCur = 0f;
		_wakeUpCur = 0f;
		_wetCur = 0f;
		_pitchPhase = 0f;
		_lfoPhase = 0f;
		_ripplePhase = 0f;
		_humPhase = 0f;
		dsp?.ResetBuffers();
	}

	private bool TryReadRing(out float sample)
	{
		var write = Volatile.Read(ref _writeIndex);
		var read = _readIndex;
		if (read == write)
		{
			sample = 0f;
			return false;
		}

		sample = _ring[read & RingMask];
		Volatile.Write(ref _readIndex, read + 1);
		return true;
	}

	private void OnAudioFilterRead(float[] data, int channels)
	{
		var dsp = Volatile.Read(ref _dspState);
		if (data == null || channels <= 0 || dsp == null)
		{
			if (data != null) Array.Clear(data, 0, data.Length);
			return;
		}

		if (_dropOutput)
		{
			_outputLevel = 0f;
			Array.Clear(data, 0, data.Length);
			return;
		}

		var epoch = Volatile.Read(ref _resetEpoch);
		var dspChanged = !ReferenceEquals(dsp, _audioDsp);
		if (dspChanged || epoch != _audioResetEpoch)
		{
			_audioDsp = dsp;
			_audioResetEpoch = epoch;
			var targetRead = Volatile.Read(ref _resetReadTarget);
			if (unchecked(targetRead - _readIndex) > 0)
			{
				Volatile.Write(ref _readIndex, targetRead);
			}
			ResetAudioThreadState(dsp);
		}

		var tGain = _targetGain;
		var tEff = _targetEffectScale;
		var tHelmet = _targetHelmet;
		var tInterf = _targetInterference;
		var tDream = _targetDream;
		var tDead = _targetDead;
		var tCredits = _targetCredits;
		var tBh = _targetBlackHole;
		var tWh = _targetWhiteHole;
		var tSun = _targetSunCorona;
		var tGdAtmo = _targetGdAtmo;
		var tGdWater = _targetGdWater;
		var tGdStorm = _targetGdStorm;
		var tBramble = _targetBramble;
		var tQuantum = _targetQuantum;
		var tMemRew = _targetMemRewind;
		var tMemProg = _targetMemProg;
		var tBurst = _targetDeathBurst;
		var tWake = _targetWakeUp;

		var frames = data.Length / channels;
		var rate = dsp.Rate;
		var invRate = dsp.InvRate;
		var step = dsp.ResampleStep;
		var paramSmooth = dsp.ParamSmooth;
		var gainSmooth = dsp.GainSmooth;
		var compAttack = dsp.CompAttack;
		var compRelease = dsp.CompRelease;
		var limRelease = dsp.LimRelease;
		var pitchBuf = dsp.PitchBuf;
		var pitchMask = dsp.PitchMask;
		var pitchWindowSamples = dsp.PitchWindowSamples;
		var modBuf = dsp.ModBuf;
		var modMask = dsp.ModMask;
		var comb0 = dsp.Comb0;
		var comb1 = dsp.Comb1;
		var comb2 = dsp.Comb2;
		var comb3 = dsp.Comb3;
		var ap0 = dsp.Ap0;
		var ap1 = dsp.Ap1;
		const float twoPi = 6.2831853f;
		var sumSq = 0f;

		for (var frame = 0; frame < frames; frame++)
		{
			// 1. Read & linearly resample 16 kHz ring to output sample rate.
			if (!_resampleHaveCur)
			{
				if (TryReadRing(out _resampleCur)) _resampleHaveCur = true;
				else { _resampleCur = 0f; _resampleNext = 0f; _resampleHaveCur = true; _resampleHaveNext = true; }
			}
			if (!_resampleHaveNext)
			{
				if (TryReadRing(out _resampleNext)) _resampleHaveNext = true;
				else { _resampleNext = 0f; _resampleHaveNext = true; }
			}

			var input = _resampleCur + (_resampleNext - _resampleCur) * (float)_resampleFrac;
			var consume = VoiceResampler.Advance(ref _resampleFrac, step);
			for (var s = 0; s < consume; s++)
			{
				_resampleCur = _resampleNext;
				_resampleHaveCur = true;
				_resampleHaveNext = false;
				if (s + 1 < consume)
				{
					_resampleNext = TryReadRing(out var next) ? next : 0f;
					_resampleHaveNext = true;
				}
			}

			// 2. Smooth all target parameters sample-by-sample (click-free transitions).
			_gainCur += (tGain - _gainCur) * gainSmooth;
			_effectCur += (tEff - _effectCur) * paramSmooth;
			_helmetCur += (tHelmet - _helmetCur) * paramSmooth;
			_interfCur += (tInterf - _interfCur) * paramSmooth;
			_dreamCur += (tDream - _dreamCur) * paramSmooth;
			_deadCur += (tDead - _deadCur) * paramSmooth;
			_creditsCur += (tCredits - _creditsCur) * paramSmooth;
			_bhCur += (tBh - _bhCur) * paramSmooth;
			_whCur += (tWh - _whCur) * paramSmooth;
			_sunCur += (tSun - _sunCur) * paramSmooth;
			_gdAtmoCur += (tGdAtmo - _gdAtmoCur) * paramSmooth;
			_gdWaterCur += (tGdWater - _gdWaterCur) * paramSmooth;
			_gdStormCur += (tGdStorm - _gdStormCur) * paramSmooth;
			_brambleCur += (tBramble - _brambleCur) * paramSmooth;
			_quantumCur += (tQuantum - _quantumCur) * paramSmooth;
			_memRewCur += (tMemRew - _memRewCur) * paramSmooth;
			_memProgCur += (tMemProg - _memProgCur) * paramSmooth;
			_burstCur += (tBurst - _burstCur) * paramSmooth;
			_wakeUpCur += (tWake - _wakeUpCur) * paramSmooth;

			var eff = _effectCur * (1f - _creditsCur);
			var bh = _bhCur * eff;
			var wh = _whCur * eff;
			var sun = _sunCur * eff;
			var gdAtmo = _gdAtmoCur * eff;
			var gdWater = _gdWaterCur * eff;
			var gdStorm = _gdStormCur * eff;
			var bramble = _brambleCur * eff;
			var quantum = _quantumCur * eff;
			var memRew = _memRewCur * eff;
			var burst = _burstCur * eff;
			var dead = _deadCur * eff;
			var dream = _dreamCur * eff;
			var wake = _wakeUpCur * eff;
			var interf = _interfCur * eff;

			// 3. Real-time dual-tap granular pitch shifter:
			//    Black Hole -> gravitational redshift (-4.5 semitones)
			//    White Hole -> gravitational blueshift (+3.5 semitones)
			//    ATP Memory Rewind -> gentle accelerating rise (0 .. +1.8 semitones)
			pitchBuf[dsp.PitchWrite & pitchMask] = input;
			var semitones = -4.5f * bh + 3.5f * wh + 1.8f * memRew * _memProgCur;
			var sample = input;
			if (semitones > 0.05f || semitones < -0.05f)
			{
				var ratio = (float)Math.Pow(2.0, semitones / 12.0);
				var deltaPhase = (1f - ratio) / pitchWindowSamples;
				_pitchPhase += deltaPhase;
				if (_pitchPhase >= 1f) _pitchPhase -= 1f;
				else if (_pitchPhase < 0f) _pitchPhase += 1f;

				var pA = _pitchPhase;
				var pB = pA + 0.5f;
				if (pB >= 1f) pB -= 1f;

				var dA = 4f + pA * pitchWindowSamples;
				var dB = 4f + pB * pitchWindowSamples;
				var tapA = ReadDelayLinear(pitchBuf, pitchMask, dsp.PitchWrite, dA);
				var tapB = ReadDelayLinear(pitchBuf, pitchMask, dsp.PitchWrite, dB);
				// Triangle/Hann crossfade sums identically to 1.0 (zero amplitude ripple).
				var wA = 1f - Math.Abs(2f * pA - 1f);
				var wB = 1f - wA;
				var shifted = tapA * wA + tapB * wB;
				var pitchMix = Math.Min(1f, Math.Max(Math.Max(bh, wh), memRew) * 1.15f);
				sample = sample * (1f - pitchMix) + shifted * pitchMix;
			}
			dsp.PitchWrite++;

			// 4. Dynamic High-Pass filter (DC block + crisp helmet/ghost/white-hole clarity).
			var hpCutoff = 75f
				+ 85f * (_helmetCur * (1f - _creditsCur))
				+ 165f * dead
				+ 135f * wh
				+ 120f * memRew
				+ 95f * wake;
			var hpCoef = (float)(1.0 / (1.0 + twoPi * hpCutoff * invRate));
			var hp = hpCoef * (_hpPrevOut + sample - _hpPrevIn);
			_hpPrevIn = sample;
			_hpPrevOut = hp;
			sample = hp;

			// 5. Dynamic 2-stage Low-Pass filter (sample-rate exact, zero backwards scaling).
			var lpCutoff = 7400f - 2100f * (_helmetCur * (1f - _creditsCur));
			if (gdAtmo > 0.001f) lpCutoff = Math.Min(lpCutoff, 5200f - 2800f * gdAtmo);
			if (gdWater > 0.001f) lpCutoff = Math.Min(lpCutoff, 4200f - 3250f * gdWater); // ~950 Hz underwater!
			if (bh > 0.001f) lpCutoff = Math.Min(lpCutoff, 5200f - 3600f * bh);
			if (sun > 0.001f || burst > 0.001f) lpCutoff = Math.Min(lpCutoff, 4800f - 2500f * Math.Max(sun, burst));
			if (dead > 0.001f) lpCutoff = Math.Min(lpCutoff, 4400f - 1500f * dead);
			if (dream > 0.001f) lpCutoff = Math.Min(lpCutoff, 4600f - 1400f * dream);
			if (wake > 0.001f) lpCutoff = Math.Min(lpCutoff, 4200f - 2100f * wake);
			if (lpCutoff < 700f) lpCutoff = 700f;

			var lpAlpha = 1f - (float)Math.Exp(-twoPi * lpCutoff * invRate);
			_lpState1 += lpAlpha * (sample - _lpState1);
			// Apply 2nd pole progressively for underwater / deep black hole for steeper acoustic roll-off.
			_lpState2 += lpAlpha * (_lpState1 - _lpState2);
			var steepMix = Math.Min(1f, gdWater * 0.9f + bh * 0.45f + gdAtmo * 0.35f);
			sample = _lpState1 * (1f - steepMix) + _lpState2 * steepMix;

			// 6. Modulated delay effects:
			//    - White Hole: radiant chorus shimmer
			//    - Giant's Deep Tornado: swirling phaser/flanger
			//    - Quantum Warp: fast phase lock sweep
			//    - ATP Memory Rewind: Nomai crystalline comb resonance + accelerating time-ripple
			modBuf[dsp.ModWrite & modMask] = sample;
			var lfoRate = 1.4f + 1.8f * gdStorm + 8.5f * quantum + 0.6f * bh;
			_lfoPhase += twoPi * lfoRate * invRate;
			if (_lfoPhase >= twoPi) _lfoPhase -= twoPi;
			var lfoSin = (float)Math.Sin(_lfoPhase);

			if (wh > 0.01f)
			{
				var dMs = 11f + 5f * lfoSin;
				var shimmer = ReadDelayLinear(modBuf, modMask, dsp.ModWrite, dMs * 0.001f * rate);
				sample = sample * (1f - 0.28f * wh) + shimmer * (0.42f * wh);
			}

			if (gdStorm > 0.01f)
			{
				var dMs = 4.2f + 2.8f * lfoSin;
				var swirl = ReadDelayLinear(modBuf, modMask, dsp.ModWrite, dMs * 0.001f * rate);
				sample = sample * (1f - 0.25f * gdStorm) + swirl * (0.35f * gdStorm);
				// Subtle deep-sea electric barrier 100 Hz hum modulation when underwater near the core.
				if (gdWater > 0.1f)
				{
					_humPhase += twoPi * 100f * invRate;
					if (_humPhase >= twoPi) _humPhase -= twoPi;
					var humMod = 1f + 0.14f * gdStorm * gdWater * (float)Math.Sin(_humPhase);
					sample *= humMod;
				}
			}

			if (quantum > 0.01f)
			{
				var dMs = 3.0f + 2.2f * lfoSin;
				var qTap = ReadDelayLinear(modBuf, modMask, dsp.ModWrite, dMs * 0.001f * rate);
				sample = sample * (1f - 0.35f * quantum) + qTap * (0.48f * quantum);
			}

			if (memRew > 0.01f)
			{
				// Crystalline Nomai comb resonance (~6.8 ms).
				var crystalTap = ReadDelayLinear(modBuf, modMask, dsp.ModWrite, 0.0068f * rate);
				sample = sample * 0.82f + crystalTap * (0.34f * memRew);
				// Accelerating time-rewind ripple synchronized with Flashback playback (2 Hz -> 14 Hz).
				var rippleHz = 2.0f + 12.0f * _memProgCur * _memProgCur;
				_ripplePhase += twoPi * rippleHz * invRate;
				if (_ripplePhase >= twoPi) _ripplePhase -= twoPi;
				var ripple = 1f - 0.22f * memRew * (0.5f - 0.5f * (float)Math.Sin(_ripplePhase));
				sample *= ripple;
			}
			dsp.ModWrite++;

			// 7. Sun Corona / Supernova Burst / Smooth RF degradation (warm saturation + plasma crackle, NEVER silent chopping!).
			var rfDrive = Math.Max(sun, Math.Max(burst, interf * 0.65f));
			if (rfDrive > 0.01f)
			{
				var drive = 1f + 2.4f * rfDrive;
				sample = (float)Math.Tanh(sample * drive) / (0.85f + 0.15f * drive);

				// Gentle analog signal wave (at most 24% dip, always continuous).
				var fade = 1f - 0.24f * rfDrive * (0.5f + 0.5f * lfoSin);
				sample *= fade;

				// Filtered plasma/RF crackle proportional to voice envelope or active burst.
				_noiseSeed = unchecked(_noiseSeed * 1664525u + 1013904223u);
				var white = (((_noiseSeed >> 8) & 0xFFFFu) / 32767.5f) - 1f;
				_rfNoiseLp += 0.28f * (white - _rfNoiseLp);
				var crackleAmp = (sun * 0.035f + burst * 0.16f + interf * 0.025f) * (burst > 0.05f ? 1f : Math.Min(1f, _compEnv * 8f + 0.15f));
				sample += (_rfNoiseLp * 0.65f + white * 0.35f) * crackleAmp;
			}

			// 8. Smooth vocal compressor (4:1 above 0.12).
			var abs = sample < 0f ? -sample : sample;
			var envCoef = abs > _compEnv ? compAttack : compRelease;
			_compEnv += (abs - _compEnv) * envCoef;
			if (_compEnv > 0.12f)
			{
				var ratio = 0.12f / _compEnv;
				var root = (float)Math.Sqrt(ratio);
				sample *= root * (float)Math.Sqrt(root);
			}

			// 9. Adaptive Schroeder reverb tailored per environment.
			var wetTarget = 0.015f * _helmetCur * (1f - _creditsCur)
				+ 0.38f * bh
				+ 0.32f * wh
				+ 0.26f * bramble
				+ 0.16f * gdWater
				+ 0.34f * dream
				+ 0.42f * dead
				+ 0.28f * memRew
				+ 0.25f * wake;
			if (wetTarget > 0.55f) wetTarget = 0.55f;
			_wetCur += (wetTarget - _wetCur) * paramSmooth;

			if (_wetCur > 0.002f)
			{
				// Darker damping for underwater & black hole; brighter for white hole & Nomai memory rewind.
				var brightEnv = Math.Max(wh, memRew);
				var darkEnv = Math.Max(gdWater, bh);
				var dampMix = 0.72f + 0.16f * brightEnv - 0.26f * darkEnv;
				var feedback = 0.72f + 0.14f * Math.Max(dead, Math.Max(bh, dream)) - 0.16f * gdWater;
				if (feedback > 0.87f) feedback = 0.87f;

				var feed = sample * 0.58f;
				var c0 = Comb(feed, comb0, ref dsp.CombIdx0, ref dsp.CombDamp0, dampMix, feedback);
				var c1 = Comb(feed, comb1, ref dsp.CombIdx1, ref dsp.CombDamp1, dampMix, feedback);
				var c2 = Comb(feed, comb2, ref dsp.CombIdx2, ref dsp.CombDamp2, dampMix, feedback);
				var c3 = Comb(feed, comb3, ref dsp.CombIdx3, ref dsp.CombDamp3, dampMix, feedback);
				var wet = (c0 + c1 + c2 + c3) * 0.25f;
				wet = Allpass(wet, ap0, ref dsp.ApIdx0, 0.5f);
				wet = Allpass(wet, ap1, ref dsp.ApIdx1, 0.5f);
				sample = sample * (1f - 0.26f * _wetCur) + wet * _wetCur;
			}

			sample *= _gainCur;

			// 10. Smooth peak limiter + denormal/NaN safety.
			if (float.IsNaN(sample) || float.IsInfinity(sample)) sample = 0f;
			var peak = sample < 0f ? -sample : sample;
			_limEnv = peak > _limEnv ? peak : _limEnv * limRelease;
			if (_limEnv > 0.85f) sample *= 0.85f / _limEnv;
			if (sample > 0.95f) sample = 0.95f;
			else if (sample < -0.95f) sample = -0.95f;
			if (sample > -1e-20f && sample < 1e-20f) sample = 0f;

			// Measure the dry decoded voice so static and after-effects never animate the mic.
			sumSq += input * input;

			var offset = frame * channels;
			for (var c = 0; c < channels; c++)
			{
				data[offset + c] = sample;
			}
		}

		if (frames > 0)
		{
			var rms = (float)Math.Sqrt(sumSq / frames);
			var prev = _outputLevel;
			_outputLevel = rms > prev ? prev + (rms - prev) * 0.65f : prev * 0.72f;
			if (_outputLevel < 0.0005f) _outputLevel = 0f;
		}
		else
		{
			_outputLevel = 0f;
		}
	}

	private static float ReadDelayLinear(float[] buf, int mask, int writePos, float delaySamples)
	{
		var idx0 = (int)delaySamples;
		var frac = delaySamples - idx0;
		var s0 = buf[(writePos - idx0) & mask];
		var s1 = buf[(writePos - idx0 - 1) & mask];
		return s0 + (s1 - s0) * frac;
	}

	private static float Comb(float input, float[] buffer, ref int index, ref float damp, float dampMix, float feedback)
	{
		var delayed = buffer[index];
		damp = delayed * dampMix + damp * (1f - dampMix);
		buffer[index] = input + damp * feedback;
		index++;
		if (index >= buffer.Length) index = 0;
		return delayed;
	}

	private static float Allpass(float input, float[] buffer, ref int index, float feedback)
	{
		var delayed = buffer[index];
		var output = -input + delayed;
		buffer[index] = input + delayed * feedback;
		index++;
		if (index >= buffer.Length) index = 0;
		return output;
	}
}
