using HarmonyLib;
using QSB.Patches;

namespace QSB.Inputs.Patches;

[HarmonyPatch]
public class InputPatches : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnClientConnect;

	private static bool IsModalMenuCommand(InputConsts.InputCommandType cmd) => cmd is
		InputConsts.InputCommandType.UP or InputConsts.InputCommandType.UP2 or
		InputConsts.InputCommandType.DOWN or InputConsts.InputCommandType.DOWN2 or
		InputConsts.InputCommandType.LEFT or InputConsts.InputCommandType.LEFT2 or
		InputConsts.InputCommandType.RIGHT or InputConsts.InputCommandType.RIGHT2 or
		InputConsts.InputCommandType.MENU_LEFT or InputConsts.InputCommandType.MENU_RIGHT or
		InputConsts.InputCommandType.MENU_CONFIRM or InputConsts.InputCommandType.CONFIRM or InputConsts.InputCommandType.CONFIRM2 or
		InputConsts.InputCommandType.ENTER or InputConsts.InputCommandType.ENTER2 or
		InputConsts.InputCommandType.CANCEL or InputConsts.InputCommandType.ESCAPE or
		InputConsts.InputCommandType.TAB or InputConsts.InputCommandType.TABL or InputConsts.InputCommandType.TABR;

	[HarmonyPrefix]
	[HarmonyPatch(typeof(AbstractCommands), nameof(AbstractCommands.Update))]
	public static bool AbstractCommands_Update(AbstractCommands __instance)
	{
		var manager = QSBInputManager.Instance;
		var inputsEnabled = manager?.InputsEnabled ?? true;
		if (inputsEnabled
			&& !(__instance.CommandType == InputConsts.InputCommandType.MAP && CompanionCode.SuppressMap))
		{
			return true;
		}
		if (!inputsEnabled
			&& (manager?.AllowModalMenuInputs ?? false)
			&& !TravelJournal.TravelJournalManager.IsTextFocused
			&& IsModalMenuCommand(__instance.CommandType))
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
