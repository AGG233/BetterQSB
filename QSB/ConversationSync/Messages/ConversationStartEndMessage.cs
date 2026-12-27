using OWML.Utils;
using QSB.Companion;
using QSB.ConversationSync.WorldObjects;
using QSB.Messaging;
using QSB.Player;
using QSB.Utility;

namespace QSB.ConversationSync.Messages;

public class ConversationStartEndMessage : QSBWorldObjectMessage<QSBCharacterDialogueTree, (uint playerId, bool start)>
{
	public ConversationStartEndMessage(uint playerId, bool start) : base((playerId, start)) { }

	public override void OnReceiveRemote()
	{
		var previous = KnowledgeProgressPolicy.MirroringCompanionConversation;
		try
		{
			KnowledgeProgressPolicy.MirroringCompanionConversation = CompanionSession.IsCompanion(From);
			ApplyConversation();
		}
		finally
		{
			KnowledgeProgressPolicy.MirroringCompanionConversation = previous;
		}
	}

	private void ApplyConversation()
	{
		var player = QSBPlayerManager.GetPlayer(Data.playerId);
		if (Data.start)
		{
			if (player != null)
			{
				player.CurrentCharacterDialogueTree = WorldObject;
			}
			WorldObject.AttachedObject.GetInteractVolume().DisableInteraction();
			WorldObject.AttachedObject.RaiseEvent(nameof(CharacterDialogueTree.OnStartConversation));
		}
		else
		{
			if (player != null)
			{
				player.CurrentCharacterDialogueTree = null;
			}
			WorldObject.AttachedObject.GetInteractVolume().EnableInteraction();
			WorldObject.AttachedObject.RaiseEvent(nameof(CharacterDialogueTree.OnEndConversation));
		}
	}
}
