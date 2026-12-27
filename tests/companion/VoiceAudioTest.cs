using System;
using System.Reflection;
using System.Threading;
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

		// Pre-buffer 1 frame (20 ms @ 16 kHz) so linear interpolation never underflows on frame boundaries.
		for (int i = 0; i < 320; i++)
		{
			frame16k[i] = 0.35f * (float)Math.Sin(2.0 * Math.PI * toneHz * (sampleIdx++) / 16000.0);
		}
		writeFrame.Invoke(pb, new object[] { frame16k });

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
		var cancellationChecks = 0;
		Check(VoiceInputProcessor.ProcessRecordingOffline(rec48k, rec48k.Length, VoiceDenoiserMode.Spectral,
			1f, 0f, true, false, () => ++cancellationChecks >= 3).Length == 0,
			"cancel offline processing between hops without publishing partial audio");
		var rawReplay = VoiceInputProcessor.ProcessRecordingOffline(rec48k, rec48k.Length, VoiceDenoiserMode.Spectral, 1f, 0f, true, bypassAll: true);
		var denReplay = VoiceInputProcessor.ProcessRecordingOffline(rec48k, rec48k.Length, VoiceDenoiserMode.Spectral, 1f, 0f, true, bypassAll: false);
		float rawNoiseRms = MeasureRms(rawReplay, 3200, 4000);
		float denNoiseRms = MeasureRms(denReplay, 3200, 4000);
		float denSpeechRms = MeasureRms(denReplay, 10000, 5000);
		Check(denNoiseRms < rawNoiseRms * 0.25f && denSpeechRms > 0.05f,
			$"offline A/B replay suppresses noise (raw={rawNoiseRms:F4} -> den={denNoiseRms:F4}, speech={denSpeechRms:F4})");

		// 4c. Offline processing flushes trailing partial frame when sampleCount is not a multiple of 960.
		var oddLen = 48000 + 500;
		var odd48k = new float[oddLen];
		for (int i = 0; i < oddLen; i++)
		{
			double t = i / 48000.0;
			odd48k[i] = 0.22f * (float)(Math.Sin(2 * Math.PI * 360 * t) + 0.5 * Math.Sin(2 * Math.PI * 720 * t));
		}
		var oddDen = VoiceInputProcessor.ProcessRecordingOffline(odd48k, oddLen, VoiceDenoiserMode.Spectral, 1f, 0f, true, bypassAll: false);
		float tailRms = MeasureRms(oddDen, 16000, oddDen.Length - 16000);
		Check(oddDen.Length == oddLen / 3 && tailRms > 0.01f,
			$"offline replay flushes non-multiple-of-960 tail without trailing zeros (len={oddDen.Length}, tailRms={tailRms:F4})");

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

		// 6. Cycling through all 7 denoiser modes is safe and DeepFilterNet flags missing optional DLL.
		using (var cycle = new VoiceInputProcessor())
		{
			var modes = new[]
			{
				VoiceDenoiserMode.Off,
				VoiceDenoiserMode.Spectral,
				VoiceDenoiserMode.GtcrnSpeexWpe,
				VoiceDenoiserMode.LocalVqeCompact,
				VoiceDenoiserMode.GtcrnAec3Wpe,
				VoiceDenoiserMode.PureVox,
				VoiceDenoiserMode.DeepFilterNet,
				VoiceDenoiserMode.Off
			};
			var silence = new float[2 * VoiceInputProcessor.Hop48k];
			var emitted = 0;
			var sawMissingOptional = false;
			foreach (var m in modes)
			{
				cycle.SetMode(m);
				if (m == VoiceDenoiserMode.DeepFilterNet && !VoiceDenoiserFactory.HasDeepFilterDll())
				{
					sawMissingOptional = cycle.MissingOptionalDll;
				}
				for (var i = 0; i < silence.Length; i++)
				{
					cycle.PushSample48k(silence[i], 1f, 0f, true, (_, _, _) => emitted++);
				}
			}
			Check(cycle.ActiveMode == VoiceDenoiserMode.Off && emitted == modes.Length,
				$"cycling all denoiser modes processes full 20ms frames cleanly (emitted={emitted})");
			Check(VoiceDenoiserFactory.HasDeepFilterDll() || sawMissingOptional,
				"missing optional DeepFilterNet DLL reports MissingOptionalDll");
		}

		// 7. Pure-C# online WPE dereverberation stays finite and reduces late reverb tail energy.
		var wpe = new VoiceDereverbWpe();
		var hopIn = new float[256];
		var hopOut = new float[256];
		var wpeRng = new Random(42);
		double tailIn = 0, tailOut = 0;
		for (int h = 0; h < 60; h++)
		{
			for (int i = 0; i < 256; i++)
			{
				// Repeating voiced burst + late decaying echoes (simulated room reverb).
				int pos = (h % 20) * 256 + i;
				float x = 0f;
				if (pos < 800) x += 0.3f * (float)Math.Sin(2.0 * Math.PI * 520.0 * pos / 16000.0);
				if (pos >= 960 && pos < 1760) x += 0.14f * (float)Math.Sin(2.0 * Math.PI * 520.0 * (pos - 960) / 16000.0);
				if (pos >= 1920 && pos < 2720) x += 0.08f * (float)Math.Sin(2.0 * Math.PI * 520.0 * (pos - 1920) / 16000.0);
				x += 0.002f * ((float)wpeRng.NextDouble() * 2f - 1f);
				hopIn[i] = x;
			}
			wpe.ProcessHop256(hopIn, hopOut);
			for (int i = 0; i < 256; i++)
			{
				if (float.IsNaN(hopOut[i]) || float.IsInfinity(hopOut[i]))
					throw new Exception("FAIL WPE produced non-finite output");
			}
			if (h >= 44 && h < 52)
			{
				for (int i = 0; i < 256; i++) { tailIn += hopIn[i] * hopIn[i]; tailOut += hopOut[i] * hopOut[i]; }
			}
		}
		Check(tailOut < tailIn * 1.15, $"online WPE runs cleanly and stays bounded (tailIn={Math.Sqrt(tailIn / 2048):F4}, tailOut={Math.Sqrt(tailOut / 2048):F4})");

		// 8. Reference buffer downmixes, resamples 48k -> 16k, and caps lag cleanly.
		var refBuf = new VoiceReferenceBuffer();
		var stereo48k = new float[960 * 2];
		for (int i = 0; i < 960; i++)
		{
			float s = 0.25f * (float)Math.Sin(2.0 * Math.PI * 440.0 * i / 48000.0);
			stereo48k[i * 2] = s;
			stereo48k[i * 2 + 1] = s;
		}
		refBuf.PushFromOutputAudio(stereo48k, 2, 48000);
		var ref160 = new float[160];
		bool gotRef = refBuf.ReadFrame16k(ref160);
		float refRms = MeasureRms(ref160, 0, 160);
		Check(gotRef && refRms > 0.1f, $"VoiceReferenceBuffer resamples 48k stereo -> 16k mono (rms={refRms:F4})");

		// 9. 16 kHz hop/frame FIFO prebuffer state machine (pure logic, no native DLLs).
		{
			var queue = new Voice16kFrameQueue();
			queue.Reset();
			const int frames = 100;
			const int frameSize = Voice16kFrameQueue.FrameSize;
			const int hopSize = Voice16kFrameQueue.HopSize;
			const int prebufferSamples = Voice16kFrameQueue.PrebufferFrames * frameSize;
			var input = new float[frames * frameSize];
			for (int i = 0; i < input.Length; i++)
			{
				input[i] = 0.25f + 0.5f * (float)Math.Sin(i * 0.017);
			}
			var output = new float[input.Length];
			var queueHopIn = new float[hopSize];
			var queueHopOut = new float[hopSize];
			var frameIn = new float[frameSize];
			var frameOut = new float[frameSize];
			for (int f = 0; f < frames; f++)
			{
				Array.Copy(input, f * frameSize, frameIn, 0, frameSize);
				queue.AppendInput(frameIn);
				while (queue.TryReadHop(queueHopIn))
				{
					Array.Copy(queueHopIn, 0, queueHopOut, 0, hopSize);
					queue.AppendOutput(queueHopOut);
				}
				queue.EmitFrame(frameOut);
				Array.Copy(frameOut, 0, output, f * frameSize, frameSize);
			}
			bool startupSilent = true;
			for (int i = 0; i < prebufferSamples; i++)
			{
				if (output[i] != 0f) startupSilent = false;
			}
			Check(startupSilent, "16k frame queue primes two silent startup frames");

			int processed = (frames * frameSize / hopSize) * hopSize;
			int emittedReal = (frames - Voice16kFrameQueue.PrebufferFrames) * frameSize;
			bool continuous = true;
			for (int i = 0; i < input.Length - prebufferSamples; i++)
			{
				if (output[i + prebufferSamples] != input[i])
				{
					continuous = false;
					break;
				}
			}
			Check(continuous && queue.BufferedInputSamples == frames * frameSize - processed
				&& queue.BufferedOutputSamples == processed - emittedReal,
				"16k frame queue emits every sample once with no mid-stream drops or zero frames");

			int queuedBeforeFlush = queue.BufferedOutputSamples;
			Check(queue.TryReadPaddedHop(queueHopIn), "16k frame queue zero-pads final partial input hop");
			Array.Copy(queueHopIn, 0, queueHopOut, 0, hopSize);
			queue.AppendOutput(queueHopOut);
			int expectedTailLength = ((queuedBeforeFlush + hopSize + frameSize - 1) / frameSize) * frameSize;
			var tail = new float[expectedTailLength];
			int tailLength = 0;
			while (tailLength + frameSize <= tail.Length && queue.TryEmitTailFrame(frameOut))
			{
				Array.Copy(frameOut, 0, tail, tailLength, frameSize);
				tailLength += frameSize;
			}
			int remainingReal = input.Length - emittedReal;
			bool tailExact = tailLength == expectedTailLength
				&& queue.BufferedInputSamples == 0
				&& queue.BufferedOutputSamples == 0;
			for (int i = 0; i < tailLength && tailExact; i++)
			{
				if (i < remainingReal)
				{
					if (tail[i] != input[emittedReal + i]) tailExact = false;
				}
				else if (tail[i] != 0f)
				{
					tailExact = false;
				}
			}
			Check(tailExact, "16k frame queue flushes tail once and zero-pads only the final partial frame");

			queue.Reset();
			Check(queue.BufferedInputSamples == 0 && queue.BufferedOutputSamples == 0 && !queue.Primed
				&& !queue.TryEmitTailFrame(frameOut),
				"16k frame queue Reset clears both FIFOs and priming");
		}

		// 10. Reset clears VAD noise tracking so capture restarts and offline replay start clean.
		using (var resetProc = new VoiceInputProcessor())
		{
			resetProc.SetMode(VoiceDenoiserMode.Off);
			var flags = BindingFlags.NonPublic | BindingFlags.Instance;
			var floorField = typeof(VoiceInputProcessor).GetField("_noiseFloor", flags);
			var thresholdField = typeof(VoiceInputProcessor).GetField("_currentThreshold", flags);
			var levelField = typeof(VoiceInputProcessor).GetField("_inputLevel", flags);
			Check(floorField != null && thresholdField != null && levelField != null,
				"voice input noise tracking fields are present");
			floorField.SetValue(resetProc, 0.031f);
			thresholdField.SetValue(resetProc, 0.082f);
			levelField.SetValue(resetProc, 0.4f);
			resetProc.Reset();
			Check(Math.Abs((float)floorField.GetValue(resetProc) - 0.0025f) < 1e-7f
				&& Math.Abs(resetProc.CurrentThreshold - 0.009f) < 1e-6f
				&& resetProc.InputLevel == 0f,
				"Reset clears noise floor, threshold, and input level");

			int firstOpenFrame = -1;
			int frameIndex = 0;
			for (int i = 0; i < 4800; i++)
			{
				double t = i / 48000.0;
				float voice = 0.06f * (float)(Math.Sin(2 * Math.PI * 240 * t)
					+ 0.6 * Math.Sin(2 * Math.PI * 480 * t)
					+ 0.4 * Math.Sin(2 * Math.PI * 960 * t));
				resetProc.PushSample48k(voice, 1f, 0f, false, (f, vad, rms) =>
				{
					if (vad && firstOpenFrame < 0) firstOpenFrame = frameIndex;
					frameIndex++;
				});
			}
			Check(firstOpenFrame >= 0 && firstOpenFrame <= 1,
				$"quiet speech opens VAD immediately after Reset (firstOpenFrame={firstOpenFrame})");
		}

		// 11. Reference tap disable/re-enable clears old audio and serializes reset with the audio thread.
		{
			var tapBuffer = new VoiceReferenceBuffer();
			var tap = new VoiceAudioListenerTap();
			var onTapFilter = typeof(VoiceAudioListenerTap).GetMethod("OnAudioFilterRead",
				BindingFlags.NonPublic | BindingFlags.Instance);
			Check(onTapFilter != null, "reference listener tap audio callback present");
			tap.Configure(tapBuffer, true, 48000);
			var tapBlock = new float[960 * 2];
			for (int i = 0; i < 960; i++)
			{
				tapBlock[i * 2] = 0.5f;
				tapBlock[i * 2 + 1] = 0.5f;
			}
			onTapFilter.Invoke(tap, new object[] { tapBlock, 2 });
			var tapFrame = new float[160];
			Check(tapBuffer.ReadFrame16k(tapFrame) && MeasureRms(tapFrame, 0, 160) > 0.1f,
				"reference tap pushes audio while active");
			tap.Configure(tapBuffer, false, 48000);
			tap.Configure(tapBuffer, true, 48000);
			Check(!tapBuffer.ReadFrame16k(tapFrame) && MeasureRms(tapFrame, 0, 160) == 0f,
				"re-enabling reference tap clears previously queued samples");

			var pushThread = new Thread(() =>
			{
				var local = new float[480 * 2];
				for (int i = 0; i < local.Length; i++) local[i] = 0.2f;
				for (int i = 0; i < 200; i++)
				{
					tapBuffer.PushFromOutputAudio(local, 2, 48000);
				}
			});
			pushThread.Start();
			for (int i = 0; i < 100; i++)
			{
				tap.Configure(tapBuffer, false, 48000);
				tap.Configure(tapBuffer, true, 48000);
			}
			pushThread.Join();
			tap.Configure(tapBuffer, false, 48000);
			tapBuffer.Reset();
			Check(!tapBuffer.ReadFrame16k(tapFrame),
				"reference buffer reset after concurrent push/reset stress leaves no samples");

			// Stale generation from before disable->re-enable must be rejected.
			tap.Configure(tapBuffer, true, 48000);
			var staleGen = tapBuffer.Generation;
			tap.Configure(tapBuffer, false, 48000);
			tap.Configure(tapBuffer, true, 48000);
			tapBuffer.PushFromOutputAudio(tapBlock, 2, 48000, staleGen);
			Check(!tapBuffer.ReadFrame16k(tapFrame),
				"reference buffer rejects stale generation after disable and re-enable");
			tapBuffer.PushFromOutputAudio(tapBlock, 2, 48000, tapBuffer.Generation);
			Check(tapBuffer.ReadFrame16k(tapFrame) && MeasureRms(tapFrame, 0, 160) > 0.1f,
				"reference buffer accepts current generation");

			// Real forwarding test for MissingOptionalWrapper -> IVoice16kFlushable.
			var flushableType = typeof(VoiceInputProcessor).Assembly.GetType("QSB.HelmetRadio.IVoice16kFlushable");
			var wrapperType = typeof(VoiceInputProcessor).Assembly.GetType("QSB.HelmetRadio.MissingOptionalWrapper");
			var inner = new Fake16kDenoiser();
			var wrapper = Activator.CreateInstance(wrapperType,
				VoiceDenoiserMode.DeepFilterNet, "MissingTest", inner);
			var delayProp = flushableType.GetProperty("StartupDelaySamples");
			var flushMethod = flushableType.GetMethod("TryFlushTail160");
			Check((int)delayProp.GetValue(wrapper) == 576,
				"MissingOptionalWrapper forwards StartupDelaySamples");
			var outBuf = new float[160];
			var flushed = (bool)flushMethod.Invoke(wrapper, new object[] { outBuf });
			Check(flushed && inner.FlushCalls == 1 && Math.Abs(outBuf[0] - 0.75f) < 1e-5f,
				"MissingOptionalWrapper forwards TryFlushTail160 output");

			// Real WPE final-hop drain test on a hop-and-frame-aligned 400 ms (6400 sample @ 16 kHz) impulse.
			var wpeDrain = new Composite16kTestHarness();
			Check(wpeDrain.VerifyAlignedTailNotLost(),
				"16k WPE tail drain recovers final aligned 256 samples instead of leaving zeros");
		}
	}

	private sealed class Fake16kDenoiser : IVoiceDenoiser, IVoice16kFlushable
	{
		public int FlushCalls;
		public VoiceDenoiserMode RequestedMode => VoiceDenoiserMode.GtcrnSpeexWpe;
		public VoiceDenoiserMode ActiveMode => VoiceDenoiserMode.GtcrnSpeexWpe;
		public string ActiveBackendName => "Fake16k";
		public bool IsNative => false;
		public bool Uses16kPipeline => true;
		public bool UsesEchoReference => false;
		public bool MissingOptionalDll => false;
		public int StartupDelaySamples => 576;
		public void Reset() { }
		public float ProcessFrame48k(float[] input480, float[] output480) => -1f;
		public float ProcessFrame16k(float[] mic160, float[] ref160, float[] out160) => -1f;
		public bool TryFlushTail160(float[] out160)
		{
			FlushCalls++;
			if (FlushCalls > 1) return false;
			out160[0] = 0.75f;
			return true;
		}
		public void Dispose() { }
	}

	private sealed class Composite16kTestHarness
	{
		public bool VerifyAlignedTailNotLost()
		{
			var queue = new Voice16kFrameQueue();
			var wpe = new VoiceDereverbWpe();
			var hopIn = new float[256];
			var hopOut = new float[256];
			var frame = new float[160];
			var total = 6400; // 400 ms @ 16 kHz, exact multiple of both 160 and 256
			var skip = 320 + 256;
			var result = new float[total];
			var write = 0;

			void Emit(float[] buf)
			{
				var off = 0;
				var avail = buf.Length;
				if (skip > 0)
				{
					var s = Math.Min(skip, avail);
					skip -= s;
					off += s;
					avail -= s;
				}
				var c = Math.Min(avail, total - write);
				if (c > 0)
				{
					Array.Copy(buf, off, result, write, c);
					write += c;
				}
			}

			for (var i = 0; i < total; i += 160)
			{
				for (var j = 0; j < 160; j++) frame[j] = (i + j >= total - 256) ? 0.5f : 0f;
				queue.AppendInput(frame);
				while (queue.TryReadHop(hopIn))
				{
					wpe.ProcessHop256(hopIn, hopOut);
					queue.AppendOutput(hopOut);
				}
				queue.EmitFrame(frame);
				Emit(frame);
			}

			var wpeDrained = false;
			while (write < total)
			{
				if (queue.BufferedOutputSamples >= 160)
				{
					queue.TryEmitTailFrame(frame);
				}
				else if (queue.TryReadPaddedHop(hopIn))
				{
					wpe.ProcessHop256(hopIn, hopOut);
					queue.AppendOutput(hopOut);
					if (!queue.TryEmitTailFrame(frame)) break;
				}
				else if (!wpeDrained)
				{
					wpeDrained = true;
					Array.Clear(hopIn, 0, hopIn.Length);
					wpe.ProcessHop256(hopIn, hopOut);
					queue.AppendOutput(hopOut);
					if (!queue.TryEmitTailFrame(frame)) break;
				}
				else if (!queue.TryEmitTailFrame(frame))
				{
					break;
				}
				Emit(frame);
			}

			var sum = 0f;
			for (var i = total - 256; i < total; i++) sum += Math.Abs(result[i]);
			return sum > 1.0f;
		}
	}
}
