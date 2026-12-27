using Mirror;
using QSB.EchoesOfTheEye.SlideProjectors.WorldObjects;
using QSB.Messaging;

namespace QSB.EchoesOfTheEye.SlideProjectors.Messages;

public class SetSlideIndexMessage : QSBWorldObjectMessage<QSBSlideProjector>
{
	private int _index;
	private bool _forward;
	private bool _playEffects;

	public SetSlideIndexMessage(int index, bool forward, bool playEffects)
	{
		_index = index;
		_forward = forward;
		_playEffects = playEffects;
	}

	public override void Serialize(NetworkWriter writer)
	{
		base.Serialize(writer);
		writer.WriteInt(_index);
		writer.WriteBool(_forward);
		writer.WriteBool(_playEffects);
	}

	public override void Deserialize(NetworkReader reader)
	{
		base.Deserialize(reader);
		_index = reader.ReadInt();
		_forward = reader.ReadBool();
		_playEffects = reader.ReadBool();
	}

	public override void OnReceiveRemote() =>
		WorldObject?.SetSlideIndex(_index, _forward, _playEffects);
}
