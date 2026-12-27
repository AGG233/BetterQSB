using OWML.Utils;
using QSB.Messaging;
using QSB.OrbSync.Messages;
using QSB.OrbSync.TransformSync;
using QSB.OwnershipSync;
using QSB.Player;
using QSB.Utility;
using QSB.Utility.LinkedWorldObject;
using System;
using UnityEngine;

namespace QSB.OrbSync.WorldObjects;

public class QSBOrb : LinkedWorldObject<NomaiInterfaceOrb, NomaiOrbTransformSync>
{
	public override bool ShouldDisplayDebug() => false;

	protected override GameObject NetworkObjectPrefab => QSBNetworkManager.singleton.OrbPrefab;
	protected override bool SpawnWithServerOwnership => false;

	/// <summary>
	/// true while THIS client is the one dragging the orb. <br/>
	/// needed to tell "i am dragging and lost ownership" apart from "someone else is dragging and
	/// i am just mirroring their state" - the latter must never cancel or steal the drag.
	/// </summary>
	public bool IsLocallyDragging { get; private set; }

	public uint DragOwnerId { get; private set; }
	public int DragSession { get; private set; }

	private static int _nextDragSession;
	// Server ledger is separate from this client's optimistic local drag.
	internal readonly DragLedger ServerDrag = new();
	private uint _appliedRevision;
	private float _nextOwnershipRequestAt;

	internal bool TryRequestOwnership(float now) =>
		OwnershipRequestGate.TryReserve(ref _nextOwnershipRequestAt, now);

	public override void SendInitialState(uint to)
	{
		if (QSBCore.IsHost) SendDragSnapshot(to);
		var slotIndex = AttachedObject != null ? Array.IndexOf(AttachedObject._slots, AttachedObject._occupiedSlot) : -1;
		this.SendMessage(new OrbSlotMessage(slotIndex, false) { To = to });
	}

	internal void SendDragSnapshot(uint to) =>
		this.SendMessage(new OrbDragMessage(ServerDrag.Owner != 0, ServerDrag.Owner, ServerDrag.Session) { To = to });

	public void BeginLocalDrag()
	{
		IsLocallyDragging = true;
		DragOwnerId = QSBPlayerManager.LocalPlayerId;
		DragSession = ++_nextDragSession;
	}

	internal void ApplyDrag(uint revision, bool dragging, uint owner, int session, bool snapshot)
	{
		if (revision < _appliedRevision || (revision == _appliedRevision && !snapshot)) return;
		_appliedRevision = revision;
		if (!dragging && snapshot)
		{
			SetDragging(false, DragOwnerId, DragSession);
			return;
		}
		// Never restart our own already released drag from the delayed echo.
		if (dragging && owner == QSBPlayerManager.LocalPlayerId &&
			(!IsLocallyDragging || DragSession != session)) return;
		SetDragging(dragging, owner, session);
	}

	// Called by the initiator on release or authority loss, and by the host
	// when the initiator disconnects. Capture the session before clearing it.
	internal void EndDrag()
	{
		var ownerId = DragOwnerId;
		var session = DragSession;
		SetDragging(false, ownerId, session);
		if (ownerId == 0 && session == 0)
		{
			return;
		}

		this.SendMessage(new OrbDragMessage(false, ownerId, session));
	}

	private void ClearDragOwnership()
	{
		DragOwnerId = 0;
		DragSession = 0;
	}

	public void SetDragging(bool value, uint ownerId, int session)
	{
		if (AttachedObject == null)
		{
			return;
		}

		if (value)
		{
			if (ownerId == 0)
			{
				return;
			}

			if (AttachedObject._isBeingDragged && DragOwnerId == ownerId && DragSession == session)
			{
				return;
			}

			var wasDragging = AttachedObject._isBeingDragged;
			DragOwnerId = ownerId;
			DragSession = session;
			AttachedObject._isBeingDragged = true;
			if (AttachedObject._interactibleCollider != null)
			{
				AttachedObject._interactibleCollider.enabled = false;
			}
			if (!wasDragging && AttachedObject._orbAudio != null)
			{
				AttachedObject._orbAudio.PlayStartDragClip();
			}

			// A remote drag taking over means our local drag flag is no longer valid.
			if (IsLocallyDragging && ownerId != QSBPlayerManager.LocalPlayerId)
			{
				IsLocallyDragging = false;
			}
		}
		else
		{
			// Ignore a stale cancel from a previous owner/session. Otherwise an owner
			// losing authority can cancel the drag the next owner has already started.
			if (ownerId != DragOwnerId || session != DragSession)
			{
				return;
			}

			AttachedObject._isBeingDragged = false;
			if (AttachedObject._interactibleCollider != null)
			{
				AttachedObject._interactibleCollider.enabled = true;
			}
			IsLocallyDragging = false;
			ClearDragOwnership();
		}
	}

	public void SetSlot(int slotIndex, bool playAudio)
	{
		var oldSlot = AttachedObject._occupiedSlot;
		var newSlot = slotIndex == -1 ? null : AttachedObject._slots[slotIndex];
		if (newSlot == oldSlot)
		{
			return;
		}

		if (oldSlot)
		{
			oldSlot._occupyingOrb = null;
			oldSlot.RaiseEvent(nameof(oldSlot.OnSlotDeactivated), oldSlot);

			AttachedObject._occupiedSlot = null;
		}

		if (newSlot)
		{
			newSlot._occupyingOrb = AttachedObject;
			if (Time.timeSinceLevelLoad > 1f)
			{
				newSlot.RaiseEvent(nameof(newSlot.OnSlotActivated), newSlot);
			}

			AttachedObject._occupiedSlot = newSlot;
			AttachedObject._enterSlotTime = Time.time;
			if (newSlot.CancelsDragOnCollision())
			{
				AttachedObject.CancelDrag();
			}

			if (playAudio && AttachedObject._orbAudio != null && newSlot.GetPlayActivationAudio())
			{
				AttachedObject._orbAudio.PlaySlotActivatedClip();
			}
		}
	}
}
