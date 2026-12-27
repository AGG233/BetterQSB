namespace QSB.HelmetRadio;

internal enum RadioRoute { Blocked, Nearby, Radio }

internal static class RadioRouting
{
	// Earlier builds sent both flags after the burst. Keep the echo audible.
	internal static bool IsCutOff(bool cutOff, bool supernovaGhost) => cutOff && !supernovaGhost;

	// Contacts and roles must be checked independently of transmission range.
	internal static RadioRoute Route(bool contact, bool cutOff, bool privateChannel, bool bothCompanions,
		bool senderRadio, bool listenerRadio, bool sameShip, bool crossDream, bool dead, float distance)
	{
		if (!contact || cutOff) return RadioRoute.Blocked;
		if (privateChannel) return bothCompanions ? RadioRoute.Radio : RadioRoute.Blocked;
		// A sleeping or respawning body is not the location of the voice.
		if (crossDream || dead) return RadioRoute.Radio;
		if (sameShip) return RadioRoute.Nearby;
		if (senderRadio && listenerRadio) return RadioRoute.Radio;
		return distance <= 30f ? RadioRoute.Nearby : RadioRoute.Blocked;
	}
}

/// <summary>Single source of truth for per-player voice gain clamping and zero-gain muting.</summary>
internal static class VoiceGainPolicy
{
	internal const float MinPlayerGain = 0f;
	internal const float MaxPlayerGain = 1.5f;

	internal static float ClampPlayerGain(float gain)
	{
		if (float.IsNaN(gain)) return 1f;
		if (gain < MinPlayerGain) return MinPlayerGain;
		return gain > MaxPlayerGain ? MaxPlayerGain : gain;
	}

	internal static bool IsSilent(float gain) => gain <= MinPlayerGain;
}
