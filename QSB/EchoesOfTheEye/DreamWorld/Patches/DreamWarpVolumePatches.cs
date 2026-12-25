using HarmonyLib;
using OWML.Common;
using QSB.Patches;
using QSB.Utility;
using System.Collections.Generic;
using UnityEngine;

namespace QSB.EchoesOfTheEye.DreamWorld.Patches;

/// <summary>
/// a warp volume tracks every body any collider below it ever entered with, and the whole dream world is a
/// single body (<c>DreamWorld_Body</c>) - so content that toggles dream world colliders could get the dream
/// world itself tracked, and the next player walking through would warp the whole dream world and desync
/// everyone. never track or warp celestial bodies, and log which volume and object tried.
/// </summary>
[HarmonyPatch(typeof(DreamWarpVolume))]
public class DreamWarpVolumePatches : QSBPatch
{
	private static readonly HashSet<string> _reported = new();

	public override QSBPatchTypes Type => QSBPatchTypes.OnModStart;

	[HarmonyPrefix]
	[HarmonyPatch("OnEnterTriggerVolume")]
	public static bool OnEnterTriggerVolume(DreamWarpVolume __instance, GameObject hitObj)
	{
		var attachedBody = GetAttachedBody(hitObj);

		if (QSBCore.DebugSettings.DebugMode)
		{
			DebugLog.DebugWrite(
				$"[DreamWarpVolume] {GetPath(__instance.gameObject)} entered by {GetPath(hitObj)} " +
				$"(attached body: {DescribeBody(attachedBody)})",
				MessageType.Info);
		}

		if (!IsAstroObject(attachedBody))
		{
			return true;
		}

		// tracking this would make the volume teleport the whole body later on
		ReportOnce(
			$"{GetPath(__instance.gameObject)}|{GetPath(hitObj)}",
			$"Warning - Warp volume {GetPath(__instance.gameObject)} was entered by {GetPath(hitObj)}, which belongs to the celestial body " +
			$"{attachedBody.name} - QSB refused to track it. The whole dream world is one body, so tracking it would teleport the entire dream world " +
			"when someone next walks through this tunnel. Something is activating a dream world collider inside this warp volume " +
			"(usually content that switches dream world objects on and off).");

		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch("OnExitTriggerVolume")]
	public static void OnExitTriggerVolume(DreamWarpVolume __instance, GameObject hitObj)
	{
		if (!QSBCore.DebugSettings.DebugMode)
		{
			return;
		}

		DebugLog.DebugWrite(
			$"[DreamWarpVolume] {GetPath(__instance.gameObject)} left by {GetPath(hitObj)} " +
			$"(attached body: {DescribeBody(GetAttachedBody(hitObj))})",
			MessageType.Info);
	}

	[HarmonyPrefix]
	[HarmonyPatch("WarpBody")]
	public static bool WarpBody(DreamWarpVolume __instance, OWRigidbody bodyToWarp, OWRigidbody destinationBody, Transform destinationTransform)
	{
		if (QSBCore.DebugSettings.DebugMode)
		{
			DebugLog.DebugWrite(
				$"[DreamWarpVolume] {GetPath(__instance.gameObject)} warps {DescribeBody(bodyToWarp)} " +
				$"to {DescribeBody(destinationBody)} / {DescribeTransform(destinationTransform)}",
				MessageType.Info);
		}

		return AllowWarp(__instance.gameObject, bodyToWarp);
	}

	/// <summary>
	/// safety net for every other way a body can end up in a warp volume's tracked list
	/// </summary>
	internal static bool AllowWarp(GameObject volume, OWRigidbody bodyToWarp)
	{
		if (bodyToWarp == null)
		{
			DebugLog.ToConsole(
				$"Warning - Warp volume {GetPath(volume)} tried to warp a null body! Skipping the warp.",
				MessageType.Warning);
			return false;
		}

		if (!IsAstroObject(bodyToWarp))
		{
			return true;
		}

		bodyToWarp.TryGetComponent<AstroObject>(out var astroObject);

		DebugLog.ToConsole(
			$"Warning - Warp volume {GetPath(volume)} tried to warp the celestial body {bodyToWarp.name}!\n" +
			$"AstroObject: name {astroObject._name}, type {astroObject._type}, custom name \"{astroObject._customName}\"\n" +
			"QSB skipped this warp: teleporting a whole body desyncs everyone and the game never does this on purpose. " +
			"Turn on [DEBUG] Debug Mode to log which object got this body into the warp volume's tracked list.\n" +
			$"{System.Environment.StackTrace}",
			MessageType.Warning);

		return false;
	}

	private static void ReportOnce(string key, string message)
	{
		if (!_reported.Add(key))
		{
			return;
		}

		DebugLog.ToConsole(message, MessageType.Warning);
	}

	internal static OWRigidbody GetAttachedBody(GameObject obj)
		=> obj == null ? null : obj.GetAttachedOWRigidbody(false);

	internal static bool IsAstroObject(OWRigidbody body)
		=> body != null
			&& body.TryGetComponent<AstroObject>(out var astroObject)
			&& astroObject._name != AstroObject.Name.ProbeCannon;

	internal static string DescribeBody(OWRigidbody body)
	{
		if (body == null)
		{
			return "null";
		}

		body.TryGetComponent<AstroObject>(out var astroObject);
		return $"{GetPath(body.gameObject)} [{(astroObject != null ? astroObject._name.ToString() : "no astro object")}]";
	}

	internal static string DescribeTransform(Transform transform)
		=> transform == null ? "null" : GetPath(transform.gameObject);

	internal static string GetPath(GameObject obj)
	{
		if (obj == null)
		{
			return "null";
		}

		var path = obj.name;

		for (var parent = obj.transform.parent; parent != null; parent = parent.parent)
		{
			path = $"{parent.name}/{path}";
		}

		return path;
	}
}

/// <summary>
/// same thing for the dream elevator warp volumes: they track bodies the same way and warp them the same way.
/// </summary>
[HarmonyPatch(typeof(DreamElevatorWarpVolume))]
public class DreamElevatorWarpVolumePatches : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnModStart;

	[HarmonyPrefix]
	[HarmonyPatch("OnEnterTriggerVolume")]
	public static bool OnEnterTriggerVolume(DreamElevatorWarpVolume __instance, GameObject hitObj)
	{
		var attachedBody = DreamWarpVolumePatches.GetAttachedBody(hitObj);

		if (QSBCore.DebugSettings.DebugMode)
		{
			DebugLog.DebugWrite(
				$"[DreamElevatorWarpVolume] {DreamWarpVolumePatches.GetPath(__instance.gameObject)} entered by {DreamWarpVolumePatches.GetPath(hitObj)} " +
				$"(attached body: {DreamWarpVolumePatches.DescribeBody(attachedBody)})",
				MessageType.Info);
		}

		return !DreamWarpVolumePatches.IsAstroObject(attachedBody);
	}

	[HarmonyPrefix]
	[HarmonyPatch("OnExitTriggerVolume")]
	public static void OnExitTriggerVolume(DreamElevatorWarpVolume __instance, GameObject hitObj)
	{
		if (!QSBCore.DebugSettings.DebugMode)
		{
			return;
		}

		DebugLog.DebugWrite(
			$"[DreamElevatorWarpVolume] {DreamWarpVolumePatches.GetPath(__instance.gameObject)} left by {DreamWarpVolumePatches.GetPath(hitObj)} " +
			$"(attached body: {DreamWarpVolumePatches.DescribeBody(DreamWarpVolumePatches.GetAttachedBody(hitObj))})",
			MessageType.Info);
	}

	[HarmonyPrefix]
	[HarmonyPatch("WarpBody")]
	public static bool WarpBody(DreamElevatorWarpVolume __instance, OWRigidbody bodyToWarp, OWRigidbody destinationBody, Transform destinationTransform)
	{
		if (QSBCore.DebugSettings.DebugMode)
		{
			DebugLog.DebugWrite(
				$"[DreamElevatorWarpVolume] {DreamWarpVolumePatches.GetPath(__instance.gameObject)} warps {DreamWarpVolumePatches.DescribeBody(bodyToWarp)} " +
				$"to {DreamWarpVolumePatches.DescribeBody(destinationBody)} / {DreamWarpVolumePatches.DescribeTransform(destinationTransform)}",
				MessageType.Info);
		}

		return DreamWarpVolumePatches.AllowWarp(__instance.gameObject, bodyToWarp);
	}
}
