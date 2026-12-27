using System.Collections.Generic;

namespace QSB.OrbSync.WorldObjects;

// One per orb on the server. Each client's session counter is local to that
// player, so only a server revision can order starts from different owners.
internal sealed class DragLedger
{
	private readonly Dictionary<uint, int> _latest = new();
	internal uint Owner { get; private set; }
	internal int Session { get; private set; }
	internal uint Revision { get; private set; }

	internal bool TryChange(bool start, uint owner, int session, uint authority)
	{
		if (owner == 0 || session <= 0) return false;
		if (start)
		{
			if (owner != authority || (_latest.TryGetValue(owner, out var last) && session <= last)) return false;
			_latest[owner] = session;
			Owner = owner;
			Session = session;
		}
		else
		{
			if (Owner != owner || Session != session) return false;
			Owner = 0;
			Session = 0;
		}
		Revision++;
		return true;
	}
}
