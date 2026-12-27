using System;
using System.Linq;
using GhostEnums;
using QSB.EchoesOfTheEye.Ghosts;
using QSB.EchoesOfTheEye.Ghosts.WorldObjects;
using QSB.Player;
using QSB.Utility;
using UnityEngine;

public class QSBPartyHouseAction : QSBGhostAction
{
	private Vector3 _initialLocalPosition;

	private Vector3 _initialLocalDirection;

	private bool _allowChasePlayer;

	private bool _waitingToLookAtPlayer;

	private bool _lookingAtPlayer;

	private float _lookAtPlayerTime;

	private TurnSpeed _lookSpeed;

	public override GhostAction.Name GetName()
	{
		return GhostAction.Name.PartyHouse;
	}

	public override float CalculateUtility()
	{
		if (!this._allowChasePlayer)
		{
			return 99f;
		}
		return 94f;
	}

	public override bool IsInterruptible()
	{
		return true;
	}

	public void ResetAllowChasePlayer()
	{
		this._allowChasePlayer = false;
	}

	private GhostPlayer GetTargetPlayer()
	{
		if (IsValidTarget(_data.interestedPlayer))
		{
			return _data.interestedPlayer;
		}

		return _data.ActivePlayers
			.Where(IsValidTarget)
			.OrderBy(x => x.playerLocation.distance)
			.FirstOrDefault();
	}

	private static bool IsValidTarget(GhostPlayer target)
	{
		if (target == null)
		{
			return false;
		}

		var player = target.player;
		if (player == null || !QSBPlayerManager.PlayerList.Contains(player))
		{
			return false;
		}

		return !player.IsDeadOrAwaitingRespawn
			&& player.InDreamWorld
			&& player.ActiveDreamLantern != null
			&& player.Body != null
			&& player.Camera != null;
	}

	public void AllowChasePlayer()
	{
		this._allowChasePlayer = true;
		this._controller.SetLanternConcealed(true, true);
		var target = GetTargetPlayer();
		if (target != null)
		{
			this._controller.FacePlayer(target.player, TurnSpeed.MEDIUM);
		}
		this._effects.SetMovementStyle(GhostEffects.MovementStyle.Stalk);
	}

	public void LookAtPlayer(float delay, TurnSpeed lookSpeed = TurnSpeed.SLOWEST)
	{
		this._waitingToLookAtPlayer = true;
		this._lookAtPlayerTime = Time.time + delay;
		this._lookSpeed = lookSpeed;
	}

	public override void Initialize(QSBGhostBrain brain)
	{
		base.Initialize(brain);
		this._initialLocalPosition = this._controller.AttachedObject.GetLocalFeetPosition();
		this._initialLocalDirection = this._controller.AttachedObject.GetLocalForward();
	}

	protected override void OnEnterAction()
	{
		this._controller.MoveToLocalPosition(this._initialLocalPosition, MoveType.PATROL);
		this._controller.FaceLocalPosition(this._initialLocalPosition + this._initialLocalDirection, TurnSpeed.MEDIUM);
		this._controller.SetLanternConcealed(true, true);
		this._effects.SetMovementStyle(GhostEffects.MovementStyle.Normal);
		this._waitingToLookAtPlayer = false;
		this._lookingAtPlayer = false;
	}

	protected override void OnExitAction()
	{
		this._allowChasePlayer = true;
	}

	public override bool Update_Action()
	{
		if (!this._lookingAtPlayer)
		{
			bool isIlluminatedByPlayer = this._data.IsIlluminatedByAnyPlayer;
			if ((this._waitingToLookAtPlayer && Time.time > this._lookAtPlayerTime) || isIlluminatedByPlayer)
			{
				var target = GetTargetPlayer();
				if (target != null)
				{
					this._controller.FacePlayer(target.player, isIlluminatedByPlayer ? TurnSpeed.SLOW : this._lookSpeed);
					this._lookingAtPlayer = true;
				}
				this._waitingToLookAtPlayer = false;
			}
		}
		return true;
	}

	public override void FixedUpdate_Action()
	{
		if (!this._allowChasePlayer)
		{
			return;
		}

		var target = GetTargetPlayer();
		if (target == null)
		{
			return;
		}

		var localPosition = target.playerLocation.localPosition;
		if (this._controller.AttachedObject.GetNodeMap().CheckLocalPointInBounds(localPosition))
		{
			this._controller.PathfindToLocalPosition(localPosition, MoveType.SEARCH);
		}
		this._controller.FaceLocalPosition(localPosition, TurnSpeed.MEDIUM);
	}
}
