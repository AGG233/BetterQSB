using QSB.EchoesOfTheEye.Ghosts.WorldObjects;
using QSB.Messaging;
using QSB.Utility;
using QSB.WorldSync;
using UnityEngine;

namespace QSB.EchoesOfTheEye.Ghosts.Messages;

public class Zone2ElevatorStateMessage : QSBMessage<(int index, Zone2ElevatorState state)>
{
	public Zone2ElevatorStateMessage(int index, Zone2ElevatorState state) : base((index, state)) { }

	public override bool AllowRelay(bool fromHost) =>
		fromHost || (Data.state == Zone2ElevatorState.TutorialElevator && To == 0);

	public override bool ShouldReceive => QSBWorldSync.AllObjectsReady;

	public override void OnReceiveRemote()
	{
		var zoneDirector = QSBWorldSync.GetUnityObject<GhostZone2Director>();
		if (zoneDirector == null)
		{
			return;
		}

		QSBGhostZone2Director.EnsureElevatorStatus(zoneDirector);

		if (Data.state == Zone2ElevatorState.TutorialElevator)
		{
			DebugLog.DebugWrite($"TUTORIAL ELEVATOR");
			if (QSBCore.IsHost)
			{
				if (!zoneDirector._lightsProjectorExtinguished)
				{
					return;
				}
				if (zoneDirector._ghostTutorialElevator != null
					&& (zoneDirector._ghostTutorialElevator.isAtTop || zoneDirector._ghostTutorialElevator.isMoving))
				{
					return;
				}
				zoneDirector._ghostTutorialElevator?.GoToDestination(1);
				if (zoneDirector._cityGhosts != null)
				{
					for (var i = 0; i < zoneDirector._cityGhosts.Length; i++)
					{
						var ghost = zoneDirector._cityGhosts[i];
						if (ghost != null)
						{
							ghost.EscalateThreatAwareness(GhostData.ThreatAwareness.IntruderConfirmed);
						}
					}
				}
				// Re-broadcast from host so all other clients receive the authoritative state.
				new Zone2ElevatorStateMessage(-1, Zone2ElevatorState.TutorialElevator).Send();
			}
			else
			{
				zoneDirector._ghostTutorialElevator?.GoToDestination(1);
			}
			return;
		}

		if (Data.state == Zone2ElevatorState.LightsExtinguished)
		{
			DebugLog.DebugWrite($"LIGHTS EXTINGUISHED");

			if (QSBGhostZone2Director.ElevatorsStatus != null)
			{
				foreach (var elevator in QSBGhostZone2Director.ElevatorsStatus)
				{
					elevator.elevatorPair.elevator?.topLight?.FadeTo(0, 0.2f);
				}
			}

			zoneDirector._lightsProjectorExtinguished = true;
			zoneDirector._ghostsAlerted = false;
			zoneDirector._ghostAlertTime = Time.time + 2f;
			zoneDirector.WakeGhosts();

			if (zoneDirector._directedGhosts != null)
			{
				for (var i = 0; i < zoneDirector._directedGhosts.Length; i++)
				{
					var ghost = zoneDirector._directedGhosts[i];
					if (ghost == null) continue;
					ghost.EscalateThreatAwareness(GhostData.ThreatAwareness.SomeoneIsInHere);
					ghost.GetWorldObject<QSBGhostBrain>()?.GetEffects()?.CancelStompyFootsteps();
				}
			}

			return;
		}

		if (QSBGhostZone2Director.ElevatorsStatus == null || Data.index < 0 || Data.index >= QSBGhostZone2Director.ElevatorsStatus.Length)
		{
			return;
		}

		var elevatorStatus = QSBGhostZone2Director.ElevatorsStatus[Data.index];
		var elev = elevatorStatus.elevatorPair.elevator;
		if (elev == null)
		{
			return;
		}

		switch (Data.state)
		{
			case Zone2ElevatorState.GoToUndercity:
				DebugLog.DebugWrite($"{Data.index} GO TO UNDERCITY");
				elev.topLight?.FadeTo(1, 0.2f);
				elev.GoToDestination(0);
				break;
			case Zone2ElevatorState.ReachedUndercity:
				DebugLog.DebugWrite($"{Data.index} REACHED UNDERCITY");
				elev.topLight?.FadeTo(0, 0.2f);
				if (Data.index == 1 && elevatorStatus.elevatorPair.ghost != null && zoneDirector._teleportNode != null)
				{
					elevatorStatus.elevatorPair.ghost.transform.position = zoneDirector._teleportNode.position;
				}
				break;
			case Zone2ElevatorState.ReturnToCity:
				DebugLog.DebugWrite($"{Data.index} RETURN TO CITY");
				elev.GoToDestination(1);
				break;
		}
	}
}
