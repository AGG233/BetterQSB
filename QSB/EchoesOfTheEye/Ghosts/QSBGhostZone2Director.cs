using QSB.EchoesOfTheEye.Ghosts.Actions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace QSB.EchoesOfTheEye.Ghosts;

public static class QSBGhostZone2Director
{
	public static ElevatorStatus[] ElevatorsStatus;

	public static void ResetElevatorStatus(GhostZone2Director dir)
	{
		if (dir == null || dir._elevators == null)
		{
			ElevatorsStatus = null;
			return;
		}

		ElevatorsStatus = new ElevatorStatus[dir._elevators.Length];
		for (var j = 0; j < dir._elevators.Length; j++)
		{
			ElevatorsStatus[j].elevatorPair = dir._elevators[j];
			ElevatorsStatus[j].activated = false;
			ElevatorsStatus[j].deactivated = false;
			ElevatorsStatus[j].lightsDeactivated = false;
		}
	}

	public static void EnsureElevatorStatus(GhostZone2Director dir)
	{
		if (ElevatorsStatus == null || (dir != null && dir._elevators != null && ElevatorsStatus.Length != dir._elevators.Length))
		{
			ResetElevatorStatus(dir);
		}
	}

	public struct ElevatorStatus
	{
		public GhostZone2Director.ElevatorPair elevatorPair;
		public bool activated;
		public bool lightsDeactivated;
		public bool deactivated;
		public float timeSinceArrival;
		public QSBElevatorWalkAction elevatorAction;
		public GhostController ghostController;
	}
}
