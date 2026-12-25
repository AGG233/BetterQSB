using Mirror;
using QSB.Companion;
using QSB.EyeOfTheUniverse.MultiplayerFinale;
using QSB.HUD;
using QSB.Player;
using QSB.Player.Messages;
using QSB.Spectate;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace QSB.TriggerSync.WorldObjects;

internal struct RecitalRequest : NetworkMessage
{
	public uint Round;
	public bool Completed;
	public int Instrument;
}

internal struct RecitalState : NetworkMessage
{
	public uint Round;
	public uint[] Members;
	public uint[] Finished;
	public int Parts;
	public bool Restore;
}

public partial class QSBInflationTrigger
{
	private const float RoundStallSeconds = 180f;

	private enum Phase { Idle, Jam, Tail, Choose, Guide, TakeSeat, Mode, Manual, Replay, Waiting, Return, Growing, Together }
	private Phase _phase;
	private static uint _nextRound;
	private uint _round;
	private uint[] _members;
	private int _parts;
	private readonly HashSet<uint> _finished = new();
	private readonly HashSet<uint> _arrived = new();
	private Recital _server;
	private TravelerEyeController[] _travelers;
	private float _since;
	private bool _restore;
	private float _nextArrival;
	private bool _deferred;
	private float _roundDeadline;
	internal bool HideSphere => _phase < Phase.Growing && TriggerOwner._state == CosmicInflationController.State.Forming;
	internal bool CapturesInput => _phase is Phase.Guide or Phase.TakeSeat or Phase.Mode or Phase.Manual
		or Phase.Replay or Phase.Waiting or Phase.Return || _talking != null;
	private static uint Me => CompanionSession.LocalId;

	public static void Register()
	{
		if (NetworkServer.active)
			NetworkServer.RegisterHandler<RecitalRequest>((conn, request) =>
			{
				if (conn.identity != null) Current?.Receive(conn.identity.netId, request);
			});
		NetworkClient.RegisterHandler<RecitalState>(state => Current?.Apply(state));
	}

	private void Receive(uint id, RecitalRequest request)
	{
		if (!QSBPlayerManager.PlayerExists(id)) return;
		if (request.Round == 0)
		{
			if (!_arrived.Add(id) && _server != null) Publish();
			return;
		}
		if (_server == null || !_arrived.Contains(id)) return;
		if (!request.Completed)
		{
			// The instrument list is built from local scene objects. Selecting by a
			// client-local index used to be rejected here without any response, which
			// left the client waiting forever when the two scene views disagreed.
			if (_server.Select(request.Round, id)) TouchRound();
			return;
		}
		// A client that auto-finishes without selecting, or whose select must be
		// retried, is still a connected member and must be able to complete.
		_server.Select(request.Round, id);
		if (_server.Finish(request.Round, id))
		{
			TouchRound();
			Publish();
		}
	}

	private void TouchRound() => _roundDeadline = Time.time + RoundStallSeconds;

	private void Publish()
	{
		var restore = _server.AllBack(QSBPlayerManager.PlayerList.Select(p => p.PlayerId));
		NetworkServer.SendToAll(new RecitalState
		{
			Round = _server.Round, Members = _server.Members, Finished = _server.Finished.ToArray(), Parts = _server.Parts, Restore = restore
		});
	}

	private void Apply(RecitalState state)
	{
		if (state.Round == 0 || (_round != 0 && _round != state.Round) || !state.Members.Contains(Me)) return;
		_round = state.Round;
		_members = state.Members;
		_parts = state.Parts;
		_finished.UnionWith(state.Finished);
		_restore |= state.Restore;
	}

	private void Change(Phase phase)
	{
		_phase = phase;
		_since = Time.time;
	}

	internal bool CanContact(uint a, uint b) => _phase < Phase.Choose || _phase >= Phase.Return
		|| Recital.Linked(_finished, a, b);

	internal bool DeferFormation()
	{
		if (TriggerOwner._state != CosmicInflationController.State.Forming) return false;
		_deferred = true;
		Change(Phase.Tail);
		return true;
	}

	private void StartRecital()
	{
		var c = TriggerOwner;
		_travelers = c._travelers.Where(t => t != null && t.gameObject.activeInHierarchy && t._signal != null).ToArray();
		if (_track == null)
		{
			var esker = _travelers.FirstOrDefault(t => t._signal.GetName() == SignalName.Traveler_Esker);
			if (esker != null) PrepareTrack(esker._signal.GetOWAudioSource()?.clip);
		}
		foreach (var traveler in _travelers)
		{
			traveler.OnStopCosmicJamSession();
			traveler._dialogueTree.GetComponent<InteractReceiver>().DisableInteraction();
		}
		c._campfire.SetState(Campfire.State.UNLIT);
		c._campfire.SetInteractionEnabled(false);
		c._repelVolume.SetVolumeActivation(false);
		Change(Phase.Choose);
		var me = QSBPlayerManager.LocalPlayer;
		if (me.ManualInvisible)
		{
			me.SetInvisible(false);
			PlayerInvisibilityMessage.Send(false);
		}
		me.SetSignalLost(true);
		QSBInvisibility.ForceFlashlightOff();
		var clip = Locator.GetAudioManager().GetSingleAudioClip(AudioType.ToolScopeStatic);
		if (clip != null) _voice.PlayOneShot(clip, .25f);
		_nextArrival = 0;
	}

	private void RefreshPeers()
	{
		foreach (var p in QSBPlayerManager.PlayerList)
		{
			if (p.IsLocalPlayer) continue;
			var lost = !CanContact(Me, p.PlayerId);
			if (p.HUDBox != null && p.HUDBox.gameObject.activeSelf == lost)
				p.HUDBox.gameObject.SetActive(!lost);
			if (p.SignalLost == lost) continue;
			p.SetSignalLost(lost);
			var text = lost
				? (Chinese ? $"{p.Name} 已离开游戏" : $"{p.Name} left!")
				: (Chinese ? $"{p.Name} 加入了游戏！" : $"{p.Name} joined!");
			SignalMessage = text;
			MessageUntil = Time.time + 3;
			if (MultiplayerHUDManager.Instance != null)
				MultiplayerHUDManager.Instance.WriteSystemMessage(text, lost ? Color.yellow : Color.green);
		}
		if (_finished.Contains(Me) && QSBPlayerManager.LocalPlayer.SignalLost)
			QSBPlayerManager.LocalPlayer.SetSignalLost(false);
	}

	private bool UpdatePerformance()
	{
		var c = TriggerOwner;
		if (_phase == Phase.Idle && c._state == CosmicInflationController.State.ReadyToCollapse)
			Change(Phase.Together); // vanilla post-jam checkpoint
		if (_phase == Phase.Idle)
		{
			SpectateManager.Instance?.StopSpectating();
			Change(Phase.Jam);
		}
		if (_phase == Phase.Tail && _deferred && (!c._travelerFinaleSource.isPlaying || Time.time > c._finishFormationTime + 6f))
			StartRecital();
		if (_phase < Phase.Choose) return false;
		if (_phase < Phase.Return)
		{
			if (_members == null && Time.unscaledTime >= _nextArrival)
			{
				NetworkClient.Send(new RecitalRequest());
				_nextArrival = Time.unscaledTime + 2f;
			}
			if (NetworkServer.active && _server == null && QSBPlayerManager.PlayerList.All(p => _arrived.Contains(p.PlayerId)))
			{
				_server = new Recital(++_nextRound, QSBPlayerManager.PlayerList.Select(p => p.PlayerId), _travelers.Length);
				TouchRound();
				Publish();
			}
			if (NetworkServer.active && !_restore && _server != null
				&& _server.AllBack(QSBPlayerManager.PlayerList.Select(p => p.PlayerId))) Publish();
			if (NetworkServer.active && !_restore && _server != null && Time.time >= _roundDeadline
				&& _server.Abandon(_server.Round, QSBPlayerManager.PlayerList.Select(p => p.PlayerId)))
			{
				TouchRound();
				Publish();
			}
			RefreshPeers();
			if (_restore) Change(Phase.Return);
		}
		UpdateInteraction();
		if (_phase == Phase.Growing)
		{
			var amount = Mathf.SmoothStep(0f, 1f, (Time.time - _since) / 8f);
			c._possibilitySphereRoot.localScale = Vector3.one * amount;
			if (amount >= 1f)
			{
				Change(Phase.Together);
				DialogueConditionManager.SharedInstance.SetConditionState("JamSessionIsOver", true);
				c._state = CosmicInflationController.State.ReadyToCollapse;
				c._stateChangeTime = Time.time;
				c._possibilitySphereController.Activate();
				c._smokeSphereTrigger.SetTriggerActivation(true);
				c._probeDestroyTrigger.SetTriggerActivation(true);
				foreach (var particle in c._smokeSphereParticles) particle.Play();
				foreach (var stream in c._smokeStreamRenderers) stream.SetActivation(false);
			}
		}
		return _phase == Phase.Together;
	}
}
