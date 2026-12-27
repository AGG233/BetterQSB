using Mirror;
using QSB.Messaging;
using QSB.Player;
using QSB.QuantumSync.Patches.Common;
using QSB.WorldSync;
using System.Linq;
using UnityEngine;

namespace QSB.QuantumSync.Messages;

public class MoonStateChangeMessage : QSBMessage
{
	private int StateIndex;
	private Vector3 OnUnitSphere;
	private int OrbitAngle;
	private int _loop;
	private uint _revision, _pivotPlayer;
	public override bool AllowRelay(bool fromHost) => fromHost;

	public MoonStateChangeMessage(int stateIndex, Vector3 onUnitSphere, int orbitAngle, uint pivotPlayer = 0)
	{
		StateIndex = stateIndex;
		OnUnitSphere = onUnitSphere;
		OrbitAngle = orbitAngle;
		_pivotPlayer = pivotPlayer;
		_loop = PlayerData.LoadLoopCount();
		_revision = MoonTransit.For(Locator.GetQuantumMoon()).Revision;
	}

	public override void Serialize(NetworkWriter writer)
	{
		base.Serialize(writer);
		writer.Write(StateIndex);
		writer.Write(OnUnitSphere);
		writer.Write(OrbitAngle);
		writer.Write(_loop);
		writer.Write(_revision);
		writer.Write(_pivotPlayer);
	}

	public override void Deserialize(NetworkReader reader)
	{
		base.Deserialize(reader);
		StateIndex = reader.Read<int>();
		OnUnitSphere = reader.ReadVector3();
		OrbitAngle = reader.Read<int>();
		_loop = reader.Read<int>();
		_revision = reader.ReadUInt();
		_pivotPlayer = reader.ReadUInt();
	}

	public override bool ShouldReceive => QSBWorldSync.AllObjectsReady;

	public override void OnReceiveRemote()
	{
		var moon = Locator.GetQuantumMoon();
		if (moon == null || _loop != PlayerData.LoadLoopCount() || !MoonTransit.For(moon).Accept(_revision)) return;
		var wasPlayerEntangled = moon.IsPlayerEntangled();
		var location = new RelativeLocationData(Locator.GetPlayerTransform().GetComponent<OWRigidbody>(), moon.transform);
		var moonBody = moon._moonBody;
		var constantForceDetector = (ConstantForceDetector)moonBody.GetAttachedForceDetector();
		var orbits = moon._orbits;
		var orbit = orbits.FirstOrDefault(x => x != null && x.GetStateIndex() == StateIndex);
		var orbitRadius = orbit != null ? orbit.GetOrbitRadius() : 10000f;
		var owRigidbody = orbit != null ? orbit.GetAttachedOWRigidbody() : Locator.GetAstroObject(AstroObject.Name.Sun).GetOWRigidbody();
		var position = OnUnitSphere * orbitRadius + owRigidbody.GetWorldCenterOfMass();
		moonBody.transform.position = position;
		if (!Physics.autoSyncTransforms)
		{
			Physics.SyncTransforms();
		}

		constantForceDetector.AddConstantVolume(owRigidbody.GetAttachedGravityVolume(), true, true);
		moonBody.SetVelocity(OWPhysics.CalculateOrbitVelocity(owRigidbody, moonBody, OrbitAngle) + owRigidbody.GetVelocity());
		moon._stateIndex = StateIndex;

		if (moon.IsPlayerInside())
		{
			moon.SetSurfaceState(StateIndex);
		}
		else
		{
			moon.SetSurfaceState(-1);
			moon._quantumSignal.SetSignalActivation(StateIndex != 5);
		}

		moon._referenceFrameVolume.gameObject.SetActive(StateIndex != 5);
		moonBody.SetIsTargetable(StateIndex != 5);
		foreach (var obj in moon._deactivateAtEye)
		{
			obj.SetActive(StateIndex != 5);
		}

		GlobalMessenger<OWRigidbody>.FireEvent("QuantumMoonChangeState", moonBody);

		if (wasPlayerEntangled)
		{
			var playerBody = Locator.GetPlayerTransform().GetComponent<OWRigidbody>();
			playerBody.MoveToRelativeLocation(location, moon.transform);
			if (StateIndex == 1 && _pivotPlayer != 0 && _pivotPlayer == QSBPlayerManager.LocalPlayerId)
			{
				QuantumMoonPatches.ClampPlayerInsideVortexReturn(moon, playerBody);
			}

			if (!Physics.autoSyncTransforms)
			{
				Physics.SyncTransforms();
			}
		}
	}
}