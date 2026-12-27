using QSB.EchoesOfTheEye.Ghosts.Messages;
using QSB.Messaging;
using QSB.Player;
using QSB.Utility;
using QSB.WorldSync;
using UnityEngine;

namespace QSB.EchoesOfTheEye.Ghosts.WorldObjects;

public class QSBGhostGrabController : WorldObject<GhostGrabController>
{
	public override void SendInitialState(uint to)
	{
		// todo SendInitialState
	}

	private int _attempt;
	private uint _target;
	private int _attachedAttempt;
	private DreamLanternController _attachedLantern;
	private bool _active;
	internal bool Rejected { get; private set; }
	internal bool Confirmed { get; private set; }
	internal int CurrentAttempt => _attempt;

	internal void Report(uint sender, int attempt, bool accepted)
	{
		// A reply for an attempt that has already exited (or has been replaced)
		// must never change the state of the current action.
		if (!_active || sender != _target || attempt != _attempt || Rejected || Confirmed) return;
		if (accepted)
		{
			Confirmed = true;
			return;
		}
		Rejected = true;
		_active = false;
	}

	public bool GrabPlayer(float speed, GhostPlayer player, bool remote = false, int attempt = 0)
	{
		if (!remote)
		{
			_attempt++;
			_target = player?.player.PlayerId ?? 0;
			Confirmed = Rejected = false;
			_active = false;
			attempt = _attempt;
		}

		var playerInfo = player?.player;
		var lantern = playerInfo?.ActiveDreamLantern;
		if (playerInfo == null || lantern == null || !playerInfo.InDreamWorld || playerInfo.IsDeadOrAwaitingRespawn
			|| (playerInfo.IsLocalPlayer && PlayerState.IsAttached()))
		{
			if (!remote) Rejected = true;
			return false;
		}
		if (!remote)
		{
			_active = true;
			if (playerInfo.IsLocalPlayer) Confirmed = true;
		}

		AttachedObject._snappingNeck = !lantern.IsHeldByPlayer();

		if (!remote)
		{
			this.SendMessage(new GrabRemotePlayerMessage(speed, playerInfo.PlayerId, _attempt));
		}

		var isLocalPlayer = playerInfo.IsLocalPlayer;

		if (isLocalPlayer && !PlayerState.IsAttached())
		{
			AttachedObject.enabled = true;
			AttachedObject._holdingInPlace = true;
			AttachedObject._grabMoveComplete = false;
			AttachedObject._extinguishStarted = false;
			AttachedObject._attachPoint.transform.parent = AttachedObject._origParent;
			AttachedObject._attachPoint.transform.position = Locator.GetPlayerTransform().position;
			AttachedObject._attachPoint.transform.rotation = Locator.GetPlayerTransform().rotation;
			AttachedObject._startLocalPos = AttachedObject._attachPoint.transform.localPosition;
			AttachedObject._startLocalRot = AttachedObject._attachPoint.transform.localRotation;
			AttachedObject._playerAttached = true;
			AttachedObject._attachPoint.AttachPlayer();
			_attachedAttempt = attempt;
			GlobalMessenger.FireEvent("PlayerGrabbedByGhost");
			OWInput.ChangeInputMode(InputMode.None);
			ReticleController.Hide();
			Locator.GetDreamWorldController().SetActiveGhostGrabController(AttachedObject);
			AttachedObject._grabStartTime = Time.time;
			AttachedObject._grabMoveDuration = Mathf.Min(Vector3.Distance(AttachedObject._startLocalPos, AttachedObject._holdPoint.localPosition) / speed, 2f);
			if (!AttachedObject._snappingNeck)
			{
				lantern.grabbedByGhost = true;
				_attachedLantern = lantern;
			}
			else
			{
				_attachedLantern = null;
			}
			RumbleManager.PlayGhostGrab();
			Achievement_Ghost.GotCaughtByGhost();
		}

		var effects = AttachedObject._effects.GetWorldObject<QSBGhostEffects>();

		if (QSBCore.IsHost)
		{
			if (AttachedObject._snappingNeck)
			{
				effects.PlaySnapNeckAnimation();
			}
			else
			{
				// todo : make this track grab counts, so we can use the fast animation
				effects.PlayBlowOutLanternAnimation();
			}
		}

		effects.AttachedObject.PlayGrabAudio(AudioType.Ghost_Grab_Contact);
		return true;
	}

	internal void ReleaseAttempt(int attempt)
	{
		if (!_active || attempt == 0 || attempt != _attempt) return;
		_active = false;
		var target = _target;
		_target = 0;
		if (target == 0) return;
		if (target == QSBPlayerManager.LocalPlayerId)
			ReleaseAttachedTarget(attempt);
		else
			this.SendMessage(new ReleaseGrabbedPlayerMessage(attempt));
	}

	internal void CancelActiveGrab()
	{
		if (_active) ReleaseAttempt(_attempt);
	}

	internal void ReleaseTarget(int attempt) => ReleaseAttachedTarget(attempt);

	private void ReleaseAttachedTarget(int attempt)
	{
		if (attempt == 0 || attempt != _attachedAttempt) return;
		_attachedAttempt = 0;
		if (_attachedLantern != null)
		{
			_attachedLantern.grabbedByGhost = false;
			_attachedLantern = null;
		}
		if (AttachedObject._playerAttached)
		{
			AttachedObject.ReleasePlayer();
		}
		AttachedObject._holdingInPlace = false;
		AttachedObject._grabMoveComplete = false;
		AttachedObject._extinguishStarted = false;
	}
}
