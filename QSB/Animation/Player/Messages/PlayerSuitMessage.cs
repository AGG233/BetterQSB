using QSB.Messaging;
using QSB.Player;
using QSB.Player.TransformSync;
using QSB.WorldSync;

namespace QSB.Animation.Player.Messages;

public class PlayerSuitMessage : QSBMessage<bool>
{
	static PlayerSuitMessage()
	{
		GlobalMessenger.AddListener(OWEvents.SuitUp, () => Handle(true));
		GlobalMessenger.AddListener(OWEvents.RemoveSuit, () => Handle(false));
	}

	private static void Handle(bool on)
	{
		if (QSBPlayerManager.LocalPlayer != null)
		{
			QSBPlayerManager.LocalPlayer.SuitedUp = on;
		}

		if (PlayerTransformSync.LocalInstance)
		{
			new PlayerSuitMessage(on).Send();
		}
	}

	public PlayerSuitMessage(bool on) : base(on) { }

	public override bool ShouldReceive => QSBWorldSync.AllObjectsReady;

	public override void OnReceiveRemote()
	{
		var player = QSBPlayerManager.GetPlayer(From);
		if (player == null)
		{
			return;
		}

		player.SuitedUp = Data;

		if (!player.IsReady)
		{
			return;
		}

		player.AnimationSync?.SetSuitState(Data);

		if (player.AudioController != null)
		{
			if (player.SuitedUp)
			{
				player.AudioController.PlayWearSuit();
			}
			else
			{
				player.AudioController.PlayRemoveSuit();
			}
		}
	}

	public override void OnReceiveLocal()
	{
		var localPlayer = QSBPlayerManager.LocalPlayer;
		if (localPlayer == null)
		{
			return;
		}

		localPlayer.SuitedUp = Data;
		if (localPlayer.AnimationSync != null)
		{
			localPlayer.AnimationSync.InSuitedUpState = Data;
		}
	}
}