namespace QSB.HelmetRadio;

internal enum RadioRoute { Blocked, Nearby, Radio }

internal static class RadioRouting
{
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
