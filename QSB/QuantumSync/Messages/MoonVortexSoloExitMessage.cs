using QSB.Messaging;
using QSB.WorldSync;
using UnityEngine;

namespace QSB.QuantumSync.Messages;

internal enum MoonDecision : byte { Enter, Pivot, ReturnPlayer, ReturnShip, ExitPlayer, ExitShip }

internal sealed class MoonVortexSoloExitMessage :
	QSBMessage<(int loop, MoonDecision action, uint sequence, uint revision, Vector3 direction, int angle)>
{
	internal MoonVortexSoloExitMessage(MoonDecision action, uint sequence, uint revision, Vector3 direction, int angle)
		: base((PlayerData.LoadLoopCount(), action, sequence, revision, direction, angle)) { }

	public override bool AllowRelay(bool fromHost) => fromHost;

	public override void OnReceiveRemote()
	{
		if (!QSBWorldSync.AllObjectsReady || Data.loop != PlayerData.LoadLoopCount()) return;
		var moon = Locator.GetQuantumMoon();
		if (moon != null) MoonTransit.For(moon).Apply(Data.action, Data.sequence, Data.revision, Data.direction, Data.angle);
	}
}
