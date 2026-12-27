using QSB.EchoesOfTheEye.Ghosts.WorldObjects;
using QSB.Messaging;
using QSB.WorldSync;
using UnityEngine;

namespace QSB.EchoesOfTheEye.Ghosts.Messages;
public class PartyPathResetMessage : QSBWorldObjectMessage<QSBGhostBrain, (int indexOne, int indexTwo, int proxyIndex)>
{
	public PartyPathResetMessage(int indexOne, int indexTwo, int proxyIndex) : base((indexOne, indexTwo, proxyIndex)) { }
	public override bool AllowRelay(bool fromHost) => fromHost;

	public override void OnReceiveRemote()
	{
		var __instance = QSBWorldSync.GetUnityObject<GhostPartyPathDirector>();
		if (__instance == null || __instance._ghostSpawns == null || WorldObject?.AttachedObject == null)
		{
			return;
		}
		if (Data.indexOne < 0 || Data.indexOne >= __instance._ghostSpawns.Length
			|| Data.indexTwo < 0 || Data.indexTwo >= __instance._ghostSpawns.Length)
		{
			return;
		}

		var spawnOne = __instance._ghostSpawns[Data.indexOne].spawnTransform;
		var spawnTwo = __instance._ghostSpawns[Data.indexTwo].spawnTransform;
		if (spawnOne == null || spawnTwo == null)
		{
			return;
		}

		WorldObject.AttachedObject.transform.position = spawnOne.position;
		WorldObject.AttachedObject.transform.eulerAngles = Vector3.up * spawnTwo.eulerAngles.y;
		WorldObject.TabulaRasa();

		__instance._numEnabledGhostProxies = Data.proxyIndex;

		if (!__instance._disableGhostProxies
			&& __instance._ghostFinalDestinations != null
			&& __instance._numEnabledGhostProxies >= 0
			&& __instance._numEnabledGhostProxies < __instance._ghostFinalDestinations.Length)
		{
			if (__instance._ghostFinalDestinations[__instance._numEnabledGhostProxies].proxyGhost != null)
			{
				__instance._ghostFinalDestinations[__instance._numEnabledGhostProxies].proxyGhost.Reveal();
			}

			__instance._numEnabledGhostProxies++;
		}
	}
}
