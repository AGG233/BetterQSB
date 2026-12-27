using HarmonyLib;
using QSB.Companion;
using QSB.Patches;

namespace QSB.LogSync.Patches;

// Suppress the discovery itself. Filtering only outbound messages leaves the
// host's save and one-shot reveal conditions changed for the next player.
[HarmonyPatch]
public class KnowledgeProgressPatches : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnClientConnect;

	[HarmonyPrefix, HarmonyPatch(typeof(ShipLogManager), nameof(ShipLogManager.RevealFact))]
	private static bool RevealFact() => !KnowledgeProgressPolicy.SuppressLocal;

	[HarmonyPrefix, HarmonyPatch(typeof(PlayerData), nameof(PlayerData.LearnFrequency))]
	private static bool LearnFrequency() => !KnowledgeProgressPolicy.SuppressLocal;

	[HarmonyPrefix, HarmonyPatch(typeof(PlayerData), nameof(PlayerData.LearnSignal))]
	private static bool LearnSignal() => !KnowledgeProgressPolicy.SuppressLocal;

	[HarmonyPrefix, HarmonyPatch(typeof(AudioSignal), nameof(AudioSignal.IdentifyFrequency))]
	private static bool IdentifyFrequency() => !KnowledgeProgressPolicy.SuppressLocal;

	[HarmonyPrefix, HarmonyPatch(typeof(AudioSignal), nameof(AudioSignal.IdentifySignal))]
	private static bool IdentifySignal() => !KnowledgeProgressPolicy.SuppressLocal;

	[HarmonyPrefix, HarmonyPatch(typeof(GameSave), nameof(GameSave.SetPersistentCondition))]
	private static bool SaveCondition(string condition) => !KnowledgeProgressPolicy.SuppressCondition(condition, persistent: true);

	[HarmonyPrefix, HarmonyPatch(typeof(DialogueConditionManager), nameof(DialogueConditionManager.SetConditionState))]
	private static bool DialogueCondition(string conditionName)
	{
		if (!KnowledgeProgressPolicy.SuppressCondition(conditionName))
		{
			return true;
		}

		if (KnowledgeProgressPolicy.InCompanionConversation && !KnowledgeProgressPolicy.IsSideEffectCondition(conditionName))
		{
			KnowledgeProgressPolicy.TrackCompanionDialogueCondition(conditionName);
			return true;
		}

		return false;
	}

	[HarmonyPrefix, HarmonyPatch(typeof(DialogueConditionManager), nameof(DialogueConditionManager.AddCondition))]
	private static bool AddCondition(string conditionName, bool conditionState)
	{
		if (!conditionState || !KnowledgeProgressPolicy.SuppressCondition(conditionName))
		{
			return true;
		}

		if (KnowledgeProgressPolicy.InCompanionConversation && !KnowledgeProgressPolicy.IsSideEffectCondition(conditionName))
		{
			KnowledgeProgressPolicy.TrackCompanionDialogueCondition(conditionName);
			return true;
		}

		return false;
	}

	[HarmonyPrefix, HarmonyPatch(typeof(DialogueConditionTrigger), nameof(DialogueConditionTrigger.OnEntry))]
	private static bool DialogueConditionTrigger_OnEntry(DialogueConditionTrigger __instance) =>
		!KnowledgeProgressPolicy.SuppressLocal || KnowledgeProgressPolicy.IsSharedWorldCondition(__instance._conditionID);

	[HarmonyPrefix, HarmonyPatch(typeof(NomaiConversationManager), nameof(NomaiConversationManager.OnFinishDialogue))]
	private static bool NomaiConversationManager_OnFinishDialogue(NomaiConversationManager __instance)
	{
		if (!KnowledgeProgressPolicy.SuppressLocal)
		{
			return true;
		}

		__instance._solanumAnimController?.EndConversation();
		return false;
	}

	[HarmonyPrefix, HarmonyPatch(typeof(PrisonerDirector), nameof(PrisonerDirector.OnFinishDialogue))]
	private static bool PrisonerDirector_OnFinishDialogue() => !KnowledgeProgressPolicy.SuppressLocal;

	[HarmonyPrefix, HarmonyPatch(typeof(SignalscopePromptTrigger), nameof(SignalscopePromptTrigger.OnEndConversation))]
	private static bool SignalscopePromptTrigger_OnEndConversation() => !KnowledgeProgressPolicy.SuppressLocal;
}
