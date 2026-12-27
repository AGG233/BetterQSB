using Mirror;
using OWML.Common;
using QSB.Messaging;
using QSB.Player;
using QSB.QuantumSync.WorldObjects;
using QSB.Utility;
using UnityEngine;
using System.Linq;

namespace QSB.QuantumSync.Messages;

public class SocketStateChangeMessage : QSBWorldObjectMessage<QSBSocketedQuantumObject>
{
	private int SocketId;
	private Quaternion LocalRotation;
	private bool IsInitialState;

	public SocketStateChangeMessage(int socketId, Quaternion localRotation, bool isInitialState = false)
	{
		SocketId = socketId;
		LocalRotation = localRotation;
		IsInitialState = isInitialState;
	}

	public override void Serialize(NetworkWriter writer)
	{
		base.Serialize(writer);
		writer.Write(SocketId);
		writer.Write(LocalRotation);
		writer.Write(IsInitialState);
	}

	public override void Deserialize(NetworkReader reader)
	{
		base.Deserialize(reader);
		SocketId = reader.Read<int>();
		LocalRotation = reader.ReadQuaternion();
		IsInitialState = reader.Remaining > 0 && reader.ReadBool();
	}

	public override bool AllowRelay(bool fromHost) => !IsInitialState || fromHost;

	public override void OnReceiveRemote()
	{
		var fromHostInitialState = IsInitialState && From == QSBPlayerManager.HostPlayerId;
		if (WorldObject.ControllingPlayer != From && !fromHostInitialState)
		{
			DebugLog.ToConsole($"Error - Got SocketStateChangeEvent for {WorldObject.Name} from {From}, but it's currently controlled by {WorldObject.ControllingPlayer}!", MessageType.Error);
			return;
		}

		WorldObject.MoveToSocket(From, SocketId, LocalRotation);
	}
}
