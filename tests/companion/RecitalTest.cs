using System;
using System.Linq;
using QSB.EyeOfTheUniverse.MultiplayerFinale;

static class RecitalTest
{
	static void Check(bool pass, string name)
	{
		if (!pass) throw new Exception(name);
		Console.WriteLine("PASS " + name);
	}

	static void Main()
	{
		foreach (var count in new[] { 1, 2, 4, 7, 12, 32 })
		{
			var r = new Recital(1);
			var ids = Enumerable.Range(1, count).Select(i => (uint)i).ToArray();
			r.UpdateMembers(ids, 0);
			Check(!r.Accept(1, 99, RecitalAction.Ready, 0, 0), "reject unknown player");
			Check(!r.Accept(2, 1, RecitalAction.Ready, 0, 0), "reject stale round");
			foreach (var id in ids)
			{
				Check(r.Stage == RecitalStage.Choosing, "no early transition");
				Check(r.Accept(1, id, RecitalAction.Select, 4, 1), "allow repeated instrument");
			}
			Check(r.Stage == RecitalStage.Playing && r.Seats.Count == count, "all ready start");
			Check(!r.Accept(1, 1, RecitalAction.Finish, 0, 1.1), "reject early finish");
			Check(!r.Accept(1, 1, RecitalAction.Ready, 0, 2), "no premature collapse");
			foreach (var id in ids)
			{
				Check(r.Accept(1, id, RecitalAction.Finish, 0, 10), "finish own part");
				Check(!r.Accept(1, id, RecitalAction.Finish, 0, 10), "ignore duplicate finish");
			}
			Check(r.Stage == RecitalStage.Concert && r.StartAt == 11, "shared start time");
			foreach (var id in ids) r.Accept(1, id, RecitalAction.Ready, 0, 12);
			Check(!r.Commit(14.99) && r.Commit(15) && !r.Commit(16), "exactly one collapse");
		}

		var s = new Recital(8);
		s.UpdateMembers(new uint[]{1,2}, 0);
		bool Act(uint id, RecitalAction action) => s.Accept(8, id, action, 2, 1);
		Act(1, RecitalAction.Select);
		Check(Act(1, RecitalAction.Ready) && s.Seats.Count == 0, "vote releases instrument");
		Check(Act(1, RecitalAction.Select) && s.Ready.Count == 0, "selection cancels vote");
		Check(Act(1, RecitalAction.Release), "put down instrument");
		Act(1, RecitalAction.Ready);
		Act(2, RecitalAction.Ready);
		Check(s.Countdown == 4 && Act(1, RecitalAction.Cancel) && !s.Commit(5), "cancel countdown");
		Act(1, RecitalAction.Ready);
		s.UpdateMembers(new uint[]{1,2,3}, 3);
		Check(!s.Commit(6) && s.Countdown == 0, "late join resets countdown");
		s.UpdateMembers(new uint[]{1,2}, 7);
		Check(s.Countdown == 10 && s.Commit(10), "direct ending after disconnect");

		var t = new Recital(9);
		t.UpdateMembers(new uint[]{1,2}, 0);
		foreach (var id in t.Members) t.Accept(9, id, RecitalAction.Select, 1, 1);
		t.UpdateMembers(new uint[]{1,2,3}, 2);
		Check(!t.Accept(9, 3, RecitalAction.Finish, 0, 3), "late spectator cannot finish someone else's part");
		t.Accept(9, 1, RecitalAction.Finish, 0, 4);
		t.UpdateMembers(new uint[]{1,3}, 5);
		Check(t.Stage == RecitalStage.Concert && t.Members.Count == 2 && t.Seats.Count == 1, "disconnect during playing");
		t.Accept(9, 1, RecitalAction.Ready, 0, 7);
		Check(!t.Commit(99), "late spectator must also confirm");
		t.Accept(9, 3, RecitalAction.Ready, 0, 8);
		t.UpdateMembers(new uint[]{1,3,4}, 9);
		Check(t.Countdown == 0 && t.StartAt == 6 && t.Seats.Count == 1, "join during concert preserves music and interrupts countdown");

		var u = new Recital(10);
		u.UpdateMembers(new uint[]{1}, 0);
		u.Accept(10, 1, RecitalAction.Select, 2, 1);
		u.UpdateMembers(new uint[]{1,2}, 2);
		u.UpdateMembers(new uint[]{2}, 3);
		Check(u.Stage == RecitalStage.Choosing && u.Seats.Count == 0, "all musicians left resets instruments");
		Check(u.Accept(10, 2, RecitalAction.Select, 3, 4) && u.Stage == RecitalStage.Playing, "remaining player may start again");

		Check(new Recital(0).PerformanceEnabled && !new Recital(0, false).PerformanceEnabled, "performance switch defaults on");

		var off = new Recital(11, false);
		off.UpdateMembers(new uint[]{1,2}, 0);
		Check(!off.Accept(11, 1, RecitalAction.Select, 2, 1) && off.Seats.Count == 0 && off.Stage == RecitalStage.Choosing, "disabled rejects instrument selection");
		Check(!off.Accept(11, 1, RecitalAction.Release, 0, 1), "disabled rejects release");
		Check(!off.Accept(11, 1, RecitalAction.Finish, 0, 1), "disabled rejects finishing");
		Check(off.Accept(11, 1, RecitalAction.Ready, 0, 2) && off.Countdown == 0, "disabled partial ready has no countdown");
		Check(off.Accept(11, 2, RecitalAction.Ready, 0, 3) && off.Countdown == 6 && off.Stage == RecitalStage.Choosing, "disabled all ready starts three second countdown");
		Check(!off.Accept(11, 2, RecitalAction.Ready, 0, 4), "disabled ignores duplicate ready");
		Check(!off.Commit(5.99) && off.Stage == RecitalStage.Choosing, "disabled rejects early commit");
		Check(off.Commit(6) && off.Stage == RecitalStage.Collapse && off.StartAt == 6.5, "disabled collapses after countdown");
		Check(!off.Commit(7), "disabled collapse only once");
		Check(!off.Accept(11, 1, RecitalAction.Cancel, 0, 8) && !off.Accept(11, 2, RecitalAction.Ready, 0, 8), "disabled rejects actions after collapse");

		var cancel = new Recital(12, false);
		cancel.UpdateMembers(new uint[]{1,2}, 0);
		cancel.Accept(12, 1, RecitalAction.Ready, 0, 1);
		cancel.Accept(12, 2, RecitalAction.Ready, 0, 2);
		Check(cancel.Countdown == 5 && cancel.Accept(12, 1, RecitalAction.Cancel, 0, 2.5) && cancel.Countdown == 0 && !cancel.Commit(99), "disabled cancel clears countdown");
		cancel.Accept(12, 1, RecitalAction.Ready, 0, 3);
		Check(cancel.Countdown == 6, "disabled ready after cancel restarts countdown");
		cancel.UpdateMembers(new uint[]{1,2,3}, 4);
		Check(cancel.Countdown == 0 && !cancel.Commit(99), "disabled new member resets countdown");

		var drop = new Recital(13, false);
		drop.UpdateMembers(new uint[]{1,2,3}, 0);
		drop.Accept(13, 1, RecitalAction.Ready, 0, 1);
		drop.Accept(13, 2, RecitalAction.Ready, 0, 1);
		drop.Accept(13, 3, RecitalAction.Ready, 0, 1);
		Check(drop.Countdown == 4, "disabled three members share countdown");
		drop.UpdateMembers(new uint[]{1,2}, 2);
		Check(drop.Countdown == 5 && drop.Stage == RecitalStage.Choosing, "disabled disconnect restarts countdown for ready remainder");
		foreach (var performance in new[] { false, true })
		{
			var directRemove = new Recital(130, performance);
			directRemove.UpdateMembers(new uint[]{1,2,3}, 0);
			foreach (var id in directRemove.Members) directRemove.Accept(130, id, RecitalAction.Ready, 0, 1);
			Check(directRemove.Countdown == 4 && directRemove.Remove(3, 3.9), "disconnect just before collapse");
			directRemove.UpdateMembers(new uint[]{1,2}, 3.91);
			Check(directRemove.Countdown == 6.9 && !directRemove.Commit(4) && directRemove.Commit(6.9),
				$"direct Remove restarts full countdown (performance={performance})");
		}
		drop.UpdateMembers(new uint[]{1}, 4);
		Check(drop.Countdown == 7, "disabled repeated disconnect restarts countdown");
		Check(drop.Commit(7) && drop.Stage == RecitalStage.Collapse && drop.StartAt == 7.5, "disabled commits once after disconnect countdown");

		var unready = new Recital(14, false);
		unready.UpdateMembers(new uint[]{1,2,3}, 0);
		unready.Accept(14, 1, RecitalAction.Ready, 0, 1);
		unready.UpdateMembers(new uint[]{1,2}, 2);
		Check(unready.Countdown == 0, "disabled disconnect with unready remainder does not count down");
		unready.Accept(14, 2, RecitalAction.Ready, 0, 3);
		Check(unready.Countdown == 6, "disabled remaining member ready starts countdown");

		var arrival = new CampfireAdmission();
		arrival.Begin(true);
		arrival.Reject();
		arrival.FinishPlacement();
		Check(!arrival.TrySync() && !arrival.PendingPlacement && !arrival.AwaitingSync &&
			arrival.TakeFailure() == CampfireAdmission.Failure.Rejected, "rejection survives scene load");
		arrival.Reject();
		Check(arrival.TakeFailure() == CampfireAdmission.Failure.None, "duplicate rejection does not repeat the notice");

		arrival = new CampfireAdmission();
		arrival.Begin(true);
		arrival.FinishPlacement();
		Check(arrival.AwaitingSync && Enumerable.Range(0, 15).All(_ => arrival.TrySync()),
			"campfire placement keeps all 15 sync attempts available");
		Check(!arrival.TrySync() && !arrival.AwaitingSync && arrival.TakeFailure() == CampfireAdmission.Failure.TimedOut
			&& arrival.TakeFailure() == CampfireAdmission.Failure.None, "missing snapshot times out once");
		arrival = new CampfireAdmission();
		arrival.Begin(true);
		arrival.Accept();
		Check(arrival.PendingPlacement && !arrival.AwaitingSync, "early snapshot preserves spawn placement");
		arrival.FinishPlacement();
		Check(Enumerable.Range(0, 20).All(_ => arrival.TrySync()), "accepted client keeps periodic sync without timeout");

		var ledger = new FinaleAdmissionLedger();
		Check(!ledger.Decide(1, false), "unknown admission falls back to current decision");
		Check(ledger.Record(1, true) && ledger.Decide(1, false), "campfire admission is snapshotted");
		Check(ledger.Record(2, false) && !ledger.Decide(2, true), "normal arrival stays out of campfire");
		Check(ledger.Forget(1) && !ledger.Decide(1, false), "removed admission falls back again");
		ledger.Clear();
		Check(ledger.Count == 0 && ledger.Decide(2, true), "clear removes all admission snapshots");

		var pending = new Recital(20, false);
		pending.UpdateMembers(new uint[]{1,2}, 0);
		pending.Accept(20, 1, RecitalAction.Ready, 0, 1);
		pending.Accept(20, 2, RecitalAction.Ready, 0, 1);
		Check(pending.Countdown == 4, "disabled ready pair starts countdown");
		Check(pending.Reserve(3, 2) && pending.Members.Contains(3) && pending.Countdown == 0, "reserved member blocks countdown");
		Check(!pending.Commit(2 + Recital.PendingTimeoutSeconds - .5), "collapse waits for pending arrival");
		Check(!pending.Reserve(3, 3) && !pending.Reserve(1, 3), "reservation is idempotent and skips live members");
		pending.UpdateMembers(new uint[]{1,2,3}, 3);
		Check(pending.Members.Contains(3) && pending.Countdown == 0, "late arrival resolves reservation but still needs a vote");
		Check(pending.Accept(20, 3, RecitalAction.Ready, 0, 4) && pending.Countdown == 7, "arrived member vote restarts countdown");
		Check(!pending.Commit(6.99) && pending.Commit(7), "collapse after arrival vote");

		var timeout = new Recital(21, false);
		timeout.UpdateMembers(new uint[]{1,2}, 0);
		timeout.Accept(21, 1, RecitalAction.Ready, 0, 1);
		timeout.Accept(21, 2, RecitalAction.Ready, 0, 1);
		timeout.Reserve(3, 2);
		var deadline = 2 + Recital.PendingTimeoutSeconds;
		Check(!timeout.Commit(deadline - .5), "pending reservation holds until timeout");
		Check(timeout.UpdateMembers(new uint[]{1,2}, deadline), "timed out reservation is removed");
		var expired = timeout.TakeExpiredPending();
		Check(expired != null && expired.Count == 1 && expired[0] == 3, "timeout exposes expired member for admission cleanup");
		Check(timeout.TakeExpiredPending() == null, "expired pending queue drains once");
		var timeoutLedger = new FinaleAdmissionLedger();
		timeoutLedger.Record(3, true);
		Check(timeoutLedger.Decide(3, false), "campfire decision recorded before timeout");
		foreach (var id in expired) timeoutLedger.Forget(id);
		Check(!timeoutLedger.Decide(3, false), "timeout cleanup forgets admission snapshot");
		Check(!timeout.Members.Contains(3) && timeout.Countdown == deadline + 3, "timeout lets remaining ready members continue");
		Check(!timeout.Commit(deadline + 2.99) && timeout.Commit(deadline + 3), "collapse proceeds after timeout");
		Check(!timeout.Reserve(4, 100), "no reservation after collapse");

		var unreadyTimeout = new Recital(24, false);
		unreadyTimeout.UpdateMembers(new uint[]{1}, 0);
		unreadyTimeout.Reserve(2, 1);
		Check(!unreadyTimeout.Commit(1 + Recital.PendingTimeoutSeconds), "unready timeout does not skip the vote");
		Check(unreadyTimeout.UpdateMembers(new uint[]{1}, 1 + Recital.PendingTimeoutSeconds), "timeout cleanup is reported for publishing");
		Check(!unreadyTimeout.Members.Contains(2) && unreadyTimeout.Countdown == 0, "unready timeout drops the stalled member");

		var dropPending = new Recital(22, false);
		dropPending.UpdateMembers(new uint[]{1,2}, 0);
		dropPending.Accept(22, 1, RecitalAction.Ready, 0, 1);
		dropPending.Accept(22, 2, RecitalAction.Ready, 0, 1);
		dropPending.Reserve(3, 2);
		Check(dropPending.Remove(3, 2.5) && !dropPending.Members.Contains(3) && dropPending.Countdown == 5.5, "disconnect releases pending reservation");
		Check(!dropPending.Commit(5.49) && dropPending.Commit(5.5), "collapse after disconnect cleanup");

		var concert = new Recital(23);
		concert.UpdateMembers(new uint[]{1,2}, 0);
		concert.Accept(23, 1, RecitalAction.Select, 1, 1);
		concert.Accept(23, 2, RecitalAction.Select, 2, 1);
		concert.Accept(23, 1, RecitalAction.Finish, 0, 2);
		concert.Accept(23, 2, RecitalAction.Finish, 0, 2);
		concert.Accept(23, 1, RecitalAction.Ready, 0, 4);
		concert.Accept(23, 2, RecitalAction.Ready, 0, 4);
		Check(concert.Stage == RecitalStage.Concert && concert.Countdown == 7, "concert ready starts countdown");
		Check(concert.Reserve(3, 5) && concert.Members.Contains(3) && concert.Countdown == 0 && concert.Seats.Count == 2, "late concert member blocks countdown without touching seats");
		concert.UpdateMembers(new uint[]{1,2,3}, 5.5);
		Check(!concert.Commit(5 + Recital.PendingTimeoutSeconds - .5), "concert waits for late arrival vote");
		Check(concert.Accept(23, 3, RecitalAction.Ready, 0, 6) && concert.Countdown == 9, "late concert arrival vote starts countdown");
		Check(concert.Commit(9) && concert.Stage == RecitalStage.Collapse, "concert collapses after all votes");
	}
}
