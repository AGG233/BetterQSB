using HarmonyLib;
using Mirror;
using OWML.Common;
using OWML.ModHelper;
using QSB.Localization;
using QSB.Menus;
using QSB.Messaging;
using QSB.Patches;
using QSB.SaveSync;
using QSB.ServerSettings;
using QSB.Utility;
using QSB.WorldSync;
using Steamworks;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using QSB.API;
using QSB.BodyCustomization;
using QSB.EchoesOfTheEye.DreamLantern;
using QSB.Inputs;
using QSB.TriggerSync.WorldObjects;
using QSB.Player;
using QSB.Player.Messages;
using QSB.Player.TransformSync;
using QSB.Spectate;
using QSB.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using QSB.Utility.Deterministic;

/*
	Copyright (C) 2020 - 2025
			Henry Pointer (_nebula / misternebula),
			Will Corby (JohnCorby),
			Aleksander Waage (AmazingAlek),
			Ricardo Lopes (Raicuparta)

	This program is free software: you can redistribute it and/or
	modify it under the terms of the GNU Affero General Public License
	as published by the Free Software Foundation, either version 3 of
	the License, or (at your option) any later version.

	This program is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY;
	without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.
	See the GNU Affero General Public License for more details.

	You should have received a copy of the GNU Affero General Public License along with this program. If not, see https://www.gnu.org/licenses/.

	This work is unofficial Fan Content created under permission from the Mobius Digital Fan Content Policy.
	It includes materials which are the property of Mobius Digital and it is neither approved nor endorsed by Mobius Digital.
*/

namespace QSB;

public class QSBCore : ModBehaviour
{
	public static IModHelper Helper { get; private set; }
	public static string DefaultServerIP;
	public static AssetBundle NetworkAssetBundle { get; private set; }
	public static AssetBundle ConversationAssetBundle { get; private set; }
	public static AssetBundle HUDAssetBundle { get; private set; }
	public static bool IsHost => NetworkServer.active || (IsInMultiplayer && MenuManager.Instance.WillBeHost);
	public static bool IsInMultiplayer;
	public static string QSBVersion => Helper.Manifest.Version;
	public static string GameVersion =>
		// ignore the last patch numbers like the title screen does
		Application.version.Split('.').Take(3).Join(delimiter: ".");
	public static bool DLCInstalled => EntitlementsManager.IsDlcOwned() == EntitlementsManager.AsyncOwnershipStatus.Owned;
	public static bool UseKcpTransport { get; private set; }
	public static ushort KcpPort { get; private set; } = 7777;
	public static bool ShowPlayerNames { get; private set; }
	public static bool ShipDamage { get; private set; }
	public static bool ShowExtraHUDElements { get; private set; }
	public static bool AlwaysShowPlanetIcons { get; private set; }

	/// <summary>
	/// host setting: let every Stranger artifact be picked up several times <br/>
	/// see <see cref="EchoesOfTheEye.DreamLantern.ArtifactPool.ArtifactPoolManager"/>
	/// </summary>
	public static bool ExtraArtifacts { get; private set; }


	public static bool TextChatInput { get; private set; }
	public static string SkinVariation { get; private set; } = "Default";
	public static string JetpackVariation { get; private set; } = "Orange";
	public static int Timeout { get; private set; }

	public static GameVendor GameVendor { get; private set; } = GameVendor.None;
	public static bool IsStandalone => GameVendor is GameVendor.Epic or GameVendor.Steam;
	public static IProfileManager ProfileManager => IsStandalone
		? QSBStandaloneProfileManager.SharedInstance
		: QSBMSStoreProfileManager.SharedInstance;
	public static readonly DebugSettings DebugSettings = new();

	/// <summary>
	/// toggle invisibility without changing physics or story triggers
	/// </summary>
	public static Key InvisibilityKey { get; private set; } = Key.V;

	/// <summary>
	/// toggle the observer mode (watch through another player's camera)
	/// </summary>
	public static Key SpectateKey { get; private set; } = Key.B;

	/// <summary>
	/// while spectating: previous player, next player
	/// </summary>
	public static Key SpectatePreviousKey { get; private set; } = Key.LeftArrow;
	public static Key SpectateNextKey { get; private set; } = Key.RightArrow;

	/// <summary>
	/// while spectating: switch between following the target's view and the free-look camera
	/// </summary>
	public static Key SpectateViewKey { get; private set; } = Key.T;

	/// <summary>
	/// default spectate view mode from the config. true = follow the target's own view direction.
	/// </summary>
	public static bool SpectateFollowView { get; private set; } = true;

	public static Assembly QSBNHAssembly = null;

	public static event Action OnSkinsBundleLoaded;

	public override object GetApi() => new QSBAPI();

	private static void DetermineGameVendor()
	{
		var gameAssemblyTypes = typeof(AstroObject).Assembly.GetTypes();
		var isEpic = gameAssemblyTypes.Any(x => x.Name == "EpicEntitlementRetriever");
		var isSteam = gameAssemblyTypes.Any(x => x.Name == "SteamEntitlementRetriever");
		var isUWP = gameAssemblyTypes.Any(x => x.Name == "MSStoreEntitlementRetriever");

		if (isEpic && !isSteam && !isUWP)
		{
			GameVendor = GameVendor.Epic;
		}
		else if (!isEpic && isSteam && !isUWP)
		{
			GameVendor = GameVendor.Steam;
		}
		else if (!isEpic && !isSteam && isUWP)
		{
			GameVendor = GameVendor.Gamepass;
		}
		else
		{
			// ???
			DebugLog.ToConsole($"FATAL - Could not determine game vendor.", MessageType.Fatal);
		}

		DebugLog.ToConsole($"Determined game vendor as {GameVendor}", MessageType.Info);
	}

	private bool _steamworksInitialized;

	public void Awake()
	{
		// no, we cant localize this - languages are loaded after the splash screen
		UIHelper.ReplaceUI(UITextType.PleaseUseController,
			"<color=orange>Quantum Space Buddies</color> is best experienced with friends...");

		DetermineGameVendor();

		QSBPatchManager.Init();
		QSBPatchManager.DoPatchType(QSBPatchTypes.OnModStart);

		if (GameVendor != GameVendor.Steam)
		{
			DebugLog.DebugWrite($"Not steam, initializing Steamworks...");

			if (!Packsize.Test())
			{
				DebugLog.ToConsole("[Steamworks.NET] Packsize Test returned false, the wrong version of Steamworks.NET is being run in this platform.", MessageType.Error);
			}

			if (!DllCheck.Test())
			{
				DebugLog.ToConsole("[Steamworks.NET] DllCheck Test returned false, One or more of the Steamworks binaries seems to be the wrong version.", MessageType.Error);
			}

			// from facepunch.steamworks SteamClient.cs
			// Normally, Steam sets these env vars when launching the game through the Steam library.
			// These would also be set when running the .exe directly, thanks to Steam's "DRM" in the exe.
			// We're setting these manually to 480 - an AppID that every Steam account owns by default.
			// This tells Steam and Steamworks that the user is playing a game they own.
			// This lets anyone use Steamworks, even if they don't own Outer Wilds.
			// We also don't have to worry about Steam achievements or DLC in this case.
			Environment.SetEnvironmentVariable("SteamAppId", "480");
			Environment.SetEnvironmentVariable("SteamGameId", "480");

			if (!SteamAPI.Init())
			{
				DebugLog.ToConsole($"FATAL - SteamAPI.Init() failed. Do you have Steam open, and are you logged in?", MessageType.Fatal);
				return;
			}

			_steamworksInitialized = true;
		}
		else
		{
			try
			{
				SteamRerouter.ModSide.Interop.Init();
			}
			catch (Exception ex)
			{
				DebugLog.ToConsole($"Warning - SteamRerouter failed to initialize: {ex}", MessageType.Warning);
			}

			DebugLog.DebugWrite($"Is steam - overriding AppID");
			OverrideAppId();
		}
	}

	public void OverrideAppId()
	{
		// Normally, Steam sets env vars when launching the game through the Steam library.
		// These would also be set when running the .exe directly, thanks to Steam's "DRM" in the exe.
		// However, for Steam players to be able to join non-Steam players, everyone has to be using Steamworks with the same AppID.
		// At this point, OW has already initialized Steamworks.
		// Since we handle achievements and DLC ownership in the rerouter, we need to re-initialize Steamworks with the new AppID.

		// (Also, Mobius forgor to change some default Steamworks code, so sometimes these env vars aren't set at all.
		// In this instance the overlay and achievements also don't work, but we can't fix that here.)

		var instance = SteamManager.s_instance;
		if (instance == null)
		{
			DebugLog.ToConsole("Warning - SteamManager.s_instance is null, skipping OverrideAppId.", MessageType.Warning);
			return;
		}

		var wasInitialized = instance.m_bInitialized;

		// reset steamworks instance
		SteamManager.s_EverInitialized = false;
		instance.m_bInitialized = false;
		SteamManager.s_instance = null;

		// Releases pointers and frees memory used by Steam to manage the current game.
		// Does not unhook the overlay, so we dont have to worry about that :peepoHappy:
		if (wasInitialized)
		{
			instance.m_GamepadTextInputDismissed?.Dispose();
			instance.m_GamepadTextInputDismissed = null;
			SteamAPI.Shutdown();
		}

		// Set the env vars to an AppID that everyone owns by default.
		// from facepunch.steamworks SteamClient.cs
		Environment.SetEnvironmentVariable("SteamAppId", "480");
		Environment.SetEnvironmentVariable("SteamGameId", "480");

		// Re-initialize Steamworks.
		instance.InitializeOnAwake();

		if (instance.m_bInitialized && instance.enabled)
		{
			instance.OnEnable();
		}
	}

	public void OnDestroy()
	{
		if (_steamworksInitialized)
		{
			SteamAPI.Shutdown();
		}
	}

	public void Start()
	{
		Helper = ModHelper;
		DebugLog.ToConsole($"* Start of QSB version {QSBVersion} - authored by {Helper.Manifest.Author}", MessageType.Info);

		CheckNewHorizons();

		RegisterAddons();

		InitAssemblies();

		// init again to get addon patches
		QSBPatchManager.Init();

		LoadBundleAsync("qsb_network_big");
		LoadBundleAsync("qsb_skins", request => BodyCustomizer.Instance.OnBundleLoaded(request.assetBundle));

		NetworkAssetBundle = LoadBundle("qsb_network");
		ConversationAssetBundle = LoadBundle("qsb_conversation");
		HUDAssetBundle = LoadBundle("qsb_hud");

		if (NetworkAssetBundle == null || ConversationAssetBundle == null || HUDAssetBundle == null)
		{
			DebugLog.ToConsole($"FATAL - An assetbundle is missing! Re-install mod or contact devs.", MessageType.Fatal);
			return;
		}

		DeterministicManager.Init();
		QSBLocalization.Init();
		CompanionKeys.BindingsChanged -= RefreshCachedShortcutKeys;
		CompanionKeys.BindingsChanged += RefreshCachedShortcutKeys;
		CompanionKeyStore.Load(ModHelper.Config);
		RefreshCachedShortcutKeys();

		var components = typeof(IAddComponentOnStart).GetDerivedTypes()
			.Select(x => gameObject.AddComponent(x))
			.ToArray();

		QSBWorldSync.Managers = components.OfType<WorldObjectManager>().ToArray();
		QSBPatchManager.OnPatchType += OnPatchType;
		QSBPatchManager.OnUnpatchType += OnUnpatchType;
	}

	private AssetBundle LoadBundle(string bundleName)
	{
		var timer = new Stopwatch();
		timer.Start();
		var ret = Helper.Assets.LoadBundle(Path.Combine("AssetBundles", bundleName));
		timer.Stop();
		DebugLog.ToConsole($"Bundle {bundleName} loaded in {timer.ElapsedMilliseconds} ms!", MessageType.Success);
		return ret;
	}

	private void LoadBundleAsync(string bundleName, Action<AssetBundleCreateRequest> runOnLoaded = null)
	{
		DebugLog.DebugWrite($"Loading {bundleName}...", MessageType.Info);
		var timer = new Stopwatch();
		timer.Start();
		var path = Path.Combine(ModHelper.Manifest.ModFolderPath, "AssetBundles", bundleName);
		var request = AssetBundle.LoadFromFileAsync(path);
		request.completed += _ =>
		{
			timer.Stop();
			DebugLog.ToConsole($"Bundle {bundleName} loaded in {timer.ElapsedMilliseconds} ms!", MessageType.Success);
			runOnLoaded?.Invoke(request);
		};
	}

	private static void OnPatchType(QSBPatchTypes type)
	{
		if (type == QSBPatchTypes.OnClientConnect)
		{
			Application.runInBackground = true;
		}
	}

	private static void OnUnpatchType(QSBPatchTypes type)
	{
		if (type == QSBPatchTypes.OnClientConnect)
		{
			Application.runInBackground = false;
		}
	}

	public static readonly SortedDictionary<string, IModBehaviour> Addons = new();
	public static readonly List<string> CosmeticAddons = new();

	private void RegisterAddons()
	{
		var addons = GetDependants();
		foreach (var addon in addons)
		{
			DebugLog.DebugWrite($"Registering addon {addon.ModHelper.Manifest.UniqueName}");
			Addons.Add(addon.ModHelper.Manifest.UniqueName, addon);
		}
	}

	/// <summary>
	/// Registers an addon that shouldn't be considered for hash checks when joining.
	/// This addon MUST NOT create any WorldObjects or NetworkBehaviours.
	/// </summary>
	/// <param name="addon">The behaviour of the addon.</param>
	public static void RegisterNotRequiredForAllPlayers(IModBehaviour addon)
	{
		var uniqueName = addon.ModHelper.Manifest.UniqueName;
		var addonAssembly = addon.GetType().Assembly;

		foreach (var type in addonAssembly.GetTypes())
		{
			if (typeof(WorldObjectManager).IsAssignableFrom(type) ||
				typeof(IWorldObject).IsAssignableFrom(type) ||
				typeof(NetworkBehaviour).IsAssignableFrom(type))
			{
				DebugLog.ToConsole($"Addon \"{uniqueName}\" cannot be cosmetic, as it creates networking objects.", MessageType.Error);
				return;
			}
		}

		DebugLog.DebugWrite($"Registering {uniqueName} as a cosmetic addon.");
		CosmeticAddons.Add(uniqueName);
	}

	private static void InitAssemblies()
	{
		static void Init(Assembly assembly)
		{
			DebugLog.DebugWrite(assembly.ToString());
			assembly
				.GetTypes()
				.SelectMany(x => x.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly))
				.Where(x => x.IsDefined(typeof(RuntimeInitializeOnLoadMethodAttribute)))
				.ForEach(x => x.Invoke(null, null));
		}

		DebugLog.DebugWrite("Running RuntimeInitializeOnLoad methods for our assemblies", MessageType.Info);
		foreach (var path in Directory.EnumerateFiles(Helper.Manifest.ModFolderPath, "*.dll"))
		{
			if (Path.GetFileNameWithoutExtension(path) == "QSB-NH")
			{
				continue;
			}

			var assembly = Assembly.LoadFile(path);
			Init(assembly);
		}

		foreach (var addon in Addons.Values)
		{
			var assembly = addon.GetType().Assembly;
			Init(assembly);
		}

		DebugLog.DebugWrite("Assemblies initialized", MessageType.Success);
	}

	public override void SetupOptionsMenu(IOptionsMenuManager optionsMenuManager)
	{
		QSBKeybindingsMenu.Setup(this, optionsMenuManager);
	}

	public override void CleanupOptionsMenu()
	{
		QSBKeybindingsMenu.Cleanup();
	}

	private static void RefreshCachedShortcutKeys()
	{
		InvisibilityKey = CompanionKeys.Get(Key.V);
		SpectateKey = CompanionKeys.Get(Key.B);
		SpectateViewKey = CompanionKeys.Get(Key.T);
		SpectatePreviousKey = CompanionKeys.Get(Key.LeftArrow);
		SpectateNextKey = CompanionKeys.Get(Key.RightArrow);
	}

	public override void Configure(IModConfig config)
	{
		DebugSettings.Update(config);
		CompanionKeyStore.Load(config);
		RefreshCachedShortcutKeys();

		Application.logMessageReceived -= OnDebugLog;

		if (DebugSettings.HookDebugLogs)
		{
			Application.logMessageReceived += OnDebugLog;
		}

		// Configure gets called before Start, so these might not exist yet
		if (GetComponent<DebugActions>() != null)
		{
			GetComponent<DebugActions>().enabled = DebugSettings.DebugMode;
			GetComponent<DebugGUI>().enabled = DebugSettings.DebugMode;
		}

		DebugCameraSettings.UpdateFromDebugSetting();

		Timeout = config.GetSettingsValue<int>("timeout");
		UseKcpTransport = config.GetSettingsValue<bool>("useKcpTransport") || DebugSettings.AutoStart;
		var foundValue = config.GetSettingsValue<int>("kcpPort");
		KcpPort = (ushort)Mathf.Clamp(foundValue, ushort.MinValue, ushort.MaxValue);
		QSBNetworkManager.UpdateTransport();

		DefaultServerIP = config.GetSettingsValue<string>("defaultServerIP");
		ShowPlayerNames = config.GetSettingsValue<bool>("showPlayerNames");
		ShipDamage = config.GetSettingsValue<bool>("shipDamage");
		ShowExtraHUDElements = config.GetSettingsValue<bool>("showExtraHud");
		TextChatInput = config.GetSettingsValue<bool>("textChatInput");
		AlwaysShowPlanetIcons = config.GetSettingsValue<bool>("alwaysShowPlanetIcons");

		ExtraArtifacts = config.GetSettingsValue<bool>("extraArtifacts");
		var follow = config.GetSettingsValue<bool>("spectateFollowView");
		if (follow != SpectateFollowView)
		{
			SpectateFollowView = follow;
			var manager = SpectateManager.Instance;
			if (manager != null && manager.IsSpectating && manager.FollowTargetView != follow)
			{
				manager.ToggleViewMode();
			}
		}

		SkinVariation = config.GetSettingsValue<string>("skinType");
		JetpackVariation = config.GetSettingsValue<string>("jetpackType");

		if (IsHost)
		{
			ServerSettingsManager.ServerShowPlayerNames = ShowPlayerNames;
			ServerSettingsManager.ServerAlwaysShowPlanetIcons = AlwaysShowPlanetIcons;
			ServerSettingsManager.ServerExtraArtifacts = ExtraArtifacts;
			new ServerSettingsMessage().Send();
		}

		if (IsInMultiplayer)
		{
			new PlayerInformationMessage().Send();
		}
	}

	private void Update()
	{
		if (_steamworksInitialized)
		{
			SteamAPI.RunCallbacks();
		}

		QSBInflationTrigger.Current?.Tick();
		Companion.CompanionSession.Tick();
		CompanionCode.Update();
		// SpectateManager handles the respawn map separately from live controls.
		if (PlayerTransformSync.LocalInstance?.Player?.IsDead == true) return;
		if (CompanionCode.Unlocked && Companion.CompanionSession.CanType && !Companion.CompanionSession.BlockShortcuts
			&& PressedThisFrame(CompanionKeys.Get(Key.F7)))
		{
			Companion.CompanionSession.SetEnabled(!Companion.CompanionSession.Enabled);
			PlayerStatusHUD.Notify(Companion.CompanionSession.Chinese
				? (Companion.CompanionSession.Enabled ? "已开启无剧透模式" : "已关闭无剧透模式")
				: (Companion.CompanionSession.Enabled ? "Spoiler-free mode ON" : "Spoiler-free mode OFF"));
		}
		if (!Companion.CompanionSession.Enabled || Companion.CompanionSession.Modal) return;
		if (Companion.CompanionSession.FinaleActive)
		{
			if (QSBInflationTrigger.Current.CanReadJournal) UpdateInvisibilityToggle();
			return;
		}

		UpdateInvisibilityToggle();
		UpdateSpectateToggle();
	}

	/// <summary>
	/// keys are read directly from the devices so that they keep working while spectating
	/// (when all of the game's own inputs are disabled).
	/// </summary>
	private static bool PressedThisFrame(Key key)
	{
		if (Keyboard.current == null || !Keyboard.current[key].wasPressedThisFrame)
		{
			return false;
		}

		// don't steal keys from menus, the map, the ship log or the text chat
		if (OWTime.IsPaused() || OWInput.IsInputMode(InputMode.None))
		{
			return false;
		}

		if (OWInput.IsInputMode(InputMode.Menu | InputMode.Map | InputMode.KeyboardInput))
		{
			return false;
		}

		return CompanionShortcutGate.Allows(OWInput.GetInputMode(), QSBSpectateInput.IsSpectating);
	}

	private static void UpdateInvisibilityToggle()
	{
		if (!PressedThisFrame(InvisibilityKey))
		{
			return;
		}

		// the key works in singleplayer too, but only to tell the player why nothing happened
		if (!IsInMultiplayer)
		{
			PlayerStatusHUD.Notify("Invisibility is multiplayer only - host or join first");
			return;
		}

		QSBInvisibility.Toggle();
	}

	private static void UpdateSpectateToggle()
	{
		if (!PressedThisFrame(SpectateKey))
		{
			return;
		}

		if (!IsInMultiplayer)
		{
			PlayerStatusHUD.Notify("Spectating is multiplayer only - host or join first");
			return;
		}

		var spectateManager = SpectateManager.Instance;
		if (spectateManager == null)
		{
			return;
		}

		if (spectateManager.IsSpectating)
		{
			spectateManager.StopSpectating();
		}
		else
		{
			spectateManager.StartSpectating();
		}
	}

	/// <summary>
	/// called when unity does Debug log
	/// </summary>
	private static void OnDebugLog(string condition, string stackTrace, LogType logType)
	{
		DebugLog.ToConsole($"[Debug] {condition}" + (stackTrace != string.Empty ? $"\nStacktrace: {stackTrace}" : string.Empty), logType switch
		{
			LogType.Error => MessageType.Error,
			LogType.Assert => MessageType.Error,
			LogType.Warning => MessageType.Warning,
			LogType.Log => MessageType.Message,
			LogType.Exception => MessageType.Error,
			_ => throw new ArgumentOutOfRangeException(nameof(logType), logType, null)
		});
	}

	private void CheckNewHorizons()
	{
		if (ModHelper.Interaction.ModExists("xen.NewHorizons"))
		{
			// NH compat has to be in a different DLL since it uses IAddComponentOnStart, and depends on the NH DLL.
			QSBNHAssembly = Assembly.LoadFrom(Path.Combine(ModHelper.Manifest.ModFolderPath, "QSB-NH.dll"));
			gameObject.AddComponent(QSBNHAssembly.GetType("QSBNH.QSBNH", true));
		}
	}
}
