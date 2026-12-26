using Concentus.Enums;
using Concentus.Structs;
using System;

namespace QSB.HelmetRadio;

// One encoder per microphone and one decoder per remote stream. Never share
// predictor state across speakers or across public and private channels.
internal static class VoiceCodec
{
	private static OpusEncoder _encoder;
	private static readonly byte[] Buffer = new byte[160];

	public static void Reset() => _encoder = null;

	public static byte[] Encode(float[] samples)
	{
		if (_encoder == null)
		{
			_encoder = OpusEncoder.Create(16000, 1, OpusApplication.OPUS_APPLICATION_VOIP);
			_encoder.Bitrate = 24000;
			_encoder.Complexity = 5;
			_encoder.SignalType = OpusSignal.OPUS_SIGNAL_VOICE;
			_encoder.UseInbandFEC = true;
			_encoder.PacketLossPercent = 10;
		}

		var count = _encoder.Encode(samples, 0, 320, Buffer, 0, Buffer.Length);
		var packet = new byte[count];
		Array.Copy(Buffer, packet, count);
		return packet;
	}

	internal sealed class Receiver
	{
		private OpusDecoder _decoder;

		internal bool Decode(byte[] bytes, float[] samples)
		{
			if (bytes == null || bytes.Length is 0 or > 160 || samples.Length < 320)
			{
				return false;
			}

			try
			{
				_decoder ??= OpusDecoder.Create(16000, 1);
				return _decoder.Decode(bytes, 0, bytes.Length, samples, 0, 320, false) == 320;
			}
			catch (Exception)
			{
				_decoder = null;
				return false;
			}
		}

		/// <summary>Recovers a missing frame using Opus in-band FEC from the following packet when available.</summary>
		internal bool DecodeFec(byte[] nextPacketBytes, float[] samples)
		{
			if (nextPacketBytes == null || nextPacketBytes.Length is 0 or > 160 || samples.Length < 320)
			{
				return false;
			}

			try
			{
				_decoder ??= OpusDecoder.Create(16000, 1);
				return _decoder.Decode(nextPacketBytes, 0, nextPacketBytes.Length, samples, 0, 320, true) == 320;
			}
			catch (Exception)
			{
				_decoder = null;
				return false;
			}
		}

		/// <summary>Generates a smooth Opus native Packet Loss Concealment (PLC) frame.</summary>
		internal bool DecodePlc(float[] samples)
		{
			if (samples.Length < 320 || _decoder == null)
			{
				return false;
			}

			try
			{
				return _decoder.Decode((byte[])null, 0, 0, samples, 0, 320, false) == 320;
			}
			catch (Exception)
			{
				_decoder = null;
				return false;
			}
		}
	}
}
