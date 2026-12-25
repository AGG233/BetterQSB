using HarmonyLib;
using QSB.Inputs;
using QSB.Patches;
using UnityEngine;

namespace QSB.Spectate;

/// <summary>
/// input handling for spectating.
/// <para/>
/// while spectating the game's own inputs are disabled, which is what "you cannot operate your
/// player" means. the spectate keys and the spectate free look are read straight from the
/// keyboard/mouse devices so they keep working while everything else is blocked.
/// </summary>
public static class QSBSpectateInput
{
	/// <summary>
	/// mouse look speed while spectating
	/// </summary>
	public const float LookSensitivity = 0.15f;

	public static bool IsSpectating => SpectateManager.Instance != null && SpectateManager.Instance.IsSpectating;

	/// <summary>
	/// enable/disable all of the local player's controls
	/// </summary>
	public static void SetSpectateInputEnabled(bool enabled)
	{
		if (QSBInputManager.Instance != null)
		{
			QSBInputManager.Instance.SetSpectateInputsEnabled(!enabled);
		}

		if (enabled)
		{
			// The first physics tick can precede the next AbstractCommands.Update.
			// Leave UpdateMovement running for ground velocity correction and friction.
			if (InputLibrary.moveXZ is AbstractCommands move)
			{
				move.AxisValue = default;
				move.AxisValueAccumulated = default;
			}

			var playerTransform = Locator.GetPlayerTransform();
			var jetpack = playerTransform != null ? playerTransform.GetComponentInChildren<JetpackThrusterController>(true) : null;
			if (jetpack == null)
			{
				return;
			}

			if (jetpack._autopilot != null)
			{
				jetpack._autopilot.Abort();
			}

			// Suppressing Update also suppresses the normal boost release.
			if (jetpack._thrusterModel is JetpackThrusterModel model && model.IsBoosterFiring())
			{
				model.DeactivateBoost();
			}
		}
	}
}

/// <summary>
/// blocks turning the body while spectating.
/// </summary>
[HarmonyPatch(typeof(PlayerCharacterController), nameof(PlayerCharacterController.UpdateTurning))]
public class SpectateBlockTurningPatches : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnClientConnect;

	[HarmonyPrefix]
	public static bool UpdateTurning() => !QSBSpectateInput.IsSpectating;
}

/// <summary>
/// blocks zero-g air control while spectating.
/// </summary>
[HarmonyPatch(typeof(PlayerCharacterController), nameof(PlayerCharacterController.UpdateAirControl))]
public class SpectateBlockAirControlPatches : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnClientConnect;

	[HarmonyPrefix]
	public static bool UpdateAirControl() => !QSBSpectateInput.IsSpectating;
}

/// <summary>
/// stops the local camera controller from applying look input on top of the spectate camera.
/// </summary>
[HarmonyPatch(typeof(PlayerCameraController), nameof(PlayerCameraController.UpdateRotation))]
public class SpectateBlockCameraRotationPatches : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnClientConnect;

	[HarmonyPrefix]
	public static bool UpdateRotation() => !QSBSpectateInput.IsSpectating;
}


/// <summary>
/// blocks jumping and pushing off while spectating. both read OWInput directly instead of going
/// through AbstractCommands, so SetInputsEnabled does not stop them.
/// </summary>
[HarmonyPatch(typeof(PlayerCharacterController))]
public class SpectateBlockJumpPatches : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnClientConnect;

	[HarmonyPrefix]
	[HarmonyPatch("UpdateJumpInput")]
	public static bool UpdateJumpInput(PlayerCharacterController __instance)
	{
		if (!QSBSpectateInput.IsSpectating)
		{
			return true;
		}

		ClearJump(__instance);
		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch("ApplyJump")]
	public static bool ApplyJump(PlayerCharacterController __instance)
	{
		if (!QSBSpectateInput.IsSpectating)
		{
			return true;
		}

		ClearJump(__instance);
		return false;
	}

	private static void ClearJump(PlayerCharacterController controller)
	{
		controller._jumpNextFixedUpdate = false;
		controller._pushNextFixedUpdate = false;
		controller._jumpChargeTime = 0f;
		controller._jumpPressedInOtherMode = false;
	}
}

/// <summary>
/// blocks the jetpack thrust, rotation and match-velocity while spectating.
/// </summary>
[HarmonyPatch(typeof(JetpackThrusterController))]
public class SpectateBlockJetpackPatches : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnClientConnect;

	[HarmonyPrefix]
	[HarmonyPatch("ReadTranslationalInput")]
	public static bool ReadTranslationalInput(out Vector3 __result)
	{
		__result = Vector3.zero;
		return !QSBSpectateInput.IsSpectating;
	}

	[HarmonyPrefix]
	[HarmonyPatch("ReadRotationalInput")]
	public static bool ReadRotationalInput(out Vector3 __result)
	{
		__result = Vector3.zero;
		return !QSBSpectateInput.IsSpectating;
	}

	[HarmonyPrefix]
	[HarmonyPatch("Update")]
	public static bool Update(JetpackThrusterController __instance)
	{
		if (!QSBSpectateInput.IsSpectating)
		{
			return true;
		}

		__instance._autopilot?.Abort();
		return false;
	}
}
