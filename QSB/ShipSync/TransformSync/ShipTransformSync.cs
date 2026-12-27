using Mirror;
using QSB.SectorSync;
using QSB.Syncs.Sectored.Rigidbodies;
using QSB.Utility;
using UnityEngine;

namespace QSB.ShipSync.TransformSync;

public class ShipTransformSync : SectoredRigidbodySync
{
	public static ShipTransformSync LocalInstance { get; private set; }

	public ShipThrusterVariableSyncer ThrusterVariableSyncer { get; private set; }

	private float _respawnFixedTime = float.NegativeInfinity;

	public void OnPlayerRespawnedInShip() => _respawnFixedTime = Time.fixedTime;

	private uint _warpSequence, _receivedWarp;
	private int _warpScene = -1;

	private void CheckWarpScene()
	{
		if (_warpScene == QSBSceneManager.SceneRevision) return;
		_warpScene = QSBSceneManager.SceneRevision;
		_warpSequence = _receivedWarp = 0;
	}

	internal void OnVortexWarp(uint sequence)
	{
		CheckWarpScene();
		_warpSequence = sequence;
		_lastSetPositionTime = float.NegativeInfinity;
		_respawnFixedTime = Time.fixedTime;
		if (!isOwned) return;
		QSBSectorManager.Instance?.UpdateReferenceSectors();
		ForceSend();
	}

	protected override void Serialize(NetworkWriter writer)
	{
		CheckWarpScene();
		writer.Write(PlayerData.LoadLoopCount());
		writer.Write(_warpSequence);
		base.Serialize(writer);
	}

	protected override void Deserialize(NetworkReader reader)
	{
		CheckWarpScene();
		var loop = reader.ReadInt();
		var sequence = reader.ReadUInt();
		if (loop != PlayerData.LoadLoopCount() || sequence < _warpSequence) return;
		_receivedWarp = _warpSequence = sequence;
		base.Deserialize(reader);
	}

	private float _lastSetPositionTime;
	private const float ForcePositionAfterTime = 1;

	/// <summary>
	/// normally prints error when attached object is null.
	/// this overrides it so that doesn't happen, since the ship can be destroyed.
	/// </summary>
	protected override bool CheckValid()
		=> AttachedTransform
			&& base.CheckValid();

	protected override bool CheckReady() =>
		base.CheckReady() &&
		Locator.GetShipBody();

	public override void OnStartClient()
	{
		base.OnStartClient();
		LocalInstance = this;
	}

	protected override OWRigidbody InitAttachedRigidbody()
	{
		SectorDetector.Init(Locator.GetShipDetector().GetComponent<SectorDetector>());
		return Locator.GetShipBody();
	}

	protected override void Init()
	{
		base.Init();

		ThrusterVariableSyncer = this.GetRequiredComponent<ShipThrusterVariableSyncer>();
		ThrusterVariableSyncer.Init();

		ShipThrusterManager.CreateShipVFX();
	}

	/// Dont do base... this is a replacement!
	protected override void ApplyToAttached()
	{
		// A reliable vortex command can overtake ordinary transform packets.
		if (_receivedWarp < _warpSequence) return;
		var prevSector = ReferenceSector?.AttachedObject;
		ApplyToSector();
		if (!ReferenceTransform)
		{
			return;
		}

		var shipDetector = Locator.GetShipDetector();
		var fogDetector = shipDetector != null ? shipDetector.GetComponent<FogWarpDetector>() : null;
		var nextSector = ReferenceSector?.AttachedObject;
		OuterFogWarpVolume prevOuter = null;
		OuterFogWarpVolume nextOuter = null;
		var fogWarpChanged = false;
		if (prevSector != nextSector)
		{
			prevOuter = fogDetector != null && fogDetector._outerWarpVolume != null
				? fogDetector._outerWarpVolume
				: GetOuterFogWarpForSector(prevSector);
			nextOuter = GetOuterFogWarpForSector(nextSector);
			fogWarpChanged = prevOuter != nextOuter;
		}

		var prevTrigger = fogWarpChanged && prevOuter != null ? prevOuter.GetSector()?.GetTriggerVolume() : null;
		// When returning to solar system (nextOuter == null), still exit prevTrigger.
		// When entering an outer fog warp volume, add to nextOuter's sector trigger so
		// Sector.AddOccupant propagates down and triggers TrackFogWarpVolume.
		var nextTrigger = fogWarpChanged && nextOuter != null ? ResolveDestinationTrigger(nextSector, nextOuter) : null;
		if (prevTrigger == nextTrigger)
		{
			fogWarpChanged = false;
		}

		var shouldMovePlayer = ShouldMovePlayer;
		var insideShip = fogWarpChanged && PlayerState.IsInsideShip();
		// A zero-g player near the ship rides along with it even outside the ship.
		// Their detectors have to cross the fog warp triggers with them too.
		var movedUnattachedPlayer = fogWarpChanged && shouldMovePlayer && !PlayerState.IsAttached();
		var migratePlayerDetectors = insideShip || movedUnattachedPlayer;
		if (fogWarpChanged && migratePlayerDetectors)
		{
			// Vanilla FogWarpVolume fires PlayerFogWarp before removing from old triggers.
			GlobalMessenger.FireEvent("PlayerFogWarp");
		}
		if (fogWarpChanged && prevTrigger != null)
		{
			if (migratePlayerDetectors)
			{
				var playerDetector = Locator.GetPlayerDetector();
				if (playerDetector != null)
				{
					prevTrigger.RemoveObjectFromVolume(playerDetector);
				}

				var playerCameraDetector = Locator.GetPlayerCameraDetector();
				if (playerCameraDetector != null)
				{
					prevTrigger.RemoveObjectFromVolume(playerCameraDetector);
				}
			}

			if (shipDetector != null)
			{
				prevTrigger.RemoveObjectFromVolume(shipDetector);
			}
		}

		var targetPos = ReferenceTransform.FromRelPos(UseInterpolation ? SmoothPosition : transform.position);
		var targetRot = ReferenceTransform.FromRelRot(UseInterpolation ? SmoothRotation : transform.rotation);

		var syncedTransforms = false;
		if (shouldMovePlayer)
		{
			if (fogWarpChanged || Time.unscaledTime >= _lastSetPositionTime + ForcePositionAfterTime)
			{
				_lastSetPositionTime = Time.unscaledTime;

				if (!PlayerState.IsAttached())
				{
					var playerBody = Locator.GetPlayerBody();
					if (playerBody != null)
					{
						var relPos = AttachedTransform.ToRelPos(playerBody.GetPosition());
						var relRot = AttachedTransform.ToRelRot(playerBody.GetRotation());

						SetPosition(AttachedRigidbody, targetPos);
						SetRotation(AttachedRigidbody, targetRot);

						playerBody.SetPosition(AttachedTransform.FromRelPos(relPos));
						playerBody.SetRotation(AttachedTransform.FromRelRot(relRot));
						GlobalMessenger.FireEvent("PlayerRepositioned");

						if (!Physics.autoSyncTransforms)
						{
							Physics.SyncTransforms();
							syncedTransforms = true;
						}
					}
					else
					{
						SetPosition(AttachedRigidbody, targetPos);
						SetRotation(AttachedRigidbody, targetRot);
					}
				}
				else
				{
					SetPosition(AttachedRigidbody, targetPos);
					SetRotation(AttachedRigidbody, targetRot);
					GlobalMessenger.FireEvent("PlayerRepositioned");
				}
			}
		}
		else
		{
			SetPosition(AttachedRigidbody, targetPos);
			SetRotation(AttachedRigidbody, targetRot);
		}

		if (fogWarpChanged)
		{
			if (!syncedTransforms && !Physics.autoSyncTransforms)
			{
				Physics.SyncTransforms();
			}

			if (nextTrigger != null)
			{
				if (migratePlayerDetectors)
				{
					var playerDetector = Locator.GetPlayerDetector();
					if (playerDetector != null && !nextTrigger.IsTrackingObject(playerDetector))
					{
						nextTrigger.AddObjectToVolume(playerDetector);
					}

					var playerCameraDetector = Locator.GetPlayerCameraDetector();
					if (playerCameraDetector != null && !nextTrigger.IsTrackingObject(playerCameraDetector))
					{
						nextTrigger.AddObjectToVolume(playerCameraDetector);
					}
				}

				if (shipDetector != null && !nextTrigger.IsTrackingObject(shipDetector))
				{
					nextTrigger.AddObjectToVolume(shipDetector);
				}
			}

			if (fogDetector != null)
			{
				fogDetector.OnFogWarp();
			}
		}

		var targetVelocity = ReferenceRigidbody.FromRelVel(Velocity, targetPos);
		var targetAngularVelocity = ReferenceRigidbody.FromRelAngVel(AngularVelocity);

		SetVelocity(AttachedRigidbody, targetVelocity);
		AttachedRigidbody.SetAngularVelocity(targetAngularVelocity);

		// Network updates can replace both velocities before the first physics step.
		if (_respawnFixedTime == Time.fixedTime && PlayerState.IsInsideShip())
		{
			var player = Locator.GetPlayerBody();
			if (player != null)
			{
				player.SetVelocity(AttachedRigidbody.GetPointVelocity(player.GetPosition()));
			}
		}
	}

	private static OWTriggerVolume ResolveDestinationTrigger(Sector destinationSector, OuterFogWarpVolume nextOuter)
	{
		// Prefer the OuterFogWarpVolume's own sector trigger so Sector.AddOccupant
		// propagates downward to subsectors and fires OnOccupantEnterSector.
		var outerTrigger = nextOuter?.GetSector()?.GetTriggerVolume();
		if (outerTrigger != null)
		{
			return outerTrigger;
		}
		return destinationSector?.GetTriggerVolume();
	}

	private static OuterFogWarpVolume GetOuterFogWarpForSector(Sector sector)
	{
		var outerWarps = Locator._outerFogWarps;
		if (outerWarps == null || sector == null)
		{
			return null;
		}

		for (var current = sector; current != null; current = current.GetParentSector())
		{
			for (var i = 0; i < outerWarps.Count; i++)
			{
				var outer = outerWarps[i];
				if (outer != null && outer.GetSector() == current)
				{
					return outer;
				}
			}
		}

		return null;
	}

	#region copied from OWRigidbody

	private static void SetPosition(OWRigidbody @this, Vector3 worldPosition)
	{
		@this._transform.position = worldPosition;
	}

	private static void SetRotation(OWRigidbody @this, Quaternion rotation)
	{
		@this._transform.rotation = rotation;
	}

	private static void SetVelocity(OWRigidbody @this, Vector3 newVelocity)
	{
		if (@this.RunningKinematicSimulation())
		{
			@this._kinematicRigidbody.velocity = newVelocity + Locator.GetCenterOfTheUniverse().GetStaticFrameVelocity_Internal();
		}
		else
		{
			@this._rigidbody.velocity = newVelocity + Locator.GetCenterOfTheUniverse().GetStaticFrameVelocity_Internal();
		}
		@this._lastVelocity = @this._currentVelocity;
		@this._currentVelocity = newVelocity;
	}

	#endregion


	/// <summary>
	/// move if inside the ship
	/// or in space near the ship
	/// </summary>
	private bool ShouldMovePlayer =>
		PlayerState.IsInsideShip() ||
		(PlayerState.InZeroG() && Vector3.Distance(AttachedTransform.position, Locator.GetPlayerBody().GetPosition()) < 100);
	protected override bool UseInterpolation => !ShouldMovePlayer;
}
