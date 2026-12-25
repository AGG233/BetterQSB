using QSB.Messaging;
using QSB.OrbSync.WorldObjects;
using Mirror;

namespace QSB.OrbSync.Messages;

public class OrbDragMessage : QSBWorldObjectMessage<QSBOrb, bool>
{
	private uint DragOwnerId;
	private int DragSession;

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
	}

	public override void Deserialize(NetworkReader reader)
	{
		base.Deserialize(reader);
		DragOwnerId = reader.ReadUInt();
		DragSession = reader.ReadInt();
	}

	public override void OnReceiveRemote() => WorldObject.SetDragging(Data, DragOwnerId, DragSession);
}
