using System;
using QSB.OwnershipSync;

class OwnershipGateTest
{
	static void Check(bool ok, string name)
	{
		if (!ok) throw new Exception(name);
		Console.WriteLine("PASS " + name);
	}

	static void Main()
	{
		var ledger = new QSB.OrbSync.WorldObjects.DragLedger();
		Check(!ledger.TryChange(true, 1, 3, 2), "reject drag without authority");
		Check(ledger.TryChange(true, 1, 3, 1), "first drag");
		Check(ledger.TryChange(true, 2, 1, 2), "new owner can start before old cancellation");
		Check(!ledger.TryChange(false, 1, 3, 2) && ledger.Owner == 2 && ledger.Revision == 2,
			"late cancellation cannot clear a newer owner");
		Check(ledger.TryChange(false, 2, 1, 0) && ledger.Owner == 0, "disconnect clears active drag");
		Check(!ledger.TryChange(true, 1, 3, 1) && ledger.TryChange(true, 1, 4, 1),
			"returning owner must start a new session");

		var next = 0f;
		Check(OwnershipRequestGate.TryReserve(ref next, 1f), "first ownership request sent");
		Check(!OwnershipRequestGate.TryReserve(ref next, 1f), "same-frame retry suppressed");
		Check(!OwnershipRequestGate.TryReserve(ref next, 1.25f), "retry inside interval suppressed");
		Check(OwnershipRequestGate.TryReserve(ref next, 1.5f), "retry after interval allowed");
		Check(!OwnershipRequestGate.TryReserve(ref next, 1.75f), "next interval starts from send time");
		Check(OwnershipRequestGate.TryReserve(ref next, 2f), "repeated contention stays throttled");
	}
}
