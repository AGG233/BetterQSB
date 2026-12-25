namespace QSB.HelmetRadio;

internal static class VoiceResampler
{
	/// <summary>
	/// advances the fractional read position by one output frame and returns how
	/// many input samples that consumed. A step above one must consume every
	/// whole sample, otherwise the fraction grows without bound and the input
	/// position races past the audio buffer.
	/// </summary>
	public static int Advance(ref double fraction, double step)
	{
		if (step <= 0.0 || double.IsNaN(step) || double.IsInfinity(step))
		{
			return 0;
		}
		fraction += step;
		if (fraction < 1.0)
		{
			return 0;
		}
		var consume = (int)fraction;
		fraction -= consume;
		return consume;
	}
}
