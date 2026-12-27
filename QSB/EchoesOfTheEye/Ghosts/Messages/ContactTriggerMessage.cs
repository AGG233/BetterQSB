using QSB.EchoesOfTheEye.Ghosts.WorldObjects;
using QSB.Messaging;
using QSB.Player;

namespace QSB.EchoesOfTheEye.Ghosts.Messages;

public class ContactTriggerMessage : QSBWorldObjectMessage<QSBGhostSensors, bool>
{
	public ContactTriggerMessage(bool inContact) : base(inContact) { }

	public override bool ShouldReceive => base.ShouldReceive && QSB.WorldSync.QSBWorldSync.AllObjectsReady;

	public override void OnReceiveRemote()
	{
		var player = QSBPlayerManager.GetPlayer(From);

		if (player?.ActiveDreamLantern != null && WorldObject?._data?.players != null && WorldObject._data.players.TryGetValue(player, out var entry))
		{
			entry.sensor.inContactWithPlayer = Data;
		}
	}
}
