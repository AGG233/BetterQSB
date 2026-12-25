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
	}
}
