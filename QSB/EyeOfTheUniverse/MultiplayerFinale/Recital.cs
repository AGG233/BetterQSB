using System;
using System.Collections.Generic;
using System.Linq;

namespace QSB.EyeOfTheUniverse.MultiplayerFinale;

// The roster is frozen at the start. Disconnects only affect the barrier,
// never the passage that somebody is already playing.
internal sealed class Recital
{
	private readonly HashSet<uint> _selected = new();
	internal readonly HashSet<uint> Finished = new();
	internal readonly uint[] Members;
	internal readonly int Parts;
	internal readonly uint Round;

	internal Recital(uint round, IEnumerable<uint> players, int available)
	{
		Round = round;
		Members = players.Distinct().OrderBy(id => id).ToArray();
		Parts = Math.Max(1, Math.Min(Members.Length, available));
	}

	internal bool Select(uint round, uint player) => round == Round && Members.Contains(player) && _selected.Add(player);
	internal bool Finish(uint round, uint player) => round == Round && _selected.Contains(player) && Finished.Add(player);

	/// <summary>
	/// release the round from a stalled or stuck member by treating every still
	/// connected member as finished. disconnected members are already ignored by
	/// <see cref="AllBack"/> and are never marked finished.
	/// </summary>
	internal bool Abandon(uint round, IEnumerable<uint> connected)
	{
		if (round != Round) return false;
		var changed = false;
		foreach (var player in connected)
		{
			if (!Members.Contains(player)) continue;
			_selected.Add(player);
			changed |= Finished.Add(player);
		}
		return changed;
	}

	internal bool AllBack(IEnumerable<uint> connected) => connected.Where(Members.Contains).All(Finished.Contains);
	internal static bool Linked(HashSet<uint> finished, uint a, uint b) => finished.Contains(a) && finished.Contains(b);
}
