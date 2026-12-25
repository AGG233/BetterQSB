using QSB.ConversationSync.Messages;
using QSB.LogSync.Messages;
using QSB.Messaging;
using QSB.Player.Messages;
using QSB.SaveSync.Messages;
using QSB.Tools.SignalscopeTool.FrequencySync.Messages;
using QSB.Tools.TranslatorTool.TranslationSync.Messages;
using QSB.Tools.TranslatorTool.Messages;
using System;
using System.Collections.Generic;

namespace QSB.Companion;

public static class KnowledgeProgressPolicy
{
	internal static bool MirroringCompanionConversation { get; set; }
	internal static bool SuppressLocal => MirroringCompanionConversation ||
		(!Patches.QSBPatch.Remote && CompanionSession.Enabled && QSBSceneManager.IsInUniverse);

	internal static bool SuppressCondition(string name) => SuppressLocal && IsKnowledgeCondition(name);

	private static readonly HashSet<string> KnowledgeConditions = new(StringComparer.Ordinal)
	{
		"LAUNCH_CODES_GIVEN",
		"SCIENTIST_3",
		"SLATE_SHIPLOG_TUTORIAL_PREREQ",
		"COMPLETED_SHIPLOG_TUTORIAL",
		"MARK_ON_HUD_TUTORIAL_COMPLETE",
		"PREFLIGHT_CHECKLIST_UNLOCKED",
		"SUIT_BOOSTER_FIRED",
		"HAS_DOZED_INTO_DREAM_WORLD",
		"HAS_COMPLETED_DREAM_ZONE_2",
		"TALKED_TO_GABBRO",
		"GABBRO_MERGE_TRIGGERED",
		"MET_SOLANUM",
		"BeginMeditation",
		"KNOWS_MEDITATION",
		"HAS_SEEN_SUN_EXPLODE",
		"KILLED_BY_SUPERNOVA_AND_KNOWS_IT"
	};

	private static readonly string[] KnowledgeConditionPrefixes =
	{
		"HAS_USED_",
		"HAS_AIMED_",
		"HAS_TAKEN_",
		"HAS_ROTATED_",
		"HAS_RETRIEVED_",
		"HAS_PLAYER_LOCKED_ON",
		"HAS_CONCEALED_",
		"HAS_FOCUSED_"
	};

	/// <summary>
	/// Called by the host before routing a QSB message. Companion knowledge stays local;
	/// mechanics, story events and discoveries made by non-companions still synchronize.
	/// </summary>
	public static bool AllowMessage(QSBMessage msg, uint sender)
	{
		if (msg == null || !CompanionSession.IsCompanion(sender))
		{
			return true;
		}

		return AllowForCompanion(msg, sender == CompanionSession.LocalId);
	}

	internal static bool AllowForCompanion(QSBMessage msg, bool fromHost)
	{
		// Directed snapshots replay shared progress previously earned by the party.
		// Only the server's own connection may use this exemption.
		if (fromHost && msg.To != uint.MaxValue && msg.To != 0)
		{
			return true;
		}

		return msg switch
		{
			RevealFactMessage => false,
			IdentifyFrequencyMessage => false,
			IdentifySignalMessage => false,
			SetAsTranslatedMessage => false,
			IsTranslatingMessage translating => !translating.Data,
			TranslatorScrollMessage => false,
			ShipLogFactSaveMessage => false,
			LaunchCodesMessage => false,
			PersistentConditionMessage persistent =>
				!IsKnowledgeCondition(persistent.Data.Condition),
			DialogueConditionMessage dialogue =>
				!IsKnowledgeCondition(dialogue.Data.Name),
			_ => true
		};
	}

	private static bool IsKnowledgeCondition(string condition)
	{
		if (string.IsNullOrEmpty(condition))
		{
			return false;
		}

		if (KnowledgeConditions.Contains(condition))
		{
			return true;
		}

		foreach (var prefix in KnowledgeConditionPrefixes)
		{
			if (condition.StartsWith(prefix, StringComparison.Ordinal))
			{
				return true;
			}
		}

		return LooksLikeFactId(condition);
	}

	private static bool LooksLikeFactId(string condition)
	{
		var marker = condition.LastIndexOf("_X", StringComparison.Ordinal);
		if (marker <= 0 || marker + 2 >= condition.Length)
		{
			return false;
		}

		for (var i = marker + 2; i < condition.Length; i++)
		{
			if (!char.IsDigit(condition[i]))
			{
				return false;
			}
		}

		return true;
	}
}
