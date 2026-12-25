using HarmonyLib;
using QSB.Messaging;
using QSB.Patches;
using QSB.Player;
using QSB.ShipSync;
using System.Linq;
using UnityEngine;

namespace QSB.QuantumSync.Patches.Common;

[HarmonyPatch(typeof(QuantumMoon))]
public class QuantumMoonPatches : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnClientConnect;

	[HarmonyPrefix]
	[HarmonyPatch(nameof(QuantumMoon.CheckPlayerFogProximity))]
	public static bool CheckPlayerFogProximity(QuantumMoon __instance)
	{
		var playerDistance = Vector3.Distance(__instance.transform.position, Locator.GetPlayerCamera().transform.position);
		var fogOffset = __instance._stateIndex == 5 ? __instance._eyeStateFogOffset : 0f;
		var distanceFromFog = playerDistance - (__instance._fogRadius + fogOffset);
		var fogAlpha = 0f;

		if (!__instance._isPlayerInside)
		{
			fogAlpha = Mathf.InverseLerp(__instance._fogThickness + __instance._fogRolloffDistance, __instance._fogThickness, distanceFromFog);
			if (distanceFromFog < 0f) // inside fog
			{
				var playersWhoCanSeeMoon = QuantumManager.IsVisibleUsingCameraFrustum((ShapeVisibilityTracker)__instance._visibilityTracker, true).PlayersWhoCanSee;
				var shipInFog = GetShipInFog(__instance);
				var anyoneInMoon = QSBPlayerManager.PlayerList.Any(x => x.IsInMoon && !x.IsLocalPlayer && PlayerInterference.CanInfluenceWorld(x));

				// this probably breaks in really obscure cases, but it should be good enough...
				if (playersWhoCanSeeMoon.Any(x => !(shipInFog && x.IsInShip) && !GetTransformInFog(__instance, x.CameraBody.transform)) || __instance.IsLockedByProbeSnapshot() || anyoneInMoon)
				{
					/* Either :
					 * - The moon is locked with a snapshot
					 * OR
					 * - Someone else is in the moon
					 * OR
					 * - If the ship is in the fog :
					 *    - there are people outside the ship who can see the moon, and who are not in the fog
					 * - If the ship is not in the fog
					 *    - There are people who can see the moon, who are not in the fog
					 */
					__instance._isPlayerInside = true;
					__instance.SetSurfaceState(__instance._stateIndex);
					Locator.GetShipLogManager().RevealFact(__instance._revealFactID);
					GlobalMessenger.FireEvent(OWEvents.PlayerEnterQuantumMoon);
				}
				else
				{
					__instance.Collapse(true);
				}
			}
		}
		else if (__instance._isPlayerInside)
		{
			fogAlpha = Mathf.InverseLerp(-__instance._fogThickness - __instance._fogRolloffDistance, -__instance._fogThickness, distanceFromFog);
			if (distanceFromFog >= 0f)
			{
				if (__instance._stateIndex != 5)
				{
					__instance._isPlayerInside = false;
					if (!__instance.IsLockedByProbeSnapshot() && !QuantumManager.IsVisibleUsingCameraFrustum((ShapeVisibilityTracker)__instance._visibilityTracker, true).FoundPlayers)
					{
						__instance.Collapse(true);
					}

					__instance.SetSurfaceState(-1);
					GlobalMessenger.FireEvent(OWEvents.PlayerExitQuantumMoon);
				}
				else
				{
					var anyoneInMoon = QSBPlayerManager.PlayerList.Any(x => x.IsInMoon && !x.IsLocalPlayer && PlayerInterference.CanInfluenceWorld(x));
					var playersWhoCanSeeMoon = QuantumManager.IsVisibleUsingCameraFrustum((ShapeVisibilityTracker)__instance._visibilityTracker, true).PlayersWhoCanSee;
					var shipInFog = GetShipInFog(__instance);

					var shouldStayAtEye = 
						__instance._hasSunCollapsed || 
						__instance.IsLockedByProbeSnapshot() ||
						anyoneInMoon ||
						playersWhoCanSeeMoon.Any(x => !(shipInFog && x.IsInShip) && !GetTransformInFog(__instance, x.CameraBody.transform));

					var vector = Locator.GetPlayerTransform().position - __instance.transform.position;
					var offset = shouldStayAtEye ? 80f : __instance._fogRadius - 1f;
					var targetPosition = __instance.transform.position + __instance._vortexReturnPivot.up * offset;

					// move first, then give the player the velocity they should have at the NEW position.
					// setting it before the move (like vanilla does) leaves the falling speed of the vortex
					// on the player, and a fixed warp target that is slightly inside geometry then turns
					// the physics push-out into a lethal impact.
					Locator.GetPlayerBody().SetPosition(targetPosition);
					Locator.GetPlayerBody().SetVelocity(__instance._moonBody.GetPointVelocity(targetPosition) - vector.normalized * 5f);
					Locator.GetPlayerBody().SetRotation(__instance._vortexReturnPivot.rotation);
					QuantumWarpProtection.NotifyWarped();
					if (!Physics.autoSyncTransforms)
					{
						Physics.SyncTransforms();
					}

					var component = Locator.GetPlayerCamera().GetComponent<PlayerCameraController>();
					component.SetDegreesY(component.GetMinDegreesY());
					__instance._vortexAudio.SetLocalVolume(0f);
					if (!shouldStayAtEye)
					{
						__instance._collapseToIndex = 1;
						__instance.Collapse(true);
					}
					else
					{
						__instance._vortexAudio.FadeIn(1f);
					}
				}
			}
		}

		__instance._playerFogBubble.SetFogAlpha(fogAlpha);
		__instance._shipLandingCamFogBubble.SetFogAlpha(fogAlpha);
		return false;
	}

	public static bool GetShipInFog(QuantumMoon moon)
	{
		if (ShipManager.Instance.IsShipWrecked)
		{
			return false;
		}

		var distance = Vector3.Distance(moon.transform.position, Locator.GetShipTransform().position);
		var fogOffset = moon._stateIndex == 5 ? moon._eyeStateFogOffset : 0f;
		var distanceFromFog = distance - (moon._fogRadius + fogOffset);
		return distanceFromFog < 10f; // to account for ship size
	}

	public static bool GetTransformInFog(QuantumMoon moon, Transform transform)
	{
		var distance = Vector3.Distance(moon.transform.position, transform.position);
		var fogOffset = moon._stateIndex == 5 ? moon._eyeStateFogOffset : 0f;
		var distanceFromFog = distance - (moon._fogRadius + fogOffset);
		return distanceFromFog < 0f;
	}
}
