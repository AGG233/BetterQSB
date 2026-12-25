using Mirror;
using QSB.Messaging;
using QSB.Player;
using QSB.QuantumSync.WorldObjects;
using System.Linq;

namespace QSB.QuantumSync.Messages;

public class QuantumOwnershipMessage : QSBWorldObjectMessage<IQSBQuantumObject, uint>
{
	/// <summary>
	/// only the host sets this, when it has to take ownership away from an existing owner
	/// (for example because that owner disconnected).
	/// </summary>
	public bool ForceTakeover;

	public QuantumOwnershipMessage(uint owner, bool forceTakeover = false) : base(owner)
	{
		ForceTakeover = forceTakeover;
	}

	public override void Serialize(NetworkWriter writer)
	{
		base.Serialize(writer);
		writer.Write(ForceTakeover);
	}

	public override void Deserialize(NetworkReader reader)
	{
		base.Deserialize(reader);
		ForceTakeover = reader.Remaining > 0 && reader.ReadBool();
	}

	public override bool ShouldReceive
	{
		get
		{
			if (!base.ShouldReceive)
			{
				return false;
			}

			// Deciding if to change the object's owner
			//		  Message
			//	   | = 0 | > 0 |
			// = 0 | No  | Yes |
			// > 0 | Yes | Only host (ForceTakeover) |
			// if Obj==Message then No
			// Obj
			//
			// Everyone may claim an unowned object or release an owned one. After a release every
			// enabled client sends a claim, so the first claim must win and the rest must be
			// rejected - accepting all of them (the last claim wins) made two clients both believe
			// they controlled the object and ran the collapse twice.
			// A non-zero owner can only be replaced by the host, and only with ForceTakeover set
			// (used when a player leaves the session while still owning objects).

			if (WorldObject.ControllingPlayer == Data)
			{
				return false;
			}

			if (Data == 0)
			{
				if (WorldObject.ControllingPlayer == 0)
				{
					return false;
				}
				if (From == WorldObject.ControllingPlayer)
				{
					return true;
				}
				// The host may also force a release when the owner left or the
				// object was disabled, which is the only non-owner release.
				var hostPlayer = QSBPlayerManager.PlayerList.FirstOrDefault();
				return ForceTakeover && hostPlayer != null && From == hostPlayer.PlayerId;
			}

			if (WorldObject.ControllingPlayer == 0)
			{
				return true;
			}

			var host = QSBPlayerManager.PlayerList.FirstOrDefault();
			return ForceTakeover && host != null && From == host.PlayerId;
		}
	}

	public override void OnReceiveLocal() => WorldObject.ControllingPlayer = Data;

	public override void OnReceiveRemote()
	{
		WorldObject.ControllingPlayer = Data;
		if (WorldObject.ControllingPlayer == 00 && WorldObject.IsEnabled)
		{
			// object has no owner, but is still active for this player. request ownership
			WorldObject.SendMessage(new QuantumOwnershipMessage(QSBPlayerManager.LocalPlayerId));
		}
	}
}
