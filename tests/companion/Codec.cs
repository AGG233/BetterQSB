using System;
using QSB.HelmetRadio;

class CodecTest
{
	static void Main()
	{
		var receiver = new VoiceCodec.Receiver();
		var input = new float[320];
		var output = new float[320];
		var random = new Random(42);
		int total = 0;
		for (int i = 0; i < 100; i++)
		{
			for (int j = 0; j < input.Length; j++) input[j] = (float)(random.NextDouble() - .5);
			var data = VoiceCodec.Encode(input);
			total += data.Length;
			if (i % 11 == 0) continue;
			if (!receiver.Decode(data, output)) throw new Exception("Decode");
			if (Array.Exists(output, float.IsNaN)) throw new Exception("NaN sample");
		}
		if (receiver.Decode(new byte[0], output) || receiver.Decode(new byte[161], output))
			throw new Exception("Invalid size accepted");
		if (total > 8000) throw new Exception("Payload over 32 kbps");
		Console.WriteLine($"PASS Opus 16 kHz mono with dropped packets, {total * 4} bits/s");
	}
}
