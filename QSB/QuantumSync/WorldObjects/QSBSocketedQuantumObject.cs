using Cysharp.Threading.Tasks;
using OWML.Common;
using QSB.Messaging;
using QSB.Player;
using QSB.QuantumSync.Messages;
using QSB.Utility;
using QSB.WorldSync;
using System;
using System.Threading;
using UnityEngine;

namespace QSB.QuantumSync.WorldObjects;

public class QSBSocketedQuantumObject : QSBQuantumObject<SocketedQuantumObject>
{
	public override async UniTask Init(CancellationToken ct)
	{
		await base.Init(ct);
		AttachedObject._randomYRotation = false;
	}

	public override string ReturnLabel()
	{
		var socket = AttachedObject.GetCurrentSocket();
		if (socket != null)
		{
			var socketObj = socket.GetWorldObject<QSBQuantumSocket>();
			return $"{base.ReturnLabel()}SocketId:{socketObj.ObjectId}";
		}
		else
		{
			return $"{base.ReturnLabel()}SocketId:NULL";
		}
	}

	public override void SendInitialState(uint to)
	{
		base.SendInitialState(to);

		if (this.ControllingPlayer != 0 && AttachedObject._occupiedSocket != null)
		{
			this.SendMessage(new SocketStateChangeMessage(
				AttachedObject._occupiedSocket.GetWorldObject<QSBQuantumSocket>().ObjectId,
				AttachedObject.transform.localRotation,
				isInitialState: true)
			{ To = to });
		}
	}

	public void MoveToSocket(uint playerId, int socketId, Quaternion localRotation)
	{
		var qsbSocket = socketId.GetWorldObject<QSBQuantumSocket>();
		if (qsbSocket == null)
		{
			DebugLog.ToConsole($"Couldn't find socket id {socketId}", MessageType.Error);
			return;
		}

		var socket = qsbSocket.AttachedObject;
		if (socket == null)
		{
			DebugLog.ToConsole($"QSBSocket id {socketId} has no attached socket.", MessageType.Error);
			return;
		}

		var wasEntangled = AttachedObject.IsPlayerEntangled();
		var component = Locator.GetPlayerTransform().GetComponent<OWRigidbody>();
		var location = new RelativeLocationData(Locator.GetPlayerTransform().GetComponent<OWRigidbody>(), AttachedObject.transform);

		AttachedObject.MoveToSocket(socket);

		// the message carries the object's local rotation at the moment of the move. for the shrine
		// that is its final rotation: QuantumShrinePatches sends the message after the 120 degree
		// rotation instead of before it. MoveToLocalRotation before moving the entangled player keeps
		// the player's relative pose identical to the owner's.
		AttachedObject.transform.localRotation = localRotation;

		if (wasEntangled)
		{
			component.MoveToRelativeLocation(location, AttachedObject.transform);
		}
	}
}
