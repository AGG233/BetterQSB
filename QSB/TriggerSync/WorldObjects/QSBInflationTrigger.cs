using Cysharp.Threading.Tasks;
using QSB.Player;
using QSB.Player.Messages;
using QSB.Spectate;
using QSB.WorldSync;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using UnityEngine;

namespace QSB.TriggerSync.WorldObjects;

public partial class QSBInflationTrigger : QSBTrigger<CosmicInflationController>
{
	internal static QSBInflationTrigger Current { get; private set; }
	internal bool FinaleStarted => _phase != Phase.Idle;
	internal string SignalMessage { get; private set; }
	internal float MessageUntil { get; private set; }
	internal int WaitingFor { get; private set; }

	private readonly HashSet<PlayerInfo> _touched = new();
	private bool _localTouched;
	private bool _entrySent;

	protected override string CompareTag => "PlayerCameraDetector";

	public override UniTask Init(CancellationToken ct)
	{
		// Only an actual entry after formation counts. The generic trigger also
		// reports objects present at scene initialization, before the jam.
		AttachedObject.OnEntry -= TriggerOwner.OnEnterFogSphere;
		AttachedObject.OnEntry += OnSphereEntry;
		QSBPlayerManager.OnRemovePlayer += Exit;
		Current = this;
		PrepareAudio();
		return UniTask.CompletedTask;
	}

	public override void OnRemoval()
	{
		ReleasePerformance();
		QSBPlayerManager.OnRemovePlayer -= Exit;
		if (Current == this)
		{
			Current = null;
		}

		if (AttachedObject != null)
		{
			AttachedObject.OnEntry -= OnSphereEntry;
			if (TriggerOwner != null)
			{
				AttachedObject.OnEntry += TriggerOwner.OnEnterFogSphere;
			}
		}

		if (FinaleStarted)
		{
			foreach (var player in QSBPlayerManager.PlayerList)
			{
				player.SetSignalLost(false);
				if (!player.IsLocalPlayer)
				{
					player.SetVisible(true);
				}
			}
		}
	}

	private void OnSphereEntry(GameObject hit)
	{
		if (!_entrySent && TriggerOwner._state == CosmicInflationController.State.ReadyToCollapse
			&& hit.CompareTag(CompareTag))
		{
			_entrySent = true;
			AttachedObject.OnEntry -= OnSphereEntry;
			OnEnterEvent(hit);
		}
	}

	internal void Tick()
	{
		if (!QSBWorldSync.AllObjectsReady || TriggerOwner == null)
		{
			return;
		}

		var state = TriggerOwner._state;
		if (state != CosmicInflationController.State.Forming && state != CosmicInflationController.State.ReadyToCollapse)
		{
			return;
		}

		if (!UpdatePerformance()) return;
		if (!_entrySent && AttachedObject._trackedObjects != null)
		{
			// A detector may already be inside when the trigger is reactivated.
			var inside = AttachedObject._trackedObjects.FirstOrDefault(o => o != null && o.CompareTag(CompareTag));
			if (inside != null) OnSphereEntry(inside);
		}
		if (!_localTouched) return;

		// Membership can change even if the departing player never entered the
		// sphere. A stale occupant or a duplicate packet cannot stand in for them.
		var players = QSBPlayerManager.PlayerList;
		WaitingFor = players.Count(p => (_members == null || _members.Contains(p.PlayerId)) && !_touched.Contains(p));
		if (state == CosmicInflationController.State.ReadyToCollapse && WaitingFor == 0
			&& players.Any(p => p.IsLocalPlayer))
		{
			QSBPlayerManager.HideAllPlayers(0);
			StartCollapse();
		}
	}

	internal static bool Chinese => TextTranslation.Get()?.GetLanguage() == TextTranslation.Language.CHINESE_SIMPLE;

	protected override void OnEnter(PlayerInfo player)
	{
		// Remote touches can arrive while our own music is still playing.
		if (player == null || !QSBPlayerManager.PlayerList.Contains(player) || !_touched.Add(player))
		{
			return;
		}

		if (!player.IsLocalPlayer)
		{
			if (_localTouched)
			{
				player.SetVisible(false, .3f);
			}
			return;
		}

		_talking = null;
		_localTouched = true;
		AttachedObject.SetTriggerActivation(false);
		TriggerOwner._probeDestroyTrigger.SetTriggerActivation(false);

		var repelVolume = (WhiteHoleFluidVolume)TriggerOwner._repelVolume;
		repelVolume._flowSpeed = -repelVolume._flowSpeed;
		repelVolume._massiveFlowSpeed = -repelVolume._massiveFlowSpeed;
		repelVolume.SetVolumeActivation(true);

		if (player.ManualInvisible)
		{
			player.SetInvisible(false);
			PlayerInvisibilityMessage.Send(false);
		}
		foreach (var other in QSBPlayerManager.PlayerList)
		{
			other.SetSignalLost(false);
			if (!other.IsLocalPlayer)
			{
				// Bodies already inside the sphere would overlap the local camera.
				other.SetVisible(!_touched.Contains(other), .5f);
			}
		}

		ReticleController.Hide();
		Locator.GetFlashlight().TurnOff(false);
		Locator.GetPromptManager().SetPromptsVisible(false);
		OWInput.ChangeInputMode(InputMode.None);
	}

	private void StartCollapse()
	{
		var repelVolume = (WhiteHoleFluidVolume)TriggerOwner._repelVolume;
		repelVolume.SetVolumeActivation(false);

		TriggerOwner._state = CosmicInflationController.State.Collapsing;
		TriggerOwner._stateChangeTime = Time.time;
		TriggerOwner._collapseStartPos = TriggerOwner._possibilitySphereRoot.localPosition;
		AttachedObject.SetTriggerActivation(false);
		TriggerOwner._inflationLight.FadeTo(1f, 1f);
		TriggerOwner._possibilitySphereController.OnCollapse();
		if (TriggerOwner._campsiteController.GetUseAltPostCollapseSocket())
		{
			TriggerOwner._playerPostCollapseSocket = TriggerOwner._altPlayerPostCollapseSocket;
			TriggerOwner._altTravelerToHidePostCollapse.SetActive(false);
		}

		Locator.GetPlayerBody().SetPosition(TriggerOwner._playerPostCollapseSocket.position);
		Locator.GetPlayerBody().SetRotation(TriggerOwner._playerPostCollapseSocket.rotation);
		Locator.GetPlayerBody().SetVelocity(-TriggerOwner._playerPostCollapseSocket.forward);
		Locator.GetPlayerTransform().GetRequiredComponent<PlayerLockOnTargeting>().LockOn(TriggerOwner._possibilitySphereRoot, 2f);
		foreach (var particles in TriggerOwner._smokeSphereParticles)
		{
			particles.Stop();
		}
	}
}
