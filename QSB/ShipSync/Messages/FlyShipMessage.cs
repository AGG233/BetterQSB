using QSB.Messaging;
using QSB.OwnershipSync;
using QSB.Player;
using QSB.Player.TransformSync;
using QSB.ShipSync.TransformSync;
using QSB.WorldSync;
using UnityEngine;

namespace QSB.ShipSync.Messages;

/// <summary>
/// TODO: initial state for the current flyer
/// </summary>
public class FlyShipMessage : QSBMessage<bool>
{
	static FlyShipMessage()
	{
		GlobalMessenger<OWRigidbody>.AddListener(OWEvents.EnterFlightConsole, _ => Handler(true));
		GlobalMessenger.AddListener(OWEvents.ExitFlightConsole, () => Handler(false));
	}

	private static void Handler(bool flying)
	{
		if (PlayerTransformSync.LocalInstance)
		{
			new FlyShipMessage(flying).Send();
		}
	}

	public FlyShipMessage(bool flying) : base(flying) { }

	public override bool AllowRelay(bool fromHost)
	{
		var ship = ShipManager.Instance;
		if (ship == null)
		{
			return fromHost;
		}
		if (Data && ship.CurrentFlyer == From)
		{
			// Suppress duplicate EnterFlightConsole broadcasts from the current flyer.
			return false;
		}
		if (fromHost)
		{
			return !Data || ship.CurrentFlyer is 0 or uint.MaxValue;
		}
		var player = QSBPlayerManager.PlayerExists(From) ? QSBPlayerManager.GetPlayer(From) : null;
		if (player == null || player.IsDeadOrAwaitingRespawn || !player.IsReady)
		{
			return false;
		}
		if (Data)
		{
			return ship.CurrentFlyer is 0 or uint.MaxValue;
		}
		return ship.CurrentFlyer == From;
	}

	public override bool ShouldReceive => QSBWorldSync.AllObjectsReady;

	public override void OnReceiveLocal() => OnReceiveRemote();

	public override void OnReceiveRemote()
	{
		var ship = ShipManager.Instance;
		if (ship == null)
		{
			return;
		}
		if (!Data && ship.CurrentFlyer != From && From != QSBPlayerManager.HostPlayerId)
		{
			return;
		}
		if (Data && ship.CurrentFlyer is not (0 or uint.MaxValue) && ship.CurrentFlyer != From && From != QSBPlayerManager.HostPlayerId)
		{
			return;
		}
		SetCurrentFlyer(From, Data);
		var shipCockpitController = ship.CockpitController;

		if (shipCockpitController == null)
		{
			return;
		}

		if (Data)
		{
			QSBPlayerManager.GetPlayer(From)?.AudioController?.PlayOneShot(AudioType.ShipCockpitBuckleUp);
			shipCockpitController._interactVolume?.DisableInteraction();
		}
		else
		{
			if (From != QSBPlayerManager.HostPlayerId || QSBPlayerManager.LocalPlayerId == From)
			{
				QSBPlayerManager.GetPlayer(From)?.AudioController?.PlayOneShot(AudioType.ShipCockpitUnbuckle);
			}
			shipCockpitController._interactVolume?.EnableInteraction();
		}
	}

	private static void SetCurrentFlyer(uint id, bool isFlying)
	{
		ShipManager.Instance.CurrentFlyer = isFlying
			? id
			: uint.MaxValue;

		if (QSBCore.IsHost)
		{
			ShipTransformSync.LocalInstance?.netIdentity.SetOwner(isFlying
				? id
				: QSBPlayerManager.LocalPlayerId);
		}
	}
}