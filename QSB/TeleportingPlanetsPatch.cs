using HarmonyLib;
using OWML.Common;
using QSB.Patches;
using QSB.Utility;
using System;
using UnityEngine;

namespace QSB;

/// <summary>
/// Diagnostic trap for the "a planet got teleported" bug (gorp).
/// moving a body that carries an AstroObject is legitimate vanilla behaviour in several places (the DLC dream
/// warp volumes move DreamWorld_Body, the comet gets moved), so this only warns now instead of logging Fatal,
/// which closes the socket and kills the process.
/// </summary>
[HarmonyPatch(typeof(OWRigidbody))]
public class TeleportingPlanetsPatch : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnModStart;

	[HarmonyPostfix]
	[HarmonyPatch(nameof(OWRigidbody.SetPosition))]
	private static void SetPosition(OWRigidbody __instance, Vector3 worldPosition)
	{
		if (__instance.TryGetComponent<AstroObject>(out var astroObject) && astroObject._name != AstroObject.Name.ProbeCannon)
		{
			DebugLog.ToConsole(
				$"Warning - Planet {__instance.name} was moved through OWRigidbody.SetPosition!\n" +
				$"AstroObject: name {astroObject._name}, type {astroObject._type}, custom name \"{astroObject._customName}\"\n" +
				$"This is not fatal anymore, but if nobody in the session did anything unusual, please report it together with the stack trace below.\n" +
				$"{Environment.StackTrace}",
				MessageType.Warning);
		}
	}
}
