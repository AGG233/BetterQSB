using System;
using System.Reflection;
using QSB.HelmetRadio;

namespace UnityEngine
{
	public class Object { public string name; public static void Destroy(Object o) { } }
	public class GameObject : Object
	{
		private readonly System.Collections.Generic.Dictionary<Type, object> _c = new();
		public Transform transform = new();
		public GameObject(string name = "") { this.name = name; }
		public T AddComponent<T>() where T : new()
		{
			var c = new T();
			_c[typeof(T)] = c;
			if (c is MonoBehaviour m) m.gameObject = this;
			return c;
		}
		public T GetComponent<T>() where T : class => _c.TryGetValue(typeof(T), out var c) ? c as T : null;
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

static class VoiceAudioTest
{
	const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

	static void Check(bool ok, string name)
	{
		if (!ok) throw new Exception("FAIL " + name);
		Console.WriteLine("PASS voice-audio " + name);
	}

	static float[] RenderPlayback(VoicePlayback pb, RadioPath path, float toneHz, float seconds = 0.6f)
	{
		pb.StopAndClear();
		pb.SetPath(path, 1f, 1f, new UnityEngine.Vector3());
		var writeFrame = typeof(VoicePlayback).GetMethod("WriteFrame", Private);
		var ensurePlay = typeof(VoicePlayback).GetMethod("EnsureSourcePlaying", Private);
		var onFilter = typeof(VoicePlayback).GetMethod("OnAudioFilterRead", Private);
		ensurePlay.Invoke(pb, null);

		int totalFrames16k = (int)(seconds / 0.02f);
		var frame16k = new float[320];
		var outChunks = new float[totalFrames16k * 960];
		var block = new float[960 * 2]; // 20ms stereo @ 48kHz
		int sampleIdx = 0;

		for (int f = 0; f < totalFrames16k; f++)
		{
			for (int i = 0; i < 320; i++)
			{
				frame16k[i] = 0.35f * (float)Math.Sin(2.0 * Math.PI * toneHz * (sampleIdx++) / 16000.0);
			}
			writeFrame.Invoke(pb, new object[] { frame16k });
			Array.Clear(block, 0, block.Length);
			onFilter.Invoke(pb, new object[] { block, 2 });
			for (int i = 0; i < 960; i++)
			{
				float s = block[i * 2];
				if (float.IsNaN(s) || float.IsInfinity(s) || Math.Abs(s) > 0.98f)
					throw new Exception($"Invalid sample {s} at frame {f}");
				outChunks[f * 960 + i] = s;
			}
		}
		return outChunks;
	}

	static float MeasureRms(float[] samples, int start, int count)
	{
		double sum = 0;
		for (int i = start; i < start + count; i++) sum += samples[i] * samples[i];
		return (float)Math.Sqrt(sum / count);
	}

	static float EstimateZeroCrossingHz(float[] samples, int start, int count, int sampleRate)
	{
		int crossings = 0;
		for (int i = start + 1; i < start + count; i++)
		{
			if (samples[i - 1] <= 0f && samples[i] > 0f) crossings++;
		}
		return crossings * (float)sampleRate / count;
	}

	static void Main()
	{
		// 1. Native fallback on non-Windows host must gracefully fall back to pure C# Spectral.
		using (var fallback = VoiceDenoiserFactory.Create(VoiceDenoiserMode.PureVox))
		{
			Check(fallback.ActiveMode == VoiceDenoiserMode.Spectral || fallback.ActiveMode == VoiceDenoiserMode.PureVox,
				"denoiser factory gracefully initializes or falls back");
		}

		// 2. DC offset + 60 Hz hum rejection + VAD stays closed.
		using (var proc = new VoiceInputProcessor())
		{
			proc.SetMode(VoiceDenoiserMode.Spectral);
			float lastRms = 1f;
			int vadCount = 0;
			int frames = 0;
			for (int i = 0; i < 48000; i++)
			{
				float hum = 0.18f + 0.14f * (float)Math.Sin(2.0 * Math.PI * 60.0 * i / 48000.0);
				proc.PushSample48k(hum, 1f, 0f, true, (f, vad, rms) =>
				{
					frames++;
					if (frames > 15) { lastRms = rms; if (vad) vadCount++; }
				});
			}
			Check(lastRms < 0.015f && vadCount == 0, $"DC+60Hz hum rejected (rms={lastRms:F4}, vad={vadCount})");
		}

		// 3. Steady broadband hiss suppressed & speech over noise opens VAD cleanly.
		using (var proc = new VoiceInputProcessor())
		{
			proc.SetMode(VoiceDenoiserMode.Spectral);
			var rng = new Random(123);
			float noiseOutRms = 0f;
			int noiseFrames = 0;
			int noiseVad = 0;
			for (int i = 0; i < 48000; i++)
			{
				float hiss = 0.045f * (float)(rng.NextDouble() * 2.0 - 1.0);
				proc.PushSample48k(hiss, 1f, 0f, true, (f, vad, rms) =>
				{
					noiseFrames++;
					if (noiseFrames > 25) { noiseOutRms += rms; if (vad) noiseVad++; }
				});
			}
			noiseOutRms /= Math.Max(1, noiseFrames - 25);
			Check(noiseOutRms < 0.012f && noiseVad <= 2,
				$"steady broadband hiss suppressed (outRms={noiseOutRms:F4}, vad={noiseVad})");

			int speechVad = 0;
			float speechOutRms = 0f;
			int speechFrames = 0;
			for (int i = 0; i < 24000; i++)
			{
				float hiss = 0.025f * (float)(rng.NextDouble() * 2.0 - 1.0);
				double t = i / 48000.0;
				float voice = 0.10f * (float)(Math.Sin(2 * Math.PI * 240 * t)
					+ 0.7 * Math.Sin(2 * Math.PI * 480 * t)
					+ 0.5 * Math.Sin(2 * Math.PI * 960 * t)
					+ 0.3 * Math.Sin(2 * Math.PI * 1440 * t));
				proc.PushSample48k(hiss + voice, 1f, 0f, true, (f, vad, rms) =>
				{
					speechFrames++;
					if (vad) speechVad++;
					speechOutRms += rms;
				});
			}
			speechOutRms /= Math.Max(1, speechFrames);
			Check(speechVad >= 18 && speechOutRms > 0.05f,
				$"voiced speech opens VAD over noise (vad={speechVad}/{speechFrames}, rms={speechOutRms:F4})");
		}

		// 4. Soft limiter prevents hard clipping.
		float hot = VoiceInputProcessor.SoftLimit(5.0f);
		Check(hot > 0.85f && hot < 0.965f, $"soft limiter smoothly caps hot signal ({hot:F4})");

		// 4b. Offline 5s-style A/B test replay compares raw vs denoised cleanly on the same 48 kHz buffer.
		var rec48k = new float[48000]; // 1.0s test recording: 0.5s noise + 0.5s speech+noise
		var rngAb = new Random(99);
		for (int i = 0; i < rec48k.Length; i++)
		{
			float n = 0.06f * (float)(rngAb.NextDouble() * 2.0 - 1.0) + 0.08f * (float)Math.Sin(2 * Math.PI * 60.0 * i / 48000.0);
			if (i >= 24000)
			{
				double t = i / 48000.0;
				n += 0.14f * (float)(Math.Sin(2 * Math.PI * 260 * t) + 0.6 * Math.Sin(2 * Math.PI * 520 * t));
			}
			rec48k[i] = n;
		}
		var rawReplay = VoiceInputProcessor.ProcessRecordingOffline(rec48k, rec48k.Length, VoiceDenoiserMode.Spectral, 1f, 0f, true, bypassAll: true);
		var denReplay = VoiceInputProcessor.ProcessRecordingOffline(rec48k, rec48k.Length, VoiceDenoiserMode.Spectral, 1f, 0f, true, bypassAll: false);
		float rawNoiseRms = MeasureRms(rawReplay, 3200, 4000);
		float denNoiseRms = MeasureRms(denReplay, 3200, 4000);
		float denSpeechRms = MeasureRms(denReplay, 10000, 5000);
		Check(denNoiseRms < rawNoiseRms * 0.25f && denSpeechRms > 0.05f,
			$"offline A/B replay suppresses noise (raw={rawNoiseRms:F4} -> den={denNoiseRms:F4}, speech={denSpeechRms:F4})");

		// 5. Playback environmental DSP verification.
		var go = new UnityEngine.GameObject("voice");
		go.AddComponent<UnityEngine.AudioSource>();
		var pb = go.AddComponent<VoicePlayback>();
		pb.Init(42, false);

		// 5a. Giant's Deep atmosphere: continuous voice, ZERO silent stutter dropouts!
		var gdAudio = RenderPlayback(pb, new RadioPath { Allowed = true, HelmetComms = true, Gain = 0.9f, GiantsDeepAtmo = 0.85f }, 440f, 0.8f);
		float minWindowRms = float.MaxValue;
		for (int w = 4800; w + 480 <= gdAudio.Length; w += 480) // check every 10ms after warmup
		{
			float r = MeasureRms(gdAudio, w, 480);
			if (r < minWindowRms) minWindowRms = r;
		}
		Check(minWindowRms > 0.05f, $"Giants Deep stays continuous with zero stutter cutouts (min10msRms={minWindowRms:F4})");

		// 5b. Giant's Deep Underwater muffles high frequencies relative to clean Credits voice.
		var cleanHigh = RenderPlayback(pb, new RadioPath { Allowed = true, Credits = true, Gain = 1f }, 2600f, 0.5f);
		var waterHigh = RenderPlayback(pb, new RadioPath { Allowed = true, Gain = 1f, GiantsDeepWater = 1f }, 2600f, 0.5f);
		float cleanRms = MeasureRms(cleanHigh, 9600, 9600);
		float waterRms = MeasureRms(waterHigh, 9600, 9600);
		Check(waterRms < cleanRms * 0.55f, $"Underwater clearly muffles highs (water={waterRms:F4} vs clean={cleanRms:F4})");

		// 5c. Black Hole shifts pitch DOWN (redshift); White Hole shifts pitch UP (blueshift).
		var bhAudio = RenderPlayback(pb, new RadioPath { Allowed = true, Gain = 1f, BlackHole = 1f }, 500f, 0.7f);
		var whAudio = RenderPlayback(pb, new RadioPath { Allowed = true, Gain = 1f, WhiteHole = 1f }, 500f, 0.7f);
		float bhHz = EstimateZeroCrossingHz(bhAudio, 12000, 18000, 48000);
		float whHz = EstimateZeroCrossingHz(whAudio, 12000, 18000, 48000);
		Check(bhHz < 445f && whHz > 555f, $"BlackHole redshift ({bhHz:F1} Hz) vs WhiteHole blueshift ({whHz:F1} Hz)");

		// 5d. Sun Corona, ATP Memory Rewind, Supernova Ghost Echo, and Tornado/Electric Core all render cleanly.
		var sunAudio = RenderPlayback(pb, new RadioPath { Allowed = true, Gain = 1f, SunCorona = 0.9f, Interference = 0.4f }, 440f, 0.5f);
		var memAudio = RenderPlayback(pb, new RadioPath { Allowed = true, Gain = 1f, MemoryRewind = 1f, MemoryRewindProgress = 0.75f }, 440f, 0.5f);
		var deadAudio = RenderPlayback(pb, new RadioPath { Allowed = true, Gain = 0.25f, Dead = true }, 440f, 0.5f);
		var stormAudio = RenderPlayback(pb, new RadioPath { Allowed = true, Gain = 0.9f, GiantsDeepAtmo = 0.8f, GiantsDeepWater = 1f, GiantsDeepStorm = 1f }, 440f, 0.5f);
		Check(MeasureRms(sunAudio, 9600, 9600) > 0.05f
			&& MeasureRms(memAudio, 9600, 9600) > 0.05f
			&& MeasureRms(deadAudio, 9600, 9600) > 0.015f
			&& MeasureRms(stormAudio, 9600, 9600) > 0.03f,
			"Sun Corona, ATP Memory Rewind, Supernova Ghost, and Deep Storm DSP render cleanly");

		// 6. Cycling through all denoiser modes (including DeepFilterNet -> PureVox -> DeepFilterNet) is safe.
		using (var cycle = new VoiceInputProcessor())
		{
			var modes = new[]
			{
				VoiceDenoiserMode.Off,
				VoiceDenoiserMode.Spectral,
				VoiceDenoiserMode.RnNoise,
				VoiceDenoiserMode.DeepFilterNet,
				VoiceDenoiserMode.PureVox,
				VoiceDenoiserMode.DeepFilterNet,
				VoiceDenoiserMode.Off
			};
			var silence = new float[VoiceInputProcessor.Hop48k];
			foreach (var m in modes)
			{
				cycle.SetMode(m);
				for (var i = 0; i < silence.Length; i++)
				{
					cycle.PushSample48k(silence[i], 1f, 0f, true, null);
				}
			}
			Check(cycle.ActiveMode == VoiceDenoiserMode.Off, "cycling all denoiser modes succeeds cleanly");
		}
	}
}
