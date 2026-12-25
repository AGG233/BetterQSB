using System;
using System.Linq;
using QSB.EyeOfTheUniverse.MultiplayerFinale;

class RecitalTest
{
	static void Check(bool ok, string name)
	{
		if (!ok) throw new Exception(name);
		Console.WriteLine("PASS " + name);
	}
	static void Main()
	{
		foreach (int instruments in new[] { 5, 6, 7 })
		foreach (int players in new[] { 1, 2, 4, 8, 10 })
		{
			var ids = Enumerable.Range(1, players).Select(i => (uint)i).ToArray();
			var r = new Recital(7, Enumerable.Reverse(ids), instruments);
			Check(r.Parts == Math.Min(instruments, players) && ids.SequenceEqual(r.Members), $"roster {players}/{instruments}");
			Check(!r.Finish(7, 1) && !r.Select(6, 1) && !r.Select(7, 999), "reject stale and unassigned");
			foreach (var id in ids)
			{
				Check(!r.AllBack(ids) && !Recital.Linked(r.Finished, 1, id), "pending companion isolated");
				Check(r.Select(7, id) && !r.Finish(6, id) && r.Finish(7, id) && !r.Finish(7, id), "exactly once");
				Check(Recital.Linked(r.Finished, 1, id) && r.AllBack(ids.Take((int)id)), "rejoin and disconnect barrier");
			}
			Check(r.AllBack(ids), "all back");
			Check(r.AllBack(ids.Concat(new uint[] {999})), "pending rejected join cannot block finale");
		}
		var stalled = new Recital(9, new uint[] { 1, 2, 3 }, 5);
		Check(!stalled.Abandon(8, new uint[] { 1, 2, 3 }), "stale abandon rejected");
		Check(stalled.Select(9, 1) && stalled.Abandon(9, new uint[] { 1, 2, 3 }), "timeout releases stalled members");
		Check(stalled.AllBack(new uint[] { 1, 2, 3 }) && stalled.Finished.Contains(1), "abandoned rounds restore everyone");
		Check(!stalled.Abandon(9, new uint[] { 1, 2, 3 }) && !stalled.Finish(9, 3), "abandon is idempotent");
		var partial = new Recital(10, new uint[] { 1, 2, 3 }, 5);
		Check(partial.Abandon(10, new uint[] { 1, 2 }) && !partial.Finished.Contains(3), "disconnected member is not marked finished");
		Check(partial.AllBack(new uint[] { 1, 2 }), "disconnect barrier waits only for connected members");
	}
}
