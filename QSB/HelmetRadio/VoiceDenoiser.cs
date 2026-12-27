using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace QSB.HelmetRadio;

public enum VoiceDenoiserMode
{
	Off = 0,
	Spectral = 1,
	GtcrnSpeexWpe = 2,
	LocalVqeCompact = 3,
	GtcrnAec3Wpe = 4,
	PureVox = 5,
	DeepFilterNet = 6
}

internal interface IVoiceDenoiser : IDisposable
{
	VoiceDenoiserMode RequestedMode { get; }
	VoiceDenoiserMode ActiveMode { get; }
	string ActiveBackendName { get; }
	bool IsNative { get; }
	bool Uses16kPipeline { get; }
	bool UsesEchoReference { get; }
	bool MissingOptionalDll { get; }
	void Reset();

	/// <summary>
	/// Processes one 480-sample (10 ms @ 48 kHz) mono frame in [-1, 1].
	/// Returns neural VAD probability in [0, 1] when available, or -1f otherwise.
	/// </summary>
	float ProcessFrame48k(float[] input480, float[] output480);

	/// <summary>
	/// Processes one 160-sample (10 ms @ 16 kHz) mono frame in [-1, 1] with optional
	/// far-end speaker reference (160 samples @ 16 kHz, may be null or zeroed).
	/// Returns neural VAD probability in [0, 1] when available, or -1f otherwise.
	/// </summary>
	float ProcessFrame16k(float[] mic160, float[] ref160, float[] out160);
}

internal static class VoiceDenoiserFactory
{
	public const int FrameSize48k = 480;
	public const int SampleRate48k = 48000;
	public const int FrameSize16k = 160;
	public const int SampleRate16k = 16000;
	public const string DeepFilterDownloadUrl = "https://github.com/Rikorose/DeepFilterNet/releases";

	public static bool HasDeepFilterDll() => ResolveNativeDllPath("deepfilter.dll") != null;

	public static IVoiceDenoiser Create(VoiceDenoiserMode mode, bool offline = false)
	{
		switch (mode)
		{
			case VoiceDenoiserMode.Off:
				return new PassThroughDenoiser();
			case VoiceDenoiserMode.Spectral:
				return new SpectralDenoiser(VoiceDenoiserMode.Spectral);
			case VoiceDenoiserMode.GtcrnSpeexWpe:
				return TryCreateNative(mode, () => new Composite16kDenoiser(mode, useAec3: false))
					?? new SpectralDenoiser(mode);
			case VoiceDenoiserMode.LocalVqeCompact:
				return TryCreateNative(mode, () => new LocalVqeDenoiser())
					?? TryCreateNative(mode, () => new Composite16kDenoiser(mode, useAec3: false))
					?? new SpectralDenoiser(mode);
			case VoiceDenoiserMode.GtcrnAec3Wpe:
				return TryCreateNative(mode, () => new Composite16kDenoiser(mode, useAec3: true))
					?? TryCreateNative(mode, () => new Composite16kDenoiser(mode, useAec3: false))
					?? new SpectralDenoiser(mode);
			case VoiceDenoiserMode.PureVox:
				return TryCreateNative(mode, () => new PureVoxDenoiser())
					?? new SpectralDenoiser(mode);
			case VoiceDenoiserMode.DeepFilterNet:
				if (!HasDeepFilterDll())
				{
					var fb = TryCreateNative(mode, () => new Composite16kDenoiser(mode, useAec3: false))
						?? new SpectralDenoiser(mode);
					return new MissingOptionalWrapper(VoiceDenoiserMode.DeepFilterNet, "DeepFilterNet3 (Missing DLL -> Fallback)", fb);
				}
				return TryCreateNative(mode, () => new DeepFilterNetDenoiser(offline))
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

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern uint GetShortPathNameW(string lpszLongPath, System.Text.StringBuilder lpszShortPath, uint cchBuffer);

	/// <summary>Converts non-ASCII Windows paths to 8.3 short paths so C fopen() in native DLLs succeeds.</summary>
	internal static string ToShortPathOrOriginal(string path)
	{
		if (!IsWindows || string.IsNullOrEmpty(path)) return path;
		try
		{
			var sb = new System.Text.StringBuilder(1024);
			var len = GetShortPathNameW(path, sb, (uint)sb.Capacity);
			if (len > 0 && len < sb.Capacity) return sb.ToString();
		}
		catch
		{
		}
		return path;
	}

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
	public bool Uses16kPipeline => false;
	public bool UsesEchoReference => false;
	public bool MissingOptionalDll => false;

	public void Reset() { }

	public float ProcessFrame48k(float[] input480, float[] output480)
	{
		Array.Copy(input480, 0, output480, 0, VoiceDenoiserFactory.FrameSize48k);
		return -1f;
	}

	public float ProcessFrame16k(float[] mic160, float[] ref160, float[] out160)
	{
		Array.Copy(mic160, 0, out160, 0, VoiceDenoiserFactory.FrameSize16k);
		return -1f;
	}

	public void Dispose() { }
}

internal sealed class MissingOptionalWrapper : IVoiceDenoiser, IVoice16kFlushable
{
	private readonly IVoiceDenoiser _inner;
	private readonly VoiceDenoiserMode _requested;
	private readonly string _backendName;

	public VoiceDenoiserMode RequestedMode => _requested;
	public VoiceDenoiserMode ActiveMode => _inner.ActiveMode;
	public string ActiveBackendName => _backendName;
	public bool IsNative => _inner.IsNative;
	public bool Uses16kPipeline => _inner.Uses16kPipeline;
	public bool UsesEchoReference => _inner.UsesEchoReference;
	public bool MissingOptionalDll => true;
	public int StartupDelaySamples => (_inner as IVoice16kFlushable)?.StartupDelaySamples ?? 0;

	public MissingOptionalWrapper(VoiceDenoiserMode requested, string backendName, IVoiceDenoiser inner)
	{
		_requested = requested;
		_backendName = backendName;
		_inner = inner;
	}

	public void Reset() => _inner.Reset();
	public float ProcessFrame48k(float[] input480, float[] output480) => _inner.ProcessFrame48k(input480, output480);
	public float ProcessFrame16k(float[] mic160, float[] ref160, float[] out160) => _inner.ProcessFrame16k(mic160, ref160, out160);
	public bool TryFlushTail160(float[] out160) => (_inner as IVoice16kFlushable)?.TryFlushTail160(out160) ?? false;
	public void Dispose() => _inner.Dispose();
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
	public bool Uses16kPipeline => false;
	public bool UsesEchoReference => false;
	public bool MissingOptionalDll => false;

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

	public float ProcessFrame16k(float[] mic160, float[] ref160, float[] out160)
	{
		Array.Copy(mic160, 0, out160, 0, VoiceDenoiserFactory.FrameSize16k);
		return -1f;
	}

	public void Dispose() { }
}

/// <summary>Native GTCRN (16 kHz / 256-sample hop) Windows x64 DLL wrapper.</summary>
internal sealed class GtcrnNativeWrapper : IDisposable
{
	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate IntPtr CreateDelegate();

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate void DestroyDelegate(IntPtr state);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate void ResetDelegate(IntPtr state);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate void ProcessDelegate(IntPtr state, [In] float[] input256, [Out] float[] output256);

	private IntPtr _state;
	private readonly DestroyDelegate _destroy;
	private readonly ResetDelegate _reset;
	private readonly ProcessDelegate _process;

	public GtcrnNativeWrapper()
	{
		var path = VoiceDenoiserFactory.ResolveNativeDllPath("gtcrn.dll");
		var module = WinNativeLoader.LoadCached(path);
		if (module == IntPtr.Zero) throw new DllNotFoundException("gtcrn.dll not found");

		var create = WinNativeLoader.GetDelegate<CreateDelegate>(module, "gtcrn_create");
		_destroy = WinNativeLoader.GetDelegate<DestroyDelegate>(module, "gtcrn_destroy");
		_reset = WinNativeLoader.GetDelegate<ResetDelegate>(module, "gtcrn_reset");
		_process = WinNativeLoader.GetDelegate<ProcessDelegate>(module, "gtcrn_process");
		if (create == null || _destroy == null || _reset == null || _process == null)
			throw new EntryPointNotFoundException("Missing gtcrn exports");

		_state = create();
		if (_state == IntPtr.Zero) throw new InvalidOperationException("gtcrn_create returned null");
	}

	public void Reset()
	{
		if (_state != IntPtr.Zero) _reset?.Invoke(_state);
	}

	public void ProcessHop256(float[] in256, float[] out256)
	{
		if (_state == IntPtr.Zero)
		{
			Array.Copy(in256, 0, out256, 0, 256);
			return;
		}
		_process(_state, in256, out256);
		for (var i = 0; i < 256; i++)
		{
			var s = out256[i];
			if (float.IsNaN(s) || float.IsInfinity(s)) out256[i] = 0f;
		}
	}

	public void Dispose()
	{
		if (_state != IntPtr.Zero && _destroy != null)
		{
			_destroy(_state);
			_state = IntPtr.Zero;
		}
	}
}

/// <summary>Native SpeexDSP MDF Echo Canceller (16 kHz / 160-sample frame) wrapper.</summary>
internal sealed class SpeexAecNativeWrapper : IDisposable
{
	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate IntPtr CreateDelegate(int frameSize, int filterLength, int sampleRate);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate void DestroyDelegate(IntPtr state);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate void ResetDelegate(IntPtr state);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate int ProcessDelegate(IntPtr state, [In] float[] mic160, [In] float[] ref160, [Out] float[] out160);

	private IntPtr _state;
	private readonly DestroyDelegate _destroy;
	private readonly ResetDelegate _reset;
	private readonly ProcessDelegate _process;

	public SpeexAecNativeWrapper()
	{
		var path = VoiceDenoiserFactory.ResolveNativeDllPath("speexaec.dll");
		var module = WinNativeLoader.LoadCached(path);
		if (module == IntPtr.Zero) throw new DllNotFoundException("speexaec.dll not found");

		var create = WinNativeLoader.GetDelegate<CreateDelegate>(module, "speexaec_create");
		_destroy = WinNativeLoader.GetDelegate<DestroyDelegate>(module, "speexaec_destroy");
		_reset = WinNativeLoader.GetDelegate<ResetDelegate>(module, "speexaec_reset");
		_process = WinNativeLoader.GetDelegate<ProcessDelegate>(module, "speexaec_process");
		if (create == null || _destroy == null || _reset == null || _process == null)
			throw new EntryPointNotFoundException("Missing speexaec exports");

		// 150 ms echo tail (2400 samples @ 16 kHz)
		_state = create(VoiceDenoiserFactory.FrameSize16k, 2400, VoiceDenoiserFactory.SampleRate16k);
		if (_state == IntPtr.Zero) throw new InvalidOperationException("speexaec_create returned null");
	}

	public void Reset()
	{
		if (_state != IntPtr.Zero) _reset?.Invoke(_state);
	}

	public void ProcessFrame160(float[] mic160, float[] ref160, float[] out160)
	{
		if (_state == IntPtr.Zero || _process(_state, mic160, ref160, out160) != 0)
		{
			Array.Copy(mic160, 0, out160, 0, VoiceDenoiserFactory.FrameSize16k);
		}
	}

	public void Dispose()
	{
		if (_state != IntPtr.Zero && _destroy != null)
		{
			_destroy(_state);
			_state = IntPtr.Zero;
		}
	}
}

/// <summary>Native Rust Sonora (WebRTC AEC3, 16 kHz / 160-sample frame) wrapper.</summary>
internal sealed class Aec3NativeWrapper : IDisposable
{
	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate IntPtr CreateDelegate(int sampleRate);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate void DestroyDelegate(IntPtr state);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate void ResetDelegate(IntPtr state);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate int ProcessDelegate(IntPtr state, [In] float[] mic160, [In] float[] ref160, [Out] float[] out160);

	private IntPtr _state;
	private readonly DestroyDelegate _destroy;
	private readonly ResetDelegate _reset;
	private readonly ProcessDelegate _process;

	public Aec3NativeWrapper()
	{
		var path = VoiceDenoiserFactory.ResolveNativeDllPath("aec3.dll");
		var module = WinNativeLoader.LoadCached(path);
		if (module == IntPtr.Zero) throw new DllNotFoundException("aec3.dll not found");

		var create = WinNativeLoader.GetDelegate<CreateDelegate>(module, "aec3_create");
		_destroy = WinNativeLoader.GetDelegate<DestroyDelegate>(module, "aec3_destroy");
		_reset = WinNativeLoader.GetDelegate<ResetDelegate>(module, "aec3_reset");
		_process = WinNativeLoader.GetDelegate<ProcessDelegate>(module, "aec3_process_16k");
		if (create == null || _destroy == null || _reset == null || _process == null)
			throw new EntryPointNotFoundException("Missing aec3 exports");

		_state = create(VoiceDenoiserFactory.SampleRate16k);
		if (_state == IntPtr.Zero) throw new InvalidOperationException("aec3_create returned null");
	}

	public void Reset()
	{
		if (_state != IntPtr.Zero) _reset?.Invoke(_state);
	}

	public void ProcessFrame160(float[] mic160, float[] ref160, float[] out160)
	{
		if (_state == IntPtr.Zero || _process(_state, mic160, ref160, out160) != 0)
		{
			Array.Copy(mic160, 0, out160, 0, VoiceDenoiserFactory.FrameSize16k);
		}
	}

	public void Dispose()
	{
		if (_state != IntPtr.Zero && _destroy != null)
		{
			_destroy(_state);
			_state = IntPtr.Zero;
		}
	}
}

/// <summary>
/// Adapts 160-sample (10 ms) 16 kHz frames to the 256-sample hop processors used by the
/// native denoisers. Input is accumulated into whole hops, every hop result is queued
/// without dropping, and frames are emitted after a fixed two-frame (20 ms) startup
/// prebuffer. After priming the queue can never underrun, so no zero frames are
/// inserted mid-stream and no samples are lost or duplicated.
/// </summary>
internal sealed class Voice16kFrameQueue
{
	public const int FrameSize = 160;
	public const int HopSize = 256;
	public const int PrebufferFrames = 2;
	private const int InputCapacity = 512;
	private const int OutputCapacity = 1024;

	private readonly float[] _input = new float[InputCapacity];
	private readonly float[] _output = new float[OutputCapacity];
	private int _inputCount;
	private int _outputCount;
	private int _primedFrames;

	public int BufferedInputSamples => _inputCount;
	public int BufferedOutputSamples => _outputCount;
	public bool Primed => _primedFrames >= PrebufferFrames;

	public void Reset()
	{
		_inputCount = 0;
		_outputCount = 0;
		_primedFrames = 0;
		Array.Clear(_input, 0, _input.Length);
		Array.Clear(_output, 0, _output.Length);
	}

	public void AppendInput(float[] frame160)
	{
		Array.Copy(frame160, 0, _input, _inputCount, FrameSize);
		_inputCount += FrameSize;
	}

	public bool TryReadHop(float[] hop256)
	{
		if (_inputCount < HopSize) return false;
		Array.Copy(_input, 0, hop256, 0, HopSize);
		_inputCount -= HopSize;
		if (_inputCount > 0) Array.Copy(_input, HopSize, _input, 0, _inputCount);
		return true;
	}

	public void AppendOutput(float[] hop256)
	{
		if (_outputCount + HopSize > _output.Length)
		{
			throw new InvalidOperationException("16 kHz output queue overflow");
		}
		Array.Copy(hop256, 0, _output, _outputCount, HopSize);
		_outputCount += HopSize;
	}

	public void EmitFrame(float[] out160)
	{
		if (_primedFrames < PrebufferFrames)
		{
			_primedFrames++;
			Array.Clear(out160, 0, FrameSize);
			return;
		}

		if (_outputCount < FrameSize)
		{
			// Unreachable while the prebuffer invariant holds; never discard queued samples.
			var copy = _outputCount;
			if (copy > 0) Array.Copy(_output, 0, out160, 0, copy);
			Array.Clear(out160, copy, FrameSize - copy);
			_outputCount = 0;
			return;
		}

		Array.Copy(_output, 0, out160, 0, FrameSize);
		_outputCount -= FrameSize;
		if (_outputCount > 0) Array.Copy(_output, FrameSize, _output, 0, _outputCount);
	}

	/// <summary>
	/// End-of-stream helper: zero-pads the pending partial input hop so the tail is
	/// processed once and identically for every native backend.
	/// </summary>
	public bool TryReadPaddedHop(float[] hop256)
	{
		if (_inputCount == 0) return false;
		if (_inputCount < HopSize)
		{
			Array.Clear(_input, _inputCount, HopSize - _inputCount);
			_inputCount = HopSize;
		}
		return TryReadHop(hop256);
	}

	/// <summary>
	/// End-of-stream helper: drains one queued output frame, zero-padding only the final
	/// partial frame. Returns false when no processed output remains.
	/// </summary>
	public bool TryEmitTailFrame(float[] out160)
	{
		if (_outputCount <= 0) return false;
		var copy = _outputCount < FrameSize ? _outputCount : FrameSize;
		Array.Copy(_output, 0, out160, 0, copy);
		if (copy < FrameSize) Array.Clear(out160, copy, FrameSize - copy);
		_outputCount -= copy;
		if (_outputCount > 0) Array.Copy(_output, copy, _output, 0, _outputCount);
		return true;
	}
}

/// <summary>
/// Plan A (GTCRN + SpeexDSP AEC + WPE) and Plan C (GTCRN + WebRTC AEC3 + WPE)
/// composite 16 kHz processing pipeline with zero per-frame allocations.
/// </summary>
internal interface IVoice16kFlushable
{
	int StartupDelaySamples { get; }
	bool TryFlushTail160(float[] out160);
}

internal sealed class Composite16kDenoiser : IVoiceDenoiser, IVoice16kFlushable
{
	private readonly VoiceDenoiserMode _requestedMode;
	private readonly bool _useAec3;
	private readonly GtcrnNativeWrapper _gtcrn;
	private readonly SpeexAecNativeWrapper _speex;
	private readonly Aec3NativeWrapper _aec3;
	private readonly VoiceDereverbWpe _wpe = new();
	private readonly float[] _aecOut160 = new float[VoiceDenoiserFactory.FrameSize16k];
	private readonly float[] _zeroRef160 = new float[VoiceDenoiserFactory.FrameSize16k];
	private readonly Voice16kFrameQueue _frameQueue = new();
	private readonly float[] _hopIn256 = new float[256];
	private readonly float[] _hopMid256 = new float[256];
	private readonly float[] _hopOut256 = new float[256];
	private bool _wpeTailDrained;

	public VoiceDenoiserMode RequestedMode => _requestedMode;
	public VoiceDenoiserMode ActiveMode => _useAec3 ? VoiceDenoiserMode.GtcrnAec3Wpe : VoiceDenoiserMode.GtcrnSpeexWpe;
	public string ActiveBackendName { get; }
	public bool IsNative => true;
	public bool Uses16kPipeline => true;
	public bool UsesEchoReference => _speex != null || _aec3 != null;
	public bool MissingOptionalDll => false;

	public Composite16kDenoiser(VoiceDenoiserMode requestedMode, bool useAec3)
	{
		_requestedMode = requestedMode;
		_useAec3 = useAec3;
		_gtcrn = new GtcrnNativeWrapper();

		try
		{
			if (useAec3)
			{
				_aec3 = new Aec3NativeWrapper();
				ActiveBackendName = "WebRTC AEC3 + WPE + GTCRN";
			}
			else
			{
				try
				{
					_speex = new SpeexAecNativeWrapper();
					ActiveBackendName = "SpeexAEC + WPE + GTCRN";
				}
				catch
				{
					ActiveBackendName = "WPE + GTCRN";
				}
			}
		}
		catch
		{
			Dispose();
			throw;
		}
	}

	public void Reset()
	{
		_speex?.Reset();
		_aec3?.Reset();
		_wpe.Reset();
		_gtcrn?.Reset();
		_frameQueue.Reset();
		_wpeTailDrained = false;
	}

	public float ProcessFrame48k(float[] input480, float[] output480)
	{
		Array.Copy(input480, 0, output480, 0, VoiceDenoiserFactory.FrameSize48k);
		return -1f;
	}

	public float ProcessFrame16k(float[] mic160, float[] ref160, float[] out160)
	{
		var refBuf = ref160 ?? _zeroRef160;
		if (_aec3 != null)
		{
			_aec3.ProcessFrame160(mic160, refBuf, _aecOut160);
		}
		else if (_speex != null)
		{
			_speex.ProcessFrame160(mic160, refBuf, _aecOut160);
		}
		else
		{
			Array.Copy(mic160, 0, _aecOut160, 0, VoiceDenoiserFactory.FrameSize16k);
		}

		_frameQueue.AppendInput(_aecOut160);
		while (_frameQueue.TryReadHop(_hopIn256))
		{
			_wpe.ProcessHop256(_hopIn256, _hopMid256);
			_gtcrn.ProcessHop256(_hopMid256, _hopOut256);
			_frameQueue.AppendOutput(_hopOut256);
		}

		_frameQueue.EmitFrame(out160);

		return -1f;
	}

	public int StartupDelaySamples => Voice16kFrameQueue.PrebufferFrames * Voice16kFrameQueue.FrameSize + VoiceDereverbWpe.HopSize;

	public bool TryFlushTail160(float[] out160)
	{
		// Emit full queued frames first; before emitting a partial zero-padded tail,
		// process any pending real input hop, then push one final zero hop exactly once
		// to drain the 256-sample overlap-add tail retained inside VoiceDereverbWpe.
		if (_frameQueue.BufferedOutputSamples >= Voice16kFrameQueue.FrameSize)
		{
			return _frameQueue.TryEmitTailFrame(out160);
		}
		if (_frameQueue.TryReadPaddedHop(_hopIn256))
		{
			_wpe.ProcessHop256(_hopIn256, _hopMid256);
			_gtcrn.ProcessHop256(_hopMid256, _hopOut256);
			_frameQueue.AppendOutput(_hopOut256);
			return _frameQueue.TryEmitTailFrame(out160);
		}
		if (!_wpeTailDrained)
		{
			_wpeTailDrained = true;
			Array.Clear(_hopIn256, 0, _hopIn256.Length);
			_wpe.ProcessHop256(_hopIn256, _hopMid256);
			_gtcrn.ProcessHop256(_hopMid256, _hopOut256);
			_frameQueue.AppendOutput(_hopOut256);
			return _frameQueue.TryEmitTailFrame(out160);
		}
		return _frameQueue.TryEmitTailFrame(out160);
	}

	public void Dispose()
	{
		_aec3?.Dispose();
		_speex?.Dispose();
		_gtcrn?.Dispose();
	}
}

/// <summary>
/// Plan B: LocalVQE Compact v1.2 (1.3M params F32 GGUF via static GGML CPU DLL)
/// joint neural AEC + noise suppression + dereverberation (16 kHz / 256-sample hop).
/// </summary>
internal sealed class LocalVqeDenoiser : IVoiceDenoiser, IVoice16kFlushable
{
	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate IntPtr OptionsNewDelegate();

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate void OptionsFreeDelegate(IntPtr opts);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate int OptionsSetModelPathDelegate(IntPtr opts, [MarshalAs(UnmanagedType.LPStr)] string path);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate int OptionsSetThreadsDelegate(IntPtr opts, int threads);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate IntPtr NewWithOptionsDelegate(IntPtr opts);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate void FreeDelegate(IntPtr ctx);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate void ResetDelegate(IntPtr ctx);

	[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
	private delegate int ProcessFrameF32Delegate(IntPtr ctx, [In] float[] mic256, [In] float[] ref256, int hopSamples, [Out] float[] out256);

	private IntPtr _ctx;
	private readonly FreeDelegate _free;
	private readonly ResetDelegate _reset;
	private readonly ProcessFrameF32Delegate _process;
	private readonly float[] _zeroRef160 = new float[VoiceDenoiserFactory.FrameSize16k];
	private readonly float[] _refFifo = new float[512];
	private int _refCount;
	private readonly Voice16kFrameQueue _frameQueue = new();
	private readonly float[] _hopMic256 = new float[256];
	private readonly float[] _hopRef256 = new float[256];
	private readonly float[] _hopOut256 = new float[256];

	public VoiceDenoiserMode RequestedMode => VoiceDenoiserMode.LocalVqeCompact;
	public VoiceDenoiserMode ActiveMode => VoiceDenoiserMode.LocalVqeCompact;
	public string ActiveBackendName => "LocalVQE v1.2 (AEC+NS+Dereverb)";
	public bool IsNative => true;
	public bool Uses16kPipeline => true;
	public bool UsesEchoReference => true;
	public bool MissingOptionalDll => false;

	public LocalVqeDenoiser()
	{
		var dllPath = VoiceDenoiserFactory.ResolveNativeDllPath("localvqe.dll");
		var modelPath = VoiceDenoiserFactory.ResolveNativeDllPath("localvqe-v1.2-1.3M-f32.gguf");
		var module = WinNativeLoader.LoadCached(dllPath);
		if (module == IntPtr.Zero) throw new DllNotFoundException("localvqe.dll not found");
		if (string.IsNullOrEmpty(modelPath)) throw new System.IO.FileNotFoundException("localvqe-v1.2-1.3M-f32.gguf not found");

		var optsNew = WinNativeLoader.GetDelegate<OptionsNewDelegate>(module, "localvqe_options_new");
		var optsFree = WinNativeLoader.GetDelegate<OptionsFreeDelegate>(module, "localvqe_options_free");
		var optsSetPath = WinNativeLoader.GetDelegate<OptionsSetModelPathDelegate>(module, "localvqe_options_set_model_path");
		var optsSetThreads = WinNativeLoader.GetDelegate<OptionsSetThreadsDelegate>(module, "localvqe_options_set_threads");
		var newWithOpts = WinNativeLoader.GetDelegate<NewWithOptionsDelegate>(module, "localvqe_new_with_options");
		_free = WinNativeLoader.GetDelegate<FreeDelegate>(module, "localvqe_free");
		_reset = WinNativeLoader.GetDelegate<ResetDelegate>(module, "localvqe_reset");
		_process = WinNativeLoader.GetDelegate<ProcessFrameF32Delegate>(module, "localvqe_process_frame_f32");
		if (optsNew == null || optsFree == null || optsSetPath == null || optsSetThreads == null
			|| newWithOpts == null || _free == null || _reset == null || _process == null)
		{
			throw new EntryPointNotFoundException("Missing localvqe exports");
		}

		var opts = optsNew();
		if (opts == IntPtr.Zero) throw new InvalidOperationException("localvqe_options_new returned null");
		try
		{
			optsSetPath(opts, WinNativeLoader.ToShortPathOrOriginal(modelPath));
			optsSetThreads(opts, 1);
			_ctx = newWithOpts(opts);
		}
		finally
		{
			optsFree(opts);
		}

		if (_ctx == IntPtr.Zero) throw new InvalidOperationException("localvqe_new_with_options returned null");
	}

	public void Reset()
	{
		if (_ctx != IntPtr.Zero) _reset?.Invoke(_ctx);
		_refCount = 0;
		Array.Clear(_refFifo, 0, _refFifo.Length);
		_frameQueue.Reset();
	}

	public float ProcessFrame48k(float[] input480, float[] output480)
	{
		Array.Copy(input480, 0, output480, 0, VoiceDenoiserFactory.FrameSize48k);
		return -1f;
	}

	public float ProcessFrame16k(float[] mic160, float[] ref160, float[] out160)
	{
		var refBuf = ref160 ?? _zeroRef160;
		Array.Copy(refBuf, 0, _refFifo, _refCount, VoiceDenoiserFactory.FrameSize16k);
		_refCount += VoiceDenoiserFactory.FrameSize16k;
		_frameQueue.AppendInput(mic160);

		while (_frameQueue.TryReadHop(_hopMic256))
		{
			if (_refCount >= 256)
			{
				Array.Copy(_refFifo, 0, _hopRef256, 0, 256);
				_refCount -= 256;
				if (_refCount > 0) Array.Copy(_refFifo, 256, _refFifo, 0, _refCount);
			}
			else
			{
				Array.Clear(_hopRef256, 0, 256);
			}

			if (_ctx == IntPtr.Zero || _process(_ctx, _hopMic256, _hopRef256, 256, _hopOut256) != 0)
			{
				Array.Copy(_hopMic256, 0, _hopOut256, 0, 256);
			}
			else
			{
				for (var i = 0; i < 256; i++)
				{
					var s = _hopOut256[i];
					if (float.IsNaN(s) || float.IsInfinity(s)) _hopOut256[i] = 0f;
				}
			}

			_frameQueue.AppendOutput(_hopOut256);
		}

		_frameQueue.EmitFrame(out160);

		return -1f;
	}

	public int StartupDelaySamples => Voice16kFrameQueue.PrebufferFrames * Voice16kFrameQueue.FrameSize;

	public bool TryFlushTail160(float[] out160)
	{
		if (_frameQueue.BufferedOutputSamples >= Voice16kFrameQueue.FrameSize)
		{
			return _frameQueue.TryEmitTailFrame(out160);
		}
		if (_frameQueue.TryReadPaddedHop(_hopMic256))
		{
			if (_refCount >= 256)
			{
				Array.Copy(_refFifo, 0, _hopRef256, 0, 256);
				_refCount -= 256;
				if (_refCount > 0) Array.Copy(_refFifo, 256, _refFifo, 0, _refCount);
			}
			else if (_refCount > 0)
			{
				Array.Copy(_refFifo, 0, _hopRef256, 0, _refCount);
				Array.Clear(_hopRef256, _refCount, 256 - _refCount);
				_refCount = 0;
			}
			else
			{
				Array.Clear(_hopRef256, 0, 256);
			}
			if (_ctx == IntPtr.Zero || _process(_ctx, _hopMic256, _hopRef256, 256, _hopOut256) != 0)
			{
				Array.Copy(_hopMic256, 0, _hopOut256, 0, 256);
			}
			else
			{
				for (var i = 0; i < 256; i++)
				{
					var s = _hopOut256[i];
					if (float.IsNaN(s) || float.IsInfinity(s)) _hopOut256[i] = 0f;
				}
			}
			_frameQueue.AppendOutput(_hopOut256);
			return _frameQueue.TryEmitTailFrame(out160);
		}
		return _frameQueue.TryEmitTailFrame(out160);
	}

	public void Dispose()
	{
		if (_ctx != IntPtr.Zero && _free != null)
		{
			_free(_ctx);
			_ctx = IntPtr.Zero;
		}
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
	public bool Uses16kPipeline => false;
	public bool UsesEchoReference => false;
	public bool MissingOptionalDll => false;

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

	public float ProcessFrame16k(float[] mic160, float[] ref160, float[] out160)
	{
		Array.Copy(mic160, 0, out160, 0, VoiceDenoiserFactory.FrameSize16k);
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
/// Separate process-lifetime hosts for live and offline audio for DeepFilterNet3 LADSPA (deepfilter.dll, mono descriptor #0, 48 kHz).
/// DeepFilterNet's LADSPA worker thread has no clean shutdown path, so we load and instantiate it
/// at most once per process, never call cleanup/FreeLibrary, and isolate blocking run() calls on
/// a dedicated managed worker thread with a bounded wait timeout so the Unity main thread cannot hang.
/// </summary>
internal sealed class DeepFilterNetDenoiser : IVoiceDenoiser
{
	private const uint ExpectedMonoUniqueId = 7843795u;
	private const int ColdStartTimeoutMs = 120;
	private const int SteadyCallTimeoutMs = 40;
	private const int ResetCallTimeoutMs = 120;
	private const int MaxConsecutiveTimeouts = 10;
	private const long MaxStallDurationMs = 2000;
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
		private static DeepFilterNetHost _live, _offline;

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
		private readonly AutoResetEvent _workReady;
		private readonly AutoResetEvent _workDone;
		private readonly Thread _worker;
		private volatile bool _stalled;
		private volatile bool _workerFaulted;
		private bool _hasCompletedFrame;
		private bool _inFlight;
		private int _consecutiveTimeouts;
		private long _firstTimeoutTimestamp;

		public bool IsStalled => _stalled;

		public static DeepFilterNetHost GetOrCreate(bool offline)
		{
			lock (HostLock)
			{
				// The native workers cannot be shut down safely. Bound their number
				// to one per stream and never reset live DSP from an audition.
				var host = offline ? (_offline ??= new DeepFilterNetHost()) : (_live ??= new DeepFilterNetHost());
				if (host._stalled) throw new TimeoutException("DeepFilterNet worker previously stalled");
				return host;
			}
		}

		private DeepFilterNetHost()
		{
			var path = VoiceDenoiserFactory.ResolveNativeDllPath("deepfilter.dll");
			var module = WinNativeLoader.LoadCached(path);
			if (module == IntPtr.Zero) throw new DllNotFoundException("deepfilter.dll not found");

			var getDesc = WinNativeLoader.GetDelegate<LadspaDescriptorFn>(module, "ladspa_descriptor");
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

			try
			{
				_workReady = new AutoResetEvent(false);
				_workDone = new AutoResetEvent(false);
				_inHandle = GCHandle.Alloc(_inBuf, GCHandleType.Pinned);
				_outHandle = GCHandle.Alloc(_outBuf, GCHandleType.Pinned);
				_ctrlHandle = GCHandle.Alloc(_controls, GCHandleType.Pinned);

				_instance = instantiate(descriptorPtr, VoiceDenoiserFactory.SampleRate48k);
				if (_instance == IntPtr.Zero)
				{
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
			catch
			{
				if (_inHandle.IsAllocated) _inHandle.Free();
				if (_outHandle.IsAllocated) _outHandle.Free();
				if (_ctrlHandle.IsAllocated) _ctrlHandle.Free();
				_workReady?.Dispose();
				_workDone?.Dispose();
				throw;
			}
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
					_workerFaulted = true;
					_stalled = true;
				}
				finally
				{
					_workDone.Set();
				}
			}
		}

		private void RecordTimeout()
		{
			var now = Stopwatch.GetTimestamp();
			if (_consecutiveTimeouts == 0)
			{
				_firstTimeoutTimestamp = now;
			}
			_consecutiveTimeouts++;
			var elapsedMs = (now - _firstTimeoutTimestamp) * 1000L / Stopwatch.Frequency;
			if (_consecutiveTimeouts >= MaxConsecutiveTimeouts || elapsedMs >= MaxStallDurationMs)
			{
				_stalled = true;
			}
		}

		private bool WaitIfInFlight(int waitMs)
		{
			if (!_inFlight) return true;
			if (_workDone.WaitOne(waitMs))
			{
				_inFlight = false;
				if (_workerFaulted || _stalled)
				{
					_stalled = true;
					return false;
				}
				_consecutiveTimeouts = 0;
				_firstTimeoutTimestamp = 0;
				_hasCompletedFrame = true;
				return true;
			}

			RecordTimeout();
			return false;
		}

		public bool ProcessFrame(float[] input480, float[] output480, int timeoutMs = -1)
		{
			if (_stalled || _workerFaulted) return false;

			lock (_callLock)
			{
				if (_stalled || _workerFaulted) return false;
				if (!WaitIfInFlight(0)) return false;

				var waitMs = timeoutMs > 0
					? timeoutMs
					: (_hasCompletedFrame ? SteadyCallTimeoutMs : ColdStartTimeoutMs);

				Array.Copy(input480, 0, _inBuf, 0, VoiceDenoiserFactory.FrameSize48k);
				_workDone.Reset();
				_inFlight = true;
				_workReady.Set();

				if (!_workDone.WaitOne(waitMs))
				{
					RecordTimeout();
					return false;
				}

				_inFlight = false;
				if (_workerFaulted || _stalled)
				{
					_stalled = true;
					return false;
				}

				_consecutiveTimeouts = 0;
				_firstTimeoutTimestamp = 0;
				_hasCompletedFrame = true;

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
			if (_stalled || _workerFaulted) return;

			lock (_callLock)
			{
				if (_stalled || _workerFaulted) return;
				if (!WaitIfInFlight(ResetCallTimeoutMs)) return;

				for (var i = 0; i < ResetFlushFrames; i++)
				{
					Array.Copy(_silence, 0, _inBuf, 0, VoiceDenoiserFactory.FrameSize48k);
					_workDone.Reset();
					_inFlight = true;
					_workReady.Set();
					if (!_workDone.WaitOne(ResetCallTimeoutMs))
					{
						RecordTimeout();
						return;
					}

					_inFlight = false;
					if (_workerFaulted || _stalled)
					{
						_stalled = true;
						return;
					}

					_consecutiveTimeouts = 0;
					_firstTimeoutTimestamp = 0;
					_hasCompletedFrame = true;
					Array.Copy(_outBuf, 0, _discard, 0, VoiceDenoiserFactory.FrameSize48k);
				}
			}
		}
	}

	private readonly DeepFilterNetHost _host;
	private SpectralDenoiser _fallback;
	private bool _permanentlyFallenBack;

	public VoiceDenoiserMode RequestedMode => VoiceDenoiserMode.DeepFilterNet;
	public VoiceDenoiserMode ActiveMode => _permanentlyFallenBack ? _fallback.ActiveMode : VoiceDenoiserMode.DeepFilterNet;
	public string ActiveBackendName => _permanentlyFallenBack ? _fallback.ActiveBackendName : "DeepFilterNet3";
	public bool IsNative => !_permanentlyFallenBack;
	public bool Uses16kPipeline => false;
	public bool UsesEchoReference => false;
	public bool MissingOptionalDll => false;

	public DeepFilterNetDenoiser(bool offline = false)
	{
		_host = DeepFilterNetHost.GetOrCreate(offline);
	}

	public void Reset()
	{
		if (_permanentlyFallenBack)
		{
			_fallback?.Reset();
			return;
		}
		_host?.Reset();
	}

	public float ProcessFrame48k(float[] input480, float[] output480)
	{
		if (!_permanentlyFallenBack && _host != null && !_host.IsStalled)
		{
			if (_host.ProcessFrame(input480, output480))
			{
				return -1f;
			}

			if (!_host.IsStalled)
			{
				// Transient worker hiccup: pass through this single 10 ms hop and recover on next frame.
				Array.Copy(input480, 0, output480, 0, VoiceDenoiserFactory.FrameSize48k);
				return -1f;
			}
		}

		_fallback ??= new SpectralDenoiser(VoiceDenoiserMode.DeepFilterNet);
		_permanentlyFallenBack = true;
		return _fallback.ProcessFrame48k(input480, output480);
	}

	public float ProcessFrame16k(float[] mic160, float[] ref160, float[] out160)
	{
		Array.Copy(mic160, 0, out160, 0, VoiceDenoiserFactory.FrameSize16k);
		return -1f;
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
