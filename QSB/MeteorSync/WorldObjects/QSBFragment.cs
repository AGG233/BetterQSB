using Cysharp.Threading.Tasks;
using QSB.Messaging;
using QSB.MeteorSync.Messages;
using QSB.Utility;
using QSB.WorldSync;
using System.Threading;
using UnityEngine;

namespace QSB.MeteorSync.WorldObjects;

public class QSBFragment : WorldObject<FragmentIntegrity>
{
	private const float TransformSendInterval = 0.35f;

	public DetachableFragment DetachableFragment { get; private set; }
	public OWRigidbody DetachedBody { get; private set; }
	public bool IsDetached => DetachableFragment != null && DetachableFragment._isDetached;
	public bool IsAtWhiteHole { get; private set; }
	public bool AtRest { get; private set; }

	private float _lastTransformSendTime;

	public override async UniTask Init(CancellationToken ct)
	{
		DetachableFragment = AttachedObject.GetComponent<DetachableFragment>();
		if (DetachableFragment != null)
		{
			DetachableFragment.OnDetachFragment += OnDetachFragment;
			DetachableFragment.OnChangeSector += OnChangeSector;
			DetachableFragment.OnComeToRest += OnComeToRest;
		}

		if (QSBCore.IsHost)
		{
			LeashLength = Random.Range(MeteorManager.WhiteHoleVolume._debrisDistMin, MeteorManager.WhiteHoleVolume._debrisDistMax);
			// SetIntegrity(0);
		}
	}

	public override void OnRemoval()
	{
		if (DetachableFragment != null)
		{
			DetachableFragment.OnDetachFragment -= OnDetachFragment;
			DetachableFragment.OnChangeSector -= OnChangeSector;
			DetachableFragment.OnComeToRest -= OnComeToRest;
		}

		MeteorManager.UnregisterDetachedFragment(this);
	}

	public override void SendInitialState(uint to)
	{
		if (LeashLength.HasValue)
		{
			this.SendMessage(new FragmentInitialStateMessage(AttachedObject._origIntegrity, LeashLength.Value) { To = to });
		}

		this.SendMessage(new FragmentIntegrityMessage(AttachedObject._integrity) { To = to });
		if (IsDetached)
		{
			SendTransformState(to);
		}
	}

	public void SetIntegrity(float integrity)
	{
		if (OWMath.ApproxEquals(AttachedObject._integrity, integrity))
		{
			return;
		}

		AttachedObject._integrity = integrity;
		AttachedObject.CallOnTakeDamage();
	}

	private void OnDetachFragment(OWRigidbody fragmentBody, OWRigidbody parentBody)
	{
		DetachedBody = fragmentBody;
		IsAtWhiteHole = false;
		AtRest = false;

		if (QSBCore.IsHost)
		{
			MeteorManager.RegisterDetachedFragment(this);
			if (QSBWorldSync.AllObjectsReady)
			{
				SendTransformState();
			}
		}
	}

	private void OnChangeSector(Sector newSector)
	{
		if (MeteorManager.WhiteHoleVolume != null && newSector == MeteorManager.WhiteHoleVolume._whiteHoleSector)
		{
			IsAtWhiteHole = true;
		}

		if (QSBCore.IsHost && QSBWorldSync.AllObjectsReady)
		{
			SendTransformState();
		}
	}

	private void OnComeToRest(OWRigidbody anchorBody)
	{
		AtRest = true;

		if (QSBCore.IsHost && QSBWorldSync.AllObjectsReady)
		{
			SendTransformState();
		}
	}

	private static OWRigidbody GetReferenceBody(bool isAtWhiteHole) =>
		isAtWhiteHole
			? MeteorManager.WhiteHoleVolume?._whiteHoleBody
			: MeteorManager.BrittleHollowBody;

	public void TickTransformSync()
	{
		if (!QSBCore.IsHost || !QSBWorldSync.AllObjectsReady || !IsDetached || AtRest)
		{
			return;
		}

		if (Time.time >= _lastTransformSendTime + TransformSendInterval)
		{
			SendTransformState();
		}
	}

	public void SendTransformState(uint to = uint.MaxValue)
	{
		if (!QSBCore.IsHost || !IsDetached || DetachedBody == null)
		{
			return;
		}

		var refBody = GetReferenceBody(IsAtWhiteHole);
		if (refBody == null)
		{
			return;
		}

		var pos = DetachedBody.GetPosition();
		var relPos = refBody.transform.ToRelPos(pos);
		var relRot = refBody.transform.ToRelRot(DetachedBody.GetRotation());
		var relVel = refBody.ToRelVel(DetachedBody.GetVelocity(), pos);
		var relAngVel = refBody.ToRelAngVel(DetachedBody.GetAngularVelocity());

		_lastTransformSendTime = Time.time;
		this.SendMessage(new FragmentTransformMessage(IsAtWhiteHole, AtRest, relPos, relRot, relVel, relAngVel) { To = to });
	}

	public void ApplyTransformState(
		bool isAtWhiteHole,
		bool atRest,
		Vector3 relPos,
		Quaternion relRot,
		Vector3 relVel,
		Vector3 relAngVel)
	{
		if (DetachableFragment == null)
		{
			return;
		}

		if (!DetachableFragment._isDetached)
		{
			DetachableFragment.CancelInvoke(nameof(global::DetachableFragment.Detach));
			if (AttachedObject != null)
			{
				AttachedObject._integrity = 0f;
			}

			DetachedBody = DetachableFragment.Detach() ?? DetachedBody;
		}

		var body = DetachedBody;
		if (body == null)
		{
			return;
		}

		if (isAtWhiteHole)
		{
			var wh = MeteorManager.WhiteHoleVolume;
			if (!IsAtWhiteHole)
			{
				IsAtWhiteHole = true;
				if (wh != null)
				{
					var fluidDetector = body.GetAttachedFluidDetector();
					if (fluidDetector is ConstantFluidDetector constantFluid)
					{
						constantFluid.SetDetectableFluid(wh._fluidVolume);
					}

					var forceDetector = body.GetAttachedForceDetector();
					if (forceDetector is ConstantForceDetector constantForce)
					{
						constantForce.ClearAllFields();
					}

					DetachableFragment.ChangeFragmentSector(wh._whiteHoleSector, wh._whiteHoleProxyShadowSuperGroup);
				}
			}

			if (wh != null)
			{
				var queueIndex = wh._growQueue.IndexOf(body);
				if (queueIndex >= 0)
				{
					wh._growQueue.RemoveAt(queueIndex);
					wh._growQueueLocationData.RemoveAt(queueIndex);
				}

				if (wh._growingBody == body)
				{
					wh._growingBody = null;
				}
			}

			if (!OWMath.ApproxEquals(body.GetLocalScale().x, 1f))
			{
				body.SetLocalScale(Vector3.one);
				DetachableFragment.EndWarpScaling();
			}
		}

		var refBody = GetReferenceBody(isAtWhiteHole);
		if (refBody == null)
		{
			return;
		}

		var targetPos = refBody.transform.FromRelPos(relPos);
		var targetRot = refBody.transform.FromRelRot(relRot);
		var targetVel = refBody.FromRelVel(relVel, targetPos);
		var targetAngVel = refBody.FromRelAngVel(relAngVel);

		body.SetPosition(targetPos);
		body.SetRotation(targetRot);
		body.SetVelocity(targetVel);
		body.SetAngularVelocity(targetAngVel);
		if (!Physics.autoSyncTransforms)
		{
			Physics.SyncTransforms();
		}

		if (atRest && !AtRest)
		{
			AtRest = true;
			var leash = body.GetComponent<DebrisLeash>();
			if (leash != null)
			{
				leash._deccelerating = false;
				leash.enabled = false;
			}

			DetachableFragment.ComeToRest(refBody);
		}
	}

	/// <summary>
	/// what the leash length will be when we eventually detach and fall thru white hole.
	/// <para/>
	/// generated by the server and sent to clients in the initial state message.
	/// </summary>
	public float? LeashLength;
}
