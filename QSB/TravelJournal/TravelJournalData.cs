using System;
using System.Collections.Generic;
using UnityEngine;

namespace QSB.TravelJournal;

public static class JournalVisibility
{
	public const int Private = 0;
	public const int All = 1;
	public const int Public = 2;
}

[Serializable]
public class JournalEntry
{
	public string Id = "";
	public uint AuthorId;
	public string AuthorGuid = ""; // Public identity assigned by the host, never the resume token.
	public string AuthorName = "";
	public int LoopCount;
	public float LoopTime;
	public string Location = "";
	public uint SpectateTargetId;
	public string SpectateTargetName = "";
	public string Text = "";
	public int Visibility = JournalVisibility.Private;
	public int Version = 1;
	public long CreatedTicks;
	public long UpdatedTicks;
	public bool Deleted;
	public bool LocalOwner;
	public bool EverShared;

	internal bool CanReplaceWith(JournalEntry incoming) =>
		!LocalOwner && incoming != null && Id == incoming.Id && !string.IsNullOrEmpty(AuthorGuid)
		&& AuthorGuid == incoming.AuthorGuid && incoming.Version > Version;

	public JournalEntry Clone() => (JournalEntry)MemberwiseClone();
}

[Serializable]
public class JournalFile
{
	public int FormatVersion = 1;
	public string JourneyId = "";
	public List<JournalEntry> Entries = new();
}

public static class JournalLimits
{
	public const int MaxTextLength = 4000;
	public const int MaxIdLength = 80;
	public const int MaxNameLength = 64;
	public const int MaxLocationLength = 64;
	public const int MaxEntriesPerAuthor = 200;
	public const int MaxTotalEntries = 2000;
}

/// <summary>
/// Validation and JSON transport helpers shared by the local store and the network
/// layer. Entries crossing the wire never carry the local ownership flag.
/// </summary>
public static class JournalWire
{
	public static string Pack(JournalEntry entry)
	{
		if (entry == null)
		{
			return "";
		}

		var copy = entry.Clone();
		copy.LocalOwner = false;
		if (copy.Deleted)
		{
			copy.Text = "";
			copy.SpectateTargetName = "";
			copy.SpectateTargetId = 0;
		}
		return JsonUtility.ToJson(copy);
	}

	public static bool TryUnpack(string json, out JournalEntry entry, bool fromRemote)
	{
		entry = null;
		if (string.IsNullOrEmpty(json) || json.Length > 64000)
		{
			return false;
		}

		try
		{
			entry = JsonUtility.FromJson<JournalEntry>(json);
		}
		catch (Exception)
		{
			entry = null;
			return false;
		}

		if (entry == null || !Normalize(entry, fromRemote, out _))
		{
			entry = null;
			return false;
		}
		return true;
	}

	/// <summary>
	/// Normalize untrusted text and numbers. Returns false when the entry has no
	/// usable identity or version.
	/// </summary>
	public static bool Normalize(JournalEntry entry, bool fromRemote, out bool changed)
	{
		changed = false;
		if (entry == null)
		{
			return false;
		}

		entry.Id = Clean(entry.Id, JournalLimits.MaxIdLength);
		if (entry.Id.Length == 0)
		{
			return false;
		}

		if (entry.Version < 1)
		{
			return false;
		}

		if (entry.Visibility < JournalVisibility.Private || entry.Visibility > JournalVisibility.Public)
		{
			entry.Visibility = JournalVisibility.Private;
			changed = true;
		}

		entry.AuthorName = Clean(entry.AuthorName, JournalLimits.MaxNameLength);
		entry.Location = Clean(entry.Location, JournalLimits.MaxLocationLength);
		entry.SpectateTargetName = Clean(entry.SpectateTargetName, JournalLimits.MaxNameLength);

		var text = CleanText(entry.Text, JournalLimits.MaxTextLength);
		if (text != entry.Text)
		{
			entry.Text = text;
			changed = true;
		}

		var loopCount = Mathf.Max(0, entry.LoopCount);
		if (loopCount != entry.LoopCount)
		{
			entry.LoopCount = loopCount;
			changed = true;
		}

		if (float.IsNaN(entry.LoopTime) || float.IsInfinity(entry.LoopTime) || entry.LoopTime < 0f)
		{
			entry.LoopTime = 0f;
			changed = true;
		}

		if (entry.Deleted)
		{
			if (entry.Text.Length != 0 || entry.SpectateTargetId != 0 || entry.SpectateTargetName.Length != 0)
			{
				entry.Text = "";
				entry.SpectateTargetId = 0;
				entry.SpectateTargetName = "";
				changed = true;
			}
		}

		if (fromRemote)
		{
			if (entry.LocalOwner)
			{
				entry.LocalOwner = false;
				changed = true;
			}
			if (entry.CreatedTicks <= 0)
			{
				entry.CreatedTicks = DateTime.UtcNow.Ticks;
				changed = true;
			}
			if (entry.UpdatedTicks <= 0)
			{
				entry.UpdatedTicks = entry.CreatedTicks;
				changed = true;
			}
		}

		return true;
	}

	public static string Clean(string value, int maxLength)
	{
		if (string.IsNullOrEmpty(value))
		{
			return "";
		}

		var builder = new System.Text.StringBuilder(Mathf.Min(value.Length, maxLength));
		for (var i = 0; i < value.Length && builder.Length < maxLength; i++)
		{
			var c = value[i];
			if (c == '\0' || char.IsControl(c) && c != '\n' && c != '\r' && c != '\t')
			{
				continue;
			}
			builder.Append(c);
		}
		return builder.ToString().Trim();
	}

	public static string CleanText(string value, int maxLength)
	{
		if (string.IsNullOrEmpty(value))
		{
			return "";
		}

		var builder = new System.Text.StringBuilder(Mathf.Min(value.Length, maxLength));
		for (var i = 0; i < value.Length && builder.Length < maxLength; i++)
		{
			var c = value[i];
			if (c == '\0')
			{
				continue;
			}
			if (char.IsControl(c) && c != '\n' && c != '\r' && c != '\t')
			{
				continue;
			}
			builder.Append(c);
		}
		return builder.ToString();
	}

	/// <summary>
	/// merges one author's final entry into the memorial. An id belongs to the
	/// first author that publishes it; another author can never replace it, no
	/// matter which version number the forged copy carries.
	/// </summary>
	public static bool AddFinalCandidate(Dictionary<string, JournalEntry> byId, JournalEntry entry)
	{
		if (byId == null || entry == null || string.IsNullOrEmpty(entry.Id))
		{
			return false;
		}
		if (byId.TryGetValue(entry.Id, out var existing))
		{
			var sameAuthor = existing != null && existing.AuthorId == entry.AuthorId;
			if (!sameAuthor && existing != null && !string.IsNullOrEmpty(existing.AuthorGuid)
				&& existing.AuthorGuid == entry.AuthorGuid)
			{
				// Two live connections sharing a resume token have the same
				// host-issued author even when their connection ids differ.
				sameAuthor = true;
			}
			if (!sameAuthor)
			{
				return false;
			}
			if (existing != null && entry.Version <= existing.Version)
			{
				return false;
			}
			byId[entry.Id] = entry;
			return true;
		}
		if (byId.Count >= JournalLimits.MaxTotalEntries)
		{
			return false;
		}
		byId[entry.Id] = entry;
		return true;
	}

	/// <summary>
	/// live shares only; tombstones stay in the relay for their id ownership
	/// record but must not consume the author's sharing quota.
	/// </summary>
	public static int CountLiveShares(IEnumerable<JournalEntry> entries, uint authorId)
	{
		var count = 0;
		if (entries == null)
		{
			return 0;
		}
		foreach (var entry in entries)
		{
			if (entry != null && entry.AuthorId == authorId && !entry.Deleted)
			{
				count++;
			}
		}
		return count;
	}

	public static int CountLiveShares(IEnumerable<JournalEntry> entries, string authorGuid)
	{
		var count = 0;
		if (entries == null || string.IsNullOrEmpty(authorGuid))
		{
			return 0;
		}
		foreach (var entry in entries)
		{
			if (entry != null && entry.AuthorGuid == authorGuid && !entry.Deleted)
			{
				count++;
			}
		}
		return count;
	}
}

/// <summary>
/// Stable keys for per-profile data. An empty profile keeps the legacy unscoped
/// keys so existing single-profile data remains reachable during startup.
/// </summary>
public static class JournalScope
{
	public static string Fingerprint(string profile)
	{
		if (string.IsNullOrEmpty(profile))
		{
			return "";
		}
		var hash = 14695981039346656037UL;
		unchecked
		{
			foreach (var c in profile)
			{
				hash ^= c;
				hash *= 1099511628211UL;
			}
		}
		return hash.ToString("x16");
	}

	public static string LegacyResumeKey(string journey) => "QSB.Journal.Resume." + journey;

	public static string ResumeKey(string profile, string journey)
	{
		var fingerprint = Fingerprint(profile);
		return fingerprint.Length == 0
			? LegacyResumeKey(journey)
			: "QSB.Journal.Resume." + fingerprint + "." + journey;
	}

	public static string LegacyOwnerKey(string journey, string token) =>
		"QSB.Journal.Owner." + journey + "." + token;

	public static string OwnerKey(string profile, string journey, string token)
	{
		var fingerprint = Fingerprint(profile);
		return fingerprint.Length == 0
			? LegacyOwnerKey(journey, token)
			: "QSB.Journal.Owner." + fingerprint + "." + journey + "." + token;
	}

	public static string LegacyStoreKey(string journey) => TravelJournalStore.SanitizeKey(journey);

	public static string StoreKey(string profile, string journey)
	{
		var fingerprint = Fingerprint(profile);
		if (fingerprint.Length == 0)
		{
			return LegacyStoreKey(journey);
		}
		return TravelJournalStore.SanitizeKey(fingerprint + "_" + LegacyStoreKey(journey));
	}

	public static bool LegacyClaimAllowed(string marker, string fingerprint) =>
		string.IsNullOrEmpty(marker) || marker == fingerprint;
}
