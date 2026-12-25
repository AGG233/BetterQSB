using HarmonyLib;
using QSB.Patches;

namespace QSB.TravelJournal;

/// <summary>
/// Holds the vanilla PostCreditsManager transition to the title screen while the
/// memorial is open. When there is no public content the vanilla transition is
/// allowed through untouched.
/// </summary>
[HarmonyPatch(typeof(LoadManager))]
public sealed class TravelJournalTitleScreenPatches : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnModStart;

	[HarmonyPrefix]
	[HarmonyPatch(nameof(LoadManager.LoadScene))]
	private static bool HoldForMemorial(OWScene scene, LoadManager.FadeType fadeType, float fadeLength, bool pauseDuringFade)
	{
		return !TravelJournalManager.HoldTitleScreenLoad(scene, fadeType, fadeLength, pauseDuringFade);
	}
}
