using System.Collections.Generic;

namespace QSB.TravelJournal;

// Credits consent is temporary. Toggling it must never send a draft through
// the live companion channel or change the saved sharing preference.
internal sealed class JournalPublication
{
	private readonly HashSet<string> _selected = new();

	internal void Reset() => _selected.Clear();

	internal bool Includes(JournalEntry note) =>
		note is { LocalOwner: true, Deleted: false } && _selected.Contains(note.Id);

	internal void Select(JournalEntry note, bool publish)
	{
		if (note is not { LocalOwner: true, Deleted: false }) return;
		if (publish) _selected.Add(note.Id);
		else _selected.Remove(note.Id);
	}

	internal JournalEntry Export(JournalEntry note, uint author, string authorGuid = null)
	{
		if (!Includes(note) || author == 0) return null;
		var copy = note.Clone();
		copy.AuthorId = author;
		if (!string.IsNullOrEmpty(authorGuid))
		{
			copy.AuthorGuid = authorGuid;
		}
		copy.Visibility = JournalVisibility.Public;
		copy.LocalOwner = false;
		return copy;
	}
}
