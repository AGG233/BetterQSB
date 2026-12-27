using QSB.Messaging;
using QSB.Player;

namespace QSB.OwnershipSync;

/// <summary>
/// sets the owner of a world object
/// also potentially gives ownership to someone else if possible
/// </summary>
public class OwnedWorldObjectMessage : QSBWorldObjectMessage<IOwnedWorldObject, uint>
{
	public OwnedWorldObjectMessage(uint owner) : base(owner) { }

	public override bool AllowRelay(bool fromHost) => fromHost || Data == 0 || Data == From;

	public override bool ShouldReceive
	{
		get
		{
			if (!base.ShouldReceive)
			{
				return false;
			}

			if (Data == 0)
			{
				return WorldObject.Owner == From || WorldObject.Owner == 0 || From == QSBPlayerManager.HostPlayerId;
			}

			if (Data != From)
			{
				return From == QSBPlayerManager.HostPlayerId;
			}

			return true;
		}
	}

	public override void OnReceiveLocal() => WorldObject.Owner = Data;

	public override void OnReceiveRemote()
	{
		WorldObject.Owner = Data;
		if (WorldObject.Owner == 0 && WorldObject.CanOwn)
		{
			// object has no owner, but is still active for this player. request ownership
			// means you should wait and check after releasing ownership in case someone else gets it
			WorldObject.SendMessage(new OwnedWorldObjectMessage(QSBPlayerManager.LocalPlayerId));
		}
	}
}
