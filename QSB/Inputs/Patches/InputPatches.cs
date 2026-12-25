using HarmonyLib;
using QSB.Patches;

namespace QSB.Inputs.Patches;

[HarmonyPatch]
public class InputPatches : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnClientConnect;

	[HarmonyPrefix]
	[HarmonyPatch(typeof(AbstractCommands), nameof(AbstractCommands.Update))]
	public static bool AbstractCommands_Update(AbstractCommands __instance)
	{
		if (QSBInputManager.Instance.InputsEnabled
			&& !(__instance.CommandType == InputConsts.InputCommandType.MAP && CompanionCode.SuppressMap))
		{
			return true;
		}

		// GetValue/GetAxisValue read these caches independently of the button flags.
		__instance.AxisValue = default;
		__instance.AxisValueAccumulated = default;
		__instance.Consumed = false;
		__instance.WasActiveLastFrame = __instance.IsActiveThisFrame;
		__instance.IsActiveThisFrame = false;

		if (__instance.WasActiveLastFrame)
		{
			__instance.InputStartedTime = float.MaxValue;
		}

		return false;
	}
}
