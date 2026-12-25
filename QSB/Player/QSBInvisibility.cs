using QSB.Player.Messages;
using QSB.Player.TransformSync;
using QSB.Utility;

namespace QSB.Player;

/// <summary>
/// handles the local player's invisibility toggle.
/// <para/>
/// Invisibility suppresses quantum observation and personal lights.
/// it does NOT remove the player from the world - sector occupancy, physics, damage and
/// ghost perception all keep working normally.
/// </summary>
public static class QSBInvisibility
{
	/// <summary>
	/// is the local player currently invisible?
	/// <para/>
	/// this is polled from OnGUI, so it must NOT go through <see cref="QSBPlayerManager.LocalPlayer"/>:
	/// that getter logs an error (with a full stack trace) whenever no local player exists yet,
	/// which happens on the title screen and for the whole session in singleplayer.
	/// </summary>
	public static bool IsInvisible
	{
		get
		{
			var localInstance = PlayerTransformSync.LocalInstance;
			return localInstance != null
				&& localInstance.Player != null
				&& localInstance.Player.IsInvisible;
		}
	}

	/// <summary>
	/// toggle invisibility for the local player. <br/>
	/// only sends a message when the state actually changes.
	/// </summary>
	public static void SetInvisible(bool invisible)
	{
		var player = QSBPlayerManager.LocalPlayer;
		if (player == null || !player.IsReady)
		{
			DebugLog.ToConsole("Warning - tried to set invisibility before the local player existed.", OWML.Common.MessageType.Warning);
			return;
		}

		if (player.IsInvisible == invisible)
		{
			return;
		}

		player.SetInvisible(invisible);

		// sync first. the local side work below only exists for the player's own screen and
		// must never be able to abort the state change before the message goes out - that is
		// exactly what happened when this called UpdateObjectsFromStates (which needs the QSB
		// tool objects that only remote bodies have).
		PlayerInvisibilityMessage.Send(invisible);

		if (invisible)
		{
			ForceFlashlightOff();
		}

		DebugLog.DebugWrite($"Local player invisibility set to {invisible}.", OWML.Common.MessageType.Info);

		PlayerStatusHUD.Notify(invisible ? "Invisibility ON" : "Invisibility OFF");
	}

	public static void Toggle() => SetInvisible(!IsInvisible);

	/// <summary>
	/// invisible players always have their flashlight off. <br/>
	/// the flashlight is a player-owned light source, and player-owned light sources are
	/// exactly what the mechanisms and the quantum illumination check react to.
	/// </summary>
	public static void ForceFlashlightOff()
	{
		var flashlight = Locator.GetFlashlight();
		if (flashlight != null && flashlight.IsFlashlightOn())
		{
			flashlight.TurnOff(playAudio: false);
		}
	}
}
