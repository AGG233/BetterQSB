using HarmonyLib;
using QSB.Messaging;
using QSB.OrbSync.Messages;
using QSB.OrbSync.WorldObjects;
using QSB.OwnershipSync;
using QSB.Patches;
using QSB.WorldSync;
using UnityEngine;

namespace QSB.OrbSync.Patches;

[HarmonyPatch(typeof(NomaiInterfaceOrb))]
public class OrbPatches : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnClientConnect;

	[HarmonyPrefix]
	[HarmonyPatch(nameof(NomaiInterfaceOrb.StartDragFromPosition))]
	private static bool StartDragFromPosition(NomaiInterfaceOrb __instance, ref bool __result,
		Vector3 manipPos)
	{
		if (!QSBWorldSync.AllObjectsReady)
		{
			return true;
		}

		var qsbOrb = __instance.GetWorldObject<QSBOrb>();
		if (qsbOrb == null)
		{
			return true;
		}

		// if authority moved away while WE were dragging, that local drag state is stale:
		// it would block every future drag attempt while also being impossible to cancel.
		// note the IsLocallyDragging check - a player who is merely watching someone else drag
		// must never reset (and therefore steal) that drag.
		if (qsbOrb.IsLocallyDragging && !qsbOrb.NetworkBehaviour.isOwned)
		{
			qsbOrb.EndDrag();
		}

		if (__instance._orbBody.IsSuspended() || __instance._isBeingDragged || qsbOrb.DragOwnerId != 0)
		{
			__result = false;
			return false;
		}

		if (__instance.RecentlyEnteredSlot())
		{
			__instance._loseFocusToStartDrag = true;
		}

		if (Vector3.Distance(manipPos, __instance.transform.position) < __instance._startDragDist)
		{
			if (!__instance._loseFocusToStartDrag)
			{
				// only start dragging once we actually own the orb. otherwise the orb does not
				// follow our hand until the ownership round trip finishes, and whoever owns it
				// in the meantime keeps moving it. ask for ownership and retry next frame.
				if (!qsbOrb.NetworkBehaviour.isOwned)
				{
					if (qsbOrb.TryRequestOwnership(Time.unscaledTime))
					{
						qsbOrb.NetworkBehaviour.netIdentity.UpdateOwnerQueue(OwnerQueueAction.Force);
					}
					__result = false;
					return false;
				}

				__instance._isBeingDragged = true;
				__instance._interactibleCollider.enabled = false;
				qsbOrb.BeginLocalDrag();
				if (__instance._orbAudio != null)
				{
					__instance._orbAudio.PlayStartDragClip();
				}

				qsbOrb.SendMessage(new OrbDragMessage(true, qsbOrb.DragOwnerId, qsbOrb.DragSession));
				qsbOrb.NetworkBehaviour.netIdentity.UpdateOwnerQueue(OwnerQueueAction.Force);
			}
		}
		else
		{
			__instance._loseFocusToStartDrag = false;
		}

		__result = __instance._isBeingDragged;
		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(nameof(NomaiInterfaceOrb.UpdateDragFromPosition))]
	private static bool UpdateDragFromPosition(NomaiInterfaceOrb __instance, ref bool __result)
	{
		if (!QSBWorldSync.AllObjectsReady)
		{
			return true;
		}

		var qsbOrb = __instance.GetWorldObject<QSBOrb>();
		if (qsbOrb == null)
		{
			return true;
		}

		if (qsbOrb.IsLocallyDragging && !qsbOrb.NetworkBehaviour.isOwned)
		{
			qsbOrb.EndDrag();
		}

		if (!qsbOrb.IsLocallyDragging)
		{
			__result = false;
			return false;
		}

		return true;
	}

	[HarmonyPrefix]
	[HarmonyPatch(nameof(NomaiInterfaceOrb.CancelDrag))]
	private static bool CancelDrag(NomaiInterfaceOrb __instance)
	{
		if (!QSBWorldSync.AllObjectsReady)
		{
			return true;
		}

		var qsbOrb = __instance.GetWorldObject<QSBOrb>();
		if (qsbOrb == null)
		{
			return true;
		}

		if (!qsbOrb.IsLocallyDragging)
		{
			// A local safety-rail check cannot release another player's session.
			return qsbOrb.DragOwnerId == 0;
		}

		qsbOrb.EndDrag();
		return true;
	}

	[HarmonyPrefix]
	[HarmonyPatch(nameof(NomaiInterfaceOrb.CheckSlotCollision))]
	private static bool CheckSlotCollision(NomaiInterfaceOrb __instance,
		bool playAudio)
	{
		if (!QSBWorldSync.AllObjectsReady)
		{
			return true;
		}

		var qsbOrb = __instance.GetWorldObject<QSBOrb>();
		if (qsbOrb == null)
		{
			return true;
		}

		if (qsbOrb.NetworkBehaviour.isOwned)
		{
			if (__instance._occupiedSlot == null)
			{
				for (var slotIndex = 0; slotIndex < __instance._slots.Length; slotIndex++)
				{
					var slot = __instance._slots[slotIndex];
					if (slot != null && slot.CheckOrbCollision(__instance))
					{
						__instance._occupiedSlot = slot;
						__instance._enterSlotTime = Time.time;
						if (slot.CancelsDragOnCollision())
						{
							__instance.CancelDrag();
						}

						if (playAudio && __instance._orbAudio != null && slot.GetPlayActivationAudio())
						{
							__instance._orbAudio.PlaySlotActivatedClip();
						}

						qsbOrb.SendMessage(new OrbSlotMessage(slotIndex, playAudio));
						break;
					}
				}
			}
			else if ((!__instance._occupiedSlot.IsAttractive() || __instance._isBeingDragged) && !__instance._occupiedSlot.CheckOrbCollision(__instance))
			{
				__instance._occupiedSlot = null;
				qsbOrb.SendMessage(new OrbSlotMessage(-1, playAudio));
			}
		}

		__instance._owCollider.SetActivation(__instance._occupiedSlot == null || !__instance._occupiedSlot.IsAttractive() || __instance._isBeingDragged);

		return false;
	}
}
