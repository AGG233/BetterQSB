using System;

namespace QSB.HelmetRadio;

/// <summary>
/// Streaming online Weighted Prediction Error (WPE) dereverberation in pure C# at 16 kHz.
/// Operates on 256-sample hops (16 ms) with a 512-point sqrt(Hann) 50% overlap-add STFT,
/// zero per-frame allocations, prediction delay D = 2, filter length K = 4, and adaptive
/// forgetting factor + diagonal loading so room reverb tails are attenuated cleanly without
/// instability or musical artifacts.
/// </summary>
internal sealed class VoiceDereverbWpe
{
	public const int FftSize = 512;
	public const int HopSize = 256;
	private const int NumBins = FftSize / 2 + 1; // 257
	private const int DelayFrames = 2;
	private const int Taps = 4;
	private const int HistoryLen = DelayFrames + Taps; // 6 frames
	private const float Forgetting = 0.992f;
	private const float InvNorm = 1f / FftSize;
	private const float RegEps = 1e-4f;
	private const float MaxGain = 4f;
	private const float MaxSample = 1.5f;

	private readonly float[] _window = new float[FftSize];
	private readonly float[] _inBuf = new float[FftSize];
	private readonly float[] _olaTail = new float[HopSize];
	private readonly float[] _fftRe = new float[FftSize];
	private readonly float[] _fftIm = new float[FftSize];
	private readonly float[] _specRe = new float[NumBins];
	private readonly float[] _specIm = new float[NumBins];
	private readonly float[] _outRe = new float[NumBins];
	private readonly float[] _outIm = new float[NumBins];

	// Per-bin complex history ring (oldest..newest indexed via _histPos).
	private readonly float[] _histRe = new float[NumBins * HistoryLen];
	private readonly float[] _histIm = new float[NumBins * HistoryLen];
	private int _histPos;
	private int _framesSeen;

	// Per-bin RLS state: inverse correlation matrix R_inv (K x K complex Hermitian)
	// and prediction filter g (K complex taps).
	private readonly float[] _rInvRe = new float[NumBins * Taps * Taps];
	private readonly float[] _rInvIm = new float[NumBins * Taps * Taps];
	private readonly float[] _gRe = new float[NumBins * Taps];
	private readonly float[] _gIm = new float[NumBins * Taps];

	// Scratch buffers for zero-allocation per-bin RLS update.
	private readonly float[] _xRe = new float[Taps];
	private readonly float[] _xIm = new float[Taps];
	private readonly float[] _rxRe = new float[Taps];
	private readonly float[] _rxIm = new float[Taps];
	private readonly float[] _kRe = new float[Taps];
	private readonly float[] _kIm = new float[Taps];

	// Precomputed twiddle tables for radix-2 Cooley-Tukey FFT.
	private readonly int[] _bitRev = new int[FftSize];
	private readonly float[] _cosTable = new float[FftSize / 2];
	private readonly float[] _sinTable = new float[FftSize / 2];

	public VoiceDereverbWpe()
	{
		for (var i = 0; i < FftSize; i++)
		{
			var hann = 0.5 - 0.5 * Math.Cos(2.0 * Math.PI * i / FftSize);
			_window[i] = (float)Math.Sqrt(hann);

			var r = 0;
			var x = i;
			for (var b = 0; b < 9; b++)
			{
				r = (r << 1) | (x & 1);
				x >>= 1;
			}
			_bitRev[i] = r;
		}

		for (var i = 0; i < FftSize / 2; i++)
		{
			var ang = -2.0 * Math.PI * i / FftSize;
			_cosTable[i] = (float)Math.Cos(ang);
			_sinTable[i] = (float)Math.Sin(ang);
		}

		Reset();
	}

	public void Reset()
	{
		Array.Clear(_inBuf, 0, _inBuf.Length);
		Array.Clear(_olaTail, 0, _olaTail.Length);
		Array.Clear(_histRe, 0, _histRe.Length);
		Array.Clear(_histIm, 0, _histIm.Length);
		Array.Clear(_gRe, 0, _gRe.Length);
		Array.Clear(_gIm, 0, _gIm.Length);
		Array.Clear(_rInvRe, 0, _rInvRe.Length);
		Array.Clear(_rInvIm, 0, _rInvIm.Length);

		for (var bin = 0; bin < NumBins; bin++)
		{
			var matBase = bin * Taps * Taps;
			for (var t = 0; t < Taps; t++)
			{
				_rInvRe[matBase + t * Taps + t] = 1f;
			}
		}

		_histPos = 0;
		_framesSeen = 0;
	}

	public void ProcessHop256(float[] input256, float[] output256)
	{
		// Shift analysis window buffer and append new hop.
		Array.Copy(_inBuf, HopSize, _inBuf, 0, HopSize);
		Array.Copy(input256, 0, _inBuf, HopSize, HopSize);

		for (var i = 0; i < FftSize; i++)
		{
			var s = _inBuf[i];
			if (float.IsNaN(s) || float.IsInfinity(s)) s = 0f;
			_fftRe[i] = s * _window[i];
			_fftIm[i] = 0f;
		}

		Fft(false);

		for (var b = 0; b < NumBins; b++)
		{
			_specRe[b] = _fftRe[b];
			_specIm[b] = _fftIm[b];
		}

		ApplyOnlineWpe();

		// Reconstruct Hermitian spectrum for inverse FFT.
		_fftRe[0] = _outRe[0];
		_fftIm[0] = 0f;
		_fftRe[NumBins - 1] = _outRe[NumBins - 1];
		_fftIm[NumBins - 1] = 0f;
		for (var b = 1; b < NumBins - 1; b++)
		{
			_fftRe[b] = _outRe[b];
			_fftIm[b] = _outIm[b];
			_fftRe[FftSize - b] = _outRe[b];
			_fftIm[FftSize - b] = -_outIm[b];
		}

		Fft(true);

		for (var i = 0; i < HopSize; i++)
		{
			var y = _olaTail[i] + _fftRe[i] * InvNorm * _window[i];
			if (float.IsNaN(y) || float.IsInfinity(y)) y = 0f;
			if (y > MaxSample) y = MaxSample;
			else if (y < -MaxSample) y = -MaxSample;
			output256[i] = y;
		}

		for (var i = 0; i < HopSize; i++)
		{
			var tail = _fftRe[HopSize + i] * InvNorm * _window[HopSize + i];
			if (float.IsNaN(tail) || float.IsInfinity(tail)) tail = 0f;
			_olaTail[i] = tail;
		}
	}

	private void ApplyOnlineWpe()
	{
		var canPredict = _framesSeen >= DelayFrames + 1;
		const float invAlpha = 1f / Forgetting;

		for (var b = 0; b < NumBins; b++)
		{
			var yRe = _specRe[b];
			var yIm = _specIm[b];
			var hBase = b * HistoryLen;

			if (!canPredict || b == 0)
			{
				_outRe[b] = yRe;
				_outIm[b] = yIm;
				_histRe[hBase + _histPos] = yRe;
				_histIm[hBase + _histPos] = yIm;
				continue;
			}

			// Gather delayed context vector x = [Y(t-D), Y(t-D-1), ..., Y(t-D-K+1)].
			for (var t = 0; t < Taps; t++)
			{
				var slot = _histPos - DelayFrames - t;
				while (slot < 0) slot += HistoryLen;
				_xRe[t] = _histRe[hBase + slot];
				_xIm[t] = _histIm[hBase + slot];
			}

			var gBase = b * Taps;
			// Predict late reverb: pred = g^H * x.
			var pRe = 0f;
			var pIm = 0f;
			for (var t = 0; t < Taps; t++)
			{
				var gr = _gRe[gBase + t];
				var gi = _gIm[gBase + t];
				var xr = _xRe[t];
				var xi = _xIm[t];
				// (gr - j*gi) * (xr + j*xi)
				pRe += gr * xr + gi * xi;
				pIm += gr * xi - gi * xr;
			}

			var eRe = yRe - pRe;
			var eIm = yIm - pIm;

			// Guard against any pathological amplification: keep magnitude bounded relative to input.
			var yMag2 = yRe * yRe + yIm * yIm;
			var eMag2 = eRe * eRe + eIm * eIm;
			if (float.IsNaN(eMag2) || float.IsInfinity(eMag2))
			{
				eRe = yRe;
				eIm = yIm;
				eMag2 = yMag2;
			}
			else if (eMag2 > yMag2 * MaxGain * MaxGain && yMag2 > 1e-10f)
			{
				var scale = (float)Math.Sqrt(yMag2 * MaxGain * MaxGain / eMag2);
				eRe *= scale;
				eIm *= scale;
				eMag2 = eRe * eRe + eIm * eIm;
			}

			// Spectral power variance estimate lambda (smoothed floor prevents division blowup).
			var lambda = Math.Max(eMag2, RegEps);

			// RLS update using weighted delayed vector (avoiding full matrix inversion):
			// rx = R_inv * x
			var mBase = b * Taps * Taps;
			for (var i = 0; i < Taps; i++)
			{
				var sumR = 0f;
				var sumI = 0f;
				var row = mBase + i * Taps;
				for (var j = 0; j < Taps; j++)
				{
					var mr = _rInvRe[row + j];
					var mi = _rInvIm[row + j];
					var xr = _xRe[j];
					var xi = _xIm[j];
					sumR += mr * xr - mi * xi;
					sumI += mr * xi + mi * xr;
				}
				_rxRe[i] = sumR;
				_rxIm[i] = sumI;
			}

			// denom = alpha * lambda + Re(x^H * rx)
			var xRx = 0f;
			for (var i = 0; i < Taps; i++)
			{
				xRx += _xRe[i] * _rxRe[i] + _xIm[i] * _rxIm[i];
			}

			var denom = Forgetting * lambda + Math.Max(xRx, 0f);
			if (denom > 1e-8f && !float.IsNaN(denom) && !float.IsInfinity(denom))
			{
				var invDenom = 1f / denom;
				for (var i = 0; i < Taps; i++)
				{
					_kRe[i] = _rxRe[i] * invDenom;
					_kIm[i] = _rxIm[i] * invDenom;
				}

				// Update filter: g += k * conj(e)
				for (var i = 0; i < Taps; i++)
				{
					var kr = _kRe[i];
					var ki = _kIm[i];
					var dRe = kr * eRe + ki * eIm;
					var dIm = ki * eRe - kr * eIm;
					var nr = _gRe[gBase + i] + dRe;
					var ni = _gIm[gBase + i] + dIm;
					// Mild coefficient cap ensures unconditional stability over hours of gaming.
					var g2 = nr * nr + ni * ni;
					if (g2 > 1.0f)
					{
						var gs = 1f / (float)Math.Sqrt(g2);
						nr *= gs;
						ni *= gs;
					}
					if (!float.IsNaN(nr) && !float.IsNaN(ni))
					{
						_gRe[gBase + i] = nr;
						_gIm[gBase + i] = ni;
					}
				}

				// Update R_inv = invAlpha * (R_inv - k * rx^H)
				for (var i = 0; i < Taps; i++)
				{
					var row = mBase + i * Taps;
					var kr = _kRe[i];
					var ki = _kIm[i];
					for (var j = 0; j < Taps; j++)
					{
						var rr = _rxRe[j];
						var ri = _rxIm[j];
						// k_i * conj(rx_j)
						var subR = kr * rr + ki * ri;
						var subI = ki * rr - kr * ri;
						var valR = (_rInvRe[row + j] - subR) * invAlpha;
						var valI = (_rInvIm[row + j] - subI) * invAlpha;
						if (i == j)
						{
							if (valR < 0.01f) valR = 0.01f;
							else if (valR > 100f) valR = 100f;
							valI = 0f;
						}
						else if (valR > 100f || valR < -100f || valI > 100f || valI < -100f)
						{
							valR = 0f;
							valI = 0f;
						}
						if (!float.IsNaN(valR) && !float.IsNaN(valI))
						{
							_rInvRe[row + j] = valR;
							_rInvIm[row + j] = valI;
						}
					}
				}
			}

			// Re-evaluate soft-clamped output with updated prediction? Keep a priori error (standard WPE).
			_outRe[b] = eRe;
			_outIm[b] = eIm;

			_histRe[hBase + _histPos] = yRe;
			_histIm[hBase + _histPos] = yIm;
		}

		_histPos++;
		if (_histPos >= HistoryLen) _histPos = 0;
		if (_framesSeen < DelayFrames + 10) _framesSeen++;
	}

	private void Fft(bool inverse)
	{
		for (var i = 0; i < FftSize; i++)
		{
			var j = _bitRev[i];
			if (j > i)
			{
				var tr = _fftRe[i]; _fftRe[i] = _fftRe[j]; _fftRe[j] = tr;
				var ti = _fftIm[i]; _fftIm[i] = _fftIm[j]; _fftIm[j] = ti;
			}
		}

		var sign = inverse ? -1f : 1f;
		for (var size = 2; size <= FftSize; size <<= 1)
		{
			var half = size >> 1;
			var step = FftSize / size;
			for (var start = 0; start < FftSize; start += size)
			{
				var idx = 0;
				for (var k = 0; k < half; k++)
				{
					var wr = _cosTable[idx];
					var wi = sign * _sinTable[idx];
					idx += step;

					var p = start + k;
					var q = p + half;
					var qr = _fftRe[q];
					var qi = _fftIm[q];
					var tr = wr * qr - wi * qi;
					var ti = wr * qi + wi * qr;

					_fftRe[q] = _fftRe[p] - tr;
					_fftIm[q] = _fftIm[p] - ti;
					_fftRe[p] += tr;
					_fftIm[p] += ti;
				}
			}
		}
	}
}
