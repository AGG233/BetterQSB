using QSB.EchoesOfTheEye.DreamLantern.WorldObjects;
using QSB.EchoesOfTheEye.DreamWorld.Messages;
using QSB.EchoesOfTheEye.Ghosts.WorldObjects;
using QSB.Messaging;
using QSB.Player.Messages;
using QSB.PlayerBodySetup.Remote;
using QSB.Utility;
using QSB.WorldSync;

namespace QSB.Player;

public partial class PlayerInfo
{
	private int _dreamRevision;
	private int _dreamRetries;
	private bool _inDreamWorld;

	// The camera can change immediately. Ghosts must wait for a usable lantern.
	internal bool CameraInDreamWorld { get; private set; }

	public bool InDreamWorld
	{
		get => _inDreamWorld;
		set
		{
			_dreamRevision++;
			_dreamRetries = 0;
			CameraInDreamWorld = _inDreamWorld = value;
		}
	}

	public QSBDreamLanternItem AssignedSimulationLantern { get; set; }

	internal DreamLanternController ActiveDreamLantern => InDreamWorld && AssignedSimulationLantern?.AttachedObject != null
		? AssignedSimulationLantern.AttachedObject.GetLanternController()
		: null;

	internal void RestoreRemoteDream(int lanternId, DreamSleepPose pose, bool animate)
	{
		var scene = QSBSceneManager.SceneRevision;
		var revision = ++_dreamRevision;
		CameraInDreamWorld = true;
		bool Stale() => scene != QSBSceneManager.SceneRevision
			|| revision != _dreamRevision || TransformSync == null
			|| !QSBPlayerManager.PlayerList.Contains(this);

		// A transient missing world object or an incomplete pose can survive
		// the first resync. Back off and bound retries for a mismatched world.
		void Retry()
		{
			if (_dreamRetries >= 3)
			{
				// Never leave an unresolved sleeper marked as "camera is in the
				// dream world": spectating and sun overrides trust that flag.
				CameraInDreamWorld = _inDreamWorld;
				return;
			}

			var delay = 30 << (2 * _dreamRetries);
			Delay.RunFramesLater(delay, () =>
			{
				if (!Stale())
				{
					_dreamRetries++;
					QSBMessageManager.Send(new RequestStateResyncMessage { To = PlayerId });
				}
			});
		}

		Delay.RunWhen(() => Stale() || (QSBWorldSync.AllObjectsReady && Body != null), () =>
		{
			if (Stale())
			{
				return;
			}

			var lantern = lanternId >= 0 ? lanternId.GetWorldObject<QSBDreamLanternItem>() : null;
			if (lantern?.AttachedObject == null || lantern.AttachedObject.GetLanternController() == null)
			{
				// Never expose an unresolved or previous lantern to ghost AI.
				SetRemoteLantern(null);
				Retry();
				return;
			}

			var entering = !InDreamWorld;
			SetRemoteLantern(lantern);
			if (DreamWorldFakePlayer.Restore(this, pose))
			{
				_dreamRetries = 0;
			}
			else
			{
				Retry();
			}

			if (entering && animate && Visible && DreamWorldSpawnAnimator != null)
			{
				SetVisible(false);
				SetVisible(true, DreamWorldSpawnAnimator.DREAMWORLD_SPAWN_TIME);
				DreamWorldSpawnAnimator.StartSpawnEffect();
			}
		});
	}

	internal void ExitRemoteDream()
	{
		_dreamRevision++;
		_dreamRetries = 0;
		CameraInDreamWorld = false;
		SetRemoteLantern(null);
		DreamWorldFakePlayer.Destroy(this);
	}

	private void SetRemoteLantern(QSBDreamLanternItem lantern)
	{
		var wasInside = _inDreamWorld;
		AssignedSimulationLantern = lantern;
		_inDreamWorld = lantern != null;
		if (wasInside == _inDreamWorld || !QSBWorldSync.AllObjectsReady)
		{
			return;
		}

		foreach (var ghost in QSBWorldSync.GetWorldObjects<QSBGhostBrain>())
		{
			if (!QSBCore.IsHost)
			{
				if (!_inDreamWorld)
				{
					ghost._data.OnPlayerExitDreamWorld(this);
				}
				continue;
			}

			if (_inDreamWorld)
			{
				ghost.OnEnterDreamWorld(this);
			}
			else
			{
				ghost.OnExitDreamWorld(this);
			}
			ghost.GetEffects().OnSectorOccupantsUpdated();
		}
	}
}
