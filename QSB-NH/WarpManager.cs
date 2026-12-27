using HarmonyLib;
using NewHorizons;
using QSB.Menus;
using QSB.Messaging;
using QSB.Player;
using QSB;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Mirror;
using QSB.Patches;
using QSB.Utility;

namespace QSBNH;
public static class WarpManager
{
	internal static bool RemoteWarp = false;

	private enum WarpReservation
	{
		Accepted,
		Loading,
		Cooldown
	}

	private static float _lastWarpAt = float.NegativeInfinity;
	private static int _lastScene = -1;

	private static WarpReservation ReserveWarp()
	{
		if (LoadManager.IsBusy())
		{
			return WarpReservation.Loading;
		}

		if (_lastScene == QSBSceneManager.SceneRevision
			&& UnityEngine.Time.unscaledTime - _lastWarpAt < 2f)
		{
			return WarpReservation.Cooldown;
		}

		_lastScene = QSBSceneManager.SceneRevision;
		_lastWarpAt = UnityEngine.Time.unscaledTime;
		return WarpReservation.Accepted;
	}

	private static string GetWarpDeniedReason(WarpReservation reservation) => reservation switch
	{
		WarpReservation.Loading => "Still loading. Try warping again in a moment.",
		WarpReservation.Cooldown => "A warp was just started. Wait a moment before warping again.",
		_ => "Warp is not available right now."
	};

	private static void NotifyWarpDenied(WarpReservation reservation) =>
		PlayerStatusHUD.Notify(GetWarpDeniedReason(reservation));

	private static void Kick(string reason)
	{
		DebugLog.DebugWrite(reason);
		if (QSBCore.IsHost) return;
		MenuManager.Instance.OnKicked(reason);
		NetworkClient.Disconnect();
	}

	public static void RemoteChangeStarSystem(string system, bool ship, bool vessel, int[] hostAddonHash)
	{
		DebugLog.DebugWrite($"Remote request received to go to {system}");

		if (!NewHorizons.Main.SystemDict.ContainsKey(system))
		{
			// If you can't go to that system then you have to be disconnected
			Kick($"You don't have the mod installed for {system}");
			return;
		}

		var localHash = QSBNH.HashAddonsForSystem(system) ?? Array.Empty<int>();
		var remoteHash = hostAddonHash ?? Array.Empty<int>();
		var missingAddonHashes = remoteHash.Except(localHash).ToArray();
		var extraAddonHashes = localHash.Except(remoteHash).ToArray();

		if (missingAddonHashes.Length > 0)
		{
			Kick($"You are missing {missingAddonHashes.Length} addon(s) that effect {system}");
			return;
		}

		if (extraAddonHashes.Length > 0)
		{
			var extraMods = extraAddonHashes.Select(x => QSBNH.HashToMod(x));

			// TODO: Disable these mods for the client and do not kick them

			Kick($"You have {extraAddonHashes.Length} extra addon(s) that effect {system}. Check the logs.");
			DebugLog.DebugWrite($"You have mods affecting {system} that the host does not: {string.Join(", ", extraMods)}");
			return;
		}

		ExecuteWarp(system, ship, vessel);
	}

	private static void ExecuteWarp(string system, bool ship, bool vessel)
	{
		try
		{
			// Flag to not send a message
			RemoteWarp = true;
			NewHorizons.Main.Instance.ChangeCurrentStarSystem(system, ship, vessel);
		}
		finally
		{
			RemoteWarp = false;
		}
	}

	public class NHWarpMessage : QSBMessage
	{
		private string _starSystem;
		private bool _shipWarp;
		private bool _vesselWarp;
		private int[] _hostAddonHash;

		public NHWarpMessage(string starSystem, bool shipWarp, bool vesselWarp, int[] hostAddonHash = null) : base()
		{
			_starSystem = starSystem;
			_shipWarp = shipWarp;
			_vesselWarp = vesselWarp;
			_hostAddonHash = hostAddonHash ?? QSBNH.HashAddonsForSystem(starSystem) ?? Array.Empty<int>();
		}

		public override void Serialize(NetworkWriter writer)
		{
			base.Serialize(writer);

			writer.Write(_starSystem);
			writer.Write(_shipWarp);
			writer.Write(_vesselWarp);
			writer.Write(_hostAddonHash ?? Array.Empty<int>());
		}

		public override void Deserialize(NetworkReader reader)
		{
			base.Deserialize(reader);

			_starSystem = reader.Read<string>();
			_shipWarp = reader.Read<bool>();
			_vesselWarp = reader.Read<bool>();
			_hostAddonHash = reader.Remaining > 0 ? (reader.Read<int[]>() ?? Array.Empty<int>()) : Array.Empty<int>();
		}

		public override bool AllowRelay(bool fromHost) =>
			fromHost ? To == uint.MaxValue : To == 0;

		public override void OnReceiveRemote()
		{
			if (string.IsNullOrEmpty(_starSystem))
			{
				if (QSBCore.IsHost)
				{
					new WarpDenied("Cannot warp: no star system selected.") { To = From }.Send();
				}
				return;
			}
			if (!QSBCore.IsHost)
			{
				RemoteChangeStarSystem(_starSystem, _shipWarp, _vesselWarp, _hostAddonHash);
				return;
			}

			if (!NewHorizons.Main.SystemDict.ContainsKey(_starSystem))
			{
				new WarpDenied($"Host does not have {_starSystem} installed") { To = From }.Send();
				return;
			}

			var addons = QSBNH.HashAddonsForSystem(_starSystem) ?? Array.Empty<int>();
			if (!new HashSet<int>(addons).SetEquals(_hostAddonHash))
			{
				new WarpDenied($"Different addons for {_starSystem}. Check your New Horizons mods.") { To = From }.Send();
				return;
			}
			var reservation = ReserveWarp();
			if (reservation != WarpReservation.Accepted)
			{
				new WarpDenied(GetWarpDeniedReason(reservation)) { To = From }.Send();
				return;
			}
			new NHWarpMessage(_starSystem, _shipWarp, _vesselWarp, addons).Send();
			ExecuteWarp(_starSystem, _shipWarp, _vesselWarp);
		}
	}

	public class WarpDenied : QSBMessage<string>
	{
		public WarpDenied(string reason) : base(reason) { }
		public override bool AllowRelay(bool fromHost) => fromHost;
		public override void OnReceiveRemote() => PlayerStatusHUD.Notify(Data);
	}

	public class NHWarpPatch : QSBPatch
	{
		public override QSBPatchTypes Type => QSBPatchTypes.OnClientConnect;

		[HarmonyPrefix]
		[HarmonyPatch(typeof(NewHorizons.Main), nameof(NewHorizons.Main.ChangeCurrentStarSystem))]
		public static bool NewHorizons_ChangeCurrentStarSystem(string newStarSystem, bool warp, bool vessel)
		{
			if (!QSBCore.IsInMultiplayer)
			{
				return true;
			}

			if (RemoteWarp)
			{
				// We're being told to warp so just do it
				RemoteWarp = false;
				return true;
			}

			DebugLog.DebugWrite($"Local request received to go to {newStarSystem}");
			if (QSBCore.IsHost)
			{
				if (string.IsNullOrEmpty(newStarSystem) || !NewHorizons.Main.SystemDict.ContainsKey(newStarSystem))
				{
					PlayerStatusHUD.Notify(string.IsNullOrEmpty(newStarSystem)
						? "Cannot warp: no star system selected."
						: $"Host does not have {newStarSystem} installed");
					return false;
				}

				var reservation = ReserveWarp();
				if (reservation != WarpReservation.Accepted)
				{
					NotifyWarpDenied(reservation);
					return false;
				}
				// The host will tell all other users to warp
				DebugLog.DebugWrite($"Host: Telling others to go to {newStarSystem}");
				new NHWarpMessage(newStarSystem, warp, vessel).Send();
				// The host can now warp 
				return true;
			}
			else
			{
				// We're a client that has to tell the host to start warping people
				DebugLog.DebugWrite($"Client: Telling host to send us to {newStarSystem}");
				new NHWarpMessage(newStarSystem, warp, vessel) { To = 0 }.Send();

				// We have to wait for the host to get back to us
				return false;
			}
		}

		[HarmonyPostfix]
		[HarmonyPatch(typeof(NewHorizons.Main), nameof(NewHorizons.Main.ChangeCurrentStarSystem))]
		public static void NewHorizons_ChangeCurrentStarSystem(NewHorizons.Main __instance)
		{
			if (!QSBCore.IsInMultiplayer || QSBPlayerManager.LocalPlayer == null)
			{
				return;
			}

			if (__instance.IsWarpingFromShip)
			{
				// If QSB doesn't say we're piloting the ship then dont keep them on as the one warping
				__instance.GetType().GetProperty(nameof(NewHorizons.Main.IsWarpingFromShip)).SetValue(__instance, QSBPlayerManager.LocalPlayer.FlyingShip);
			}
		}
	}
}
