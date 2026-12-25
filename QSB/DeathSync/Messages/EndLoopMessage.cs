using Mirror;
using QSB.ClientServerStateSync;
using QSB.ClientServerStateSync.Messages;
using QSB.Messaging;
using QSB.Patches;
using QSB.Utility;

namespace QSB.DeathSync.Messages;

// when all players die
public class EndLoopMessage : QSBMessage
{
	/// <summary>
	/// loop this message was sent in. used so a late message can't rewind a loop we already reset.
	/// </summary>
	private int LoopCount;

	public EndLoopMessage() => LoopCount = TimeLoop.GetLoopCount();

	public override void Serialize(NetworkWriter writer)
	{
		base.Serialize(writer);
		writer.Write(LoopCount);
	}

	public override void Deserialize(NetworkReader reader)
	{
		base.Deserialize(reader);
		LoopCount = reader.Read<int>();
	}

	public override void OnReceiveLocal() => OnReceiveRemote();

	public override void OnReceiveRemote()
	{
		var manager = LoopEndManager.Instance;
		if (manager != null)
		{
			// Validate and deduplicate before touching any global state. A stale message
			// from a previous loop must not undo the new loop's respawn patches or make
			// the host broadcast the old "waiting for all players to die" state.
			if (!manager.TryAcceptLoopEndMessage(LoopCount))
			{
				return;
			}
		}
		else
		{
			if (QSBSceneManager.CurrentScene != OWScene.SolarSystem)
			{
				return;
			}

			if (LoopCount >= 0 && TimeLoop.GetLoopCount() != LoopCount)
			{
				DebugLog.DebugWrite($"Ignoring loop end from loop {LoopCount} (we are in loop {TimeLoop.GetLoopCount()}).", OWML.Common.MessageType.Info);
				return;
			}
		}

		DebugLog.DebugWrite($" ~~~~ END LOOP - all players are dead ~~~~ ");

		QSBPatchManager.DoUnpatchType(QSBPatchTypes.RespawnTime);

		if (QSBCore.IsHost
		    && ServerStateManager.Instance.GetServerState() != ServerState.WaitingForAllPlayersToDie)
		{
			new ServerStateMessage(ServerState.WaitingForAllPlayersToDie).Send();
		}

		// players that are already dead (waiting in the respawn map) never die again,
		// so they need to be told to rewind the loop explicitly.
		if (manager != null)
		{
			manager.RequestLoopEnd(LoopCount);
		}
		else
		{
			Locator.GetDeathManager().KillPlayer(DeathType.TimeLoop);
		}
	}
}
