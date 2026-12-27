using GhostEnums;
using QSB.Player;
using QSB.Utility;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace QSB.EchoesOfTheEye.Ghosts.Actions;

public class QSBGrabAction : QSBGhostAction
{
	private bool _playerIsGrabbed;
	private float _grabTime;
	private bool _grabAnimComplete;
	private PlayerInfo _grabbedPlayer;
	private int _grabAttempt;

	public override GhostAction.Name GetName()
	{
		return GhostAction.Name.Grab;
	}

	public override float CalculateUtility()
	{
		if (_data.interestedPlayer == null)
		{
			return -100f;
		}

		if (_playerIsGrabbed || _data.interestedPlayer.player.IsAttached || !_data.interestedPlayer.sensor.inContactWithPlayer)
		{
			return -100f;
		}

		return 100f;
	}

	public override bool IsInterruptible()
	{
		return false;
	}

	protected override void OnEnterAction()
	{
		_grabAttempt = 0;
		_grabbedPlayer = null;
		_playerIsGrabbed = false;
		_grabAnimComplete = false;
		_effects.SetMovementStyle(GhostEffects.MovementStyle.Chase);
		_effects.PlayGrabAnimation();
		_effects.AttachedObject.OnGrabComplete += OnGrabComplete;
		_controller.SetLanternConcealed(false, true);
		_controller.ChangeLanternFocus(0f, 2f);
		if (_data.previousAction != GhostAction.Name.Chase)
		{
			_effects.PlayVoiceAudioNear((_data.interestedPlayer.sensor.isPlayerVisible || PlayerData.GetReducedFrights()) ? AudioType.Ghost_Grab_Shout : AudioType.Ghost_Grab_Scream, 1f);
		}
	}

	protected override void OnExitAction()
	{
		ReleaseGrabbedPlayer();
		_effects.PlayDefaultAnimation();
		_playerIsGrabbed = false;
		_grabAnimComplete = false;
		_effects.AttachedObject.OnGrabComplete -= OnGrabComplete;
	}

	internal void ReleaseGrabbedPlayer()
	{
		if (_grabAttempt != 0)
		{
			var controller = _controller;
			var grab = controller != null ? controller.GetGrabController() : null;
			if (grab != null)
			{
				grab.ReleaseAttempt(_grabAttempt);
			}
			_grabAttempt = 0;
		}
		_grabbedPlayer = null;
	}

	public override bool Update_Action()
	{
		if (_grabbedPlayer != null && (!_grabbedPlayer.InDreamWorld || _grabbedPlayer.IsDeadOrAwaitingRespawn
			|| !QSBPlayerManager.PlayerList.Contains(_grabbedPlayer)))
		{
			return false;
		}

		if (_playerIsGrabbed)
		{
			var grab = _controller.GetGrabController();
			return !grab.Rejected && UnityEngine.Time.time - _grabTime < (grab.Confirmed ? 12f : 4f);
		}

		if (_data.interestedPlayer == null || _data.interestedPlayer.player.IsAttached) return false;
		if (_data.interestedPlayer.playerLocation.distanceXZ > 1.7f)
		{
			_controller.MoveToLocalPosition(_data.interestedPlayer.playerLocation.localPosition, MoveType.GRAB);
		}

		_controller.FaceLocalPosition(_data.interestedPlayer.playerLocation.localPosition, TurnSpeed.FASTEST);
		if (_sensors.CanGrabPlayer(_data.interestedPlayer))
		{
			GrabPlayer(_data.interestedPlayer);
		}
		else
		{
			DebugLog.DebugWrite($"can't grab player!" +
				$"\r\nIn Grab Distance:{_data.interestedPlayer.playerLocation.distanceXZ < 2f + _sensors.AttachedObject._grabDistanceBuff}" +
				$"\r\nIn Grab Angle:{_data.interestedPlayer.playerLocation.degreesToPositionXZ < 20f + _sensors.AttachedObject._grabAngleBuff}" +
				$"\r\nIn Grab Window:{_sensors.AttachedObject._animator.GetFloat("GrabWindow") > 0.5f}");
		}

		return _playerIsGrabbed || !_grabAnimComplete;
	}

	private void GrabPlayer(GhostPlayer player)
	{
		_grabbedPlayer = player.player;
		_playerIsGrabbed = true;
		_grabTime = UnityEngine.Time.time;
		_controller.StopMovingInstantly();
		_controller.StopFacing();
		_controller.SetLanternConcealed(true, false);
		var grab = _controller.GetGrabController();
		grab.GrabPlayer(1f, player);
		_grabAttempt = grab.CurrentAttempt;
	}

	private void OnGrabComplete()
	{
		_grabAnimComplete = true;
	}

	public bool isPlayerGrabbed()
	{
		return _playerIsGrabbed;
	}
}
