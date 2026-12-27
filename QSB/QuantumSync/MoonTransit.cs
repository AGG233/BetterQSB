using QSB.Messaging;
using QSB.Player;
using QSB.QuantumSync.Messages;
using QSB.QuantumSync.Patches.Common;
using QSB.QuantumSync.Patches.Server;
using QSB.QuantumSync.WorldObjects;
using QSB.ShipSync;
using QSB.WorldSync;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace QSB.QuantumSync;

// One coordinator per moon. Only the host decides whether to move the moon.
// A player's local fog test is a request, never a remote collapse.
internal sealed class MoonTransit
{
	private static MoonTransit _current;
	private readonly QuantumMoon _moon;
	private readonly int _scene = QSBSceneManager.SceneRevision;
	private readonly Dictionary<uint, uint> _lastRequest = new();
	private readonly Dictionary<uint, float> _departures = new();
	private uint _request, _decision, _applied;
	private float _retryAt, _fogExitRetryAt, _nextCollapse;
	private bool _received, _needsCollapse, _fogExitPending;
	private uint _fogExitRevision;

	internal uint Revision { get; private set; }
	internal uint PivotPlayer { get; set; }
	internal uint Entering { get; private set; }
	internal uint Exiting { get; set; }

	private MoonTransit(QuantumMoon moon) => _moon = moon;

	internal static MoonTransit For(QuantumMoon moon)
	{
		if (_current == null || _current._scene != QSBSceneManager.SceneRevision || _current._moon != moon)
			_current = new MoonTransit(moon);
		return _current;
	}

	internal void Advance()
	{
		Revision++;
		_departures.Clear();
		_needsCollapse = false;
		_fogExitPending = false;
	}

	internal bool Accept(uint revision)
	{
		if (_received && revision <= Revision) return false;
		_received = true;
		Revision = revision;
		_retryAt = 0;
		if (_fogExitPending && _fogExitRevision != revision)
		{
			_fogExitRevision = revision;
			_fogExitRetryAt = 0;
			_fogExitAttempts = 0;
		}
		return true;
	}

	internal void Request(bool entering, bool ship)
	{
		if (Time.unscaledTime < _retryAt || QSBPlayerManager.LocalPlayer.IsDeadOrAwaitingRespawn) return;
		_retryAt = Time.unscaledTime + .5f;
		var revision = QSBCore.IsHost || _received ? Revision : uint.MaxValue;
		if (QSBCore.IsHost) Handle(QSBPlayerManager.LocalPlayerId, ++_request, revision, entering, ship);
		else new MoonVortexExitMessage(++_request, revision, entering, ship).Send();
	}

	private const int MaxFogExitAttempts = 6;
	private int _fogExitAttempts;

	internal void RequestFogExit()
	{
		_fogExitPending = true;
		_fogExitRevision = Revision;
		_fogExitAttempts = 0;
		_fogExitRetryAt = 0;
		SendFogExit();
	}

	internal void TickFogExit()
	{
		if (!_fogExitPending) return;
		if (_moon._isPlayerInside || QSBPlayerManager.LocalPlayer.IsDeadOrAwaitingRespawn)
		{
			_fogExitPending = false;
			return;
		}
		SendFogExit();
	}

	private void SendFogExit()
	{
		if (Time.unscaledTime < _fogExitRetryAt || QSBPlayerManager.LocalPlayer.IsDeadOrAwaitingRespawn) return;
		_fogExitAttempts++;
		var delay = _fogExitAttempts <= MaxFogExitAttempts
			? Mathf.Min(2f, 0.5f * _fogExitAttempts)
			: 4f;
		_fogExitRetryAt = Time.unscaledTime + delay;
		var revision = QSBCore.IsHost || _received ? Revision : uint.MaxValue;
		if (QSBCore.IsHost) HandleFogExit(QSBPlayerManager.LocalPlayerId, ++_request, revision);
		else new MoonFogExitMessage(++_request, revision).Send();
	}

	internal void HandleFogExit(uint id, uint request, uint revision)
	{
		var player = QSBPlayerManager.PlayerList.FirstOrDefault(p => p.PlayerId == id);
		if (!QSBCore.IsHost || player == null || player.IsDeadOrAwaitingRespawn || !player.IsReady
			|| (_lastRequest.TryGetValue(id, out var last) && request <= last)) return;
		_lastRequest[id] = request;
		if (revision != Revision)
		{
			_moon.GetWorldObject<QSBQuantumMoon>()?.SendInitialState(id);
			return;
		}
		if (_moon._stateIndex == 5) return;
		if (player.CameraBody == null
			|| QuantumMoonPatches.GetTransformInFog(_moon, player.CameraBody.transform)
			|| _moon.IsLockedByProbeSnapshot()
			|| ServerQuantumMoonPatches.AnyOtherLivingPlayerInMoon(_moon, id)
			|| AnyOtherLivingPlayerInFog(id)
			|| QuantumMoonPatches.HasOutsideObserver(_moon, id))
			return;

		var previousExiting = Exiting;
		Exiting = id;
		try { _moon.Collapse(true); }
		finally { Exiting = previousExiting; }
	}

	private bool AnyOtherLivingPlayerInFog(uint excludeId)
	{
		foreach (var player in QSBPlayerManager.PlayerList)
		{
			if (player.PlayerId == excludeId || player.IsDeadOrAwaitingRespawn || !player.IsReady
				|| !PlayerInterference.CanInfluenceWorld(player) || player.CameraBody == null)
				continue;
			if (QuantumMoonPatches.GetTransformInFog(_moon, player.CameraBody.transform))
				return true;
		}
		return false;
	}

	internal void Handle(uint id, uint request, uint revision, bool entering, bool ship)
	{
		var player = QSBPlayerManager.PlayerList.FirstOrDefault(p => p.PlayerId == id);
		if (!QSBCore.IsHost || player == null || player.IsDeadOrAwaitingRespawn || !player.IsReady
			|| (_lastRequest.TryGetValue(id, out var last) && request <= last)) return;
		_lastRequest[id] = request;
		if (revision != Revision)
		{
			_moon.GetWorldObject<QSBQuantumMoon>()?.SendInitialState(id);
			return;
		}
		if (entering)
		{
			if (player.CameraBody == null || Vector3.Distance(player.CameraBody.transform.position, _moon.transform.position)
				> _moon._fogRadius + (_moon._stateIndex == 5 ? _moon._eyeStateFogOffset : 0f) + 50f) return;
			Entering = id;
			try
			{
				// A rejected collapse (including an exhausted candidate search)
				// leaves the moon in place. Resolve the crossing on that surface.
				if (_moon.IsLockedByProbeSnapshot() || ServerQuantumMoonPatches.AnyOtherLivingPlayerInMoon(_moon, id)
					|| QuantumMoonPatches.HasOutsideObserver(_moon, id) || !_moon.Collapse(true))
					Decide(id, MoonDecision.Enter);
			}
			finally { Entering = 0; }
			return;
		}

		if (_moon._stateIndex != 5 || !ServerQuantumMoonPatches.IsPlayerInMoon(_moon, player)
			|| _departures.ContainsKey(id)) return;
		if (ship && (!player.IsInShip || ShipManager.Instance?.ShipCockpitUI == null || ShipManager.Instance.IsShipWrecked)) return;
		if (!ship && (player.IsAttached || player.IsInShip)) return;

		if (_moon._hasSunCollapsed || _moon.IsLockedByProbeSnapshot())
		{
			Decide(id, ship ? MoonDecision.ReturnShip : MoonDecision.ReturnPlayer);
			return;
		}

		if (!ship && !ServerQuantumMoonPatches.AnyOtherLivingPlayerInMoon(_moon, id))
		{
			Decide(id, MoonDecision.Pivot);
			if (!ServerQuantumMoonPatches.RequestSixthLocationVortexExit(_moon, id))
				Decide(id, MoonDecision.ReturnPlayer);
			return;
		}

		// Multiple requests can arrive before even one ExitMoon acknowledgement.
		// Track departures until all have physically left, died or disconnected.
		foreach (var p in QSBPlayerManager.PlayerList)
			if (p.PlayerId == id || (ship && p.IsInShip)) _departures[p.PlayerId] = Time.unscaledTime + 3f;
		_needsCollapse = true;
		Decide(id, ship ? MoonDecision.ExitShip : MoonDecision.ExitPlayer);
	}

	internal void Tick()
	{
		if (!_needsCollapse || _moon._stateIndex != 5 || Time.unscaledTime < _nextCollapse) return;
		_nextCollapse = Time.unscaledTime + .25f;
		foreach (var id in _departures.Keys.ToArray())
		{
			var player = QSBPlayerManager.PlayerList.FirstOrDefault(p => p.PlayerId == id);
			if (!ServerQuantumMoonPatches.IsPlayerInMoon(_moon, player))
				_departures.Remove(id);
			else if (Time.unscaledTime >= _departures[id])
			{
				// A timeout is not evidence that a player left. Refresh occupancy
				// and permit a retry if that client is still at the exit.
				_departures.Remove(id);
				if (!player.IsLocalPlayer) new Player.Messages.RequestStateResyncMessage { To = id }.ForceSend();
			}
		}
		if (_departures.Count == 0 && !ServerQuantumMoonPatches.AnyOtherLivingPlayerInMoon(_moon, 0))
			ServerQuantumMoonPatches.RequestSixthLocationVortexExit(_moon, 0);
	}

	private void Decide(uint id, MoonDecision action)
	{
		var ship = action is MoonDecision.ExitShip or MoonDecision.ReturnShip;
		var direction = Vector3.zero;
		if (action is MoonDecision.ExitShip or MoonDecision.ExitPlayer)
		{
			var orbit = _moon._orbits.FirstOrDefault(o => o != null && o.GetStateIndex() == 1);
			if (orbit == null || orbit.GetAttachedOWRigidbody() == null)
			{
				Decide(id, ship ? MoonDecision.ReturnShip : MoonDecision.ReturnPlayer);
				return;
			}
			var center = orbit.GetAttachedOWRigidbody().GetWorldCenterOfMass();
			for (var i = 0; i < 10; i++)
			{
				var candidate = Random.onUnitSphere;
				candidate.y *= .4f;
				candidate.Normalize();
				if (Physics.CheckSphere(center + candidate * orbit.GetOrbitRadius(), 35f, OWLayerMask.physicalMask)) continue;
				direction = candidate;
				break;
			}
			if (direction == Vector3.zero) action = ship ? MoonDecision.ReturnShip : MoonDecision.ReturnPlayer;
		}
		var angle = Random.Range(0, 360);
		var sequence = ++_decision;
		if (ship || id != QSBPlayerManager.LocalPlayerId)
			new MoonVortexSoloExitMessage(action, sequence, Revision, direction, angle)
				{ To = ship ? uint.MaxValue : id }.Send();
		if (ship || id == QSBPlayerManager.LocalPlayerId)
			Apply(action, sequence, Revision, direction, angle);
	}

	internal void Apply(MoonDecision action, uint sequence, uint revision, Vector3 direction, int angle)
	{
		if (sequence <= _applied || revision != Revision) return;
		_applied = sequence;
		if (action == MoonDecision.Enter)
		{
			QuantumMoonPatches.Enter(_moon);
			if (_moon._isPlayerInside) _fogExitPending = false;
			return;
		}
		if (_moon._stateIndex != 5) return;
		var ship = action is MoonDecision.ExitShip or MoonDecision.ReturnShip;
		if (!ship && (!_moon._isPlayerInside || QSBPlayerManager.LocalPlayer.IsDeadOrAwaitingRespawn)) return;
		if (action is MoonDecision.ExitShip or MoonDecision.ExitPlayer)
			QuantumMoonPatches.ExitSixthLocationLocallyToTimberHearth(_moon, ship, direction, angle, sequence);
		else QuantumMoonPatches.ReturnToPivot(_moon, ship, action != MoonDecision.Pivot, sequence);
	}
}
