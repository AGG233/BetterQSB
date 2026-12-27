using Mirror;
using QSB.Messaging;
using QSB.Utility;
using System.Collections.Generic;

namespace QSB.OwnershipSync;

public static class OwnershipManager
{
	#region host only

	/// <summary>
	/// whoever is first gets ownership
	/// </summary>
	private static readonly Dictionary<NetworkIdentity, List<uint>> _ownerQueue = new();

	public static void RegisterOwnerQueue(this NetworkIdentity identity)
	{
		if (identity == null || _ownerQueue.ContainsKey(identity))
		{
			return;
		}
		_ownerQueue[identity] = new List<uint>();
	}
	public static void UnregisterOwnerQueue(this NetworkIdentity identity)
	{
		if (identity != null)
		{
			_ownerQueue.Remove(identity);
		}
	}

	private static bool TryGetAttachedWorldPosition(NetworkIdentity identity, out UnityEngine.Vector3 worldPos)
	{
		worldPos = default;
		if (identity == null)
		{
			return false;
		}
		var raft = identity.GetComponent<EchoesOfTheEye.RaftSync.TransformSync.RaftTransformSync>();
		if (raft != null && raft.AttachedTransform != null)
		{
			worldPos = raft.AttachedTransform.position;
			return true;
		}
		var orb = identity.GetComponent<OrbSync.TransformSync.NomaiOrbTransformSync>();
		if (orb != null && orb.AttachedTransform != null)
		{
			worldPos = orb.AttachedTransform.position;
			return true;
		}
		var angler = identity.GetComponent<Anglerfish.TransformSync.AnglerTransformSync>();
		if (angler != null && angler.AttachedTransform != null)
		{
			worldPos = angler.AttachedTransform.position;
			return true;
		}
		var jelly = identity.GetComponent<JellyfishSync.TransformSync.JellyfishTransformSync>();
		if (jelly != null && jelly.AttachedTransform != null)
		{
			worldPos = jelly.AttachedTransform.position;
			return true;
		}
		return false;
	}

	private static bool IsPlayerAliveAndReady(uint playerId, out Player.PlayerInfo player)
	{
		player = QSB.Player.QSBPlayerManager.PlayerExists(playerId)
			? QSB.Player.QSBPlayerManager.GetPlayer(playerId)
			: null;
		return player != null && !player.IsDeadOrAwaitingRespawn && player.IsReady;
	}

	private static bool IsPlayerWithinRange(uint playerId, NetworkIdentity identity, float maxDistance)
	{
		if (!IsPlayerAliveAndReady(playerId, out var player))
		{
			return false;
		}
		if (!TryGetAttachedWorldPosition(identity, out var objectWorldPos))
		{
			// Objects without a single world position (e.g. RotatingElementsVariableSyncer<T>)
			// only require a live, ready player.
			var behaviours = identity.GetComponents<UnityEngine.MonoBehaviour>();
			for (var i = 0; i < behaviours.Length; i++)
			{
				var t = behaviours[i]?.GetType();
				if (t != null && t.IsGenericType
					&& t.GetGenericTypeDefinition() == typeof(EchoesOfTheEye.RotatingElementsVariableSyncer<>))
				{
					return true;
				}
			}
			return false;
		}
		var playerTransform = player.Body != null ? player.Body.transform : player.CameraBody?.transform;
		if (playerTransform == null)
		{
			return false;
		}
		return (playerTransform.position - objectWorldPos).sqrMagnitude <= maxDistance * maxDistance;
	}

	private static bool CanForceOwnerQueue(NetworkIdentity identity, uint playerId)
	{
		// Only interactive world objects (rafts and Nomai orbs) legitimately
		// request Force ownership from clients, and only while nearby and uncontested.
		var raft = identity.GetComponent<EchoesOfTheEye.RaftSync.TransformSync.RaftTransformSync>();
		if (raft != null)
		{
			return IsPlayerWithinRange(playerId, identity, 20f);
		}
		var orbSync = identity.GetComponent<OrbSync.TransformSync.NomaiOrbTransformSync>();
		if (orbSync != null)
		{
			var dragOwner = orbSync.Orb?.ServerDrag?.Owner ?? 0u;
			if (dragOwner != 0 && dragOwner != playerId && QSB.Player.QSBPlayerManager.PlayerExists(dragOwner))
			{
				var holder = QSB.Player.QSBPlayerManager.GetPlayer(dragOwner);
				if (holder != null && !holder.IsDeadOrAwaitingRespawn)
				{
					return false;
				}
			}
			return IsPlayerWithinRange(playerId, identity, 20f);
		}
		return false;
	}

	private static bool CanAddOwnerQueue(NetworkIdentity identity, uint playerId, bool queueWasEmpty)
	{
		if (!IsPlayerAliveAndReady(playerId, out _))
		{
			return false;
		}
		if (!queueWasEmpty)
		{
			return true;
		}
		// Taking an empty queue grants immediate network authority; require a live ready player nearby.
		return IsPlayerWithinRange(playerId, identity, 800f);
	}

	public static void ServerUpdateOwnerQueue(this NetworkIdentity identity, uint id, OwnerQueueAction action)
	{
		if (identity == null || !_ownerQueue.TryGetValue(identity, out var ownerQueue))
		{
			return;
		}
		var isHostCaller = NetworkServer.localConnection?.identity != null
			&& id == NetworkServer.localConnection.identity.netId;
		var oldOwner = ownerQueue.Count != 0 ? ownerQueue[0] : uint.MaxValue;

		switch (action)
		{
			case OwnerQueueAction.Add:
				if (!isHostCaller && !CanAddOwnerQueue(identity, id, ownerQueue.Count == 0))
				{
					return;
				}
				ownerQueue.SafeAdd(id);
				break;

			case OwnerQueueAction.Remove:
				ownerQueue.Remove(id);
				break;

			case OwnerQueueAction.Force:
				if (!isHostCaller && !CanForceOwnerQueue(identity, id))
				{
					return;
				}
				ownerQueue.Remove(id);
				ownerQueue.Insert(0, id);
				break;
			default:
				return;
		}

		var newOwner = ownerQueue.Count != 0 ? ownerQueue[0] : uint.MaxValue;
		if (oldOwner != newOwner)
		{
			SetOwner(identity, newOwner);
		}
	}

	/// <summary>
	/// transfer ownership to a different client
	/// </summary>
	public static void OnDisconnect(NetworkConnectionToClient conn)
	{
		var id = conn.GetPlayerId();
		foreach (var identity in _ownerQueue.Keys)
		{
			identity.ServerUpdateOwnerQueue(id, OwnerQueueAction.Remove);
		}
	}

	public static void SetOwner(this NetworkIdentity identity, uint id)
	{
		var oldConn = identity.connectionToClient;
		var newConn = id != uint.MaxValue ? id.GetNetworkConnection() : null;

		if (oldConn == newConn)
		{
			return;
		}

		identity.RemoveClientAuthority();

		if (newConn != null)
		{
			identity.AssignClientAuthority(newConn);
		}
	}

	#endregion

	#region any client

	public static void UpdateOwnerQueue(this NetworkIdentity identity, OwnerQueueAction action)
	{
		new OwnerQueueMessage(identity.netId, action).Send();
	}

	#endregion
}
