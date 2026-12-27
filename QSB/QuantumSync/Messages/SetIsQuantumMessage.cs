using QSB.Messaging;
using QSB.QuantumSync.WorldObjects;

namespace QSB.QuantumSync.Messages;

public class SetIsQuantumMessage : QSBWorldObjectMessage<IQSBQuantumObject, bool>
{
	public SetIsQuantumMessage(bool isQuantum) : base(isQuantum) { }

	public override bool ShouldReceive => base.ShouldReceive && QSB.WorldSync.QSBWorldSync.AllObjectsReady;

	public override void OnReceiveRemote()
	{
		// Non-owners may legitimately trigger quantum state changes (see QuantumObjectPatches.SetIsQuantum).
		if (WorldObject == null || !QSB.Player.QSBPlayerManager.PlayerExists(From))
		{
			return;
		}
		WorldObject.SetIsQuantum(Data);
	}
}