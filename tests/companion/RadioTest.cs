using System;
using QSB.HelmetRadio;

static class RadioTest
{
	static void CheckPolicy(bool ok, string description)
	{
		if (!ok) throw new Exception(description);
		Console.WriteLine("PASS radio " + description);
	}

	static void Check(RadioRoute expected, string description, bool contact = true, bool cutOff = false,
		bool channel = false, bool roles = false, bool send = false, bool hear = false, bool ship = false,
		bool dream = false, bool dead = false, float distance = 1000)
	{
		var route = RadioRouting.Route(contact, cutOff, channel, roles, send, hear, ship, dream, dead, distance);
		if (route != expected) throw new Exception(description);
		Console.WriteLine("PASS radio " + description);
	}

	static void Main()
	{
		Check(RadioRoute.Nearby, "range boundary", distance: 30);
		Check(RadioRoute.Blocked, "no receiver", send: true, distance: 30.01f);
		Check(RadioRoute.Blocked, "no transmitter", hear: true);
		Check(RadioRoute.Radio, "helmet or ship", send: true, hear: true);
		Check(RadioRoute.Nearby, "same ship", send: true, hear: true, ship: true);
		Check(RadioRoute.Radio, "dream", dream: true);
		Check(RadioRoute.Radio, "ordinary death", dead: true);
		Check(RadioRoute.Blocked, "private role", channel: true, send: true, hear: true);
		Check(RadioRoute.Radio, "private no helmet", channel: true, roles: true);
		foreach (var channel in new[] {false,true})
		{
			foreach (var oldCutOff in new[] {false,true})
				Check(RadioRoute.Radio, $"supernova echo private={channel} legacyCutOff={oldCutOff}",
					cutOff: RadioRouting.IsCutOff(oldCutOff, true), roles: true, channel: channel, dead: true);
			Check(RadioRoute.Blocked, "explicit cutoff", cutOff: RadioRouting.IsCutOff(true, false), roles: true, channel: channel, dead: true);
			Check(RadioRoute.Blocked, "no contact", contact: false, roles: true, channel: channel, dream: true);
		}
		Check(RadioRoute.Blocked, "supernova respects private channel", channel: true, dead: true);
		CheckPolicy(VoiceGainPolicy.IsSilent(0f), "zero player gain counts as silent");
		CheckPolicy(!VoiceGainPolicy.IsSilent(0.01f), "positive player gain is not silent");
		CheckPolicy(VoiceGainPolicy.ClampPlayerGain(-1f) == 0f
			&& VoiceGainPolicy.ClampPlayerGain(VoiceGainPolicy.MaxPlayerGain + 1f) == VoiceGainPolicy.MaxPlayerGain
			&& VoiceGainPolicy.ClampPlayerGain(float.NaN) == 1f,
			"player gain clamps to the supported range");
	}
}
