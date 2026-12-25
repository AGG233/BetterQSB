using HarmonyLib;
using OWML.Common;
using OWML.Utils;
using QSB.Patches;
using QSB.Utility;
using System;
using UnityEngine;

namespace QSB.Utility.Deterministic;

/// <summary>
/// safety net around <see cref="OWRigidbody.Awake"/>.
/// <para/>
/// if Awake throws halfway through (another mod patching it, a broken parent, ...), the rigidbody
/// keeps null internal fields and every FixedUpdate call on it throws again. that floods the log
/// with thousands of exceptions per second and destroys the framerate.
/// <para/>
/// this finalizer logs the original exception (so the real cause can be found) and repairs the
/// fields the rest of the game needs instead of letting one broken object break the whole scene.
/// </summary>
[HarmonyPatch(typeof(OWRigidbody), nameof(OWRigidbody.Awake))]
public class RigidbodyAwakeSafetyPatch : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnModStart;

	private const int MaxLoggedExceptions = 10;

	private static int _loggedExceptions;

	[HarmonyFinalizer]
	public static Exception Finalizer(OWRigidbody __instance, Exception __exception)
	{
		if (__exception == null)
		{
			return null;
		}

			try
			{
				LogFailure(__instance, __exception);

				if (!TryRepair(__instance))
				{
					Isolate(__instance);
				}
			}
			catch
		{
			// a finalizer must never throw
		}

		// swallow the exception. a half-initialized rigidbody is much better than one that
		// throws on every FixedUpdate for the rest of the session.
		return null;
	}

	public static void LogFailure(OWRigidbody body, Exception exception)
	{
		if (_loggedExceptions >= MaxLoggedExceptions)
		{
			return;
		}

		_loggedExceptions++;
		try
		{
			DebugLog.ToConsole(
				$"Error while initializing OWRigidbody '{(body ? body.name : "<null>")}' - repairing it."
				+ $" {exception.GetType().Name}: {exception.Message}\n{exception.StackTrace}",
				MessageType.Error);
		}
		catch
		{
			// never let logging break the finalizer
		}
	}

	public static bool TryRepair(OWRigidbody body)
	{
		try
		{
			Repair(body);
			return IsInitialized(body);
		}
		catch (Exception ex)
		{
			try
			{
				DebugLog.ToConsole($"Failed to repair OWRigidbody '{(body ? body.name : "<null>")}': {ex}", MessageType.Error);
			}
			catch
			{
				// never let logging break the finalizer
			}

			return false;
		}
	}

	public static void Isolate(OWRigidbody body)
	{
		if (!body)
		{
			return;
		}

		try
		{
			// Stop FixedEarlyUpdate from running on the broken object. It remains in the
			// scene, but no longer throws every physics frame.
			body.enabled = false;
		}
		catch
		{
			// a finalizer must never throw
		}
		try
		{
			// Repair creates and enables this applier before the steps that can
			// fail. It must not keep calling AddVelocityChange on a broken body.
			if (body._offsetApplier != null)
			{
				body._offsetApplier.enabled = false;
			}
		}
		catch
		{
			// a finalizer must never throw
		}
		try
		{
			CenterOfTheUniverse.UntrackRigidbody(body);
		}
		catch
		{
			// a finalizer must never throw
		}
	}

	private static bool IsInitialized(OWRigidbody body)
		=> body
		   && body._transform
		   && body._scaleRoot
		   && body._offsetApplier
		   && body._rigidbody
		   && body._referenceFrame != null;

	/// <summary>
	/// re-do the parts of OWRigidbody.Awake that the rest of the game depends on, without
	/// re-running steps that already completed.
	/// </summary>
	public static void Repair(OWRigidbody body)
	{
		if (!body)
		{
			return;
		}

		if (!body._transform)
		{
			body._transform = body.transform;
		}

		if (!body._scaleRoot)
		{
			body._scaleRoot = body._transform;
		}

		// Capture the original parent before anything can unparent us. The deterministic
		// patch defers that unparent until Start to preserve sibling indexes.
		if (!body._origParent && body._transform.parent)
		{
			body._origParent = body._transform.parent;
		}

		if (body._origParent && !body._origParentBody)
		{
			body._origParentBody = body._origParent.GetAttachedOWRigidbody();
		}

		if (!CenterOfTheUniverse.s_rigidbodies.Contains(body))
		{
			CenterOfTheUniverse.TrackRigidbody(body);
		}

		if (!body._offsetApplier)
		{
			body._offsetApplier = body.gameObject.GetAddComponent<CenterOfTheUniverseOffsetApplier>();
		}

		// Init only assigns the body field, so it is safe to repeat after a partial Awake.
		body._offsetApplier.Init(body);

		if (body._simulateInSector)
		{
			// -= then += makes this idempotent even if the original Awake subscribed
			// before throwing at a later step.
			body._simulateInSector.OnSectorOccupantsUpdated -= body.OnSectorOccupantsUpdated;
			body._simulateInSector.OnSectorOccupantsUpdated += body.OnSectorOccupantsUpdated;
		}

		// Vanilla unparents the body in Awake. During deterministic loading the
		// original patch defers this to Start to preserve sibling indexes.
		if (body._transform.parent)
		{
			if (DeterministicManager.IsPatched)
			{
				DeterministicRigidbodyPatches.DeferUnparent(body);
			}
			else
			{
				body._transform.parent = null;
			}
		}

		if (!body._rigidbody)
		{
			body._rigidbody = body.gameObject.GetRequiredComponent<Rigidbody>();
		}

		if (body._rigidbody)
		{
			body._rigidbody.interpolation = RigidbodyInterpolation.None;

			if (!body._autoGenerateCenterOfMass)
			{
				body._rigidbody.centerOfMass = body._centerOfMass;
			}

			if (body.IsSimulatedKinematic() && !body.RunningKinematicSimulation())
			{
				body.EnableKinematicSimulation();
			}

			body._origCenterOfMass = body.RunningKinematicSimulation()
				? body._kinematicRigidbody.centerOfMass
				: body._rigidbody.centerOfMass;
		}

		if (body._referenceFrame == null)
		{
			body._referenceFrame = new ReferenceFrame(body);
		}
	}
}
