using QSB.EchoesOfTheEye.Ghosts.WorldObjects;
using QSB.Messaging;

namespace QSB.EchoesOfTheEye.Ghosts.Messages;

public class SetMovementStyleMessage : QSBWorldObjectMessage<QSBGhostEffects, GhostEffects.MovementStyle>
{
	public SetMovementStyleMessage(GhostEffects.MovementStyle style) : base(style) { }
	public override bool AllowRelay(bool fromHost) => fromHost;

	public override void OnReceiveRemote()
		=> WorldObject.SetMovementStyle(Data, true);
}
