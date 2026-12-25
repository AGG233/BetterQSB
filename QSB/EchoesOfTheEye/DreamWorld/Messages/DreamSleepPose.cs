using Mirror;
using UnityEngine;

namespace QSB.EchoesOfTheEye.DreamWorld.Messages;

// A late joiner's remote body is already in the simulation. Position its
// sleeping copy in the same moving campfire frame the game uses on wake-up.
internal struct DreamSleepPose
{
	public DreamArrivalPoint.Location Campfire;
	public Vector3 Position;
	public Quaternion Rotation;

	public static DreamSleepPose Capture()
	{
		var controller = Locator.GetDreamWorldController();
		var campfire = controller != null ? controller.GetDreamCampfire() : null;
		if (campfire == null)
		{
			return default;
		}

		var sleep = controller._relativeSleepLocation;
		return new DreamSleepPose
		{
			Campfire = campfire.GetLocation(),
			Position = sleep.localPosition,
			Rotation = sleep.localRotation
		};
	}

	public void Write(NetworkWriter writer)
	{
		writer.WriteInt((int)Campfire);
		writer.WriteVector3(Position);
		writer.WriteQuaternion(Rotation);
	}

	public static DreamSleepPose Read(NetworkReader reader) => reader.Remaining < 32 ? default : new DreamSleepPose
	{
		Campfire = (DreamArrivalPoint.Location)reader.ReadInt(),
		Position = reader.ReadVector3(),
		Rotation = reader.ReadQuaternion()
	};
}
