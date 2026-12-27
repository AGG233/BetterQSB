using QSB.EchoesOfTheEye.Ghosts.WorldObjects;
using QSB.Messaging;
using QSB.Player;
using QSB.WorldSync;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace QSB.EchoesOfTheEye.Ghosts.Messages;

public class GrabRemotePlayerMessage : QSBWorldObjectMessage<QSBGhostGrabController, (float speed, uint playerId, int attempt)>
{
	public GrabRemotePlayerMessage(float speed, uint playerId, int attempt) : base((speed, playerId, attempt)) { }

	public override bool AllowRelay(bool fromHost) => fromHost;

	public override void OnReceiveRemote()
	{
		var allGhosts = QSBWorldSync.GetWorldObjects<QSBGhostBrain>();
		var owningGhost = allGhosts.FirstOrDefault(x => x.AttachedObject._controller == WorldObject.AttachedObject._effects._controller);
		var player = QSBPlayerManager.GetPlayer(Data.playerId);
		var accepted = owningGhost != null && player != null
			&& owningGhost._data.players.TryGetValue(player, out var target)
			&& WorldObject.GrabPlayer(Data.speed, target, true, Data.attempt);
		if (Data.playerId == QSBPlayerManager.LocalPlayerId)
			WorldObject.SendMessage(new GrabReply(Data.attempt, accepted) { To = 0 });
	}
}

public sealed class ReleaseGrabbedPlayerMessage : QSBWorldObjectMessage<QSBGhostGrabController, int>
{
	public ReleaseGrabbedPlayerMessage(int attempt) : base(attempt) { }
	public override bool AllowRelay(bool fromHost) => fromHost;
	public override void OnReceiveRemote()
	{
		if (QSBCore.IsHost) return;
		WorldObject?.ReleaseTarget(Data);
	}
}

public sealed class GrabReply : QSBWorldObjectMessage<QSBGhostGrabController, (int attempt, bool accepted)>
{
	public GrabReply(int attempt, bool accepted) : base((attempt, accepted)) { }
	public override bool AllowRelay(bool fromHost) => To == 0;
	public override void OnReceiveRemote()
	{
		if (QSBCore.IsHost) WorldObject?.Report(From, Data.attempt, Data.accepted);
	}
}
