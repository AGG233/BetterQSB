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
		var next = 0f;
		Check(OwnershipRequestGate.TryReserve(ref next, 1f), "first ownership request sent");
		Check(!OwnershipRequestGate.TryReserve(ref next, 1f), "same-frame retry suppressed");
		Check(!OwnershipRequestGate.TryReserve(ref next, 1.25f), "retry inside interval suppressed");
		Check(OwnershipRequestGate.TryReserve(ref next, 1.5f), "retry after interval allowed");
		Check(!OwnershipRequestGate.TryReserve(ref next, 1.75f), "next interval starts from send time");
		Check(OwnershipRequestGate.TryReserve(ref next, 2f), "repeated contention stays throttled");
	}
}
