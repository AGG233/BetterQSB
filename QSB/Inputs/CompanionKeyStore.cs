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
				if (ApplyMap(map))
				{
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
				try { File.Delete(legacyFile); } catch { }
				if (!string.IsNullOrWhiteSpace(raw) && CompanionKeys.Configure(raw))
				{
					Save();
					return;
				}
			}
			catch
			{
				// Ignore malformed legacy handoff file and continue fallback checks.
			}
		}

		// Migrate legacy comma-separated companionBindings if present in an older config.json.
		if (legacyConfig != null && legacyConfig.Settings != null
			&& legacyConfig.Settings.ContainsKey("companionBindings"))
		{
			try
			{
				var legacy = legacyConfig.GetSettingsValue<string>("companionBindings");
				if (!string.IsNullOrWhiteSpace(legacy) && CompanionKeys.Configure(legacy))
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

	public static void Save()
	{
		var helper = QSBCore.Helper;
		if (helper == null)
		{
			return;
		}

		try
		{
			var map = new Dictionary<string, string>(CompanionKeys.Count);
			for (var i = 0; i < CompanionKeys.Count; i++)
			{
				map[CompanionKeys.Actions[i].Id] = CompanionKeys.GetAt(i).ToString();
			}
			helper.Storage.Save(map, FileName);
		}
		catch (Exception ex)
		{
			DebugLog.ToConsole($"Failed to save {FileName}: {ex.Message}", MessageType.Warning);
		}
	}

	private static bool ApplyMap(Dictionary<string, string> map)
	{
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

		return CompanionKeys.Configure(string.Join(",", parts));
	}
}
