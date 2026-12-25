using HarmonyLib;
using QSB.Patches;

namespace QSB.Spectate;

// Ignore the local dream override for the spectator camera. SpectateManager
// supplies the target's override even if the local player is awake.
[HarmonyPatch(typeof(DreamWorldController), nameof(DreamWorldController.ApplySunOverrides))]
public class SpectateDreamSunOverridePatch : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnClientConnect;

	[HarmonyPrefix]
	public static bool ApplySunOverrides(
		OWCamera owCamera,
		SunLightController.SunOverrideSettings settings,
		ref SunLightController.SunOverrideSettings __result)
	{
		if (!SpectateManager.IsSpectateCamera(owCamera))
		{
			return true;
		}

		__result = settings;
		return false;
	}
}
