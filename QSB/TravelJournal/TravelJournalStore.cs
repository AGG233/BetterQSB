using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace QSB.TravelJournal;

/// <summary>
/// Per-profile, per-Journey local persistence for authored entries. Writes go to a temporary file
/// first, then replace the target while keeping the previous version as a backup.
/// </summary>
public static class TravelJournalStore
{
	public const string FolderName = "TravelJournal";

	public static string FolderPath
	{
		get
		{
			try
			{
				var modFolder = QSBCore.Helper != null && QSBCore.Helper.Manifest != null
					? QSBCore.Helper.Manifest.ModFolderPath
					: null;
				if (!string.IsNullOrEmpty(modFolder))
				{
					return Path.Combine(modFolder, FolderName);
				}
			}
			catch (Exception)
			{
				// Fall through to the Unity data directory.
			}

			return Path.Combine(Application.persistentDataPath, FolderName);
		}
	}

	public static string SanitizeKey(string journey)
	{
		if (string.IsNullOrEmpty(journey))
		{
			return "local";
		}

		var builder = new StringBuilder(journey.Length);
		foreach (var c in journey)
		{
			if (char.IsLetterOrDigit(c) || c == '_' || c == '-')
			{
				builder.Append(c);
			}
		}

		var cleaned = builder.ToString();
		if (cleaned.Length == 0)
		{
			// Stable non-cryptographic hash for unusual journey ids.
			uint hash = 2166136261;
			foreach (var c in journey)
			{
				hash ^= c;
				hash *= 16777619;
			}
			return "j" + hash.ToString("x8");
		}

		if (cleaned.Length > 64)
		{
			return cleaned.Substring(0, 64);
		}
		return cleaned;
	}

	public static string JournalPath(string key) =>
		Path.Combine(FolderPath, "journal_" + SanitizeKey(key) + ".json");

	public static string MemorialPath(string key) =>
		Path.Combine(FolderPath, "memorial_" + SanitizeKey(key) + ".txt");

	public static bool HasJournal(string key)
	{
		var path = JournalPath(key);
		return File.Exists(path) || File.Exists(path + ".bak");
	}

	public static List<JournalEntry> Load(string key, string journey)
	{
		var path = JournalPath(key);
		if (TryRead(path, journey, out var entries))
		{
			return entries;
		}

		var backup = path + ".bak";
		if (TryRead(backup, journey, out entries))
		{
			return entries;
		}

		return new List<JournalEntry>();
	}

	public static bool Save(string key, string journey, IEnumerable<JournalEntry> ownEntries)
	{
		if (string.IsNullOrEmpty(key))
		{
			return false;
		}

		try
		{
			var file = new JournalFile
			{
				FormatVersion = 1,
				JourneyId = journey ?? "",
				Entries = ownEntries != null ? ownEntries.Where(e => e != null).ToList() : new List<JournalEntry>()
			};
			var json = JsonUtility.ToJson(file, true);
			return AtomicWriteText(JournalPath(key), json);
		}
		catch (Exception ex)
		{
			Debug.LogWarning("[TravelJournal] Save failed: " + ex.Message);
			return false;
		}
	}

	public static bool SaveMemorial(string key, string content)
	{
		if (string.IsNullOrEmpty(key) || content == null)
		{
			return false;
		}

		try
		{
			return AtomicWriteText(MemorialPath(key), content);
		}
		catch (Exception ex)
		{
			Debug.LogWarning("[TravelJournal] Memorial save failed: " + ex.Message);
			return false;
		}
	}

	public static bool AtomicWriteText(string path, string text)
	{
		if (string.IsNullOrEmpty(path))
		{
			return false;
		}

		var directory = Path.GetDirectoryName(path);
		var temp = path + ".tmp";
		var backup = path + ".bak";
		try
		{
			if (!string.IsNullOrEmpty(directory))
			{
				Directory.CreateDirectory(directory);
			}

			var bytes = new UTF8Encoding(false).GetBytes(text ?? "");
			using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
			{
				stream.Write(bytes, 0, bytes.Length);
				stream.Flush(true);
			}

			if (File.Exists(path))
			{
				try
				{
					File.Replace(temp, path, backup);
				}
				catch (Exception)
				{
					try
					{
						File.Copy(path, backup, true);
					}
					catch (Exception)
					{
						// The primary write below is still attempted even if the backup copy fails.
					}
					File.Copy(temp, path, true);
					TryDelete(temp);
				}
			}
			else
			{
				File.Move(temp, path);
			}
			return true;
		}
		catch (Exception ex)
		{
			TryDelete(temp);
			Debug.LogWarning("[TravelJournal] Atomic write failed: " + ex.Message);
			return false;
		}
	}

	private static bool TryRead(string path, string journey, out List<JournalEntry> entries)
	{
		entries = null;
		try
		{
			if (!File.Exists(path))
			{
				return false;
			}

			var json = File.ReadAllText(path, Encoding.UTF8);
			if (string.IsNullOrWhiteSpace(json))
			{
				return false;
			}

			var file = JsonUtility.FromJson<JournalFile>(json);
			if (file == null || file.FormatVersion != 1 || file.JourneyId != journey || file.Entries == null)
			{
				return false;
			}

			var byId = new Dictionary<string, JournalEntry>();
			foreach (var raw in file.Entries)
			{
				if (raw == null)
				{
					continue;
				}

				var entry = raw.Clone();
				entry.LocalOwner = true;
				if (string.IsNullOrEmpty(entry.Id))
				{
					entry.Id = Guid.NewGuid().ToString("N");
				}
				if (entry.Version < 1)
				{
					entry.Version = 1;
				}

				if (!JournalWire.Normalize(entry, fromRemote: false, out _))
				{
					continue;
				}

				if (!byId.TryGetValue(entry.Id, out var existing) || entry.Version > existing.Version)
				{
					byId[entry.Id] = entry;
				}
			}

			entries = byId.Values.ToList();
			return true;
		}
		catch (Exception)
		{
			entries = null;
			return false;
		}
	}

	private static void TryDelete(string path)
	{
		try
		{
			if (File.Exists(path))
			{
				File.Delete(path);
			}
		}
		catch (Exception)
		{
			// Best effort cleanup of a failed temporary write.
		}
	}
}
