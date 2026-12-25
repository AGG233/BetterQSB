using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace QSB.HelmetRadio;

/// <summary>
/// One received voice stream (a sender on one channel). Network packets are ordered,
/// de-duplicated and concealed on the main thread into a 16 kHz PCM ring; the audio handler
/// resamples to the output rate and applies real-time filtering, compression, reverb and a
/// limiter to the decoded microphone signal.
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
	private const int PlaybackTargetSamples = 3 * FrameSamples; // 60 ms audio cushion on top of the 80 ms jitter delay
	private const int PlcWaitSamples = FrameSamples;
	private const float IdleTimeout = 0.12f;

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

	// Shared between main and audio thread.
	private volatile bool _dropOutput = true;
	private volatile float _targetGain;
	private volatile float _targetInterference;
	private volatile float _targetDream;
	private volatile float _targetDead;

	// Audio-thread only DSP state.
	private int _dspRate = 48000;
	private float _rateScale = 1f;
	private double _resampleStep = 1.0 / 3.0;
	private double _resampleFrac;
	private float _resampleCur;
	private float _resampleNext;
	private bool _resampleHaveCur;
	private bool _resampleHaveNext;
	private float _hpCoef;
	private float _hpPrevIn;
	private float _hpPrevOut;
	private float _lpState;
	private float _compAttack;
	private float _compRelease;
	private float _compEnv;
	private float _paramSmooth;
	private float _gainSmooth;
	private float _gateSmooth;
	private float _limRelease;
	private float _limEnv;
	private float _gainCur;
	private float _interfCur;
	private float _dreamCur;
	private float _deadCur;
	private float _wetCur;
	private float _gateCur = 1f;
	private float _gateTarget = 1f;
	private float _gateTimer;
	private uint _gateSeed = 0x9E3779B9u;
	private float _combDamp0;
	private float _combDamp1;
	private float _combDamp2;
	private float _combDamp3;
	private float[] _comb0;
	private float[] _comb1;
	private float[] _comb2;
	private float[] _comb3;
	private float[] _ap0;
	private float[] _ap1;
	private int _combIdx0;
	private int _combIdx1;
	private int _combIdx2;
	private int _combIdx3;
	private int _apIdx0;
	private int _apIdx1;

	internal void Init(uint sender, bool privateChannel)
	{
		if (_initialized)
		{
			return;
		}

		Sender = sender;
		PrivateChannel = privateChannel;
		_initialized = true;
		gameObject.name = "QSB_RadioVoice_" + sender + (privateChannel ? "_private" : "_public");
		_source = GetComponent<AudioSource>();
		if (_source == null)
		{
			_source = gameObject.AddComponent<AudioSource>();
		}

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
		_source.bypassEffects = false; // The playback PCM stream is supplied by OnAudioFilterRead.
		_source.bypassListenerEffects = true;
		_source.bypassReverbZones = true;

		var rate = AudioSettings.outputSampleRate;
		if (rate <= 0)
		{
			rate = 48000;
		}

		_dspRate = rate;
		AllocateDsp(rate);
	}

	/// <summary>Applies the routed path for this frame. Disallowed paths stop and release the stream immediately.</summary>
	internal void SetPath(bool allowed, bool spatial, float gain, float interference, bool dream, bool dead, Vector3 worldPosition)
	{
		if (!allowed)
		{
			StopAndClear();
			return;
		}

		if (!_initialized)
		{
			return;
		}

		var blend = spatial ? 1f : 0f;
		if (!Mathf.Approximately(_source.spatialBlend, blend))
		{
			_source.spatialBlend = blend;
		}

		if (spatial)
		{
			transform.position = worldPosition;
		}

		_targetGain = Mathf.Clamp(gain, 0f, 4f);
		_targetInterference = Mathf.Clamp01(interference);
		_targetDream = dream ? 1f : 0f;
		_targetDead = dead ? 1f : 0f;
	}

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
			return;
		}

		for (var i = 0; i < _incoming.Count; i++)
		{
			if (_incoming[i].Sequence == sequence)
			{
				return;
			}
		}

		if (_incoming.Count >= MaxIncomingFrames)
		{
			return;
		}

		_incoming.Add(new IncomingFrame { Sequence = sequence, Payload = payload });
		_lastPacketTime = now;
	}

	/// <summary>Main-thread clock: releases de-duplicated frames into the audio ring after the 80 ms jitter delay.</summary>
	internal void Tick(float now)
	{
		if (!_initialized || !_started)
		{
			return;
		}

		if (now < _playStartTime)
		{
			return;
		}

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
					if (!WriteFrame(_lastFrame))
					{
						break;
					}
				}
				else if (!WritePlcFrame())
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
					// A long outage is a new start, not a reason to stretch stale audio.
					_nextSeq = _incoming[bestIndex].Sequence;
					_hasLastFrame = false;
					_concealDecay = 1f;
					continue;
				}

				// A later packet is already here, but the missing one may still be
				// in flight. Keep waiting while decoded audio covers the gap; only
				// conceal once the buffer is nearly empty.
				if (BufferedSamples() > PlcWaitSamples)
				{
					break;
				}

				if (!WritePlcFrame())
				{
					break;
				}

				_nextSeq = unchecked((ushort)(_nextSeq + 1));
				continue;
			}

			break;
		}
	}

	/// <summary>Stops output and drops pending audio; the next burst starts fresh after the jitter delay.</summary>
	internal void StopAndClear()
	{
		if (!_initialized)
		{
			return;
		}

		_dropOutput = true;
		if (_source != null && _source.isPlaying)
		{
			_source.Stop();
		}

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

	/// <summary>Immediate release used on disconnect and channel switches.</summary>
	internal void ReleaseNow()
	{
		_dropOutput = true;
		if (_source != null && _source.isPlaying)
		{
			_source.Stop();
		}

		_incoming.Clear();
		_started = false;
		_initialized = false;
	}

	private void OnDestroy()
	{
		_dropOutput = true;
		if (_source != null && _source.isPlaying)
		{
			_source.Stop();
		}

		if (_silenceClip != null)
		{
			Destroy(_silenceClip);
			_silenceClip = null;
		}

		_incoming.Clear();
		_initialized = false;
	}

	private static int SeqDiff(ushort a, ushort b) => unchecked((short)(a - b));

	private bool IsRingEmpty()
	{
		return _writeIndex == Volatile.Read(ref _readIndex);
	}

	private int FreeSamples()
	{
		return RingCapacity - (_writeIndex - Volatile.Read(ref _readIndex));
	}

	private int BufferedSamples()
	{
		return _writeIndex - Volatile.Read(ref _readIndex);
	}

	private void PruneLate()
	{
		for (var i = _incoming.Count - 1; i >= 0; i--)
		{
			if (SeqDiff(_incoming[i].Sequence, _nextSeq) < 0)
			{
				_incoming.RemoveAt(i);
			}
		}
	}

	private bool WriteFrame(float[] frame)
	{
		var free = FreeSamples();
		if (free < FrameSamples)
		{
			return false;
		}

		var write = _writeIndex;
		for (var i = 0; i < FrameSamples; i++)
		{
			_ring[(write + i) & RingMask] = frame[i];
		}

		Volatile.Write(ref _writeIndex, write + FrameSamples);
		return true;
	}

	private bool WritePlcFrame()
	{
		if (_hasLastFrame)
		{
			_concealDecay *= 0.65f;
			var gain = _concealDecay;
			for (var i = 0; i < FrameSamples; i++)
			{
				_plcFrame[i] = _lastFrame[i] * gain;
			}
		}
		else
		{
			Array.Clear(_plcFrame, 0, FrameSamples);
		}

		return WriteFrame(_plcFrame);
	}

	private void EnsureSourcePlaying()
	{
		if (_source == null || _source.isPlaying)
		{
			return;
		}

		var rate = AudioSettings.outputSampleRate;
		if (rate > 0 && rate != _dspRate)
		{
			_dspRate = rate;
			AllocateDsp(rate);
		}

		if (_needsReset)
		{
			_writeIndex = 0;
			_readIndex = 0;
			ResetDspState();
			_needsReset = false;
		}

		_source.clip = _silenceClip;
		_dropOutput = false;
		_source.Play();
	}

	private void AllocateDsp(int rate)
	{
		_dspRate = rate;
		_rateScale = rate / 48000f;
		_resampleStep = (double)SampleRate / rate;
		_hpCoef = (float)(1.0 / (1.0 + 2.0 * Math.PI * 80.0 / rate));
		_compAttack = 1f - (float)Math.Exp(-1.0 / (0.005 * rate));
		_compRelease = 1f - (float)Math.Exp(-1.0 / (0.080 * rate));
		_paramSmooth = 1f - (float)Math.Exp(-1.0 / (0.050 * rate));
		_gainSmooth = 1f - (float)Math.Exp(-1.0 / (0.015 * rate));
		_gateSmooth = 1f - (float)Math.Exp(-1.0 / (0.002 * rate));
		_limRelease = (float)Math.Exp(-1.0 / (0.120 * rate));
		_comb0 = new float[Math.Max(1, (int)(rate * 0.0297f))];
		_comb1 = new float[Math.Max(1, (int)(rate * 0.0371f))];
		_comb2 = new float[Math.Max(1, (int)(rate * 0.0411f))];
		_comb3 = new float[Math.Max(1, (int)(rate * 0.0437f))];
		_ap0 = new float[Math.Max(1, (int)(rate * 0.0050f))];
		_ap1 = new float[Math.Max(1, (int)(rate * 0.0017f))];
		ResetDspState();
	}

	private void ResetDspState()
	{
		_resampleFrac = 0d;
		_resampleCur = 0f;
		_resampleNext = 0f;
		_resampleHaveCur = false;
		_resampleHaveNext = false;
		_hpPrevIn = 0f;
		_hpPrevOut = 0f;
		_lpState = 0f;
		_compEnv = 0f;
		_limEnv = 0f;
		_gainCur = 0f;
		_interfCur = 0f;
		_dreamCur = 0f;
		_deadCur = 0f;
		_wetCur = 0f;
		_gateCur = 1f;
		_gateTarget = 1f;
		_gateTimer = 0f;
		_combDamp0 = 0f;
		_combDamp1 = 0f;
		_combDamp2 = 0f;
		_combDamp3 = 0f;
		_combIdx0 = 0;
		_combIdx1 = 0;
		_combIdx2 = 0;
		_combIdx3 = 0;
		_apIdx0 = 0;
		_apIdx1 = 0;
		if (_comb0 != null)
		{
			Array.Clear(_comb0, 0, _comb0.Length);
			Array.Clear(_comb1, 0, _comb1.Length);
			Array.Clear(_comb2, 0, _comb2.Length);
			Array.Clear(_comb3, 0, _comb3.Length);
			Array.Clear(_ap0, 0, _ap0.Length);
			Array.Clear(_ap1, 0, _ap1.Length);
		}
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
		if (data == null || channels <= 0 || _comb0 == null || _comb1 == null || _comb2 == null
			|| _comb3 == null || _ap0 == null || _ap1 == null)
		{
			if (data != null)
			{
				Array.Clear(data, 0, data.Length);
			}

			return;
		}

		if (_dropOutput)
		{
			Array.Clear(data, 0, data.Length);
			return;
		}

		var targetGain = _targetGain;
		var targetInterference = _targetInterference;
		var targetDream = _targetDream;
		var targetDead = _targetDead;
		var frames = data.Length / channels;
		var rate = _dspRate;
		var step = _resampleStep;

		for (var frame = 0; frame < frames; frame++)
		{
			if (!_resampleHaveCur)
			{
				if (TryReadRing(out _resampleCur))
				{
					_resampleHaveCur = true;
				}
				else
				{
					_resampleCur = 0f;
					_resampleNext = 0f;
					_resampleHaveCur = true;
					_resampleHaveNext = true;
				}
			}

			if (!_resampleHaveNext)
			{
				if (TryReadRing(out _resampleNext))
				{
					_resampleHaveNext = true;
				}
				else
				{
					_resampleNext = 0f;
					_resampleHaveNext = true;
				}
			}

			var input = _resampleCur + (_resampleNext - _resampleCur) * (float)_resampleFrac;
			var consume = VoiceResampler.Advance(ref _resampleFrac, step);
			for (var stepped = 0; stepped < consume; stepped++)
			{
				_resampleCur = _resampleNext;
				_resampleHaveCur = true;
				_resampleHaveNext = false;
				if (stepped + 1 < consume)
				{
					if (TryReadRing(out _resampleNext))
					{
						_resampleHaveNext = true;
					}
					else
					{
						_resampleNext = 0f;
					}
				}
			}

			_gainCur += (targetGain - _gainCur) * _gainSmooth;
			_interfCur += (targetInterference - _interfCur) * _paramSmooth;
			_dreamCur += (targetDream - _dreamCur) * _paramSmooth;
			_deadCur += (targetDead - _deadCur) * _paramSmooth;

			// DC blocker.
			var hp = _hpCoef * (_hpPrevOut + input - _hpPrevIn);
			_hpPrevIn = input;
			_hpPrevOut = hp;

			// Radio band low-pass, tightened by interference, dream and dead signal paths.
			var alphaLp = 0.38f * _rateScale - 0.16f * _interfCur - 0.13f * _dreamCur - 0.16f * _deadCur;
			if (alphaLp < 0.025f)
			{
				alphaLp = 0.025f;
			}
			else if (alphaLp > 0.95f)
			{
				alphaLp = 0.95f;
			}

			_lpState += alphaLp * (hp - _lpState);
			var sample = _lpState;

			// Interference: soft gain reduction and short, smooth dropouts of the voice itself.
			_gateTimer -= 1f;
			if (_gateTimer <= 0f)
			{
				_gateTimer = rate * 0.018f;
				_gateSeed = unchecked(_gateSeed * 1664525u + 1013904223u);
				var r = ((_gateSeed >> 8) & 0xFFFFu) / 65535f;
				_gateTarget = _interfCur > 0.02f && r < _interfCur * 0.6f ? 0f : 1f;
			}

			_gateCur += (_gateTarget - _gateCur) * _gateSmooth;
			sample *= _gateCur * (1f - 0.45f * _interfCur);

			// Compressor (roughly 4:1 above 0.12, smooth attack/release).
			var abs = sample < 0f ? -sample : sample;
			var envCoef = abs > _compEnv ? _compAttack : _compRelease;
			_compEnv += (abs - _compEnv) * envCoef;
			if (_compEnv > 0.12f)
			{
				var ratio = 0.12f / _compEnv;
				var root = (float)Math.Sqrt(ratio);
				sample *= root * (float)Math.Sqrt(root);
			}

			// Reverb built from delayed copies of the decoded voice, stronger in dream/dead states.
			var wetTarget = 0.025f + 0.32f * _dreamCur + 0.12f * _deadCur;
			_wetCur += (wetTarget - _wetCur) * _paramSmooth;
			if (_wetCur > 0.001f)
			{
				var feed = sample * 0.6f;
				var c0 = Comb(feed, _comb0, ref _combIdx0, ref _combDamp0);
				var c1 = Comb(feed, _comb1, ref _combIdx1, ref _combDamp1);
				var c2 = Comb(feed, _comb2, ref _combIdx2, ref _combDamp2);
				var c3 = Comb(feed, _comb3, ref _combIdx3, ref _combDamp3);
				var wet = (c0 + c1 + c2 + c3) * 0.25f;
				wet = Allpass(wet, _ap0, ref _apIdx0, 0.5f);
				wet = Allpass(wet, _ap1, ref _apIdx1, 0.5f);
				sample = sample * (1f - 0.3f * _wetCur) + wet * _wetCur;
			}

			sample *= _gainCur;

			// Peak limiter with smooth release.
			var peak = sample < 0f ? -sample : sample;
			if (peak > _limEnv)
			{
				_limEnv = peak;
			}
			else
			{
				_limEnv *= _limRelease;
			}

			if (_limEnv > 0.85f)
			{
				sample *= 0.85f / _limEnv;
			}

			if (sample > 0.95f)
			{
				sample = 0.95f;
			}
			else if (sample < -0.95f)
			{
				sample = -0.95f;
			}

			if (sample > -1e-20f && sample < 1e-20f)
			{
				sample = 0f;
			}

			var offset = frame * channels;
			for (var c = 0; c < channels; c++)
			{
				data[offset + c] = sample;
			}
		}
	}

	private static float Comb(float input, float[] buffer, ref int index, ref float damp)
	{
		var delayed = buffer[index];
		damp = delayed * 0.75f + damp * 0.25f;
		buffer[index] = input + damp * 0.72f;
		index++;
		if (index >= buffer.Length)
		{
			index = 0;
		}

		return delayed;
	}

	private static float Allpass(float input, float[] buffer, ref int index, float feedback)
	{
		var delayed = buffer[index];
		var output = -input + delayed;
		buffer[index] = input + delayed * feedback;
		index++;
		if (index >= buffer.Length)
		{
			index = 0;
		}

		return output;
	}
}
