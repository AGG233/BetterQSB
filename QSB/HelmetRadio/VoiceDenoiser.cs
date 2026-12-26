using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace QSB.HelmetRadio;

public enum VoiceDenoiserMode
{
	Off = 0,
	Spectral = 1,
	RnNoise = 2,
	DeepFilterNet = 3,
	PureVox = 4
}

internal interface IVoiceDenoiser : IDisposable
{
	VoiceDenoiserMode RequestedMode { get; }
	VoiceDenoiserMode ActiveMode { get; }
	string ActiveBackendName { get; }
	bool IsNative { get; }
	void Reset();

	/// <summary>
	/// Processes one 480-sample (10 ms @ 48 kHz) mono frame in [-1, 1].
	/// Returns neural VAD probability in [0, 1] when available, or -1f otherwise.
	/// </summary>
	float ProcessFrame48k(float[] input480, float[] output480);
}

internal static class VoiceDenoiserFactory
{
	public const int FrameSize48k = 480;
	public const int SampleRate48k = 48000;

	public static IVoiceDenoiser Create(VoiceDenoiserMode mode)
	{
		switch (mode)
		{
			case VoiceDenoiserMode.Off:
				return new PassThroughDenoiser();
			case VoiceDenoiserMode.Spectral:
				return new SpectralDenoiser(VoiceDenoiserMode.Spectral);
			case VoiceDenoiserMode.RnNoise:
				return TryCreateNative(mode, () => new RnNoiseDenoiser())
					?? new SpectralDenoiser(mode);
			case VoiceDenoiserMode.DeepFilterNet:
				return TryCreateNative(mode, () => new DeepFilterNetDenoiser())
					?? new SpectralDenoiser(mode);
			case VoiceDenoiserMode.PureVox:
				return TryCreateNative(mode, () => new PureVoxDenoiser())
					?? new SpectralDenoiser(mode);
			default:
				return new SpectralDenoiser(VoiceDenoiserMode.Spectral);
		}
	}

	private static IVoiceDenoiser TryCreateNative(VoiceDenoiserMode mode, Func<IVoiceDenoiser> factory)
	{
		try
		{
			return factory();
		}
		catch (Exception)
		{
			return null;
		}
	}

	internal static string ResolveNativeDllPath(string dllFileName)
	{
		var asmDir = Path.GetDirectoryName(typeof(VoiceDenoiserFactory).Assembly.Location);
		if (!string.IsNullOrEmpty(asmDir))
		{
			var inNative = Path.Combine(asmDir, "Native", dllFileName);
			if (File.Exists(inNative)) return inNative;
			var inRoot = Path.Combine(asmDir, dllFileName);
			if (File.Exists(inRoot)) return inRoot;
		}

		var baseDir = AppDomain.CurrentDomain.BaseDirectory;
		if (!string.IsNullOrEmpty(baseDir))
		{
			var inBaseNative = Path.Combine(baseDir, "Native", dllFileName);
			if (File.Exists(inBaseNative)) return inBaseNative;
			var inBase = Path.Combine(baseDir, dllFileName);
			if (File.Exists(inBase)) return inBase;
		}

		return null;
	}
}

internal static class WinNativeLoader
{
	private const uint LoadWithAlteredSearchPath = 0x00000008;
	private static readonly object CacheLock = new();
	private static readonly Dictionary<string, IntPtr> LoadedModules = new(StringComparer.OrdinalIgnoreCase);

	internal static bool IsWindows => Environment.OSVersion.Platform == PlatformID.Win32NT;

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern IntPtr LoadLibraryExW(string lpFileName, IntPtr hFile, uint dwFlags);

	[DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true, ExactSpelling = true)]
	private static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

	internal static IntPtr LoadCached(string path)
	{
		if (!IsWindows || string.IsNullOrEmpty(path) || !File.Exists(path))
		{
			return IntPtr.Zero;
		}

		lock (CacheLock)
		{
			if (LoadedModules.TryGetValue(path, out var existing) && existing != IntPtr.Zero)
			{
				return existing;
			}

			var loaded = LoadLibraryExW(path, IntPtr.Zero, LoadWithAlteredSearchPath);
			if (loaded != IntPtr.Zero)
			{
				LoadedModules[path] = loaded;
			}
			return loaded;
		}
	}

	internal static T GetDelegate<T>(IntPtr module, string exportName) where T : class
	{
		if (module == IntPtr.Zero) return null;
		var proc = GetProcAddress(module, exportName);
		if (proc == IntPtr.Zero) return null;
		return Marshal.GetDelegateForFunctionPointer(proc, typeof(T)) as T;
	}
}

internal sealed class PassThroughDenoiser : IVoiceDenoiser
{
	public VoiceDenoiserMode RequestedMode => VoiceDenoiserMode.Off;
	public VoiceDenoiserMode ActiveMode => VoiceDenoiserMode.Off;
	public string ActiveBackendName => "Off";
	public bool IsNative => false;

	public void Reset() { }

	public float ProcessFrame48k(float[] input480, float[] output480)
	{
		Array.Copy(input480, 0, output480, 0, VoiceDenoiserFactory.FrameSize48k);
		return -1f;
	}

	public void Dispose() { }
}

/// <summary>
/// Pure-C# 48 kHz STFT spectral denoiser (1024-point radix-2 FFT, 512-sample hop,
/// Hann COLA overlap-add, adaptive noise PSD tracker, decision-directed Wiener/MMSE gain
/// with spectral floor and frequency smoothing). Zero native dependencies; also serves as
/// automatic fallback when a native DLL is unavailable.
/// </summary>
internal sealed class SpectralDenoiser : IVoiceDenoiser
{
	private const int FftSize = 1024;
	private const int HopSize = 512;
	private const int Bins = FftSize / 2 + 1;
	private const float GainFloor = 0.075f; // ~-22.5 dB floor prevents musical noise
	private const float AlphaDd = 0.96f;

	private readonly VoiceDenoiserMode _requestedMode;
	private readonly float[] _win = new float[FftSize];
	private readonly float[] _wsumInv = new float[HopSize];
	private readonly float[] _inQueue = new float[FftSize + VoiceDenoiserFactory.FrameSize48k];
	private int _inQueueCount;
	private readonly float[] _outQueue = new float[FftSize + VoiceDenoiserFactory.FrameSize48k];
	private int _outQueueCount;
	private readonly float[] _analysisBuf = new float[FftSize];
	private readonly float[] _olaPrev = new float[HopSize];
	private readonly float[] _re = new float[FftSize];
	private readonly float[] _im = new float[FftSize];
	private readonly float[] _noisePsd = new float[Bins];
	private readonly float[] _prevCleanMag2 = new float[Bins];
	private readonly float[] _gain = new float[Bins];
	private readonly float[] _gainSmooth = new float[Bins];
	private readonly float[] _cosTable = new float[FftSize / 2];
	private readonly float[] _sinTable = new float[FftSize / 2];
	private readonly int[] _bitRev = new int[FftSize];
	private int _warmupFrames;

	public VoiceDenoiserMode RequestedMode => _requestedMode;
	public VoiceDenoiserMode ActiveMode => VoiceDenoiserMode.Spectral;
	public string ActiveBackendName => _requestedMode == VoiceDenoiserMode.Spectral ? "Spectral (C#)" : "Spectral (Fallback)";
	public bool IsNative => false;

	public SpectralDenoiser(VoiceDenoiserMode requestedMode)
	{
		_requestedMode = requestedMode;
		for (var i = 0; i < FftSize; i++)
		{
			_win[i] = 0.5f - 0.5f * (float)Math.Cos(2.0 * Math.PI * i / FftSize);
		}
		for (var i = 0; i < HopSize; i++)
		{
			var s = _win[i] * _win[i] + _win[i + HopSize] * _win[i + HopSize];
			_wsumInv[i] = s > 1e-8f ? 1f / s : 1f;
		}
		for (var i = 0; i < FftSize / 2; i++)
		{
			var angle = -2.0 * Math.PI * i / FftSize;
			_cosTable[i] = (float)Math.Cos(angle);
			_sinTable[i] = (float)Math.Sin(angle);
		}
		var bits = 10; // log2(1024)
		for (var i = 0; i < FftSize; i++)
		{
			var rev = 0;
			var v = i;
			for (var b = 0; b < bits; b++)
			{
				rev = (rev << 1) | (v & 1);
				v >>= 1;
			}
			_bitRev[i] = rev;
		}

		Reset();
	}

	public void Reset()
	{
		Array.Clear(_inQueue, 0, _inQueue.Length);
		Array.Clear(_outQueue, 0, _outQueue.Length);
		Array.Clear(_analysisBuf, 0, _analysisBuf.Length);
		Array.Clear(_olaPrev, 0, _olaPrev.Length);
		Array.Clear(_prevCleanMag2, 0, _prevCleanMag2.Length);
		for (var k = 0; k < Bins; k++)
		{
			_noisePsd[k] = 1e-6f;
			_gain[k] = 1f;
		}
		_inQueueCount = 0;
		_outQueueCount = 0;
		_warmupFrames = 0;
	}

	public float ProcessFrame48k(float[] input480, float[] output480)
	{
		const int n = VoiceDenoiserFactory.FrameSize48k;
		Array.Copy(input480, 0, _inQueue, _inQueueCount, n);
		_inQueueCount += n;

		while (_inQueueCount >= HopSize)
		{
			ProcessHop512();
			_inQueueCount -= HopSize;
			if (_inQueueCount > 0)
			{
				Array.Copy(_inQueue, HopSize, _inQueue, 0, _inQueueCount);
			}
		}

		if (_outQueueCount >= n)
		{
			Array.Copy(_outQueue, 0, output480, 0, n);
			_outQueueCount -= n;
			if (_outQueueCount > 0)
			{
				Array.Copy(_outQueue, n, _outQueue, 0, _outQueueCount);
			}
		}
		else
		{
			// First frame priming (only happens on the very first 10ms hop after reset).
			var pad = n - _outQueueCount;
			Array.Clear(output480, 0, pad);
			if (_outQueueCount > 0)
			{
				Array.Copy(_outQueue, 0, output480, pad, _outQueueCount);
				_outQueueCount = 0;
			}
		}

		return -1f;
	}

	private void ProcessHop512()
	{
		Array.Copy(_analysisBuf, HopSize, _analysisBuf, 0, HopSize);
		Array.Copy(_inQueue, 0, _analysisBuf, HopSize, HopSize);

		for (var i = 0; i < FftSize; i++)
		{
			_re[i] = _analysisBuf[i] * _win[i];
			_im[i] = 0f;
		}

		Fft(_re, _im, false);

		_warmupFrames++;
		// Estimate speech band SNR across 250 Hz .. 3800 Hz (bins 5..82 at 46.875 Hz/bin).
		var bandSig = 0f;
		var bandNoise = 0f;
		for (var k = 5; k <= 82; k++)
		{
			var mag2 = _re[k] * _re[k] + _im[k] * _im[k];
			bandSig += mag2;
			bandNoise += _noisePsd[k];
		}
		var frameSnr = bandSig / (bandNoise + 1e-12f);
		var likelyNoise = _warmupFrames <= 8 || frameSnr < 2.2f;

		for (var k = 0; k < Bins; k++)
		{
			var mag2 = _re[k] * _re[k] + _im[k] * _im[k];
			var noise = _noisePsd[k];

			if (_warmupFrames <= 6)
			{
				noise = _warmupFrames == 1 ? Math.Max(mag2, 1e-9f) : noise * 0.7f + mag2 * 0.3f;
			}
			else if (mag2 < noise)
			{
				// Fast downward adaptation tracks dropping noise floor quickly.
				noise = noise * 0.88f + mag2 * 0.12f;
			}
			else if (likelyNoise)
			{
				// Moderate upward tracking during non-speech frames.
				noise = noise * 0.96f + mag2 * 0.04f;
			}
			else if (mag2 < noise * 3.0f)
			{
				// Very slow upward drift during speech only for near-floor bins.
				noise = noise * 0.996f + mag2 * 0.004f;
			}

			if (noise < 1e-10f) noise = 1e-10f;
			_noisePsd[k] = noise;

			// Decision-directed a priori SNR (Ephraim-Malah).
			var postSnr = mag2 / noise;
			var instPrior = postSnr > 1f ? postSnr - 1f : 0f;
			var prevPrior = _prevCleanMag2[k] / noise;
			var priorSnr = AlphaDd * prevPrior + (1f - AlphaDd) * instPrior;

			// Slightly stronger suppression outside core voice band (> 6 kHz, bin > 128).
			var overSub = k > 128 ? 1.45f : 1.15f;
			var g = priorSnr / (priorSnr + overSub);
			if (g < GainFloor) g = GainFloor;
			if (g > 1f) g = 1f;
			_gain[k] = g;
		}

		// Light 3-bin frequency smoothing eliminates isolated musical-noise spikes.
		_gainSmooth[0] = _gain[0];
		_gainSmooth[Bins - 1] = _gain[Bins - 1];
		for (var k = 1; k < Bins - 1; k++)
		{
			_gainSmooth[k] = 0.2f * _gain[k - 1] + 0.6f * _gain[k] + 0.2f * _gain[k + 1];
		}

		for (var k = 0; k < Bins; k++)
		{
			var g = _gainSmooth[k];
			_re[k] *= g;
			_im[k] *= g;
			_prevCleanMag2[k] = _re[k] * _re[k] + _im[k] * _im[k];
			if (k > 0 && k < FftSize / 2)
			{
				_re[FftSize - k] = _re[k];
				_im[FftSize - k] = -_im[k];
			}
		}

		Fft(_re, _im, true);

		var invN = 1f / FftSize;
		for (var i = 0; i < HopSize; i++)
		{
			var cur = _re[i] * invN * _win[i];
			var sample = (_olaPrev[i] + cur) * _wsumInv[i];
			if (float.IsNaN(sample) || float.IsInfinity(sample)) sample = 0f;
			_outQueue[_outQueueCount++] = sample;
			_olaPrev[i] = _re[i + HopSize] * invN * _win[i + HopSize];
		}
	}

	private void Fft(float[] re, float[] im, bool inverse)
	{
		for (var i = 0; i < FftSize; i++)
		{
			var j = _bitRev[i];
			if (j > i)
			{
				var tr = re[i]; re[i] = re[j]; re[j] = tr;
				var ti = im[i]; im[i] = im[j]; im[j] = ti;
			}
		}

		var sinSign = inverse ? -1f : 1f;
		for (var len = 2; len <= FftSize; len <<= 1)
		{
			var half = len >> 1;
			var tableStep = FftSize / len;
			for (var i = 0; i < FftSize; i += len)
			{
				var idx = 0;
				for (var j = 0; j < half; j++)
				{
					var wr = _cosTable[idx];
					var wi = _sinTable[idx] * sinSign;
					idx += tableStep;

					var uRe = re[i + j];
					var uIm = im[i + j];
					var vRe = re[i + j + half] * wr - im[i + j + half] * wi;
					var vIm = re[i + j + half] * wi + im[i + j + half] * wr;

					re[i + j] = uRe + vRe;
					im[i + j] = uIm + vIm;
					re[i + j + half] = uRe - vRe;
					im[i + j + half] = uIm - vIm;
				}
			}
		}
	}

	public void Dispose() { }
}

/// <summary>Native xiph/rnnoise Windows x64 DLL wrapper (48 kHz, 480 samples/frame, returns neural VAD).</summary>
internal sealed class RnNoiseDenoiser : IVoiceDenoiser
{
	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate int GetFrameSizeDelegate();

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate IntPtr CreateDelegate(IntPtr model);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate void DestroyDelegate(IntPtr state);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate float ProcessFrameDelegate(IntPtr state, [Out] float[] outFrame, [In] float[] inFrame);

	private IntPtr _module;
	private IntPtr _state;
	private readonly CreateDelegate _create;
	private readonly DestroyDelegate _destroy;
	private readonly ProcessFrameDelegate _process;
	private readonly float[] _scaledIn = new float[VoiceDenoiserFactory.FrameSize48k];
	private readonly float[] _scaledOut = new float[VoiceDenoiserFactory.FrameSize48k];

	public VoiceDenoiserMode RequestedMode => VoiceDenoiserMode.RnNoise;
	public VoiceDenoiserMode ActiveMode => VoiceDenoiserMode.RnNoise;
	public string ActiveBackendName => "RNNoise";
	public bool IsNative => true;

	public RnNoiseDenoiser()
	{
		var path = VoiceDenoiserFactory.ResolveNativeDllPath("rnnoise.dll");
		_module = WinNativeLoader.LoadCached(path);
		if (_module == IntPtr.Zero) throw new DllNotFoundException("rnnoise.dll not found");

		try
		{
			var getFrameSize = WinNativeLoader.GetDelegate<GetFrameSizeDelegate>(_module, "rnnoise_get_frame_size");
			_create = WinNativeLoader.GetDelegate<CreateDelegate>(_module, "rnnoise_create");
			_destroy = WinNativeLoader.GetDelegate<DestroyDelegate>(_module, "rnnoise_destroy");
			_process = WinNativeLoader.GetDelegate<ProcessFrameDelegate>(_module, "rnnoise_process_frame");
			if (getFrameSize == null || _create == null || _destroy == null || _process == null)
				throw new EntryPointNotFoundException("Missing rnnoise exports");
			if (getFrameSize() != VoiceDenoiserFactory.FrameSize48k)
				throw new InvalidOperationException("Unexpected rnnoise frame size");

			_state = _create(IntPtr.Zero);
			if (_state == IntPtr.Zero)
				throw new InvalidOperationException("rnnoise_create returned null");
		}
		catch
		{
			Dispose();
			throw;
		}
	}

	public void Reset()
	{
		if (_state != IntPtr.Zero && _destroy != null)
		{
			_destroy(_state);
			_state = _create(IntPtr.Zero);
		}
	}

	public float ProcessFrame48k(float[] input480, float[] output480)
	{
		if (_state == IntPtr.Zero)
		{
			Array.Copy(input480, 0, output480, 0, VoiceDenoiserFactory.FrameSize48k);
			return -1f;
		}

		for (var i = 0; i < VoiceDenoiserFactory.FrameSize48k; i++)
		{
			var s = input480[i] * 32768f;
			if (s > 32767f) s = 32767f;
			else if (s < -32768f) s = -32768f;
			_scaledIn[i] = s;
		}

		var vad = _process(_state, _scaledOut, _scaledIn);
		const float invScale = 1f / 32768f;
		for (var i = 0; i < VoiceDenoiserFactory.FrameSize48k; i++)
		{
			var s = _scaledOut[i] * invScale;
			output480[i] = float.IsNaN(s) || float.IsInfinity(s) ? 0f : s;
		}

		return float.IsNaN(vad) ? -1f : Math.Max(0f, Math.Min(1f, vad));
	}

	public void Dispose()
	{
		if (_state != IntPtr.Zero && _destroy != null)
		{
			_destroy(_state);
			_state = IntPtr.Zero;
		}
		_module = IntPtr.Zero;
	}
}

/// <summary>Native PureVox (purevox_denoise_rust 202611f) Windows x64 DLL wrapper (48 kHz / 480 samples).</summary>
internal sealed class PureVoxDenoiser : IVoiceDenoiser
{
	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate int GetFrameSizeDelegate();

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate IntPtr CreateDelegate();

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate void ResetDelegate(IntPtr state);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate int ProcessFrameDelegate(IntPtr state, [Out] float[] outFrame, [In] float[] inFrame);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate void DestroyDelegate(IntPtr state);

	private IntPtr _module;
	private IntPtr _state;
	private readonly ResetDelegate _reset;
	private readonly ProcessFrameDelegate _process;
	private readonly DestroyDelegate _destroy;

	public VoiceDenoiserMode RequestedMode => VoiceDenoiserMode.PureVox;
	public VoiceDenoiserMode ActiveMode => VoiceDenoiserMode.PureVox;
	public string ActiveBackendName => "PureVox";
	public bool IsNative => true;

	public PureVoxDenoiser()
	{
		var path = VoiceDenoiserFactory.ResolveNativeDllPath("purevox.dll");
		_module = WinNativeLoader.LoadCached(path);
		if (_module == IntPtr.Zero) throw new DllNotFoundException("purevox.dll not found");

		try
		{
			var getFrameSize = WinNativeLoader.GetDelegate<GetFrameSizeDelegate>(_module, "purevox_get_frame_size");
			var create = WinNativeLoader.GetDelegate<CreateDelegate>(_module, "purevox_create");
			_reset = WinNativeLoader.GetDelegate<ResetDelegate>(_module, "purevox_reset");
			_process = WinNativeLoader.GetDelegate<ProcessFrameDelegate>(_module, "purevox_process_frame");
			_destroy = WinNativeLoader.GetDelegate<DestroyDelegate>(_module, "purevox_destroy");
			if (getFrameSize == null || create == null || _reset == null || _process == null || _destroy == null)
				throw new EntryPointNotFoundException("Missing purevox exports");
			if (getFrameSize() != VoiceDenoiserFactory.FrameSize48k)
				throw new InvalidOperationException("Unexpected purevox frame size");

			_state = create();
			if (_state == IntPtr.Zero)
				throw new InvalidOperationException("purevox_create returned null");
		}
		catch
		{
			Dispose();
			throw;
		}
	}

	public void Reset()
	{
		if (_state != IntPtr.Zero && _reset != null)
		{
			_reset(_state);
		}
	}

	public float ProcessFrame48k(float[] input480, float[] output480)
	{
		if (_state == IntPtr.Zero)
		{
			Array.Copy(input480, 0, output480, 0, VoiceDenoiserFactory.FrameSize48k);
			return -1f;
		}

		if (_process(_state, output480, input480) != 0)
		{
			Array.Copy(input480, 0, output480, 0, VoiceDenoiserFactory.FrameSize48k);
		}

		return -1f;
	}

	public void Dispose()
	{
		if (_state != IntPtr.Zero && _destroy != null)
		{
			_destroy(_state);
			_state = IntPtr.Zero;
		}
		_module = IntPtr.Zero;
	}
}

/// <summary>
/// Process-singleton host for DeepFilterNet3 LADSPA (deepfilter.dll, mono descriptor #0, 48 kHz).
/// DeepFilterNet's LADSPA worker thread has no clean shutdown path, so we load and instantiate it
/// at most once per process, never call cleanup/FreeLibrary, and isolate blocking run() calls on
/// a dedicated managed worker thread with a bounded wait timeout so the Unity main thread cannot hang.
/// </summary>
internal sealed class DeepFilterNetDenoiser : IVoiceDenoiser
{
	private const uint ExpectedMonoUniqueId = 7843795u;
	private const int CallTimeoutMs = 25;
	private const int ResetFlushFrames = 4;

	[StructLayout(LayoutKind.Sequential)]
	private struct LadspaDescriptorWin64
	{
		public uint UniqueID;
		public IntPtr Label;
		public int Properties;
		public IntPtr Name;
		public IntPtr Maker;
		public IntPtr Copyright;
		public uint PortCount;
		public IntPtr PortDescriptors;
		public IntPtr PortNames;
		public IntPtr PortRangeHints;
		public IntPtr ImplementationData;
		public IntPtr Instantiate;
		public IntPtr ConnectPort;
		public IntPtr Activate;
		public IntPtr Run;
		public IntPtr RunAdding;
		public IntPtr SetRunAddingGain;
		public IntPtr Deactivate;
		public IntPtr Cleanup;
	}

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate IntPtr LadspaDescriptorFn(uint index);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate IntPtr InstantiateFn(IntPtr descriptor, uint sampleRate);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate void ConnectPortFn(IntPtr instance, uint port, IntPtr dataLocation);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate void ActivateFn(IntPtr instance);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate void RunFn(IntPtr instance, uint sampleCount);

	private sealed class DeepFilterNetHost
	{
		private static readonly object HostLock = new();
		private static DeepFilterNetHost _shared;

		private readonly object _callLock = new();
		private readonly IntPtr _instance;
		private readonly RunFn _run;
		private readonly float[] _inBuf = new float[VoiceDenoiserFactory.FrameSize48k];
		private readonly float[] _outBuf = new float[VoiceDenoiserFactory.FrameSize48k];
		private readonly float[] _controls = { 100f, -15f, 35f, 35f, 0f, 0.02f };
		private readonly float[] _silence = new float[VoiceDenoiserFactory.FrameSize48k];
		private readonly float[] _discard = new float[VoiceDenoiserFactory.FrameSize48k];
		private GCHandle _inHandle;
		private GCHandle _outHandle;
		private GCHandle _ctrlHandle;
		private readonly AutoResetEvent _workReady = new(false);
		private readonly AutoResetEvent _workDone = new(false);
		private readonly Thread _worker;
		private volatile bool _stalled;

		public bool IsStalled => _stalled;

		public static DeepFilterNetHost GetOrCreate()
		{
			lock (HostLock)
			{
				if (_shared != null)
				{
					if (_shared._stalled)
						throw new TimeoutException("DeepFilterNet worker previously stalled");
					return _shared;
				}

				_shared = new DeepFilterNetHost();
				return _shared;
			}
		}

		private DeepFilterNetHost()
		{
			var path = VoiceDenoiserFactory.ResolveNativeDllPath("deepfilter.dll");
			var module = WinNativeLoader.LoadCached(path);
			if (module == IntPtr.Zero) throw new DllNotFoundException("deepfilter.dll not found");

			var getDesc = WinNativeLoader.GetDelegate<LadspaDescriptorFn>(module, "ladspa_descriptor")
				?? WinNativeLoader.GetDelegate<LadspaDescriptorFn>(module, "get_ladspa_descriptor");
			if (getDesc == null) throw new EntryPointNotFoundException("ladspa_descriptor not found");

			var descriptorPtr = getDesc(0);
			if (descriptorPtr == IntPtr.Zero) throw new InvalidOperationException("Mono LADSPA descriptor null");

			var desc = (LadspaDescriptorWin64)Marshal.PtrToStructure(descriptorPtr, typeof(LadspaDescriptorWin64));
			if (desc.UniqueID != ExpectedMonoUniqueId || desc.PortCount < 2
				|| desc.Instantiate == IntPtr.Zero || desc.ConnectPort == IntPtr.Zero || desc.Run == IntPtr.Zero)
			{
				throw new InvalidOperationException("Unexpected DeepFilterNet LADSPA descriptor layout");
			}

			var instantiate = (InstantiateFn)Marshal.GetDelegateForFunctionPointer(desc.Instantiate, typeof(InstantiateFn));
			var connectPort = (ConnectPortFn)Marshal.GetDelegateForFunctionPointer(desc.ConnectPort, typeof(ConnectPortFn));
			_run = (RunFn)Marshal.GetDelegateForFunctionPointer(desc.Run, typeof(RunFn));
			var activate = desc.Activate != IntPtr.Zero
				? (ActivateFn)Marshal.GetDelegateForFunctionPointer(desc.Activate, typeof(ActivateFn))
				: null;

			_inHandle = GCHandle.Alloc(_inBuf, GCHandleType.Pinned);
			_outHandle = GCHandle.Alloc(_outBuf, GCHandleType.Pinned);
			_ctrlHandle = GCHandle.Alloc(_controls, GCHandleType.Pinned);

			_instance = instantiate(descriptorPtr, VoiceDenoiserFactory.SampleRate48k);
			if (_instance == IntPtr.Zero)
			{
				_inHandle.Free();
				_outHandle.Free();
				_ctrlHandle.Free();
				throw new InvalidOperationException("DeepFilterNet instantiate returned null");
			}

			connectPort(_instance, 0, _inHandle.AddrOfPinnedObject());
			connectPort(_instance, 1, _outHandle.AddrOfPinnedObject());
			var ctrlBase = _ctrlHandle.AddrOfPinnedObject();
			var maxCtrl = Math.Min((int)desc.PortCount - 2, _controls.Length);
			for (var i = 0; i < maxCtrl; i++)
			{
				connectPort(_instance, (uint)(2 + i), IntPtr.Add(ctrlBase, i * sizeof(float)));
			}

			activate?.Invoke(_instance);

			_worker = new Thread(WorkerLoop)
			{
				IsBackground = true,
				Name = "QSB-DeepFilterNet-Worker"
			};
			_worker.Start();
		}

		private void WorkerLoop()
		{
			while (true)
			{
				_workReady.WaitOne();
				try
				{
					_run(_instance, VoiceDenoiserFactory.FrameSize48k);
				}
				catch
				{
					_stalled = true;
				}
				finally
				{
					_workDone.Set();
				}
			}
		}

		public bool ProcessFrame(float[] input480, float[] output480, int timeoutMs = CallTimeoutMs)
		{
			if (_stalled) return false;

			lock (_callLock)
			{
				if (_stalled) return false;

				Array.Copy(input480, 0, _inBuf, 0, VoiceDenoiserFactory.FrameSize48k);
				_workDone.Reset();
				_workReady.Set();

				if (!_workDone.WaitOne(timeoutMs) || _stalled)
				{
					_stalled = true;
					return false;
				}

				for (var i = 0; i < VoiceDenoiserFactory.FrameSize48k; i++)
				{
					var s = _outBuf[i];
					output480[i] = float.IsNaN(s) || float.IsInfinity(s) ? 0f : s;
				}
				return true;
			}
		}

		public void Reset()
		{
			if (_stalled) return;

			lock (_callLock)
			{
				if (_stalled) return;
				for (var i = 0; i < ResetFlushFrames; i++)
				{
					Array.Copy(_silence, 0, _inBuf, 0, VoiceDenoiserFactory.FrameSize48k);
					_workDone.Reset();
					_workReady.Set();
					if (!_workDone.WaitOne(CallTimeoutMs) || _stalled)
					{
						_stalled = true;
						return;
					}
					Array.Copy(_outBuf, 0, _discard, 0, VoiceDenoiserFactory.FrameSize48k);
				}
			}
		}
	}

	private readonly DeepFilterNetHost _host;
	private SpectralDenoiser _fallback;

	public VoiceDenoiserMode RequestedMode => VoiceDenoiserMode.DeepFilterNet;
	public VoiceDenoiserMode ActiveMode => _fallback != null ? _fallback.ActiveMode : VoiceDenoiserMode.DeepFilterNet;
	public string ActiveBackendName => _fallback != null ? _fallback.ActiveBackendName : "DeepFilterNet3";
	public bool IsNative => _fallback == null;

	public DeepFilterNetDenoiser()
	{
		_host = DeepFilterNetHost.GetOrCreate();
	}

	public void Reset()
	{
		if (_fallback != null)
		{
			_fallback.Reset();
			return;
		}
		_host?.Reset();
	}

	public float ProcessFrame48k(float[] input480, float[] output480)
	{
		if (_fallback == null && _host != null && !_host.IsStalled)
		{
			if (_host.ProcessFrame(input480, output480))
			{
				return -1f;
			}
		}

		_fallback ??= new SpectralDenoiser(VoiceDenoiserMode.DeepFilterNet);
		return _fallback.ProcessFrame48k(input480, output480);
	}

	public void Dispose()
	{
		_fallback?.Dispose();
		_fallback = null;
		// Never unload deepfilter.dll or destroy the singleton LADSPA instance;
		// just flush stale internal buffers so the next session starts clean.
		_host?.Reset();
	}
}
