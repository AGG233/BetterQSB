using QSB.OrbSync.WorldObjects;
using QSB.OwnershipSync;
using QSB.Syncs.Unsectored.Transforms;
using QSB.Utility.LinkedWorldObject;
using QSB.WorldSync;
using UnityEngine;

namespace QSB.OrbSync.TransformSync;

public class NomaiOrbTransformSync : UnsectoredTransformSync, ILinkedNetworkBehaviour
{
	/// <summary>
	/// normally prints error when attached object is null.
	/// this overrides it so that doesn't happen, since the orb can be destroyed.
	/// </summary>
	protected override bool CheckValid() => AttachedTransform && base.CheckValid();

	protected override bool UseInterpolation => true;
	protected override float DistanceChangeThreshold => 1f;

	private QSBOrb _qsbOrb;
	internal QSBOrb Orb => _qsbOrb;
	public void SetWorldObject(IWorldObject worldObject) => _qsbOrb = (QSBOrb)worldObject;

	protected override Transform InitLocalTransform() => _qsbOrb.AttachedObject.transform;
	protected override Transform InitRemoteTransform() => _qsbOrb.AttachedObject.transform;

	public override void OnStartClient()
	{
		if (QSBCore.IsHost)
		{
			netIdentity.RegisterOwnerQueue();
		}

		base.OnStartClient();
	}

	public override void OnStopClient()
	{
		if (QSBCore.IsHost)
		{
			netIdentity.UnregisterOwnerQueue();
		}

		base.OnStopClient();
	}

	/// <summary>
	/// authority over an orb can move to another player at any time - the owner queue is rebuilt
	/// whenever the orb is suspended/unsuspended, so a player who is currently dragging can lose
	/// ownership mid-drag. when that happens the local drag can no longer be cancelled through the
	/// network (only the owner's cancel used to be broadcast), which left the orb permanently
	/// "dragging" and un-focusable for everyone. end the drag cleanly instead.
	/// </summary>
	public override void OnStopAuthority()
	{
		base.OnStopAuthority();

		if (!QSBWorldSync.AllObjectsReady || _qsbOrb == null)
		{
			return;
		}

		if (_qsbOrb.IsLocallyDragging && _qsbOrb.AttachedObject != null)
		{
			_qsbOrb.EndDrag();
		}
	}

	protected override void Init()
	{
		base.Init();
		var body = AttachedTransform.GetAttachedOWRigidbody();
		SetReferenceTransform(body.GetOrigParent());

		body.OnUnsuspendOWRigidbody += OnUnsuspend;
		body.OnSuspendOWRigidbody += OnSuspend;
		netIdentity.UpdateOwnerQueue(body.IsSuspended() ? OwnerQueueAction.Remove : OwnerQueueAction.Add);
	}

	protected override void Uninit()
	{
		base.Uninit();

		var body = AttachedTransform.GetAttachedOWRigidbody();
		body.OnUnsuspendOWRigidbody -= OnUnsuspend;
		body.OnSuspendOWRigidbody -= OnSuspend;
	}

	/// <summary>
	/// suspending the orb empties the owner queue, so the next unsuspend hands ownership to
	/// whichever client's message reaches the host first - which may not be the player who is
	/// actually dragging it. a locally dragging player reclaims ownership instead of queueing.
	/// </summary>
	private void OnUnsuspend(OWRigidbody suspendedBody) =>
		netIdentity.UpdateOwnerQueue(_qsbOrb != null && _qsbOrb.IsLocallyDragging
			? OwnerQueueAction.Force
			: OwnerQueueAction.Add);
	private void OnSuspend(OWRigidbody suspendedBody) => netIdentity.UpdateOwnerQueue(OwnerQueueAction.Remove);

	protected override void ApplyToAttached()
	{
		base.ApplyToAttached();

		_qsbOrb.AttachedObject.SetTargetPosition(AttachedTransform.position);
	}
}
