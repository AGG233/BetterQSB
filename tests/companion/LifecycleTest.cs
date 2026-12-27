using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Mono.Cecil;
using Mono.Cecil.Cil;
using QSB.EyeOfTheUniverse.MultiplayerFinale;
using QSB.HelmetRadio;
using QSB.SaveSync;
using Profile = QSB.SaveSync.QSBStandaloneProfileManager.QSBProfileData;

static class LifecycleTest
{
	private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

	private static void Check(bool pass, string name)
	{
		if (!pass) throw new Exception(name);
		Console.WriteLine("PASS " + name);
	}

	static void Main()
	{
		CheckCapture();
		CheckCampfireReset();
		CheckProfiles();
	}

	private static void CheckCapture()
	{
		var type = typeof(HelmetRadioManager);
		var radio = FormatterServices.GetUninitializedObject(type);
		type.GetField("_resampleSource", Private).SetValue(radio, new List<float>());
		var tail = type.GetField("_pttTailFramesLeft", Private);
		var pressed = type.GetField("_wasPtt", Private);
		tail.SetValue(radio, 2);
		pressed.SetValue(radio, true);
		type.GetMethod("ResetCaptureBuffers", Private).Invoke(radio, null);
		Check((int)tail.GetValue(radio) == 0 && !(bool)pressed.GetValue(radio),
			"capture reset discards PTT tail and key state");

		// Unity's microphone is unavailable in Mono. Inspect the woven entry points instead.
		using var module = ModuleDefinition.ReadModule(type.Assembly.Location);
		var methods = module.GetType(type.FullName).Methods;
		foreach (var name in new[] { "StartCapture", "ReleaseCapture", "OnChannelChanged" })
		{
			var body = methods.Single(m => m.Name == name).Body;
			Check(body.Instructions.Any(i => i.Operand is MethodReference call && call.Name == "ResetCaptureBuffers"),
				name + " resets capture buffers");
		}
		Check(!methods.Single(m => m.Name == "PushSample48k").Body.Instructions.Any(i => i.OpCode == OpCodes.Newobj),
			"48 kHz capture loop allocates no per-sample closures or delegates");
	}

	private static void CheckCampfireReset()
	{
		const BindingFlags shared = BindingFlags.NonPublic | BindingFlags.Static;
		var arrival = typeof(CampfireArrival);
		var admission = arrival.GetProperty("Admission", shared);
		var previous = admission.GetValue(null);
		var type = previous.GetType();
		type.GetMethod("Reject", Private).Invoke(previous, null);
		arrival.GetMethod("ResetSession", shared).Invoke(null, null);
		var next = admission.GetValue(null);
		type.GetMethod("Begin", Private).Invoke(next, new object[] { true });
		Check((bool)type.GetProperty("PendingPlacement", Private).GetValue(next) &&
			(bool)type.GetProperty("AwaitingSync", Private).GetValue(next) &&
			(bool)type.GetMethod("TrySync", Private).Invoke(next, null),
			"reconnecting after rejection starts a fresh campfire admission");
	}

	private static void CheckProfiles()
	{
		// The test runner places this executable in a disposable directory.
		var root = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), Guid.NewGuid().ToString("N"));
		var manager = new QSBStandaloneProfileManager();
		var type = manager.GetType();
		var saves = Path.Combine(root, "SteamSaves");
		type.GetField("_profilesPath", Private).SetValue(manager, saves);
		type.GetField("_profileBackupPath", Private).SetValue(manager, Path.Combine(root, "Backup"));
		type.GetField("_profileTempPath", Private).SetValue(manager, Path.Combine(root, "Temp"));
		type.GetField("_jsonSerializer", Private).SetValue(manager, new Newtonsoft.Json.JsonSerializer());
		var current = type.GetProperty("currentProfile");
		var profile = new Profile { profileName = "Reused" };
		var dir = Directory.CreateDirectory(Path.Combine(saves, profile.profileName));
		var marker = Path.Combine(dir.FullName, "companion-profile-id");
		var old = Guid.NewGuid().ToString("N");
		File.WriteAllText(marker, old);
		string Id() => (string)type.GetMethod("GetOrCreateCompanionProfileId", Private).Invoke(manager, null);
		bool Save(bool create) => (bool)type.GetMethod("TrySaveProfile", Private).Invoke(manager,
			new object[] { profile, null, null, null, null, false, create });

		Check(Save(true), "create profile in directory left by older version");
		current.SetValue(manager, profile);
		var fresh = Id();
		Check(Guid.TryParseExact(fresh, "N", out _) && fresh != old && File.ReadAllText(marker) == fresh,
			"new profile never inherits orphaned identity");
		Check(Save(false) && File.ReadAllText(marker) == fresh, "ordinary save preserves identity");
		File.WriteAllText(marker, old);
		Check(Id() == fresh, "active profile identity is cached");
		current.SetValue(manager, new Profile { profileName = "Other" });
		Check(Id() != fresh, "switching profiles invalidates cached identity");
		current.SetValue(manager, profile);
		Check(Id() == old, "switching back reloads persisted identity");
	}
}
