using QSB.Messaging;
using QSB.WorldSync;

namespace QSB.QuantumSync.Messages;

internal sealed class MoonFogExitMessage : QSBMessage<(int loop, uint sequence, uint revision)>
{
	internal MoonFogExitMessage(uint sequence, uint revision)
		: base((PlayerData.LoadLoopCount(), sequence, revision)) => To = 0;

	public override bool AllowRelay(bool fromHost) => To == 0;

	public override void OnReceiveRemote()
	{
		if (!QSBCore.IsHost || !QSBWorldSync.AllObjectsReady || Data.loop != PlayerData.LoadLoopCount()) return;
		var moon = Locator.GetQuantumMoon();
		if (moon != null) MoonTransit.For(moon).HandleFogExit(From, Data.sequence, Data.revision);
	}
}
