using QSB.Messaging;
using QSB.Player;
using QSB.Player.TransformSync;
using QSB.Utility;
using QSB.WorldSync;
using QSB.WorldSync.Messages;

namespace QSB.EyeOfTheUniverse.EyeStateSync.Messages;

public class EyeStateMessage : QSBMessage<EyeState>
{
	static EyeStateMessage()
	{
		GlobalMessenger<EyeState>.AddListener(OWEvents.EyeStateChanged, Handler);
		RequestInitialStatesMessage.SendInitialState += SendInitialState;
		QSBSceneManager.OnPostSceneLoad += OnPostSceneLoad;
	}

	private static void OnPostSceneLoad(OWScene scene, OWScene loadScene)
	{
		if (loadScene != OWScene.EyeOfTheUniverse)
		{
			return;
		}

		Delay.RunWhen(() => QSBWorldSync.AllObjectsReady, () => SendCurrentState(uint.MaxValue));
	}

	private static void SendInitialState(uint to) => SendCurrentState(to);

	private static void SendCurrentState(uint to)
	{
		var eyeStateManager = Locator.GetEyeStateManager();
		if (eyeStateManager != null
			&& PlayerTransformSync.LocalInstance != null
			&& QSBSceneManager.CurrentScene == OWScene.EyeOfTheUniverse)
		{
			new EyeStateMessage(eyeStateManager.GetState()) { To = to }.Send();
		}
	}

	private static void Handler(EyeState state)
	{
		if (PlayerTransformSync.LocalInstance != null)
		{
			new EyeStateMessage(state).Send();
		}
	}

	private EyeStateMessage(EyeState state) : base(state) { }

	public override bool ShouldReceive => PlayerTransformSync.LocalInstance?.Player != null;

	public override void OnReceiveLocal()
	{
		var localPlayer = QSBPlayerManager.LocalPlayer;
		if (localPlayer != null)
		{
			localPlayer.EyeState = Data;
		}
	}

	public override void OnReceiveRemote()
	{
		var player = QSBPlayerManager.GetPlayer(From);
		if (player != null)
		{
			player.EyeState = Data;
		}
	}
}