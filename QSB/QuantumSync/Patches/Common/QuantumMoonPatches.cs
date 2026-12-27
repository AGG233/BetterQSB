using HarmonyLib;
using QSB.Messaging;
using QSB.QuantumSync.Patches.Server;
using QSB.Patches;
using QSB.Player;
using QSB.ShipSync;
using QSB.WorldSync;
using QSB.ShipSync.TransformSync;
using System.Linq;
using UnityEngine;

namespace QSB.QuantumSync.Patches.Common;

[HarmonyPatch(typeof(QuantumMoon))]
public class QuantumMoonPatches : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnClientConnect;

	internal static void ClampPlayerInsideVortexReturn(QuantumMoon moon, OWRigidbody playerBody)
	{
		if (PlayerState.IsAttached() || PlayerState.IsInsideShip() || playerBody == null || moon == null || moon._vortexReturnPivot == null)
		{
			return;
		}

		var safeOffset = Mathf.Max(80f, moon._fogRadius - 3f);
		var cam = Locator.GetPlayerCamera();
		if (Vector3.Distance(moon.transform.position, playerBody.transform.position) > safeOffset
			|| (cam != null && Vector3.Distance(moon.transform.position, cam.transform.position) >= moon._fogRadius - 1f))
		{
			var pivotUp = moon._vortexReturnPivot.up;
			var clampedPos = moon.transform.position + pivotUp * safeOffset;
			playerBody.SetPosition(clampedPos);
			QuantumWarpProtection.NotifyWarped();
			playerBody.SetVelocity(moon._moonBody.GetPointVelocity(clampedPos) - pivotUp * 5f);
		}
	}

	internal static void ExitSixthLocationLocallyToTimberHearth(QuantumMoon moon, bool ship, Vector3 direction, int angle, uint sequence)
	{
		var timberHearthOrbit = moon._orbits?.FirstOrDefault(x => x != null && x.GetStateIndex() == 1);
		var orbitBody = timberHearthOrbit != null
			? timberHearthOrbit.GetAttachedOWRigidbody()
			: Locator.GetAstroObject(AstroObject.Name.TimberHearth)?.GetOWRigidbody();
		var orbitRadius = timberHearthOrbit != null ? timberHearthOrbit.GetOrbitRadius() : 450f;

		if (orbitBody == null) return;
		var passenger = ship && PlayerState.IsInsideShip();
		if (ship && (Locator.GetShipBody() == null || ShipManager.Instance?.ShipCockpitUI == null || ShipManager.Instance.IsShipWrecked)) return;
		if (!ship && (PlayerState.IsAttached() || PlayerState.IsInsideShip())) return;

		var center = orbitBody.GetWorldCenterOfMass();
		var targetDir = direction.normalized;
		var targetPosition = center + targetDir * orbitRadius;
		var body = ship ? Locator.GetShipBody() : Locator.GetPlayerBody();
		var passengerPose = passenger && !PlayerState.IsAttached()
			? new RelativeLocationData(Locator.GetPlayerBody(), body.transform) : default;
		var rotation = ship ? body.GetRotation() : Quaternion.FromToRotation(Vector3.up, targetDir);
		body.WarpToPositionRotation(targetPosition, rotation);
		body.SetVelocity(OWPhysics.CalculateOrbitVelocity(orbitBody, body, angle) + orbitBody.GetVelocity());
		if (ship)
		{
			ShipTransformSync.LocalInstance?.OnVortexWarp(sequence);
			if (!passenger) return;
			if (PlayerState.IsAttached()) GlobalMessenger.FireEvent("PlayerRepositioned");
			else Locator.GetPlayerBody().MoveToRelativeLocation(passengerPose, body.transform);
		}
		QuantumWarpProtection.NotifyWarped();
		if (!Physics.autoSyncTransforms) Physics.SyncTransforms();

		moon._isPlayerInside = false;
		moon.SetSurfaceState(-1);
		moon._vortexAudio.SetLocalVolume(0f);
		moon._playerFogBubble.SetFogAlpha(0f);
		moon._shipLandingCamFogBubble.SetFogAlpha(0f);

		var cameraController = Locator.GetPlayerCamera().GetComponent<PlayerCameraController>();
		if (!ship && cameraController != null)
		{
			cameraController.SetDegreesY(cameraController.GetMinDegreesY());
		}

		GlobalMessenger.FireEvent(OWEvents.PlayerExitQuantumMoon);
	}

	internal static bool HasOutsideObserver(QuantumMoon moon, uint exclude = 0)
	{
		var shipInFog = GetShipInFog(moon);
		var visible = QuantumManager.IsVisibleUsingCameraFrustum((ShapeVisibilityTracker)moon._visibilityTracker, false);
		return visible.PlayersWhoCanSee.Any(p => p.PlayerId != exclude && PlayerInterference.CanInfluenceWorld(p)
			&& !ServerQuantumMoonPatches.IsPlayerInShrine(moon, p)
			&& !(shipInFog && p.IsInShip) && p.CameraBody != null && !GetTransformInFog(moon, p.CameraBody.transform));
	}

	internal static void Enter(QuantumMoon moon)
	{
		if (moon._isPlayerInside || !GetTransformInFog(moon, Locator.GetPlayerCamera().transform)
			|| QSBPlayerManager.LocalPlayer.IsDeadOrAwaitingRespawn) return;
		moon._isPlayerInside = true;
		moon.SetSurfaceState(moon._stateIndex);
		Locator.GetShipLogManager().RevealFact(moon._revealFactID);
		GlobalMessenger.FireEvent(OWEvents.PlayerEnterQuantumMoon);
	}

	internal static void ReturnToPivot(QuantumMoon moon, bool ship, bool locked, uint sequence)
	{
		if (moon._vortexReturnPivot == null) return;
		var pivot = moon._vortexReturnPivot;
		var offset = locked ? 80f : Mathf.Max(80f, moon._fogRadius - (ship ? 18f : 3f));
		var pos = moon.transform.position + pivot.up * offset;
		var body = ship ? Locator.GetShipBody() : Locator.GetPlayerBody();
		if (body == null || (!ship && (PlayerState.IsAttached() || PlayerState.IsInsideShip()))) return;
		var passenger = ship && PlayerState.IsInsideShip();
		var pose = passenger && !PlayerState.IsAttached()
			? new RelativeLocationData(Locator.GetPlayerBody(), body.transform) : default;
		body.WarpToPositionRotation(pos, ship ? body.GetRotation() : pivot.rotation);
		body.SetVelocity(moon._moonBody.GetPointVelocity(pos) - pivot.up * 5f);
		if (ship)
		{
			ShipTransformSync.LocalInstance?.OnVortexWarp(sequence);
			if (!passenger) return;
			if (PlayerState.IsAttached()) GlobalMessenger.FireEvent("PlayerRepositioned");
			else Locator.GetPlayerBody().MoveToRelativeLocation(pose, body.transform);
		}
		else
		{
			var camera = Locator.GetPlayerCamera().GetComponent<PlayerCameraController>();
			if (camera != null) camera.SetDegreesY(camera.GetMinDegreesY());
		}
		QuantumWarpProtection.NotifyWarped();
		moon._vortexAudio.SetLocalVolume(0f);
		if (locked) moon._vortexAudio.FadeIn(1f);
	}

	[HarmonyPrefix]
	[HarmonyPatch(nameof(QuantumMoon.CheckPlayerFogProximity))]
	public static bool CheckPlayerFogProximity(QuantumMoon __instance)
	{
		if (!QSBWorldSync.AllObjectsReady) return false;
		var transit = MoonTransit.For(__instance);
		if (QSBCore.IsHost) transit.Tick();
		var playerDistance = Vector3.Distance(__instance.transform.position, Locator.GetPlayerCamera().transform.position);
		var fogOffset = __instance._stateIndex == 5 ? __instance._eyeStateFogOffset : 0f;
		var distanceFromFog = playerDistance - (__instance._fogRadius + fogOffset);
		var fogAlpha = 0f;

		if (!__instance._isPlayerInside)
		{
			fogAlpha = Mathf.InverseLerp(__instance._fogThickness + __instance._fogRolloffDistance, __instance._fogThickness, distanceFromFog);
			if (distanceFromFog < 0f) // inside fog
			{
				transit.Request(entering: true, ship: false);
			}
			else if (__instance._stateIndex != 5)
			{
				transit.TickFogExit();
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
					__instance.SetSurfaceState(-1);
					GlobalMessenger.FireEvent(OWEvents.PlayerExitQuantumMoon);
					transit.RequestFogExit();
				}
				else
				{
					var ship = PlayerState.IsInsideShip() && ShipManager.Instance?.ShipCockpitUI != null && !ShipManager.Instance.IsShipWrecked;
					// A seated player moves only as a passenger of the authoritative ship.
					if (ship || !PlayerState.IsAttached()) transit.Request(entering: false, ship);
				}
			}
		}

		__instance._playerFogBubble.SetFogAlpha(fogAlpha);
		__instance._shipLandingCamFogBubble.SetFogAlpha(fogAlpha);
		return false;
	}

	public static bool GetShipInFog(QuantumMoon moon)
	{
		if (ShipManager.Instance?.ShipCockpitUI == null || ShipManager.Instance.IsShipWrecked || Locator.GetShipTransform() == null)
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
