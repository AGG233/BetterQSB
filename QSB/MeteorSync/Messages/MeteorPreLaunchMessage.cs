using QSB.Messaging;
using QSB.MeteorSync.WorldObjects;

namespace QSB.MeteorSync.Messages;

public class MeteorPreLaunchMessage : QSBWorldObjectMessage<QSBMeteorLauncher>
{
	public override bool AllowRelay(bool fromHost) => fromHost;
	public override void OnReceiveRemote() => WorldObject.PreLaunchMeteor();
}