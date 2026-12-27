using QSB.GeyserSync.WorldObjects;
using QSB.Messaging;

namespace QSB.GeyserSync.Messages;

public class GeyserMessage : QSBWorldObjectMessage<QSBGeyser, bool>
{
	public GeyserMessage(bool state) : base(state) { }
	public override bool AllowRelay(bool fromHost) => fromHost;

	public override void OnReceiveRemote() => WorldObject.SetState(Data);
}