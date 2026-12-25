using HarmonyLib;
using QSB.HelmetRadio;
using QSB.Patches;
using QSB.TravelJournal;
using UnityEngine;

namespace QSB.Inputs.Patches;

[HarmonyPatch(typeof(CursorManager))]
public sealed class CompanionCursorPatches : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnModStart;

	// The vanilla cursor manager relocks the cursor every frame in character
	// mode, including while keyboard gameplay commands are suspended.
	[HarmonyPrefix, HarmonyPatch(nameof(CursorManager.RefreshCursorState))]
	private static bool Refresh()
	{
		if (!TravelJournalManager.IsOpen && !TravelJournalManager.ShowingMemorial && !HelmetRadioManager.MenuOpen)
			return true;

		Cursor.visible = true;
		Cursor.lockState = CursorLockMode.None;
		return false;
	}
}
