using Mirror;
using QSB.Companion;
using QSB.ClientServerStateSync;
using UnityEngine.InputSystem;
using QSB.EyeOfTheUniverse.MultiplayerFinale;
using QSB.HelmetRadio;
using QSB.Player;
using QSB.Spectate;
using QSB.TravelJournal;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
#pragma warning disable CS0162 // The performance switch is a compile-time constant.

namespace QSB.TriggerSync.WorldObjects;

internal struct RecitalRequest : NetworkMessage
{
	public uint Round;
	public RecitalAction Action;
	public int Value;
}

internal struct RecitalState : NetworkMessage
{
	public uint Round;
	public uint[] Members, Musicians, Finished, Ready;
	public int[] Instruments;
	public RecitalStage Stage;
	public double StartAt, Countdown;
	public float Duration;
}

internal struct PlayedNote : NetworkMessage
{
	public uint Round, Player;
	public int Key;
}

public partial class QSBInflationTrigger
{
	private enum Phase { Idle, Jam, Confirm, Choose, Guide, TakeSeat, Mode, Manual, Replay, Free, Together, Collapse }
	private Phase _phase;
	private static uint _nextRound;
	private RecitalState _state;
	private static uint Me => CompanionSession.LocalId;
	private Recital _server;
	private TravelerEyeController[] _travelers;
	private readonly Dictionary<uint, double> _lastNote = new();
	private readonly Dictionary<uint, double> _lastSync = new();
	private double _retryAt;
	private double _waitingSince = -1;
	private bool _reminded;
	private string _waitingNames;
	private double _nextRepublish;
	private float _since, _jamDuration;
	private bool _concertStarted;
	private ScreenPrompt _confirmInteractPrompt, _confirmStatusPrompt;
	private bool _confirmPromptsRegistered, _confirmNearSphere;
	private double _confirmRetryAt, _confirmRequestAt;
	private FinaleCompanionRenderer _companionRenderer;

	internal bool CapturesInput => EnablePlayerPerformance && (_phase is Phase.Guide or Phase.TakeSeat
		or Phase.Mode or Phase.Manual or Phase.Replay or Phase.Free) && !PlayerState.InConversation();
	internal bool CanJoin => _server != null && _server.Stage != RecitalStage.Collapse;
	internal bool Cinematic => _phase == Phase.Collapse;
	internal bool CanReadJournal => (_phase is Phase.Confirm or Phase.Choose or Phase.Together)
		&& _state.Stage != RecitalStage.Collapse && _state.Countdown == 0;
	internal float VoiceGain => Cinematic
		? Mathf.Lerp(1f, .65f, Mathf.Clamp01((Time.unscaledTime - _since) / 7f))
		: Playing ? .8f : 1f;
	internal bool Transition => _phase == Phase.TakeSeat;
	internal bool Playing => EnablePlayerPerformance && _phase is Phase.Manual or Phase.Replay or Phase.Free;
	internal bool CanContact(uint a, uint b) => true;
	internal bool Voted => IsReadyToDepart(Me);
	internal bool IsReadyToDepart(uint id) => _state.Ready != null && Array.IndexOf(_state.Ready, id) >= 0;
	internal float CountdownProgress => _state.Countdown == 0 ? 0f
		: Mathf.Clamp01(1f - (float)((_state.Countdown - NetworkTime.time) / Recital.CountdownSeconds));
	internal float RosterOpacity => _state.Stage != RecitalStage.Collapse ? 1f
		: Mathf.Clamp01((float)((_state.StartAt - NetworkTime.time) / Recital.CollapseDelay));
	private static int Instrument(TravelerEyeController t) => (int)t._signal.GetName() + 1;
	private TravelerEyeController Find(int instrument) => _travelers?.FirstOrDefault(t => t != null && Instrument(t) == instrument);
	private int Choice(uint player)
	{
		var index = _state.Musicians == null ? -1 : Array.IndexOf(_state.Musicians, player);
		return index >= 0 ? _state.Instruments[index] : 0;
	}

	public static void Register()
	{
		if (NetworkServer.active)
			_admission.Clear();
		QSBPlayerManager.OnRemovePlayer -= OnPlayerRemoved;
		QSBPlayerManager.OnRemovePlayer += OnPlayerRemoved;
		if (NetworkServer.active)
		{
			NetworkServer.UnregisterHandler<RecitalRequest>();
			NetworkServer.RegisterHandler<RecitalRequest>((conn, request) =>
			{
				if (conn.identity != null) Current?.Receive(conn, conn.identity.netId, request);
			});
		}
		NetworkClient.UnregisterHandler<RecitalState>();
		NetworkClient.RegisterHandler<RecitalState>(state =>
		{
			if (state.Round == 0)
			{
				// Record rejection even while the Eye scene is still loading (Current == null).
				CampfireArrival.Admission.Reject();
				return;
			}
			Current?.Apply(state);
		});
		if (EnablePlayerPerformance)
		{
			NetworkClient.UnregisterHandler<PlayedNote>();
			NetworkClient.RegisterHandler<PlayedNote>(note => Current?.Hear(note));
		}
	}

	private void Request(RecitalAction action, int value = 0) =>
		NetworkClient.Send(new RecitalRequest { Round = _state.Round, Action = action, Value = value });

	private void Receive(NetworkConnectionToClient conn, uint id, RecitalRequest request)
	{
		if (_server == null) return;
		var now = NetworkTime.time;
		if (request.Action == RecitalAction.Sync)
		{
			// Throttle every Sync request per connection to avoid broadcast amplification,
			// and reply only to the requester with the latest snapshot.
			if (_lastSync.TryGetValue(id, out var last) && now - last < .5) return;
			_lastSync[id] = now;
			FlushExpiredAdmissions();
			conn?.Send(BuildState());
			return;
		}
		if (request.Round != _server.Round || !_server.Members.Contains(id)) return;
		if (!EnablePlayerPerformance && (request.Action is RecitalAction.Select or RecitalAction.Release
			or RecitalAction.Finish or RecitalAction.Note)) return;
		if (request.Action == RecitalAction.Note)
		{
			if (_server.Stage is not (RecitalStage.Playing or RecitalStage.Concert) || !_server.Seats.ContainsKey(id)
				|| request.Value < AutoExcerpt || request.Value >= Keys.Length
				|| (request.Value == AutoExcerpt && (_server.Stage != RecitalStage.Playing || _server.Finished.Contains(id))) || (_lastNote.TryGetValue(id, out var sent) && now - sent < .035)) return;
			_lastNote[id] = now;
			NetworkServer.SendToAll(new PlayedNote { Round = request.Round, Player = id, Key = request.Value });
			return;
		}
		if (request.Action == RecitalAction.Select && Find(request.Value) == null) return;
		if (_server.Accept(request.Round, id, request.Action, request.Value, now)) Publish();
	}

	private void FlushExpiredAdmissions()
	{
		var expired = _server?.TakeExpiredPending();
		if (expired == null) return;
		for (var i = 0; i < expired.Count; i++)
		{
			var id = expired[i];
			_admission.Forget(id);
			foreach (var pair in NetworkServer.connections)
			{
				var conn = pair.Value;
				if (conn?.identity != null && conn.identity.netId == id)
				{
					// Round == 0 explicitly withdraws any previously sent JoinCampfire decision.
					conn.Send(new RecitalState { Round = 0 });
					break;
				}
			}
		}
	}

	private RecitalState BuildState()
	{
		var ids = _server.Seats.Keys.OrderBy(id => id).ToArray();
		return new RecitalState
		{
			Round = _server.Round, Members = _server.Members.OrderBy(id => id).ToArray(),
			Musicians = ids, Instruments = ids.Select(id => _server.Seats[id]).ToArray(),
			Ready = _server.Ready.ToArray(), Finished = _server.Finished.ToArray(),
			Stage = _server.Stage, StartAt = _server.StartAt, Countdown = _server.Countdown, Duration = _jamDuration
		};
	}

	private void Publish()
	{
		FlushExpiredAdmissions();
		_server.ClearPendingCleanup();
		NetworkServer.SendToAll(BuildState());
	}

	private void Apply(RecitalState state)
	{
		if (state.Members == null || state.Musicians == null || state.Instruments == null
			|| state.Ready == null || state.Finished == null || (_state.Round != 0 && state.Round != _state.Round)
			|| (state.Stage != RecitalStage.Collapse && !state.Members.Contains(Me)) || state.Instruments.Length != state.Musicians.Length) return;
		if (_state.Stage == RecitalStage.Collapse && state.Stage != RecitalStage.Collapse) return;
		if (EnablePlayerPerformance && _travelers == null) return;
		_state = state;
		CampfireArrival.Admission.Accept();
		if (!EnablePlayerPerformance)
		{
			UpdateWaiting(state);
			return;
		}
		_selected = Find(Choice(Me));
		if (state.Stage == RecitalStage.Choosing && _seated)
		{
			RestoreTravelers();
			Change(Phase.Choose);
		}
		UpdateWaiting(state);
		if (state.Stage == RecitalStage.Playing && _phase is Phase.Choose or Phase.Guide)
		{
			_releaseSince = -1;
			_invitation = null;
			if (!state.Musicians.Contains(Me)) { HideTravelers(); Change(Phase.Together); }
			else Change(Phase.TakeSeat);
		}
		if (state.Stage == RecitalStage.Concert && !_concertStarted)
		{
			_concertStarted = true;
			HideTravelers();
			StartConcert();
			Change(Phase.Together);
		}
		if (state.Countdown > 0 && _phase is Phase.Free or Phase.Guide)
			Change(state.Stage == RecitalStage.Choosing ? Phase.Choose : Phase.Together);
	}

	private void UpdateWaiting(RecitalState state)
	{
		var waiting = state.Members.Except(state.Ready).ToArray();
		var names = string.Join(", ", QSBPlayerManager.PlayerList
			.Where(p => waiting.Contains(p.PlayerId)).Select(p => SpectateManager.GetDisplayName(p)));
		if (state.Ready.Length == 0 || waiting.Length == 0 || state.Stage == RecitalStage.Collapse)
		{
			_waitingSince = -1;
			_reminded = false;
		}
		else if (_waitingSince < 0 || names != _waitingNames)
		{
			_waitingSince = NetworkTime.time;
			_reminded = false;
		}
		_waitingNames = names;
		WaitingFor = Voted && state.Stage != RecitalStage.Collapse && state.Countdown == 0
			? Mathf.Max(0, state.Members.Length - state.Ready.Length) : 0;
	}

	private void Change(Phase phase)
	{
		_phase = phase;
		_since = Time.unscaledTime;
	}

	private void BeginChoices()
	{
		CampfireArrival.Admission.FinishPlacement();
		var c = TriggerOwner;
		if (EnablePlayerPerformance)
		{
			_props.Discover();
			_travelers = c._travelers.Where(t => t != null && t.gameObject.activeInHierarchy && t._signal != null).ToArray();
			_jamDuration = c._finishFormationTime > c._startFormationTime
				? c._finishFormationTime + 4f - _jamStart : c._travelerFinaleSource.clip?.length ?? 0;
			if (_track == null) PrepareTrack(_travelers.FirstOrDefault(t => t._signal.GetName() == SignalName.Traveler_Esker)?._signal.GetOWAudioSource()?.clip);
			Change(Phase.Choose);
		}
		else
		{
			_travelers = null;
			_props.Reset();
			Change(Phase.Confirm);
		}
		if (NetworkServer.active) _server = new Recital(++_nextRound, EnablePlayerPerformance);
	}

	private float _jamStart;
	private readonly List<uint> _live = new();
	private static readonly FinaleAdmissionLedger _admission = new();

	internal static void RecordAdmission(uint playerId, bool joinCampfire)
	{
		if (playerId == 0) return;
		_admission.Record(playerId, joinCampfire);
		if (joinCampfire) Current?.ReserveArrival(playerId);
	}

	internal static bool JoinCampfireFor(uint playerId) =>
		_admission.Decide(playerId, Current?.CanJoin == true);

	internal static void ResetAdmissions() => _admission.Clear();

	private static void OnPlayerRemoved(PlayerInfo player)
	{
		if (player == null) return;
		var id = player.PlayerId;
		_admission.Forget(id);
		var current = Current;
		if (current == null) return;
		current._lastSync.Remove(id);
		current._lastNote.Remove(id);
		if (current._server != null && current._server.Remove(id, NetworkTime.time))
			current.Publish();
	}

	private void ReserveArrival(uint playerId)
	{
		if (_server == null) return;
		if (_server.Reserve(playerId, NetworkTime.time)) Publish();
	}

	private void UpdatePerformance()
	{
		if (EnablePlayerPerformance) TickMusic();
		var now = NetworkTime.time;
		var c = TriggerOwner;
		if (_phase == Phase.Idle)
		{
			ClearMemorial();
			SpectateManager.Instance?.StopSpectating();
			_jamStart = c._stateChangeTime;
			Change(Phase.Jam);
		}
		if (_phase == Phase.Jam)
		{
			if (c._state != CosmicInflationController.State.ReadyToCollapse) return;
			// Let the installed finale music finish before free interaction starts.
			if (c._finishFormationTime > c._startFormationTime && Time.time < c._finishFormationTime + 4f) return;
			BeginChoices();
		}
		if (_server != null)
		{
			_live.Clear();
			foreach (var player in QSBPlayerManager.PlayerList)
			{
				// Only a client that reached this interaction can cast a vote.
				// Its first sync request also serves as the arrival handshake.
				if (!player.IsReady || player.State != ClientState.AliveInEye || player.IsDeadOrAwaitingRespawn) continue;
				if (player.IsLocalPlayer || _lastSync.ContainsKey(player.PlayerId)) _live.Add(player.PlayerId);
			}
			if (_server.UpdateMembers(_live, now) || _server.Commit(now)) Publish();
		}
		if (_state.Stage != RecitalStage.Collapse && now >= _retryAt && !NetworkServer.active && CampfireArrival.Admission.TrySync())
		{
			Request(RecitalAction.Sync);
			_retryAt = now + (_state.Round == 0 ? 1 : 10);
		}
		if (_state.Stage == RecitalStage.Collapse && now >= _state.StartAt)
		{
			StartCollapse();
			return;
		}
		if (_phase == Phase.Confirm) UpdateConfirm();
		else UpdateInteraction();
	}

	private void EnsureConfirmPrompts()
	{
		if (_confirmPromptsRegistered) return;
		var manager = Locator.GetPromptManager();
		if (manager == null) return;
		_confirmInteractPrompt ??= new ScreenPrompt(InputLibrary.interact, "");
		_confirmStatusPrompt ??= new ScreenPrompt("");
		manager.AddScreenPrompt(_confirmInteractPrompt, PromptPosition.Center, false);
		manager.AddScreenPrompt(_confirmStatusPrompt, PromptPosition.BottomCenter, false);
		_confirmPromptsRegistered = true;
	}

	private void HideConfirmPrompts()
	{
		if (_confirmInteractPrompt != null) _confirmInteractPrompt.SetVisibility(false);
		if (_confirmStatusPrompt != null) _confirmStatusPrompt.SetVisibility(false);
	}

	private void UnregisterConfirmPrompts()
	{
		HideConfirmPrompts();
		if (!_confirmPromptsRegistered)
		{
			return;
		}
		var manager = Locator.GetPromptManager();
		if (manager != null)
		{
			if (_confirmInteractPrompt != null) manager.RemoveScreenPrompt(_confirmInteractPrompt);
			if (_confirmStatusPrompt != null) manager.RemoveScreenPrompt(_confirmStatusPrompt);
		}
		_confirmPromptsRegistered = false;
	}

	private void UpdateConfirm()
	{
		if (_state.Round == 0 || _state.Members == null || _state.Ready == null || !_state.Members.Contains(Me)
			|| _state.Stage == RecitalStage.Collapse)
		{
			HideConfirmPrompts();
			return;
		}
		EnsureConfirmPrompts();
		var now = NetworkTime.time;
		var camera = Locator.GetPlayerCamera();
		var sphere = TriggerOwner?._possibilitySphereRoot;
		if (camera == null || sphere == null)
		{
			HideConfirmPrompts();
			return;
		}
		var delta = sphere.position - camera.transform.position;
		var up = TriggerOwner.transform.up;
		var horizontal = Vector3.ProjectOnPlane(delta, up).sqrMagnitude;
		_confirmNearSphere = horizontal <= 12.25f && delta.sqrMagnitude < 64f
			&& (delta.sqrMagnitude < .7f || Vector3.Dot(camera.transform.forward, delta.normalized) > .78f);
		var inConversation = PlayerState.InConversation();
		var modal = TravelJournalManager.IsOpen || HelmetRadioManager.MenuOpen;
		if (Voted && (horizontal > 25f || delta.sqrMagnitude > 100f || inConversation) && now >= _confirmRetryAt)
		{
			_confirmRetryAt = now + .5;
			Request(RecitalAction.Cancel);
		}
		var interacting = Application.isFocused && !OWTime.IsPaused() && !inConversation && !modal
			&& OWInput.GetInputMode() == InputMode.Character && !OWInput.IsChangePending();
		var waitingTime = _waitingSince < 0 ? 0 : now - _waitingSince;
		if (waitingTime >= 60 && !Voted && !_reminded && interacting)
		{
			_reminded = true;
			PlayerStatusHUD.Notify(Chinese ? "同伴正在等待你触碰新的宇宙" : "Your companions are waiting at the new universe");
		}
		var canResync = NetworkServer.active && waitingTime >= 180 && interacting;
		if (canResync && now >= _nextRepublish && Keyboard.current?.f5Key.wasPressedThisFrame == true)
		{
			_nextRepublish = now + 2;
			Publish();
			new QSB.Player.Messages.RequestStateResyncMessage().ForceSend();
		}
		if (_confirmPromptsRegistered)
		{
			var showInteract = interacting && _confirmNearSphere;
			if (_confirmInteractPrompt != null)
			{
				if (showInteract)
				{
					_confirmInteractPrompt.SetText(Voted
						? (Chinese ? "取消等待" : "Cancel")
						: (Chinese ? "触碰新的宇宙" : "Touch the new universe"));
					_confirmInteractPrompt.SetVisibility(true);
				}
				else
				{
					_confirmInteractPrompt.SetVisibility(false);
				}
			}
			var counting = _state.Countdown > now && Application.isFocused && !inConversation;
			if (_confirmStatusPrompt != null)
			{
				if (counting)
				{
					var left = Mathf.Max(0, Mathf.CeilToInt((float)(_state.Countdown - now)));
					_confirmStatusPrompt.SetText(Chinese ? $"准备出发  {left}" : $"Ready to depart  {left}");
					_confirmStatusPrompt.SetVisibility(true);
				}
				else if (interacting && (canResync || (Voted && waitingTime >= 60)))
				{
					var hint = canResync ? (Chinese ? "   [F5] 重新同步" : "   [F5] Resync") : "";
					_confirmStatusPrompt.SetText((Chinese ? "等待 " : "Waiting for ") + _waitingNames + hint);
					_confirmStatusPrompt.SetVisibility(true);
				}
				else
				{
					_confirmStatusPrompt.SetVisibility(false);
				}
			}
		}
		if (!interacting || !_confirmNearSphere || now < _confirmRequestAt
			|| !OWInput.IsNewlyPressed(InputLibrary.interact, InputMode.Character))
		{
			return;
		}
		_confirmRequestAt = now + .25;
		Request(Voted ? RecitalAction.Cancel : RecitalAction.Ready);
	}
}
