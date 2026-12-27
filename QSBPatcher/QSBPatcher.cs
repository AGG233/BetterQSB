using System;
using System.IO;
using System.Text.RegularExpressions;

namespace QSBPatcher;

public static class QSBPatcher
{
	public static void Main(string[] args)
	{
		var basePath = args.Length > 0 ? args[0] : ".";
		MigrateLegacyCompanionBindings(basePath);

		var gamePath = AppDomain.CurrentDomain.BaseDirectory;

		var steamDLLPath = Path.Combine(basePath, "com.rlabrecque.steamworks.net.dll");

		var managedPath = Path.Combine(gamePath, GetDataPath(gamePath), "Managed");

		File.Copy(steamDLLPath, Path.Combine(managedPath, "com.rlabrecque.steamworks.net.dll"), true);
	}

	private static void MigrateLegacyCompanionBindings(string basePath)
	{
		try
		{
			var newKeysPath = Path.Combine(basePath, "companion-keys.json");
			var configPath = Path.Combine(basePath, "config.json");
			if (HasValidKeysFile(newKeysPath) || !File.Exists(configPath))
			{
				return;
			}

			var json = File.ReadAllText(configPath);
			var match = Regex.Match(
				json,
				"\"companionBindings\"\\s*:\\s*(?:\\{[^{}]*\"value\"\\s*:\\s*\"([^\"]+)\"|\"([^\"]+)\")",
				RegexOptions.CultureInvariant);
			if (!match.Success)
			{
				return;
			}

			var value = !string.IsNullOrWhiteSpace(match.Groups[1].Value)
				? match.Groups[1].Value
				: match.Groups[2].Value;
			if (!string.IsNullOrWhiteSpace(value))
			{
				File.WriteAllText(Path.Combine(basePath, "companion-keys-legacy.txt"), value.Trim());
			}
		}
		catch
		{
			// Best-effort migration only; never block game startup.
		}
	}

	private static bool HasValidKeysFile(string path)
	{
		if (!File.Exists(path))
		{
			return false;
		}

		try
		{
			var content = File.ReadAllText(path).Trim();
			if (content.Length < 4 || content[0] != '{' || content[content.Length - 1] != '}')
			{
				return false;
			}

			return Regex.IsMatch(content, "\"[^\"]+\"\\s*:\\s*\"[^\"]+\"", RegexOptions.CultureInvariant);
		}
		catch
		{
			return false;
		}
	}

	private static string GetDataDirectoryName()
	{
		var gamePath = AppDomain.CurrentDomain.BaseDirectory;
		return $"{GetExecutableName(gamePath)}_Data";
	}

	private static string GetDataPath(string gamePath)
	{
		return Path.Combine(gamePath, $"{GetDataDirectoryName()}");
	}

	private static string GetExecutableName(string gamePath)
	{
		var executableNames = new[] { "Outer Wilds.exe", "OuterWilds.exe" };
		foreach (var executableName in executableNames)
		{
			var executablePath = Path.Combine(gamePath, executableName);
			if (File.Exists(executablePath))
			{
				return Path.GetFileNameWithoutExtension(executablePath);
			}
		}

		throw new FileNotFoundException($"Outer Wilds exe file not found in {gamePath}");
	}
}
