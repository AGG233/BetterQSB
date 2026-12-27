using Mirror;
using QSB.Messaging;
using QSB.MeteorSync.WorldObjects;
using UnityEngine;

namespace QSB.MeteorSync.Messages;

public class FragmentTransformMessage : QSBWorldObjectMessage<QSBFragment>
{
	private bool _isAtWhiteHole;
	private bool _atRest;
	private Vector3 _relPos;
	private Quaternion _relRot;
	private Vector3 _relVel;
	private Vector3 _relAngVel;

	public FragmentTransformMessage(
		bool isAtWhiteHole,
		bool atRest,
		Vector3 relPos,
		Quaternion relRot,
		Vector3 relVel,
		Vector3 relAngVel)
	{
		_isAtWhiteHole = isAtWhiteHole;
		_atRest = atRest;
		_relPos = relPos;
		_relRot = relRot;
		_relVel = relVel;
		_relAngVel = relAngVel;
	}

	public override bool AllowRelay(bool fromHost) => fromHost;

	public override void Serialize(NetworkWriter writer)
	{
		base.Serialize(writer);
		writer.Write(_isAtWhiteHole);
		writer.Write(_atRest);
		writer.Write(_relPos);
		writer.Write(_relRot);
		writer.Write(_relVel);
		writer.Write(_relAngVel);
	}

	public override void Deserialize(NetworkReader reader)
	{
		base.Deserialize(reader);
		_isAtWhiteHole = reader.ReadBool();
		_atRest = reader.ReadBool();
		_relPos = reader.ReadVector3();
		_relRot = reader.ReadQuaternion();
		_relVel = reader.ReadVector3();
		_relAngVel = reader.ReadVector3();
	}

	public override void OnReceiveRemote() =>
		WorldObject?.ApplyTransformState(_isAtWhiteHole, _atRest, _relPos, _relRot, _relVel, _relAngVel);
}
