using QSB.Messaging;
using QSB.WorldSync;

namespace QSB.QuantumSync.Messages;

public sealed class MoonVortexExitMessage : QSBMessage<(int loop, uint sequence, uint revision, bool enter, bool ship)>
{
	public MoonVortexExitMessage(uint sequence, uint revision, bool enter, bool ship)
		: base((PlayerData.LoadLoopCount(), sequence, revision, enter, ship)) => To = 0;

	public override bool AllowRelay(bool fromHost) => To == 0;

	public override void OnReceiveRemote()
	{
		if (!QSBCore.IsHost || !QSBWorldSync.AllObjectsReady || Data.loop != PlayerData.LoadLoopCount()) return;
		var moon = Locator.GetQuantumMoon();
		if (moon != null) MoonTransit.For(moon).Handle(From, Data.sequence, Data.revision, Data.enter, Data.ship);
	}
}
