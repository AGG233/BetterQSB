using HarmonyLib;
using OWML.Common;
using QSB.Patches;
using QSB.Utility;
using UnityEngine;

namespace QSB.QuantumSync;

/// <summary>
/// short grace period after QSB hard-warps the player (quantum moon vortex, shrine collapse, ...).
/// <para/>
/// those warps place the player at a fixed transform. if that transform is even slightly inside
/// geometry, the physics engine pushes the player out at high speed on the next fixed update and the
/// game reports it as a lethal impact. the player did nothing wrong, so impacts are ignored for a
/// moment after a warp.
/// </summary>
public static class QuantumWarpProtection
{
	private const float GraceSeconds = 1f;

	private static float _lastWarpTime = float.NegativeInfinity;

	public static bool IsProtected => Time.unscaledTime - _lastWarpTime < GraceSeconds;

	public static void NotifyWarped() => _lastWarpTime = Time.unscaledTime;

	public static float TimeSinceWarp => Time.unscaledTime - _lastWarpTime;

	public static void LogIgnoredImpact(float speed)
	{
		var message = $"Ignored {speed:F1} m/s impact right after a quantum warp ({TimeSinceWarp:F2}s).";

		// anything remotely lethal is worth seeing without debug mode - it means a warp put the
		// player inside geometry again, which is exactly what we still want reports about.
		if (speed >= 15f)
		{
			DebugLog.ToConsole(message, MessageType.Message);
		}
		else
		{
			DebugLog.DebugWrite(message, MessageType.Info);
		}
	}
}

/// <summary>
/// the high speed impact sensor (>300 m/s) kills through its own path, so it needs the same shield.
/// </summary>
[HarmonyPatch]
public class QuantumWarpHighSpeedImpactPatches : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnClientConnect;

	[HarmonyPrefix]
	[HarmonyPatch(typeof(HighSpeedImpactSensor), "CheckForImpacts_New")]
	public static bool CheckForImpacts_New(HighSpeedImpactSensor __instance) =>
		!QuantumWarpProtection.IsProtected || !__instance.gameObject.CompareTag("Player");

	[HarmonyPrefix]
	[HarmonyPatch(typeof(HighSpeedImpactSensor), "CheckForImpacts_Old")]
	public static bool CheckForImpacts_Old(HighSpeedImpactSensor __instance) =>
		!QuantumWarpProtection.IsProtected || !__instance.gameObject.CompareTag("Player");
}

/// <summary>
/// records how the player died and how long ago the last quantum warp was, so a death that the warp
/// shield did not cover can be identified from a normal log (no debug mode needed).
/// </summary>
[HarmonyPatch]
public class QuantumWarpDeathDiagnostics : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnClientConnect;

	[HarmonyPrefix]
	[HarmonyPatch(typeof(DeathManager), nameof(DeathManager.KillPlayer))]
	public static void KillPlayerPrefix(DeathType deathType) =>
		DebugLog.ToConsole(
			$"Death: {deathType} - last quantum warp was {QuantumWarpProtection.TimeSinceWarp:F2}s ago.",
			MessageType.Message);
}
