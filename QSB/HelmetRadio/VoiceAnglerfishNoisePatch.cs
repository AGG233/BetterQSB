using HarmonyLib;
using QSB.Patches;
using QSB.Player;
using UnityEngine;

namespace QSB.HelmetRadio;

/// <summary>
/// Dark Bramble Easter egg: if a player exits their ship/shuttle inside Dark Bramble
/// without wearing a sealed spacesuit helmet, speaking into the microphone emits an
/// in-game acoustic radius via <see cref="PlayerNoiseMaker"/>, alerting nearby
/// Anglerfish to investigate or chase (synced across multiplayer by QSB's AnglerPatches).
/// </summary>
[HarmonyPatch(typeof(PlayerNoiseMaker))]
public sealed class VoiceAnglerfishNoisePatch : QSBPatch
{
	private const float MinVoiceNoiseRadius = 130f;
	private const float MaxVoiceNoiseRadius = 340f;

	public override QSBPatchTypes Type => QSBPatchTypes.OnModStart;

	[HarmonyPostfix]
	[HarmonyPatch(nameof(PlayerNoiseMaker.Update))]
	private static void UpdatePostfix(PlayerNoiseMaker __instance)
	{
		if (__instance == null || !HelmetRadioManager.RadioAvailable)
		{
			return;
		}

		if (OWTime.IsPaused() || QSBInvisibility.IsInvisible)
		{
			return;
		}

		if (!PlayerState.InBrambleDimension()
			|| PlayerState.IsInsideShip()
			|| PlayerState.IsInsideShuttle()
			|| PlayerState.IsDead())
		{
			return;
		}

		var suit = Locator.GetPlayerSuit();
		var sealedInSuit = PlayerState.IsWearingSuit() && suit != null && suit.IsWearingHelmet();
		if (sealedInSuit)
		{
			return;
		}

		var loudness = HelmetRadioManager.LocalVoiceNoiseLevel;
		if (loudness <= 0.012f)
		{
			return;
		}

		var t = Mathf.InverseLerp(0.012f, 0.28f, loudness);
		var radius = Mathf.Lerp(MinVoiceNoiseRadius, MaxVoiceNoiseRadius, t);
		if (radius > __instance._noiseRadius)
		{
			__instance._noiseRadius = radius;
		}
	}
}
