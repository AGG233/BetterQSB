using System;
using System.Collections.Generic;
using System.IO;
using OWML.Common;
using QSB.Utility;

namespace QSB.Inputs;

/// <summary>
/// Persists companion shortcut keybindings in <c>companion-keys.json</c>, with one-time
/// migration from the legacy comma-separated <c>companionBindings</c> config entry.
/// </summary>
internal static class CompanionKeyStore
{
	private const string FileName = "companion-keys.json";
	private static bool _loaded;

	public static void Load(IModConfig legacyConfig = null)
	{
		var helper = QSBCore.Helper;
		if (_loaded || helper == null)
		{
			return;
		}
		_loaded = true;

		var filePath = Path.Combine(helper.Manifest.ModFolderPath, FileName);
		if (File.Exists(filePath))
		{
			try
			{
				var map = helper.Storage.Load<Dictionary<string, string>>(FileName, false);
				if (ApplyMap(map, out var migratedPartially))
				{
					if (migratedPartially)
					{
						Save();
					}
					return;
				}
				DebugLog.ToConsole($"Invalid {FileName}; falling back to default shortcuts.", MessageType.Warning);
			}
			catch (Exception ex)
			{
				DebugLog.ToConsole($"Failed to load {FileName}: {ex.Message}", MessageType.Warning);
			}
		}

		// Migrate legacy comma-separated companionBindings captured by QSBPatcher before OWML FixConfigs stripped it.
		var legacyFile = Path.Combine(helper.Manifest.ModFolderPath, "companion-keys-legacy.txt");
		if (File.Exists(legacyFile))
		{
			try
			{
				var raw = File.ReadAllText(legacyFile).Trim();
				if (!string.IsNullOrWhiteSpace(raw) && CompanionKeys.ConfigurePartial(raw))
				{
					if (Save())
					{
						try { File.Delete(legacyFile); } catch { }
					}
					return;
				}

				PreserveMalformedLegacyFile(legacyFile);
			}
			catch (Exception ex)
			{
				DebugLog.ToConsole($"Failed to migrate legacy shortcuts from {Path.GetFileName(legacyFile)}: {ex.Message}", MessageType.Warning);
				PreserveMalformedLegacyFile(legacyFile);
			}
		}

		// Migrate legacy comma-separated companionBindings if present in an older config.json.
		if (legacyConfig != null && legacyConfig.Settings != null
			&& legacyConfig.Settings.ContainsKey("companionBindings"))
		{
			try
			{
				var legacy = legacyConfig.GetSettingsValue<string>("companionBindings");
				if (!string.IsNullOrWhiteSpace(legacy) && CompanionKeys.ConfigurePartial(legacy))
				{
					Save();
					return;
				}
			}
			catch
			{
				// Ignore malformed legacy entry and keep defaults.
			}
		}

		CompanionKeys.ResetDefaults();
	}

	public static bool Save()
	{
		var helper = QSBCore.Helper;
		if (helper == null)
		{
			return false;
		}

		try
		{
			var map = new Dictionary<string, string>(CompanionKeys.Count);
			for (var i = 0; i < CompanionKeys.Count; i++)
			{
				map[CompanionKeys.Actions[i].Id] = CompanionKeys.GetAt(i).ToString();
			}
			helper.Storage.Save(map, FileName);
			return true;
		}
		catch (Exception ex)
		{
			DebugLog.ToConsole($"Failed to save {FileName}: {ex.Message}", MessageType.Warning);
			return false;
		}
	}

	private static void PreserveMalformedLegacyFile(string legacyFile)
	{
		try
		{
			if (!File.Exists(legacyFile))
			{
				return;
			}
			var backupPath = legacyFile + ".bak";
			if (File.Exists(backupPath))
			{
				File.Delete(backupPath);
			}
			File.Move(legacyFile, backupPath);
			DebugLog.ToConsole(
				$"Malformed legacy shortcut file preserved as {Path.GetFileName(backupPath)}; using default shortcuts.",
				MessageType.Warning);
		}
		catch
		{
			// Leave the legacy file untouched if renaming fails.
		}
	}

	private static bool ApplyMap(Dictionary<string, string> map, out bool migratedPartially)
	{
		migratedPartially = false;
		if (map == null || map.Count == 0)
		{
			return false;
		}

		var parts = new string[CompanionKeys.Count];
		for (var i = 0; i < CompanionKeys.Count; i++)
		{
			var action = CompanionKeys.Actions[i];
			parts[i] = map.TryGetValue(action.Id, out var keyName) && !string.IsNullOrWhiteSpace(keyName)
				? keyName.Trim()
				: action.DefaultKey.ToString();
		}

		var csv = string.Join(",", parts);
		if (CompanionKeys.Configure(csv))
		{
			return true;
		}

		if (CompanionKeys.ConfigurePartial(csv))
		{
			migratedPartially = true;
			return true;
		}

		return false;
	}
}
