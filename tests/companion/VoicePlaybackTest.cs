using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using QSB.HelmetRadio;

namespace UnityEngine
{
	public class Object
	{
		public string name;
		public static void Destroy(Object o) { }
	}
	public class GameObject : Object
	{
		readonly Dictionary<Type, object> _components = new();
		public Transform transform = new();
		public GameObject(string name = "") { this.name = name; }
		public T AddComponent<T>() where T : new()
		{
			var component = new T();
			_components[typeof(T)] = component;
			if (component is MonoBehaviour mono) mono.gameObject = this;
			return component;
		}
		public T GetComponent<T>() where T : class =>
			_components.TryGetValue(typeof(T), out var component) ? component as T : null;
	}
	public class Transform { public Vector3 position; }
	public class MonoBehaviour : Object
	{
		public GameObject gameObject;
		public Transform transform => gameObject?.transform;
		public T GetComponent<T>() where T : class => gameObject?.GetComponent<T>();
	}
	public struct Vector3 { public float x, y, z; }
	public static class Mathf
	{
		public static bool Approximately(float a, float b) => Math.Abs(a - b) < 1e-5f;
		public static float Clamp(float v, float lo, float hi) => Math.Max(lo, Math.Min(hi, v));
		public static float Clamp01(float v) => Clamp(v, 0f, 1f);
	}
	public enum AudioRolloffMode { Linear }
	public class AudioClip : Object
	{
		public static AudioClip Create(string name, int length, int channels, int frequency, bool stream) => new();
		public bool SetData(float[] data, int offset) => true;
	}
	public class AudioSource : MonoBehaviour
	{
		public AudioClip clip;
		public bool loop, playOnAwake, isPlaying, bypassEffects, bypassListenerEffects, bypassReverbZones;
		public float volume, spatialBlend, dopplerLevel, spread, minDistance, maxDistance, time;
		public int priority;
		public AudioRolloffMode rolloffMode;
		public void Play() => isPlaying = true;
		public void Stop() => isPlaying = false;
	}
	public static class AudioSettings { public static int outputSampleRate = 48000; }
}

class VoicePlaybackTest
{
	const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

	static void Check(bool ok, string name)
	{
		if (!ok) throw new Exception(name);
		Console.WriteLine("PASS " + name);
	}

	static ushort NextSequence(VoicePlayback playback) =>
		(ushort)typeof(VoicePlayback).GetField("_nextSeq", Private).GetValue(playback);

	static int IncomingCount(VoicePlayback playback) =>
		((ICollection)typeof(VoicePlayback).GetField("_incoming", Private).GetValue(playback)).Count;

	static void Drain(VoicePlayback playback, int samples)
	{
		var read = typeof(VoicePlayback).GetField("_readIndex", Private);
		read.SetValue(playback, (int)read.GetValue(playback) + samples);
	}

	static void Main()
	{
		var fraction = 0.0;
		var consumed = 0;
		for (var i = 0; i < 10; i++) consumed += VoiceResampler.Advance(ref fraction, 2.0);
		Check(consumed == 20 && Math.Abs(fraction) < 1e-9, "step above one consumes every whole input sample");

		fraction = 0.0;
		consumed = 0;
		for (var i = 0; i < 10; i++) consumed += VoiceResampler.Advance(ref fraction, 0.5);
		Check(consumed == 5 && Math.Abs(fraction) < 1e-9, "step below one keeps a fractional position");

		fraction = 0.0;
		consumed = 0;
		for (var i = 0; i < 1000; i++) consumed += VoiceResampler.Advance(ref fraction, 16000.0 / 8000.0);
		Check(consumed == 2000 && Math.Abs(fraction) < 1e-9, "8 kHz output consumes two input samples per frame");

		fraction = 0.0;
		consumed = 0;
		for (var i = 0; i < 44100; i++) consumed += VoiceResampler.Advance(ref fraction, 16000.0 / 44100.0);
		Check(Math.Abs(consumed - 16000) <= 1 && fraction >= 0.0 && fraction < 1.0, "44.1 kHz output consumes at the correct rate");

		var unchanged = 0.25;
		Check(VoiceResampler.Advance(ref unchanged, 0.0) == 0 && unchanged == 0.25, "invalid step is ignored");

		var go = new UnityEngine.GameObject("voice");
		go.AddComponent<UnityEngine.AudioSource>();
		var playback = go.AddComponent<VoicePlayback>();
		playback.Init(1, false);
		var payload = new byte[] { 1 };

		playback.Enqueue(100, payload, 0f);
		playback.Enqueue(101, payload, 0f);
		playback.Tick(.08f);
		Check(NextSequence(playback) == 102, "initial frames advance to the first gap");

		playback.Enqueue(104, payload, .1f);
		playback.Tick(.1f);
		Check(NextSequence(playback) == 102 && IncomingCount(playback) == 1,
			"a short reorder waits while decoded audio is still buffered");

		playback.Enqueue(102, payload, .11f);
		Check(IncomingCount(playback) == 2, "late packet is still accepted while waiting");
		playback.Tick(.11f);
		Check(NextSequence(playback) == 103 && IncomingCount(playback) == 1, "late packet is repaired in order");
		Drain(playback, 320);
		playback.Enqueue(103, payload, .12f);
		playback.Tick(.12f);
		Check(NextSequence(playback) == 104 && IncomingCount(playback) == 1, "following packet stays queued for its turn");
		Drain(playback, 320);
		playback.Tick(.13f);
		Check(IncomingCount(playback) == 0 && NextSequence(playback) == 105, "reordered packets finish in order");

		// Out-of-order first packet within initial jitter delay must not be dropped.
		var go2 = new UnityEngine.GameObject("voice2");
		var source2 = go2.AddComponent<UnityEngine.AudioSource>();
		var playback2 = go2.AddComponent<VoicePlayback>();
		playback2.Init(2, false);
		playback2.Enqueue(101, payload, 0f);
		playback2.Enqueue(100, payload, 0.01f);
		Check(NextSequence(playback2) == 100 && IncomingCount(playback2) == 2,
			"earlier first packet arriving inside jitter delay is kept");
		playback2.Tick(0.08f);
		Check(NextSequence(playback2) == 102 && IncomingCount(playback2) == 0,
			"out-of-order first packets play in sequence");

		// Mid-stream output sample rate change rebuilds DSP even while AudioSource is playing.
		source2.isPlaying = true;
		UnityEngine.AudioSettings.outputSampleRate = 44100;
		playback2.Enqueue(102, payload, 0.10f);
		playback2.Tick(0.10f);
		var dspRate = (int)typeof(VoicePlayback).GetField("_dspRate", Private).GetValue(playback2);
		var step = (double)typeof(VoicePlayback).GetField("_resampleStep", Private).GetValue(playback2);
		Check(dspRate == 44100 && Math.Abs(step - (16000.0 / 44100.0)) < 1e-6,
			"mid-stream output sample rate change rebuilds DSP");

		// The new DspState must reset audio-thread scalars on first use instead of
		// carrying the old resampler phase / filter envelopes into the new rate.
		var resampleFrac = typeof(VoicePlayback).GetField("_resampleFrac", Private);
		var hpPrevIn = typeof(VoicePlayback).GetField("_hpPrevIn", Private);
		var lpState1 = typeof(VoicePlayback).GetField("_lpState1", Private);
		var gainCur = typeof(VoicePlayback).GetField("_gainCur", Private);
		var audioDsp = typeof(VoicePlayback).GetField("_audioDsp", Private);
		resampleFrac.SetValue(playback2, 0.37d);
		hpPrevIn.SetValue(playback2, 0.25f);
		lpState1.SetValue(playback2, 0.25f);
		gainCur.SetValue(playback2, 0.8f);
		var onFilter2 = typeof(VoicePlayback).GetMethod("OnAudioFilterRead", Private);
		onFilter2.Invoke(playback2, new object[] { new float[0], 1 });
		var newState = typeof(VoicePlayback).GetField("_dspState", Private).GetValue(playback2);
		Check(Math.Abs((double)resampleFrac.GetValue(playback2)) < 1e-12
			&& (float)hpPrevIn.GetValue(playback2) == 0f
			&& (float)lpState1.GetValue(playback2) == 0f
			&& (float)gainCur.GetValue(playback2) == 0f
			&& ReferenceEquals(audioDsp.GetValue(playback2), newState),
			"sample rate change resets audio-thread DSP state on first use");
		UnityEngine.AudioSettings.outputSampleRate = 48000;

		// Real Opus encode -> decode + in-band FEC + native PLC + sample-rate drop rendering.
		VoiceCodec.Reset();
		var opusPackets = new byte[8][];
		var pcm = new float[VoicePlayback.FrameSamples];
		var sampleIndex = 0;
		for (var p = 0; p < opusPackets.Length; p++)
		{
			for (var i = 0; i < pcm.Length; i++)
			{
				pcm[i] = 0.35f * (float)Math.Sin(2.0 * Math.PI * 440.0 * (sampleIndex++) / VoicePlayback.SampleRate);
			}
			opusPackets[p] = VoiceCodec.Encode(pcm);
		}

		var go3 = new UnityEngine.GameObject("voice3");
		go3.AddComponent<UnityEngine.AudioSource>();
		var playback3 = go3.AddComponent<VoicePlayback>();
		playback3.Init(3, false);
		playback3.SetPath(new RadioPath { Allowed = true, Credits = true, Gain = 1f }, 1f, 1f, new UnityEngine.Vector3());
		var onFilter = typeof(VoicePlayback).GetMethod("OnAudioFilterRead", Private);
		var stereoBlock = new float[960 * 2];
		double energySum = 0;
		int renderedSamples = 0;

		void RenderBlocks(int count)
		{
			for (var b = 0; b < count; b++)
			{
				Array.Clear(stereoBlock, 0, stereoBlock.Length);
				onFilter.Invoke(playback3, new object[] { stereoBlock, 2 });
				for (var i = 0; i < stereoBlock.Length; i += 2)
				{
					var s = stereoBlock[i];
					if (float.IsNaN(s) || float.IsInfinity(s) || Math.Abs(s) > 0.98f)
						throw new Exception($"Invalid Opus rendered sample {s}");
					energySum += s * s;
					renderedSamples++;
				}
			}
		}

		playback3.Enqueue(200, opusPackets[0], 0.00f);
		playback3.Enqueue(201, opusPackets[1], 0.02f);
		playback3.Enqueue(202, opusPackets[2], 0.04f);
		playback3.Enqueue(204, opusPackets[4], 0.08f); // Drop 203 -> Opus in-band FEC
		playback3.Tick(0.08f);
		Check(NextSequence(playback3) == 203, "real Opus frames decode in order up to gap");

		RenderBlocks(2);
		playback3.Tick(0.12f);
		Check(NextSequence(playback3) == 205 && IncomingCount(playback3) == 0,
			"Opus in-band FEC recovers single missing frame and decodes following frame");

		playback3.Enqueue(207, opusPackets[7], 0.14f); // Drop 205 (PLC) and 206 (FEC)
		RenderBlocks(2);
		playback3.Tick(0.16f);
		RenderBlocks(1);
		playback3.Tick(0.18f);
		RenderBlocks(2);
		var rms = (float)Math.Sqrt(energySum / Math.Max(1, renderedSamples));
		Check(NextSequence(playback3) == 208 && IncomingCount(playback3) == 0 && rms > 0.05f,
			$"Opus PLC/FEC path renders continuous non-zero audio (rms={rms:F4})");

		// Mid-stream output sample rate drop (48 kHz -> 22.05 kHz) must not throw during OnAudioFilterRead.
		UnityEngine.AudioSettings.outputSampleRate = 22050;
		playback3.Enqueue(208, opusPackets[0], 0.20f);
		playback3.Tick(0.20f);
		RenderBlocks(1);
		UnityEngine.AudioSettings.outputSampleRate = 48000;
		Check(true, "mid-stream sample rate drop renders safely via atomic DspState swap");
	}
}
