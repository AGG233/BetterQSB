using HarmonyLib;
using QSB.Patches;
using System.Reflection;

namespace QSB.ShipSync.Patches;

[HarmonyPatch(typeof(FogWarpDetector))]
public class FogWarpDetectorPatches : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnClientConnect;

	private static readonly FieldInfo TrackEventField = AccessTools.Field(typeof(FogWarpDetector), nameof(FogWarpDetector.OnTrackFogWarpVolume));
	private static readonly FieldInfo UntrackEventField = AccessTools.Field(typeof(FogWarpDetector), nameof(FogWarpDetector.OnUntrackFogWarpVolume));
	private static readonly FieldInfo OuterChangeEventField = AccessTools.Field(typeof(FogWarpDetector), nameof(FogWarpDetector.OnOuterFogWarpVolumeChange));

	[HarmonyPrefix]
	[HarmonyPatch(nameof(FogWarpDetector.TrackFogWarpVolume))]
	public static bool TrackFogWarpVolume(FogWarpDetector __instance, FogWarpVolume volume)
	{
		if (volume == null || !__instance._warpVolumes.SafeAdd(volume))
		{
			return false;
		}

		var outerChanged = false;
		__instance.enabled = true;
		if (volume.IsOuterWarpVolume())
		{
			if (__instance._outerWarpVolume != volume)
			{
				outerChanged = true;
			}

			__instance._outerWarpVolume = (OuterFogWarpVolume)volume;
		}

		(TrackEventField?.GetValue(__instance) as FogWarpDetector.TrackFogWarpVolumeEvent)?.Invoke(volume);
		if (outerChanged)
		{
			(OuterChangeEventField?.GetValue(__instance) as FogWarpDetector.OuterFogWarpVolumeChangeEvent)?.Invoke(__instance._outerWarpVolume);
			Locator.GetMarkerManager()?.RequestFogMarkerUpdate();
		}

		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(nameof(FogWarpDetector.UntrackFogWarpVolume))]
	public static bool UntrackFogWarpVolume(FogWarpDetector __instance, FogWarpVolume volume)
	{
		if (!__instance._warpVolumes.Remove(volume))
		{
			return false;
		}

		(UntrackEventField?.GetValue(__instance) as FogWarpDetector.UntrackFogWarpVolumeEvent)?.Invoke(volume);
		if (volume.IsOuterWarpVolume() && __instance._outerWarpVolume == volume)
		{
			OuterFogWarpVolume nextOuter = null;
			for (var i = __instance._warpVolumes.Count - 1; i >= 0; i--)
			{
				var remaining = __instance._warpVolumes[i];
				if (remaining != null && remaining.IsOuterWarpVolume())
				{
					nextOuter = (OuterFogWarpVolume)remaining;
					break;
				}
			}

			if (__instance._outerWarpVolume != nextOuter)
			{
				__instance._outerWarpVolume = nextOuter;
				(OuterChangeEventField?.GetValue(__instance) as FogWarpDetector.OuterFogWarpVolumeChangeEvent)?.Invoke(__instance._outerWarpVolume);
				Locator.GetMarkerManager()?.RequestFogMarkerUpdate();
			}
		}

		if (__instance._warpVolumes.Count == 0)
		{
			__instance.enabled = false;
			__instance._targetFogFraction = 0f;
		}

		return false;
	}
}
