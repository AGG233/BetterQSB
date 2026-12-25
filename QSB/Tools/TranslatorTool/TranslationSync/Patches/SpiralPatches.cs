using HarmonyLib;
using QSB.Messaging;
using QSB.Patches;
using QSB.Tools.TranslatorTool.TranslationSync.Messages;
using QSB.Tools.TranslatorTool.TranslationSync.WorldObjects;
using QSB.WorldSync;

namespace QSB.Tools.TranslatorTool.TranslationSync.Patches;

public class SpiralPatches : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnClientConnect;

	[HarmonyPrefix]
	[HarmonyPatch(typeof(NomaiText), nameof(NomaiText.SetAsTranslated))]
	public static bool SetAsTranslated(NomaiText __instance, int id)
	{
		if (Remote || __instance is GhostWallText)
		{
			return true;
		}

		// The translator has already rendered the text. Do not mark the
		// shared entry read or run CheckSetDatabaseCondition on this client.
		if (Companion.KnowledgeProgressPolicy.SuppressLocal) return false;

		if (__instance.IsTranslated(id))
		{
			return true;
		}

		__instance.GetWorldObject<QSBNomaiText>()
			.SendMessage(new SetAsTranslatedMessage(id));
		return true;
	}
}