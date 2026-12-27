using OWML.Common;
using QSB.ItemSync.WorldObjects.Items;
using QSB.Player.TransformSync;
using QSB.Tools.FlashlightTool;
using QSB.Tools.ProbeTool;
using QSB.Utility;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace QSB.Player;

public static class QSBPlayerManager
{
	public static PlayerInfo LocalPlayer
	{
		get
		{
			var localInstance = PlayerTransformSync.LocalInstance;
			if (localInstance == null)
			{
				DebugLog.ToConsole("Error - Trying to get LocalPlayer when the local PlayerTransformSync instance is null." +
					$"{Environment.NewLine} Stacktrace : {Environment.StackTrace} ", MessageType.Error);
				return null;
			}

			return localInstance.Player;
		}
	}
	public static uint LocalPlayerId => LocalPlayer?.PlayerId ?? uint.MaxValue;
	public static uint HostPlayerId
	{
		get
		{
			if (Mirror.NetworkServer.active)
			{
				var id = Mirror.NetworkServer.localConnection?.identity?.netId ?? 0;
				if (id != 0) return id;
			}
			return PlayerList.FirstOrDefault()?.PlayerId ?? 0;
		}
	}

	/// <summary>
	/// called right after player is added
	/// </summary>
	public static Action<PlayerInfo> OnAddPlayer;
	/// <summary>
	/// called right before player is removed
	/// </summary>
	public static Action<PlayerInfo> OnRemovePlayer;

	public static readonly List<PlayerInfo> PlayerList = new();

	public static PlayerInfo GetPlayer(uint id)
	{
		if (id is uint.MaxValue or 0)
		{
			return default;
		}

		var player = PlayerList.FirstOrDefault(x => x.PlayerId == id);
		if (player == null)
		{
			DebugLog.ToConsole($"Error - Player with id {id} does not exist! Stacktrace : {Environment.StackTrace}", MessageType.Error);
			return default;
		}

		return player;
	}

	public static bool PlayerExists(uint id) =>
		id is not (uint.MaxValue or 0) && PlayerList.Any(x => x.PlayerId == id);

	/// <summary>
	/// players whose camera counts as "someone is looking at this".
	/// <para/>
	/// an invisible player is still physically standing in the world, so by default their camera
	/// still counts - only quantum objects pass <paramref name="excludeInvisible"/> and ignore them.
	/// </summary>
	public static List<PlayerInfo> GetPlayersWithCameras(bool includeLocalCamera = true, bool excludeInvisible = false)
	{
		var cameraList = PlayerList
			.Where(x => x.Camera != null
				&& x.PlayerId != LocalPlayerId
				&& (!excludeInvisible || PlayerInterference.CanInfluenceWorld(x)))
			.ToList();

		if (!includeLocalCamera)
		{
			return cameraList;
		}

		if (LocalPlayer == default)
		{
			DebugLog.ToConsole("Error - LocalPlayer is null.", MessageType.Error);
			return cameraList;
		}

		if (LocalPlayer.Camera == null)
		{
			DebugLog.ToConsole("Error - LocalPlayer.Camera is null.", MessageType.Error);
			LocalPlayer.Camera = Locator.GetPlayerCamera();
		}

		if (LocalPlayer.Camera != null && (!excludeInvisible || PlayerInterference.CanInfluenceWorld(LocalPlayer)))
		{
			cameraList.Add(LocalPlayer);
		}

		return cameraList;
	}

	/// <summary>
	/// remote player light sources that are allowed to affect the world right now.
	/// invisible players are excluded, so they can never illuminate (and therefore lock)
	/// a quantum object or light up a mechanism.
	/// </summary>
	public static (Flashlight LocalFlashlight, IEnumerable<QSBFlashlight> RemoteFlashlights) GetPlayerFlashlights()
		=> (PlayerInterference.LocalPlayerCanInfluenceWorld() ? Locator.GetFlashlight() : null,
			PlayerList.Where(x => x.FlashLight != null && PlayerInterference.CanInfluenceWorld(x)).Select(x => x.FlashLight));

	public static (SurveyorProbe LocalProbe, IEnumerable<QSBSurveyorProbe> RemoteProbes) GetPlayerProbes()
		=> (PlayerInterference.LocalPlayerCanInfluenceWorld() ? Locator.GetProbe() : null,
			PlayerList.Where(x => x.Probe != null && PlayerInterference.CanInfluenceWorld(x)).Select(x => x.Probe));

	public static IEnumerable<ThrusterLightTracker> GetThrusterLightTrackers()
		=> PlayerList.Where(PlayerInterference.CanInfluenceWorld)
			.Select(x => x.ThrusterLightTracker)
			.Where(x => x != null);

	public static void ShowAllPlayers(float time = 2f)
		=> PlayerList.ForEach(x => x.SetVisible(true, time));

	public static void HideAllPlayers(float time = 2f)
		=> PlayerList.ForEach(x => x.SetVisible(false, time));

	public static PlayerInfo GetClosestPlayerToWorldPoint(Vector3 worldPoint, bool includeLocalPlayer) => includeLocalPlayer
		? GetClosestPlayerToWorldPoint(PlayerList, worldPoint)
		: GetClosestPlayerToWorldPoint(PlayerList.Where(x => x != LocalPlayer).ToList(), worldPoint);

	public static PlayerInfo GetClosestPlayerToWorldPoint(List<PlayerInfo> playerList, Vector3 worldPoint)
	{
		if (playerList == null)
		{
			DebugLog.ToConsole("Error - Cannot get closest player from null player list.", MessageType.Error);
			return null;
		}

		playerList = playerList.Where(x => x.IsReady && x.Body != null).ToList();

		if (playerList.Count == 0)
		{
			DebugLog.ToConsole("Error - Cannot get closest player from empty (ready) player list.", MessageType.Error);
			return null;
		}

		return playerList.MinBy(x => Vector3.Distance(x.Body.transform.position, worldPoint));
	}

	public static IEnumerable<(PlayerInfo Player, IQSBItem HeldItem)> GetPlayerCarryItems()
		=> PlayerList.Select(x => (x, x.HeldItem));
}
