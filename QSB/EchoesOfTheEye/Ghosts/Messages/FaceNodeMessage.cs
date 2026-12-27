using GhostEnums;
using QSB.EchoesOfTheEye.Ghosts.WorldObjects;
using QSB.Messaging;
using QSB.Utility;
using QSB.WorldSync;
using System;
using System.Linq;

namespace QSB.EchoesOfTheEye.Ghosts.Messages;

public class FaceNodeMessage : QSBWorldObjectMessage<QSBGhostController, (int mapId, int nodeIndex, TurnSpeed turnSpeed, float nodeDelay, bool autoFocusLantern)>
{
	public FaceNodeMessage(GhostNode node, TurnSpeed turnSpeed, float nodeDelay, bool autoFocusLantern) : base(Process(node, turnSpeed, nodeDelay, autoFocusLantern)) { }
	public override bool AllowRelay(bool fromHost) => fromHost;

	private static (int mapId, int nodeIndex, TurnSpeed turnSpeed, float nodeDelay, bool autoFocusLantern) Process(GhostNode node, TurnSpeed turnSpeed, float nodeDelay, bool autoFocusLantern)
	{
		(int mapId, int nodeIndex, TurnSpeed turnSpeed, float nodeDelay, bool autoFocusLantern) ret = new();

		ret.turnSpeed = turnSpeed;
		ret.nodeDelay = nodeDelay;
		ret.autoFocusLantern = autoFocusLantern;

		var nodeMaps = QSBWorldSync.GetWorldObjects<QSBGhostNodeMap>();
		var owner = nodeMaps.FirstOrDefault(x => x?.AttachedObject?._nodes != null && x.AttachedObject._nodes.Contains(node));
		if (owner == null)
		{
			ret.mapId = -1;
			ret.nodeIndex = -1;
			return ret;
		}

		ret.mapId = owner.ObjectId;
		ret.nodeIndex = Array.IndexOf(owner.AttachedObject._nodes, node);

		return ret;
	}

	public override void OnReceiveRemote()
	{
		if (QSBCore.IsHost)
		{
			DebugLog.ToConsole("Error - Received FaceNodeMessage on host. Something has gone horribly wrong!", OWML.Common.MessageType.Error);
			return;
		}

		if (Data.mapId < 0)
		{
			return;
		}

		var map = Data.mapId.GetWorldObject<QSBGhostNodeMap>();
		var nodes = map?.AttachedObject?._nodes;
		if (nodes == null || Data.nodeIndex < 0 || Data.nodeIndex >= nodes.Length)
		{
			return;
		}

		var node = nodes[Data.nodeIndex];

		WorldObject.FaceNode(node, Data.turnSpeed, Data.nodeDelay, Data.autoFocusLantern, true);
	}
}
