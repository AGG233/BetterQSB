using System;
using System.Threading;
using UnityEngine;

namespace QSB.HelmetRadio;

/// <summary>
/// Single-producer / single-consumer 16 kHz far-end reference ring buffer fed from Unity's
/// active AudioListener output thread and read by the microphone thread for acoustic echo
/// cancellation (SpeexDSP / WebRTC AEC3 / LocalVQE). The consumer read stays lock-free;
/// producer pushes and resets/activation are serialized by a short lock (no allocations).
/// </summary>
internal sealed class VoiceReferenceBuffer
{
	public const int TargetRate = 16000;
	private const int Capacity = 8192; // power of two (~512 ms @ 16 kHz)
	private const int Mask = Capacity - 1;
	private const int MaxLagSamples = 960; // cap lag to ~60 ms to stay tightly aligned

	private readonly float[] _ring = new float[Capacity];
	private readonly object _sync = new();
	private int _writePos;
	private int _readPos;
	private double _resamplePhase;
	private float _prevSample;
	private bool _hasPrev;
	private bool _enabled = true;
	private int _generation = 1;

	internal int Generation => Volatile.Read(ref _generation);

	public void Reset()
	{
		lock (_sync)
		{
			ResetLocked();
		}
	}

	/// <summary>
	/// Enables/disables the producer and clears all prior samples. Serialized with
	/// <see cref="PushFromOutputAudio"/> so an in-flight audio callback can never
	/// repopulate the buffer after a disable or re-enable reset.
	/// </summary>
	internal int SetActive(bool active)
	{
		lock (_sync)
		{
			if (active)
			{
				ResetLocked();
				_enabled = true;
			}
			else
			{
				_enabled = false;
				ResetLocked();
			}
			return _generation;
		}
	}

	private void ResetLocked()
	{
		Volatile.Write(ref _readPos, Volatile.Read(ref _writePos));
		_resamplePhase = 0.0;
		_prevSample = 0f;
		_hasPrev = false;
		Array.Clear(_ring, 0, _ring.Length);
		var next = unchecked(_generation + 1);
		if (next <= 0) next = 1;
		Volatile.Write(ref _generation, next);
	}

	/// <summary>
	/// Downmixes interleaved output audio and linearly resamples it to 16 kHz into the ring.
	/// Zero allocations; safe to call from Unity's audio thread.
	/// </summary>
	public void PushFromOutputAudio(float[] interleaved, int channels, int sampleRate) =>
		PushFromOutputAudio(interleaved, channels, sampleRate, expectedGeneration: -1);

	internal void PushFromOutputAudio(float[] interleaved, int channels, int sampleRate, int expectedGeneration)
	{
		if (interleaved == null || interleaved.Length == 0 || channels <= 0 || sampleRate <= 0)
		{
			return;
		}

		lock (_sync)
		{
			if (!_enabled || (expectedGeneration >= 0 && _generation != expectedGeneration))
			{
				return;
			}

			var frames = interleaved.Length / channels;
			if (frames <= 0)
			{
				return;
			}

			var invChannels = 1f / channels;
			var step = (double)sampleRate / TargetRate;
			var write = Volatile.Read(ref _writePos);
			var phase = _resamplePhase;
			var prev = _prevSample;
			var hasPrev = _hasPrev;

			for (var i = 0; i < frames; i++)
			{
				var baseIdx = i * channels;
				var sum = 0f;
				for (var c = 0; c < channels; c++)
				{
					sum += interleaved[baseIdx + c];
				}

				var cur = sum * invChannels;
				if (float.IsNaN(cur) || float.IsInfinity(cur)) cur = 0f;
				if (!hasPrev)
				{
					prev = cur;
					hasPrev = true;
				}

				while (phase < 1.0)
				{
					var interp = prev + (cur - prev) * (float)phase;
					_ring[write & Mask] = interp;
					write++;
					phase += step;
				}

				phase -= 1.0;
				prev = cur;
			}

			_resamplePhase = phase;
			_prevSample = prev;
			_hasPrev = hasPrev;
			Volatile.Write(ref _writePos, write);
		}
	}

	/// <summary>
	/// Reads one 160-sample (10 ms @ 16 kHz) reference frame.
	/// Pads with zeros on underrun and skips stale samples if the producer got > 60 ms ahead.
	/// Returns true when real reference samples were read.
	/// </summary>
	public bool ReadFrame16k(float[] dst160)
	{
		if (dst160 == null || dst160.Length == 0)
		{
			return false;
		}

		lock (_sync)
		{
			var count = dst160.Length;
			var write = Volatile.Read(ref _writePos);
			var read = Volatile.Read(ref _readPos);
			var avail = unchecked(write - read);

			if (avail > MaxLagSamples)
			{
				read = unchecked(write - MaxLagSamples);
				avail = MaxLagSamples;
			}

			if (avail <= 0)
			{
				Array.Clear(dst160, 0, count);
				return false;
			}

			var toCopy = avail < count ? avail : count;
			for (var i = 0; i < toCopy; i++)
			{
				dst160[i] = _ring[unchecked(read + i) & Mask];
			}

			if (toCopy < count)
			{
				Array.Clear(dst160, toCopy, count - toCopy);
			}

			Volatile.Write(ref _readPos, unchecked(read + toCopy));
			return true;
		}
	}
}

/// <summary>
/// Read-only tap attached to the active Unity AudioListener to supply speaker output
/// (game SFX/music + teammate voices) to the AEC far-end reference buffer without altering audio.
/// </summary>
public sealed class VoiceAudioListenerTap : MonoBehaviour
{
	private volatile VoiceReferenceBuffer _buffer;
	private volatile bool _active;
	private volatile int _expectedGeneration = -1;
	private volatile int _outputSampleRate = 48000;

	internal void Configure(VoiceReferenceBuffer buffer, bool active, int sampleRate)
	{
		_outputSampleRate = sampleRate > 0 ? sampleRate : 48000;
		if (!active)
		{
			var wasActive = _active;
			var changed = !ReferenceEquals(_buffer, buffer);
			_active = false;
			_expectedGeneration = -1;
			if (changed)
			{
				_buffer?.SetActive(false);
				_buffer = buffer;
				buffer?.SetActive(false);
			}
			else
			{
				_buffer = buffer;
				if (wasActive && buffer != null) buffer.SetActive(false);
			}
			return;
		}

		if (!_active || !ReferenceEquals(_buffer, buffer))
		{
			var previous = _buffer;
			_active = false;
			_expectedGeneration = -1;
			if (previous != null && !ReferenceEquals(previous, buffer))
			{
				previous.SetActive(false);
			}
			_buffer = buffer;
			_expectedGeneration = buffer != null ? buffer.SetActive(true) : -1;
			_active = buffer != null;
			return;
		}

		_buffer = buffer;
		_expectedGeneration = buffer != null ? buffer.Generation : -1;
	}

	private void OnAudioFilterRead(float[] data, int channels)
	{
		if (!_active) return;
		var gen = _expectedGeneration;
		var buf = _buffer;
		if (buf == null) return;
		buf.PushFromOutputAudio(data, channels, _outputSampleRate, gen);
	}
}
