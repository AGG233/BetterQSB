using QSB.Player.TransformSync;

namespace QSB.Player;

/// <summary>
/// Filters quantum observation and personal light sources. Physical occupancy,
/// story triggers and ghost perception still use the normal player list.
/// </summary>
public static class PlayerInterference
{
	/// <summary>
	/// can this player affect the world of other players? <br/>
	/// this is deliberately about "affecting the world", not about rendering. <br/>
	/// a player can be rendered invisible without being unable to affect the world, and vice versa.
	/// </summary>
	public static bool CanInfluenceWorld(PlayerInfo player)
	{
		if (player == null)
		{
			// unknown player - assume they matter
			return true;
		}

		return !player.IsDeadOrAwaitingRespawn && !player.IsInvisible;
	}

	/// <summary>
	/// convenience overload for the local machine. <br/>
	/// deliberately avoids <see cref="QSBPlayerManager.LocalPlayer"/>, which logs an error when
	/// there is no local player.
	/// </summary>
	public static bool LocalPlayerCanInfluenceWorld()
	{
		var localInstance = PlayerTransformSync.LocalInstance;
		return localInstance == null
			|| localInstance.Player == null
			|| CanInfluenceWorld(localInstance.Player);
	}
}
