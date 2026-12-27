using QSB.Messaging;
using QSB.OrbSync.WorldObjects;
using Mirror;
using QSB.WorldSync;

namespace QSB.OrbSync.Messages;

public class OrbDragMessage : QSBWorldObjectMessage<QSBOrb, bool>
{
	private uint DragOwnerId;
	private int DragSession;
	private uint _revision;

	public OrbDragMessage(bool isDragging, uint dragOwnerId, int dragSession) : base(isDragging)
	{
		DragOwnerId = dragOwnerId;
		DragSession = dragSession;
	}

	public override void Serialize(NetworkWriter writer)
	{
		base.Serialize(writer);
		writer.Write(DragOwnerId);
		writer.Write(DragSession);
		writer.Write(_revision);
	}

	public override void Deserialize(NetworkReader reader)
	{
		base.Deserialize(reader);
		DragOwnerId = reader.ReadUInt();
		DragSession = reader.ReadInt();
		_revision = reader.ReadUInt();
	}

	public override bool AllowRelay(bool fromHost)
	{
		if (!QSBWorldSync.AllObjectsReady) return false;
		var orb = ObjectId.GetWorldObject<QSBOrb>();
		if (orb == null || orb.NetworkBehaviour == null) return false;
		var ledger = orb.ServerDrag;
		if (To != uint.MaxValue)
		{
			if (!fromHost || DragOwnerId != ledger.Owner || DragSession != ledger.Session
				|| Data != (ledger.Owner != 0)) return false;
		}
		else
		{
			if (From != DragOwnerId && (!fromHost || Data)) return false;
			var authority = orb.NetworkBehaviour.netIdentity.connectionToClient?.identity?.netId ?? 0;
			if (!ledger.TryChange(Data, DragOwnerId, DragSession, authority))
			{
				if (Data) orb.SendDragSnapshot(From);
				return false;
			}
		}
		_revision = ledger.Revision;
		return true;
	}

	public override void OnReceiveLocal() => OnReceiveRemote();
	public override void OnReceiveRemote() =>
		WorldObject?.ApplyDrag(_revision, Data, DragOwnerId, DragSession, To != uint.MaxValue);
}
