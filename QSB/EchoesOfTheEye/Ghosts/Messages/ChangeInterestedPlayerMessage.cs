using QSB.EchoesOfTheEye.Ghosts.WorldObjects;
using QSB.Messaging;
using QSB.Player;
using QSB.Utility;

namespace QSB.EchoesOfTheEye.Ghosts.Messages;

public class ChangeInterestedPlayerMessage : QSBWorldObjectMessage<QSBGhostSensors, uint>
{
	public ChangeInterestedPlayerMessage(uint playerId) : base(playerId) { }
	public override bool AllowRelay(bool fromHost) => fromHost;

	public override void OnReceiveRemote()
	{
		var player = QSBPlayerManager.GetPlayer(Data);
		if (player?.ActiveDreamLantern != null && WorldObject._data.players.TryGetValue(player, out var entry))
		{
			WorldObject._data.interestedPlayer = entry;
		}
	}
}
