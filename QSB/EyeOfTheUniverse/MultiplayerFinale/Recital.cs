using System;
using System.Collections.Generic;
using System.Linq;

namespace QSB.EyeOfTheUniverse.MultiplayerFinale;

internal enum RecitalAction : byte { Sync, Select, Release, Finish, Ready, Cancel, Note }
internal enum RecitalStage : byte { Choosing, Playing, Concert, Collapse }

// Client admission can outlive scene loading. Spawn placement and the host's
// acknowledgement are independent, and the HUD may not exist when a reply arrives.
internal sealed class CampfireAdmission
{
	internal enum Failure { None, Rejected, TimedOut }
	internal bool PendingPlacement { get; private set; }
	internal bool AwaitingSync { get; private set; }
	internal Failure Error { get; private set; }
	private int _attempts;
	private bool _notified;

	internal void Begin(bool joinCampfire)
	{
		if (Error != Failure.None) return;
		PendingPlacement = AwaitingSync = joinCampfire;
	}

	internal void FinishPlacement() => PendingPlacement = false;

	internal void Reject()
	{
		PendingPlacement = AwaitingSync = false;
		Error = Failure.Rejected;
	}

	internal void Accept()
	{
		AwaitingSync = false;
		if (Error == Failure.TimedOut) Error = Failure.None;
	}

	internal bool TrySync()
	{
		if (Error != Failure.None) return false;
		if (!AwaitingSync) return true;
		// Give the fifteenth request the same response window as the previous ones.
		if (_attempts++ < 15) return true;
		AwaitingSync = false;
		Error = Failure.TimedOut;
		return false;
	}

	internal Failure TakeFailure()
	{
		if (_notified || Error == Failure.None) return Failure.None;
		_notified = true;
		return Error;
	}
}

// Host-side snapshot of the campfire decision made when a join was accepted.
// The delayed game-state snapshot must not re-sample CanJoin after the host
// has moved into the irreversible collapse stage.
internal sealed class FinaleAdmissionLedger
{
	private readonly Dictionary<uint, bool> _joinCampfire = new();

	internal bool Record(uint playerId, bool joinCampfire)
	{
		if (playerId == 0) return false;
		var changed = !_joinCampfire.TryGetValue(playerId, out var previous) || previous != joinCampfire;
		_joinCampfire[playerId] = joinCampfire;
		return changed;
	}

	internal bool Decide(uint playerId, bool currentCanJoin) =>
		playerId != 0 && _joinCampfire.TryGetValue(playerId, out var join) ? join : currentCanJoin;

	internal bool Forget(uint playerId) => _joinCampfire.Remove(playerId);
	internal void Clear() => _joinCampfire.Clear();
	internal int Count => _joinCampfire.Count;
}

// Host-only. Seats are frozen during the performance. Everyone present, including
// a later arrival, still gets a vote before the irreversible transition.
internal sealed class Recital
{
	internal const double CountdownSeconds = 3;
	internal const double CollapseDelay = .5;
	internal const double PendingTimeoutSeconds = 30;
	internal readonly uint Round;
	internal readonly Dictionary<uint, int> Seats = new();
	internal readonly HashSet<uint> Finished = new();
	internal readonly HashSet<uint> Ready = new();
	internal readonly HashSet<uint> Members = new();
	private readonly Dictionary<uint, double> _pending = new();
	private readonly List<uint> _expiredPending = new();
	private bool _pendingCleanupPending;
	internal List<uint> TakeExpiredPending()
	{
		if (_expiredPending.Count == 0) return null;
		var copy = new List<uint>(_expiredPending);
		_expiredPending.Clear();
		return copy;
	}
	internal RecitalStage Stage { get; private set; }
	internal double StartAt { get; private set; }
	internal double Countdown { get; private set; }
	internal readonly bool PerformanceEnabled;

	internal Recital(uint round, bool performanceEnabled = true)
	{
		Round = round;
		PerformanceEnabled = performanceEnabled;
	}

	// Reserve a member before the client has finished loading. The reservation is
	// a real member (so every ready set must include it) and blocks the countdown
	// until the client becomes live, disconnects, or the admission times out.
	internal bool Reserve(uint id, double now)
	{
		if (id == 0 || Stage == RecitalStage.Collapse) return false;
		PrunePending(now);
		if (_pending.ContainsKey(id) || Members.Contains(id)) return false;
		_pending[id] = now + PendingTimeoutSeconds;
		Members.Add(id);
		Advance(now);
		return true;
	}

	private void PrunePending(double now)
	{
		if (_pending.Count == 0) return;
		List<uint> expired = null;
		foreach (var pair in _pending)
		{
			if (now < pair.Value) continue;
			(expired ??= new List<uint>()).Add(pair.Key);
		}
		if (expired == null) return;
		foreach (var id in expired)
		{
			_pending.Remove(id);
			Members.Remove(id);
			Ready.Remove(id);
			if (Stage != RecitalStage.Concert) Seats.Remove(id);
			Finished.Remove(id);
			_expiredPending.Add(id);
			_pendingCleanupPending = true;
		}
	}

	internal bool UpdateMembers(IEnumerable<uint> ids, double now)
	{
		if (Stage == RecitalStage.Collapse) return false;
		var live = ids as ICollection<uint> ?? new HashSet<uint>(ids);

		// A live player has arrived: their reservation is resolved even in the
		// same tick the deadline elapses, so an in-flight load is never dropped.
		foreach (var id in live) _pending.Remove(id);
		PrunePending(now);

		var desired = new HashSet<uint>(live);
		desired.UnionWith(_pending.Keys);
		var changed = !Members.SetEquals(desired);
		if (changed)
		{
			Members.Clear();
			Members.UnionWith(desired);
			Ready.IntersectWith(Members);
			if (Stage != RecitalStage.Concert)
			{
				foreach (var id in Seats.Keys.Where(id => !Members.Contains(id)).ToArray()) Seats.Remove(id);
				Finished.IntersectWith(Members);
			}
			Countdown = 0;
		}
		var stage = Stage;
		var startAt = StartAt;
		var countdown = Countdown;
		Advance(now);
		return changed || _pendingCleanupPending || Stage != stage || StartAt != startAt || Countdown != countdown;
	}

	internal bool Accept(uint round, uint id, RecitalAction action, int instrument, double now)
	{
		PrunePending(now);
		if (round != Round || !Members.Contains(id) || Stage == RecitalStage.Collapse) return false;
		if (!PerformanceEnabled)
		{
			switch (action)
			{
				case RecitalAction.Ready:
					if (!Ready.Add(id)) return false;
					break;
				case RecitalAction.Cancel:
					if (!Ready.Remove(id)) return false;
					break;
				default:
					return false;
			}
			Advance(now);
			return true;
		}
		switch (action)
		{
			case RecitalAction.Select when Stage == RecitalStage.Choosing && instrument > 0:
				Ready.Remove(id);
				Seats[id] = instrument;
				break;
			case RecitalAction.Release when Stage == RecitalStage.Choosing:
				if (!Seats.Remove(id)) return false;
				break;
			case RecitalAction.Finish when Stage == RecitalStage.Playing && now >= StartAt && Seats.ContainsKey(id):
				if (!Finished.Add(id)) return false;
				break;
			case RecitalAction.Ready when Stage != RecitalStage.Playing:
				if (!Ready.Add(id)) return false;
				if (Stage == RecitalStage.Choosing) Seats.Remove(id);
				break;
			case RecitalAction.Cancel:
				if (!Ready.Remove(id)) return false;
				break;
			default: return false;
		}
		Advance(now);
		return true;
	}

	internal bool Remove(uint id, double now)
	{
		if (Stage == RecitalStage.Collapse) return false;
		var changed = _pending.Remove(id);
		if (Members.Remove(id)) changed = true;
		if (Ready.Remove(id)) changed = true;
		if (Stage != RecitalStage.Concert && Seats.Remove(id)) changed = true;
		if (Finished.Remove(id)) changed = true;
		if (!changed) return false;
		Countdown = 0;
		Advance(now);
		return true;
	}

	internal void ClearPendingCleanup() => _pendingCleanupPending = false;

	private void Advance(double now)
	{
		if (!PerformanceEnabled)
		{
			Seats.Clear();
			Finished.Clear();
			if (_pending.Count > 0 || Members.Count == 0 || Ready.Count != Members.Count) Countdown = 0;
			else if (Countdown == 0) Countdown = now + CountdownSeconds;
			return;
		}
		if (Stage == RecitalStage.Choosing && Members.Count != 0 && Seats.Count == Members.Count)
		{
			Stage = RecitalStage.Playing;
			StartAt = now + .6;
		}
		if (Stage == RecitalStage.Playing && Finished.Count == Seats.Count)
		{
			Stage = Seats.Count > 0 ? RecitalStage.Concert : RecitalStage.Choosing;
			StartAt = now + 1;
		}
		if (_pending.Count > 0 || Members.Count == 0 || Ready.Count != Members.Count) Countdown = 0;
		else if (Countdown == 0) Countdown = now + CountdownSeconds;
	}

	internal bool Commit(double now)
	{
		PrunePending(now);
		if (_pending.Count > 0 || Countdown == 0 || now < Countdown || Stage == RecitalStage.Collapse) return false;
		Stage = RecitalStage.Collapse;
		StartAt = now + CollapseDelay;
		return true;
	}
}
