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

	internal static bool SuppressCondition(string name) => SuppressCondition(name, persistent: false);

	internal static bool SuppressCondition(string name, bool persistent) =>
		SuppressLocal && IsKnowledgeCondition(name, inEye: QSBSceneManager.CurrentScene == OWScene.EyeOfTheUniverse, persistent: persistent);

	private static int _companionConversationDepth;
	private static readonly Dictionary<string, (bool Exists, bool State)> _conversationSnapshot = new(StringComparer.Ordinal);
	private static readonly Dictionary<string, bool> _remoteDuringConversation = new(StringComparer.Ordinal);

	internal static bool InCompanionConversation => _companionConversationDepth > 0;

	internal static void BeginCompanionConversation()
	{
		_companionConversationDepth++;
	}

	internal static void TrackCompanionDialogueCondition(string name)
	{
		if (_companionConversationDepth <= 0 || string.IsNullOrEmpty(name) || _conversationSnapshot.ContainsKey(name))
		{
			return;
		}

		var manager = DialogueConditionManager.SharedInstance;
		if (manager == null)
		{
			return;
		}

		var exists = manager.ConditionExists(name);
		var state = exists && manager.GetConditionState(name);
		_conversationSnapshot[name] = (exists, state);
	}

	internal static void RecordRemoteDialogueCondition(string name, bool state)
	{
		if (_companionConversationDepth <= 0 || string.IsNullOrEmpty(name))
		{
			return;
		}

		_remoteDuringConversation[name] = state;
	}

	internal static void EndCompanionConversation()
	{
		if (_companionConversationDepth <= 0)
		{
			return;
		}

		_companionConversationDepth--;
		if (_companionConversationDepth > 0)
		{
			return;
		}

		var manager = DialogueConditionManager.SharedInstance;
		if (manager != null && manager._dictConditions != null)
		{
			foreach (var pair in _conversationSnapshot)
			{
				if (_remoteDuringConversation.TryGetValue(pair.Key, out var remoteState))
				{
					manager._dictConditions[pair.Key] = remoteState;
				}
				else if (pair.Value.Exists)
				{
					manager._dictConditions[pair.Key] = pair.Value.State;
				}
				else
				{
					manager._dictConditions.Remove(pair.Key);
				}
			}
		}

		_conversationSnapshot.Clear();
		_remoteDuringConversation.Clear();
	}

	internal static void ResetConversationSandbox()
	{
		_companionConversationDepth = 0;
		_conversationSnapshot.Clear();
		_remoteDuringConversation.Clear();
	}

	private static readonly HashSet<string> SharedWorldConditions = new(StringComparer.Ordinal)
	{
		// Eye finale
		"JamSessionIsOver",
		"AllTravelersGathered",
		"AnyTravelersGathered",
		"PROBE_ENTERED_EYE",
		"PRISONER_JOIN",
		"PRISONER_LEAVE",
		// Physical world & save-mechanics
		"BrokeMapSatellite",
		"CrashedModelRocket",
		"LandedModelRocket",
		"HIDE_TEMPLE_BASEMENT_ENTRIES",
		"PLAYER_ENTERED_TIMELOOPCORE",
		"PROBE_ENTERED_TIMELOOPCORE",
		"PLAYER_ENTERED_TIMELOOPCORE_MULTIPLE",
		"THERE_IS_BUT_VOID",
		"DESTROYED_TIMELINE_LAST_SAVE",
		"GAME_OVER_LAST_SAVE",
		"DENWA_RENJI(KARI)_ACTIVATED" // EggScroll.EggScrollConditionName (literal avoids triggering EggScroll..cctor outside Unity)
	};

	private static readonly HashSet<string> SideEffectConditions = new(StringComparer.Ordinal)
	{
		"LAUNCH_CODES_GIVEN",
		"SCIENTIST_3",
		"BeginMeditation",
		"KNOWS_MEDITATION"
	};

	private static readonly HashSet<string> BlockedEyeConditions = new(StringComparer.Ordinal)
	{
		"MET_SOLANUM",
		"MET_PRISONER"
	};

	internal static bool IsSharedWorldCondition(string condition)
	{
		if (string.IsNullOrEmpty(condition))
		{
			return false;
		}

		return SharedWorldConditions.Contains(condition)
			|| condition.StartsWith("LOOP_COUNT_", StringComparison.Ordinal);
	}

	internal static bool IsSideEffectCondition(string condition) =>
		!string.IsNullOrEmpty(condition) && SideEffectConditions.Contains(condition);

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

		return AllowForCompanion(msg, sender == CompanionSession.LocalId, QSBSceneManager.CurrentScene == OWScene.EyeOfTheUniverse);
	}

	internal static bool AllowForCompanion(QSBMessage msg, bool fromHost) =>
		AllowForCompanion(msg, fromHost, inEye: false);

	private static bool AllowForCompanion(QSBMessage msg, bool fromHost, bool inEye)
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
			EnterRemoteDialogueMessage => false,
			PersistentConditionMessage persistent =>
				IsSharedWorldCondition(persistent.Data.Condition),
			DialogueConditionMessage dialogue =>
				!IsKnowledgeCondition(dialogue.Data.Name, inEye: inEye, persistent: false),
			_ => true
		};
	}

	private static bool IsKnowledgeCondition(string condition, bool inEye = false, bool persistent = false)
	{
		if (string.IsNullOrEmpty(condition))
		{
			return false;
		}

		if (IsSharedWorldCondition(condition))
		{
			return false;
		}

		if (!persistent && inEye && !SideEffectConditions.Contains(condition)
			&& !BlockedEyeConditions.Contains(condition) && !LooksLikeFactId(condition))
		{
			return false;
		}

		return true;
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
