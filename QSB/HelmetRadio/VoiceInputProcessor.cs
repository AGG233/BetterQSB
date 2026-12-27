using System;

namespace QSB.HelmetRadio;

/// <summary>
/// Full 48 kHz -> 16 kHz microphone preprocessing chain for poor / noisy mics:
/// DC blocker -> 90 Hz 2nd-order HPF -> 50/60 Hz hum notches -> pluggable 48 kHz denoiser
/// (Off / Spectral C# / RNNoise / DeepFilterNet3 / PureVox) -> 7.2 kHz anti-aliasing LPF
/// -> exact 3:1 decimation to 16 kHz -> speech-band SNR & neural VAD with hysteresis
/// -> soft downward expander -> voice-only AGC -> user gain & soft limiter.
/// </summary>
internal sealed class VoiceInputProcessor : IDisposable
{
	public const int CaptureRate = VoiceDenoiserFactory.SampleRate48k; // 48000 Hz
	public const int Hop48k = VoiceDenoiserFactory.FrameSize48k; // 480 samples (10 ms)
	public const int Frame16k = 320; // 20 ms @ 16 kHz
	private const int Hop16k = 160; // 10 ms @ 16 kHz

	private IVoiceDenoiser _denoiser;
	private VoiceDenoiserMode _configuredMode = (VoiceDenoiserMode)(-1);

	// 48 kHz pre-filter state.
	private float _dcPrevIn;
	private float _dcPrevOut;
	private Biquad _hpf90;
	private Biquad _notch50;
	private Biquad _notch60;
	private Biquad _antiAliasLp;

	// 48 kHz framing buffers.
	private readonly float[] _hopIn48k = new float[Hop48k];
	private readonly float[] _hopOut48k = new float[Hop48k];
	private readonly float[] _mic160 = new float[Hop16k];
	private readonly float[] _ref160 = new float[Hop16k];
	private readonly float[] _out160 = new float[Hop16k];
	private int _hopFill;
	private readonly float[] _frame16k = new float[Frame16k];
	private readonly float[] _rawFrame16k = new float[Frame16k];
	private int _frame16kFill;
	private float _hopVadSum;
	private int _hopVadCount;

	// 16 kHz VAD + dynamics state.
	private Biquad _vadBandPass;
	private float _noiseFloor = 0.0025f;
	private float _currentThreshold = 0.009f;
	private float _inputLevel;
	private bool _vadOpen;
	private float _expanderGain = 1f;
	private float _agcGain = 1f;

	public VoiceDenoiserMode ActiveMode => _denoiser?.ActiveMode ?? VoiceDenoiserMode.Off;
	public string ActiveBackendName => _denoiser?.ActiveBackendName ?? "Off";
	public bool UsesEchoReference => _denoiser?.UsesEchoReference == true;
	public bool MissingOptionalDll => _denoiser?.MissingOptionalDll == true;
	public float InputLevel => _inputLevel;
	public float CurrentThreshold => _currentThreshold;
	public float AgcGain => _agcGain;
	/// <summary>Latest 20 ms 16 kHz unprocessed microphone frame (only user gain + soft limit) for A/B mic testing.</summary>
	public float[] LatestRawFrame16k => _rawFrame16k;

	public VoiceInputProcessor()
	{
		_hpf90 = Biquad.HighPass(CaptureRate, 90f, 0.7071f);
		_notch50 = Biquad.Notch(CaptureRate, 50f, 10f);
		_notch60 = Biquad.Notch(CaptureRate, 60f, 10f);
		_antiAliasLp = Biquad.LowPass(CaptureRate, 7200f, 0.7071f);
		_vadBandPass = Biquad.BandPass(16000f, 1100f, 0.75f);
		SetMode(VoiceDenoiserMode.Spectral);
	}

	public void SetMode(VoiceDenoiserMode mode, bool offline = false)
	{
		if (mode == _configuredMode && _denoiser != null)
		{
			return;
		}

		_configuredMode = mode;
		_denoiser?.Dispose();
		_denoiser = VoiceDenoiserFactory.Create(mode, offline);
	}

	public void Reset()
	{
		_dcPrevIn = 0f;
		_dcPrevOut = 0f;
		_hpf90.Reset();
		_notch50.Reset();
		_notch60.Reset();
		_antiAliasLp.Reset();
		_vadBandPass.Reset();
		_hopFill = 0;
		_frame16kFill = 0;
		_hopVadSum = 0f;
		_hopVadCount = 0;
		_vadOpen = false;
		_expanderGain = 1f;
		_agcGain = 1f;
		_denoiser?.Reset();
		ResetNoiseTracking();
	}

	public void ResetNoiseTracking()
	{
		_noiseFloor = 0.0025f;
		_currentThreshold = 0.009f;
		_inputLevel = 0f;
		_vadOpen = false;
	}

	/// <summary>
	/// Feeds one 48 kHz mono sample. Whenever a full 320-sample (20 ms @ 16 kHz)
	/// processed frame is ready, invokes <paramref name="onFrame"/> with the processed
	/// PCM frame, VAD speech decision, and post-processed RMS level.
	/// </summary>
	public void PushSample48k(
		float sample,
		float userGain,
		float manualThreshold,
		bool autoGainEnabled,
		Action<float[], bool, float> onFrame,
		Func<float[], bool> readReference16k = null)
	{
		_hopIn48k[_hopFill++] = sample;
		if (_hopFill < Hop48k)
		{
			return;
		}

		_hopFill = 0;
		ProcessHop48k(userGain, manualThreshold, autoGainEnabled, onFrame, readReference16k);
	}

	private void ProcessHop48k(
		float userGain,
		float manualThreshold,
		bool autoGainEnabled,
		Action<float[], bool, float> onFrame,
		Func<float[], bool> readReference16k)
	{
		var denoiseOn = _denoiser != null && _denoiser.ActiveMode != VoiceDenoiserMode.Off;

		// Capture parallel raw 16 kHz frame (simple 3-sample boxcar average, no HPF/denoiser/AGC)
		// before in-place filtering so live mic test can A/B compare raw vs denoised audio.
		var rawBase = _frame16kFill;
		for (var i = 0; i < Hop16k; i++)
		{
			var k = i * 3;
			var rawAvg = (_hopIn48k[k] + _hopIn48k[k + 1] + _hopIn48k[k + 2]) * (1f / 3f);
			_rawFrame16k[rawBase + i] = SoftLimit(rawAvg * userGain);
		}

		// 1. DC blocker + 90 Hz HPF (+ 50/60 Hz hum notches when denoiser is enabled).
		for (var i = 0; i < Hop48k; i++)
		{
			var x = _hopIn48k[i];
			var dc = x - _dcPrevIn + 0.996f * _dcPrevOut;
			_dcPrevIn = x;
			_dcPrevOut = dc;
			var y = _hpf90.Process(dc);
			if (denoiseOn)
			{
				y = _notch50.Process(y);
				y = _notch60.Process(y);
			}
			_hopIn48k[i] = y;
		}

		float neuralVad;
		if (_denoiser != null && _denoiser.Uses16kPipeline)
		{
			// Anti-aliasing 7.2 kHz LPF + exact 3:1 decimation BEFORE 16 kHz AEC/WPE/GTCRN/LocalVQE.
			var d = 0;
			for (var i = 0; i < Hop48k; i++)
			{
				var lp = _antiAliasLp.Process(_hopIn48k[i]);
				if (i % 3 == 2)
				{
					_mic160[d++] = lp;
				}
			}

			if (readReference16k != null && _denoiser.UsesEchoReference)
			{
				if (!readReference16k(_ref160))
				{
					Array.Clear(_ref160, 0, Hop16k);
				}
			}
			else
			{
				Array.Clear(_ref160, 0, Hop16k);
			}

			neuralVad = _denoiser.ProcessFrame16k(_mic160, _ref160, _out160);
			Array.Copy(_out160, 0, _frame16k, _frame16kFill, Hop16k);
			_frame16kFill += Hop16k;
		}
		else
		{
			// 2. Pluggable 48 kHz denoiser (Off / Spectral C# / PureVox / optional DeepFilterNet).
			if (_denoiser != null)
			{
				neuralVad = _denoiser.ProcessFrame48k(_hopIn48k, _hopOut48k);
			}
			else
			{
				Array.Copy(_hopIn48k, 0, _hopOut48k, 0, Hop48k);
				neuralVad = -1f;
			}

			// 3. Anti-aliasing 7.2 kHz LPF + exact 3:1 decimation (480 -> 160 samples @ 16 kHz).
			for (var i = 0; i < Hop48k; i++)
			{
				var lp = _antiAliasLp.Process(_hopOut48k[i]);
				if (i % 3 == 2)
				{
					_frame16k[_frame16kFill++] = lp;
				}
			}
		}

		if (neuralVad >= 0f)
		{
			_hopVadSum += neuralVad;
			_hopVadCount++;
		}

		if (_frame16kFill < Frame16k)
		{
			return;
		}

		_frame16kFill = 0;
		var avgNeuralVad = _hopVadCount > 0 ? _hopVadSum / _hopVadCount : -1f;
		_hopVadSum = 0f;
		_hopVadCount = 0;

		FinalizeFrame16k(userGain, manualThreshold, autoGainEnabled, denoiseOn, avgNeuralVad, onFrame);
	}

	private void FinalizeFrame16k(
		float userGain,
		float manualThreshold,
		bool autoGainEnabled,
		bool denoiseOn,
		float neuralVad,
		Action<float[], bool, float> onFrame)
	{
		// Measure speech-band and full-band energy on pre-AGC signal scaled by userGain.
		var fullSum = 0f;
		var speechSum = 0f;
		for (var i = 0; i < Frame16k; i++)
		{
			var s = _frame16k[i] * userGain;
			fullSum += s * s;
			var bp = _vadBandPass.Process(s);
			speechSum += bp * bp;
		}

		var fullRms = (float)Math.Sqrt(fullSum / Frame16k);
		var speechRms = (float)Math.Sqrt(speechSum / Frame16k);
		var speechRatio = speechRms / (fullRms + 1e-5f);
		var levelMetric = denoiseOn ? Math.Max(speechRms * 1.15f, fullRms * 0.75f) : fullRms;
		_inputLevel = _inputLevel + (levelMetric - _inputLevel) * 0.35f;

		bool speechDetected;
		if (manualThreshold > 0f)
		{
			_currentThreshold = manualThreshold;
			var holdThreshold = manualThreshold * 0.68f;
			speechDetected = _vadOpen ? levelMetric >= holdThreshold : levelMetric >= manualThreshold;
		}
		else
		{
			var openThreshold = Clamp(_noiseFloor * 2.6f + 0.0014f, 0.0022f, 0.065f);
			var holdThreshold = openThreshold * 0.65f;

			// Distinguish human speech (strong 300-3400 Hz energy) from broadband hiss/clicks.
			var energyOpen = levelMetric >= openThreshold && (!denoiseOn || speechRatio >= 0.28f || levelMetric >= openThreshold * 1.8f);
			var energyHold = levelMetric >= holdThreshold;

			if (neuralVad >= 0f)
			{
				// RNNoise provides a real neural speech probability: fuse with energy floor.
				var neuralOpen = neuralVad >= 0.55f && levelMetric >= Math.Max(0.0012f, _noiseFloor * 1.35f);
				var neuralHold = neuralVad >= 0.30f && levelMetric >= Math.Max(0.0009f, _noiseFloor * 1.15f);
				speechDetected = _vadOpen ? (neuralHold || energyHold) : (neuralOpen || (energyOpen && neuralVad >= 0.25f));
			}
			else
			{
				speechDetected = _vadOpen ? energyHold : energyOpen;
			}

			// Update noise floor tracker ONLY when not speaking (or very slowly upward to avoid latching).
			if (!speechDetected)
			{
				var alpha = levelMetric < _noiseFloor ? 0.06f : 0.015f;
				_noiseFloor = Clamp(_noiseFloor + (levelMetric - _noiseFloor) * alpha, 0.0004f, 0.035f);
			}
			else
			{
				_noiseFloor = Math.Min(0.035f, _noiseFloor + 0.000003f);
			}

			_currentThreshold = Clamp(_noiseFloor * 2.6f + 0.0014f, 0.0022f, 0.065f);
		}

		_vadOpen = speechDetected;

		// Voice-only AGC: smoothly targets ~-18 dBFS (0.125 RMS) only while speaking.
		if (autoGainEnabled)
		{
			if (speechDetected && fullRms > 0.003f)
			{
				const float targetRms = 0.125f;
				var desired = Clamp(targetRms / fullRms, 0.5f, 3.8f);
				var rate = desired < _agcGain ? 0.14f : 0.045f; // faster ducking than boosting
				_agcGain += (desired - _agcGain) * rate;
			}
		}
		else
		{
			_agcGain += (1f - _agcGain) * 0.15f;
		}

		// Soft downward expander attenuates residual noise floor between words without harsh cuts.
		var targetExpander = (!denoiseOn || speechDetected) ? 1f : 0.12f; // -18.4 dB soft floor
		var totalGain = userGain * _agcGain;
		var postSum = 0f;
		const float expAttack = 0.08f; // fast open (~1 ms per sample? no, per sample at 16k: 0.015 -> ~4 ms)
		const float expRelease = 0.00045f; // smooth ~140 ms release at 16 kHz
		const float expOpenStep = 0.015f;
		_ = expAttack;

		for (var i = 0; i < Frame16k; i++)
		{
			var step = targetExpander > _expanderGain ? expOpenStep : expRelease;
			_expanderGain += (targetExpander - _expanderGain) * step;

			var v = _frame16k[i] * totalGain * _expanderGain;
			// Smooth soft limiter above 0.78 prevents harsh digital clipping on cheap mics.
			v = SoftLimit(v);
			_frame16k[i] = v;
			postSum += v * v;
		}

		var postRms = (float)Math.Sqrt(postSum / Frame16k);
		onFrame?.Invoke(_frame16k, speechDetected, postRms);
	}

	internal static float SoftLimit(float x)
	{
		const float knee = 0.78f;
		const float ceiling = 0.96f;
		var abs = x < 0f ? -x : x;
		if (abs <= knee) return x;
		var excess = abs - knee;
		var span = ceiling - knee;
		var shaped = knee + span * (float)Math.Tanh(excess / span);
		return x < 0f ? -shaped : shaped;
	}

	/// <summary>
	/// Processes a recorded 48 kHz mono buffer offline into 16 kHz PCM using the requested
	/// denoiser, gain, threshold, and AGC settings for instant A/B auditioning.
	/// </summary>
	public static float[] ProcessRecordingOffline(
		float[] raw48k,
		int sampleCount,
		VoiceDenoiserMode mode,
		float userGain,
		float manualThreshold,
		bool autoGainEnabled,
		bool bypassAll,
		Func<bool> cancelled = null)
	{
		if (cancelled?.Invoke() == true) return Array.Empty<float>();
		if (raw48k == null || sampleCount <= 0) return Array.Empty<float>();
		var count = Math.Min(sampleCount, raw48k.Length);
		var outLen = count / 3;
		if (outLen <= 0) return Array.Empty<float>();

		if (bypassAll)
		{
			var rawOut = new float[outLen];
			for (var i = 0; i < outLen; i++)
			{
				if (i % Hop48k == 0 && cancelled?.Invoke() == true) return Array.Empty<float>();
				var k = i * 3;
				var avg = (raw48k[k] + raw48k[k + 1] + raw48k[k + 2]) * (1f / 3f);
				rawOut[i] = SoftLimit(avg * userGain);
			}
			return rawOut;
		}

		var result = new float[outLen];
		var writePos = 0;
		var skipSamples = 0;
		Action<float[], bool, float> onFrame = (frame16k, _, _) =>
		{
			var srcOffset = 0;
			var available = Frame16k;
			if (skipSamples > 0)
			{
				var toSkip = Math.Min(skipSamples, available);
				skipSamples -= toSkip;
				srcOffset += toSkip;
				available -= toSkip;
			}
			if (available <= 0) return;
			var copy = Math.Min(available, outLen - writePos);
			if (copy > 0)
			{
				Array.Copy(frame16k, srcOffset, result, writePos, copy);
				writePos += copy;
			}
		};

		using (var proc = new VoiceInputProcessor())
		{
			proc.SetMode(mode, offline: true);
			proc.Reset();
			if (proc._denoiser is IVoice16kFlushable startup)
			{
				skipSamples = startup.StartupDelaySamples;
			}
			for (var i = 0; i < count; i++)
			{
				if (i % Hop48k == 0 && cancelled?.Invoke() == true) return Array.Empty<float>();
				proc.PushSample48k(raw48k[i], userGain, manualThreshold, autoGainEnabled, onFrame);
			}

			// Flush any remaining partial hop/frame by zero-padding up to the next 20 ms boundary
			// so the tail 0..20 ms contains real denoised audio instead of trailing zeros.
			if (writePos < outLen && (proc._hopFill > 0 || proc._frame16kFill > 0))
			{
				var padSamples = proc._hopFill > 0 ? (Hop48k - proc._hopFill) : 0;
				var frame16kAfterHop = proc._frame16kFill + (proc._hopFill > 0 ? Hop16k : 0);
				if (frame16kAfterHop < Frame16k)
				{
					padSamples += Hop48k;
				}
				for (var i = 0; i < padSamples; i++)
				{
					proc.PushSample48k(0f, userGain, manualThreshold, autoGainEnabled, onFrame);
				}
			}

			// Drain buffered 16 kHz STFT/WPE/prebuffer tail frames so output stays aligned with bypassAll.
			if (proc._denoiser is IVoice16kFlushable flushable && flushable.StartupDelaySamples > 0 && writePos < outLen)
			{
				var tail160 = new float[Voice16kFrameQueue.FrameSize];
				var totalGain = userGain * proc._agcGain;
				while (writePos < outLen && flushable.TryFlushTail160(tail160))
				{
					var srcOffset = 0;
					var available = tail160.Length;
					if (skipSamples > 0)
					{
						var toSkip = Math.Min(skipSamples, available);
						skipSamples -= toSkip;
						srcOffset += toSkip;
						available -= toSkip;
					}
					if (available <= 0) continue;
					var copy = Math.Min(available, outLen - writePos);
					for (var j = 0; j < copy; j++)
					{
						var v = SoftLimit(tail160[srcOffset + j] * totalGain * proc._expanderGain);
						result[writePos + j] = v;
					}
					writePos += copy;
				}
			}
		}
		return result;
	}

	private static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);

	public void Dispose()
	{
		_denoiser?.Dispose();
		_denoiser = null;
	}

	internal struct Biquad
	{
		private float _b0, _b1, _b2, _a1, _a2;
		private float _z1, _z2;

		public void Reset() { _z1 = 0f; _z2 = 0f; }

		public float Process(float x)
		{
			var y = _b0 * x + _z1;
			_z1 = _b1 * x - _a1 * y + _z2;
			_z2 = _b2 * x - _a2 * y;
			return y;
		}

		public static Biquad HighPass(float fs, float fc, float q)
		{
			var w0 = 2.0 * Math.PI * fc / fs;
			var cosW = Math.Cos(w0);
			var alpha = Math.Sin(w0) / (2.0 * q);
			var a0 = 1.0 + alpha;
			return new Biquad
			{
				_b0 = (float)((1.0 + cosW) * 0.5 / a0),
				_b1 = (float)(-(1.0 + cosW) / a0),
				_b2 = (float)((1.0 + cosW) * 0.5 / a0),
				_a1 = (float)(-2.0 * cosW / a0),
				_a2 = (float)((1.0 - alpha) / a0)
			};
		}

		public static Biquad LowPass(float fs, float fc, float q)
		{
			var w0 = 2.0 * Math.PI * fc / fs;
			var cosW = Math.Cos(w0);
			var alpha = Math.Sin(w0) / (2.0 * q);
			var a0 = 1.0 + alpha;
			return new Biquad
			{
				_b0 = (float)((1.0 - cosW) * 0.5 / a0),
				_b1 = (float)((1.0 - cosW) / a0),
				_b2 = (float)((1.0 - cosW) * 0.5 / a0),
				_a1 = (float)(-2.0 * cosW / a0),
				_a2 = (float)((1.0 - alpha) / a0)
			};
		}

		public static Biquad BandPass(float fs, float fc, float q)
		{
			var w0 = 2.0 * Math.PI * fc / fs;
			var cosW = Math.Cos(w0);
			var alpha = Math.Sin(w0) / (2.0 * q);
			var a0 = 1.0 + alpha;
			return new Biquad
			{
				_b0 = (float)(alpha / a0),
				_b1 = 0f,
				_b2 = (float)(-alpha / a0),
				_a1 = (float)(-2.0 * cosW / a0),
				_a2 = (float)((1.0 - alpha) / a0)
			};
		}

		public static Biquad Notch(float fs, float fc, float q)
		{
			var w0 = 2.0 * Math.PI * fc / fs;
			var cosW = Math.Cos(w0);
			var alpha = Math.Sin(w0) / (2.0 * q);
			var a0 = 1.0 + alpha;
			return new Biquad
			{
				_b0 = (float)(1.0 / a0),
				_b1 = (float)(-2.0 * cosW / a0),
				_b2 = (float)(1.0 / a0),
				_a1 = (float)(-2.0 * cosW / a0),
				_a2 = (float)((1.0 - alpha) / a0)
			};
		}
	}
}
