using QSB.EchoesOfTheEye.DreamLantern.WorldObjects;
using QSB.EchoesOfTheEye.Ghosts.WorldObjects;
using QSB.Messaging;
using QSB.Player;
using QSB.Player.TransformSync;
using Mirror;
using QSB.WorldSync;

namespace QSB.EchoesOfTheEye.DreamWorld.Messages;

public class EnterDreamWorldMessage : QSBWorldObjectMessage<QSBDreamLanternItem>
{
	private DreamSleepPose _pose;

	public EnterDreamWorldMessage() => _pose = DreamSleepPose.Capture();

	public override void Serialize(NetworkWriter writer)
	{
		base.Serialize(writer);
		_pose.Write(writer);
	}

	public override void Deserialize(NetworkReader reader)
	{
		base.Deserialize(reader);
		_pose = DreamSleepPose.Read(reader);
	}

	// Keep remote entries while loading. RestoreRemoteDream resolves ObjectId
	// once the local world is ready, unless a newer entry or exit supersedes it.
	public override bool ShouldReceive => From != QSBPlayerManager.LocalPlayerId || base.ShouldReceive;

	static EnterDreamWorldMessage()
	{
		GlobalMessenger.AddListener(OWEvents.EnterDreamWorld, () =>
		{
			if (!PlayerTransformSync.LocalInstance)
			{
				return;
			}

			Locator.GetDreamWorldController()
				.GetPlayerLantern()
				.GetWorldObject<QSBDreamLanternItem>()
				.SendMessage(new EnterDreamWorldMessage());
		});
	}

	public override void OnReceiveLocal()
	{
		var player = QSBPlayerManager.LocalPlayer;
		if (WorldObject?.AttachedObject == null)
		{
			return;
		}

		player.AssignedSimulationLantern = WorldObject;
		player.InDreamWorld = true;

		foreach (var ghost in QSBWorldSync.GetWorldObjects<QSBGhostBrain>())
		{
			ghost.OnEnterDreamWorld(player);
		}
	}

	public override void OnReceiveRemote()
		=> QSBPlayerManager.GetPlayer(From)?.RestoreRemoteDream(ObjectId, _pose, true);
}
