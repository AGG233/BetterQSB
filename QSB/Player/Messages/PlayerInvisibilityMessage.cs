using QSB.Messaging;
using QSB.Player.TransformSync;
using QSB.Utility;

namespace QSB.Player.Messages;

/// <summary>
/// sent when a player toggles their own invisibility
/// </summary>
public class PlayerInvisibilityMessage : QSBMessage<bool>
{
	public PlayerInvisibilityMessage(bool invisible) : base(invisible) { }

	// The sender already applied the toggle. A delayed echo must not undo a newer toggle.
	public override void OnReceiveRemote()
	{
		var player = QSBPlayerManager.GetPlayer(From);
		if (player == null)
		{
			DebugLog.ToConsole($"Warning - got invisibility message about player that doesnt exist! (id:{From})", OWML.Common.MessageType.Warning);
			return;
		}

		player.SetInvisible(Data);
	}

	/// <summary>
	/// broadcast our invisibility state. <br/>
	/// only call this when the state actually changed, or late joiners will get a silence-breaking spam of messages.
	/// </summary>
	public static void Send(bool invisible)
	{
		if (PlayerTransformSync.LocalInstance != null)
		{
			new PlayerInvisibilityMessage(invisible).Send();
		}
	}
}
