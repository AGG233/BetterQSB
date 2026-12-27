using Mirror;
using QSB.Messaging;
using QSB.Patches;
using QSB.Utility;
using UnityEngine;

namespace QSB.Syncs.Occasional;

public class OrbitalProbeLaunchMessage : QSBMessage
{
	private Quaternion _cannonRelRot;

	public OrbitalProbeLaunchMessage(Quaternion cannonRelRot)
	{
		_cannonRelRot = cannonRelRot;
		_loop = PlayerData.LoadLoopCount();
	}

	private int _loop;
	private bool _snapshot;

	public override bool AllowRelay(bool fromHost) => fromHost;

	internal static void SendLaunchedState(uint to)
	{
		var cannon = Locator._orbitalProbeCannon?.GetComponent<OrbitalProbeLaunchController>();
		var giant = Locator.GetAstroObject(AstroObject.Name.GiantsDeep);
		if (cannon == null || !cannon._hasLaunchedProbe || giant == null) return;
		new OrbitalProbeLaunchMessage(giant.transform.ToRelRot(cannon.transform.rotation))
			{ To = to, _snapshot = true }.Send();
	}

	public override void Serialize(NetworkWriter writer)
	{
		base.Serialize(writer);
		writer.Write(_cannonRelRot);
		writer.Write(_loop);
		writer.Write(_snapshot);
	}

	public override void Deserialize(NetworkReader reader)
	{
		base.Deserialize(reader);
		_cannonRelRot = reader.ReadQuaternion();
		_loop = reader.Read<int>();
		_snapshot = reader.Read<bool>();
	}

	public override void OnReceiveRemote()
	{
		if (_loop != PlayerData.LoadLoopCount() || QSBSceneManager.CurrentScene != OWScene.SolarSystem) return;
		var revision = QSBSceneManager.SceneRevision;
		Delay.RunWhen(() => revision != QSBSceneManager.SceneRevision || !QSBCore.IsInMultiplayer
			|| (Locator._orbitalProbeCannon != null && Locator.GetAstroObject(AstroObject.Name.GiantsDeep) != null
				&& Locator._orbitalProbeCannon.GetComponent<OrbitalProbeLaunchController>()?._probeLaunchTime > 0f),
			() =>
			{
				if (revision == QSBSceneManager.SceneRevision && QSBCore.IsInMultiplayer
					&& _loop == PlayerData.LoadLoopCount()) Apply();
			});
	}

	private void Apply()
	{
		var cannon = Locator._orbitalProbeCannon != null
			? Locator._orbitalProbeCannon.GetComponent<OrbitalProbeLaunchController>()
			: null;
		var giantsDeep = Locator.GetAstroObject(AstroObject.Name.GiantsDeep);
		if (cannon == null || giantsDeep == null || cannon._hasLaunchedProbe || cannon._probeBody == null)
		{
			return;
		}

		if (_snapshot)
		{
			// A late join gets the actual transforms from OccasionalTransformSync.
			// Don't apply the launch impulse a second time.
			cannon._hasLaunchedProbe = true;
			foreach (var body in cannon._fakeDebrisBodies)
				if (body != null) Object.Destroy(body.gameObject);
			foreach (var proxy in cannon._realDebrisSectorProxies)
				if (proxy != null) proxy.gameObject.SetActive(true);
			cannon.enabled = false;
			return;
		}
		var gdTransform = giantsDeep.transform;
		var cannonBody = cannon.GetAttachedOWRigidbody();
		if (cannonBody != null)
		{
			cannonBody.SetRotation(gdTransform.FromRelRot(_cannonRelRot));
		}
		else
		{
			cannon.transform.rotation = gdTransform.FromRelRot(_cannonRelRot);
		}

		if (!Physics.autoSyncTransforms)
		{
			Physics.SyncTransforms();
		}

		if (!cannon._hasLaunchedProbe)
		{
			var prevRemote = QSBPatch.Remote;
			QSBPatch.Remote = true;
			try
			{
				cannon.LaunchProbe();
			}
			finally
			{
				QSBPatch.Remote = prevRemote;
			}

			cannon._hasLaunchedProbe = true;
		}
	}
}
