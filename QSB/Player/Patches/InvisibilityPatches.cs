using HarmonyLib;
using QSB.Patches;
using UnityEngine;

namespace QSB.Player.Patches;

/// <summary>
/// "invisible" means other players cannot see you, and the light sources you own do not exist.
/// <para/>
/// NOTE: it does NOT hide you from mechanisms. region occupancy, physics, damage, ghost
/// perception and every player-detecting mechanism keep reacting to you - you are still
/// standing in the world. the only thing invisibility suppresses is the quantum observer
/// effect, which is decided per visibility tracker in
/// <see cref="QSB.QuantumSync.QuantumManager.IsQuantumVisibilityTracker"/>.
/// </summary>
[HarmonyPatch(typeof(ThrusterLightTracker))]
public class InvisibilityThrusterLightPatches : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnClientConnect;

	/// <summary>
	/// the jetpack light is a light source owned by the invisible player and therefore does not
	/// exist - exactly like the flashlight, which is forced off while invisible.
	/// </summary>
	[HarmonyPrefix]
	[HarmonyPatch(nameof(ThrusterLightTracker.GetLightRange))]
	public static bool GetLightRange(ThrusterLightTracker __instance, out float __result)
	{
		__result = 0f;
		return __instance != Locator.GetThrusterLightTracker() || PlayerInterference.LocalPlayerCanInfluenceWorld();
	}

	[HarmonyPrefix]
	[HarmonyPatch(nameof(ThrusterLightTracker.CheckIlluminationAtPoint))]
	public static bool CheckIlluminationAtPoint(ThrusterLightTracker __instance, out bool __result)
	{
		__result = false;
		return __instance != Locator.GetThrusterLightTracker() || PlayerInterference.LocalPlayerCanInfluenceWorld();
	}
}

[HarmonyPatch(typeof(SurveyorProbe), nameof(SurveyorProbe.CheckIlluminationAtPoint))]
public class InvisibilityProbeLightPatches : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnClientConnect;

	[HarmonyPrefix]
	public static bool CheckIlluminationAtPoint(SurveyorProbe __instance, out bool __result)
	{
		__result = false;
		return __instance != Locator.GetProbe() || PlayerInterference.LocalPlayerCanInfluenceWorld();
	}
}

[HarmonyPatch(typeof(VisionDetector))]
public class InvisibilityVisionDetectorPatches : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnClientConnect;

	[HarmonyPrefix]
	[HarmonyPatch(nameof(VisionDetector.CheckIllumination))]
	public static bool CheckIllumination(Light[] lights, out bool __result)
	{
		__result = false;
		if (PlayerInterference.LocalPlayerCanInfluenceWorld())
		{
			return true;
		}

		// Preserve the vanilla environmental light test. The other branches check
		// the local suit and probe (including a special case for the probe itself).
		if (lights != null)
		{
			foreach (var light in lights)
			{
				if (light != null && light.intensity > 0f && light.range > 0f)
				{
					__result = true;
					break;
				}
			}
		}

		return false;
	}
}
