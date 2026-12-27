using HarmonyLib;
using OWML.Utils;
using QSB.Patches;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace QSB.Utility.Deterministic;

/// <summary>
/// used to capture the true path of a rigidbody before it changes parent
/// </summary>
[HarmonyPatch(typeof(OWRigidbody))]
public static class DeterministicRigidbodyPatches
{
	/// <summary>
	/// changing the parent has to be deferred until Start to preserve the sibling index.
	/// for example, anglerfish bodies all share the same parent, so unparenting one clobbers the sibling index of all the others.
	/// </summary>
	private static readonly Dictionary<OWRigidbody, Transform> _setParentQueue = new();

	[HarmonyPrefix]
	[HarmonyPatch(nameof(OWRigidbody.Awake))]
	private static bool Awake(OWRigidbody __instance)
	{
		try
		{
			__instance._transform = __instance.transform;

			// ADDED
			if (!DeterministicManager.ParentCache.ContainsKey(__instance._transform))
			{
				DeterministicManager.ParentCache.Add(__instance._transform, (__instance._transform.GetSiblingIndex(), __instance._transform.parent));
			}

			if (!__instance._scaleRoot)
			{
				__instance._scaleRoot = __instance._transform;
			}

			// Capture and queue the original parent before any step that can throw.
			// If initialization fails below, the repair path must still keep the
			// deterministic unparent deferred until Start.
			__instance._origParent = __instance._transform.parent;
			__instance._origParentBody = __instance._origParent ? __instance._origParent.GetAttachedOWRigidbody() : null;
			DeferUnparent(__instance);

			CenterOfTheUniverse.TrackRigidbody(__instance);
			__instance._offsetApplier = __instance.gameObject.GetAddComponent<CenterOfTheUniverseOffsetApplier>();
			__instance._offsetApplier.Init(__instance);
			if (__instance._simulateInSector)
			{
				__instance._simulateInSector.OnSectorOccupantsUpdated += __instance.OnSectorOccupantsUpdated;
			}

			// REMOVED
			/*if (__instance._transform.parent != null)
			{
				__instance._transform.parent = null;
			}*/

			__instance._rigidbody = __instance.GetRequiredComponent<Rigidbody>();
			__instance._rigidbody.interpolation = RigidbodyInterpolation.None;

			if (!__instance._autoGenerateCenterOfMass)
			{
				__instance._rigidbody.centerOfMass = __instance._centerOfMass;
			}

			if (__instance.IsSimulatedKinematic())
			{
				__instance.EnableKinematicSimulation();
			}

			__instance._origCenterOfMass = __instance.RunningKinematicSimulation() ? __instance._kinematicRigidbody.centerOfMass : __instance._rigidbody.centerOfMass;
			__instance._referenceFrame = new ReferenceFrame(__instance);
		}
		catch (Exception ex)
		{
			// never let this patch leave a half-initialized rigidbody behind - every FixedUpdate
			// on such an object throws, which completely destroys the framerate.
			RigidbodyAwakeSafetyPatch.LogFailure(__instance, ex);
			if (!RigidbodyAwakeSafetyPatch.TryRepair(__instance))
			{
				RigidbodyAwakeSafetyPatch.Isolate(__instance);
			}
		}

		return false;
	}

	internal static void DeferUnparent(OWRigidbody body)
	{
		if (body && body._transform && body._transform.parent)
		{
			_setParentQueue[body] = null;
		}
	}

	private static Transform GetTransform(OWRigidbody instance) =>
		instance._transform != null ? instance._transform : instance.transform;

	[HarmonyPrefix]
	[HarmonyPatch(nameof(OWRigidbody.Start))]
	private static void Start(OWRigidbody __instance)
	{
		if (_setParentQueue.TryGetValue(__instance, out var parent))
		{
			GetTransform(__instance).parent = parent;
			_setParentQueue.Remove(__instance);
		}
	}

	[HarmonyPrefix]
	[HarmonyPatch(nameof(OWRigidbody.OnDestroy))]
	private static void OnDestroy(OWRigidbody __instance)
	{
		var transform = GetTransform(__instance);
		if (transform != null)
		{
			DeterministicManager.ParentCache.Remove(transform);
		}
		_setParentQueue.Remove(__instance);
	}

	[HarmonyPrefix]
	[HarmonyPatch(nameof(OWRigidbody.Suspend), typeof(Transform), typeof(OWRigidbody))]
	private static bool Suspend(OWRigidbody __instance, Transform suspensionParent, OWRigidbody suspensionBody)
	{
		if (suspensionBody == null)
		{
			return false;
		}

		if (!__instance._suspended || __instance._unsuspendNextUpdate)
		{
			var transform = GetTransform(__instance);
			__instance._suspensionBody = suspensionBody;
			var direction = __instance.GetVelocity() - suspensionBody.GetPointVelocity(transform.position);
			__instance._cachedRelativeVelocity = suspensionBody.transform.InverseTransformDirection(direction);
			if (__instance.RunningKinematicSimulation())
			{
				__instance._cachedAngularVelocity = __instance._kinematicRigidbody != null ? __instance._kinematicRigidbody.angularVelocity : Vector3.zero;
			}
			else
			{
				if (__instance._rigidbody == null)
				{
					__instance._rigidbody = __instance.GetComponent<Rigidbody>();
				}
				__instance._cachedAngularVelocity = __instance._rigidbody != null ? __instance._rigidbody.angularVelocity : Vector3.zero;
			}
			__instance.enabled = false;
			if (__instance._offsetApplier != null)
			{
				__instance._offsetApplier.enabled = false;
			}

			if (__instance.RunningKinematicSimulation())
			{
				if (__instance._kinematicRigidbody != null)
				{
					__instance._kinematicRigidbody.enabled = false;
				}
			}
			else if (__instance._rigidbody != null)
			{
				__instance.MakeKinematic();
			}

			// ADDED
			if (_setParentQueue.ContainsKey(__instance))
			{
				_setParentQueue[__instance] = suspensionParent;
			}
			else
			{
				transform.parent = suspensionParent;
			}

			// REMOVED
			// __instance._transform.parent = suspensionParent;

			__instance._suspended = true;
			__instance._unsuspendNextUpdate = false;
			if (!Physics.autoSyncTransforms)
			{
				Physics.SyncTransforms();
			}

			if (__instance._childColliders == null)
			{
				__instance._childColliders = __instance.GetComponentsInChildren<Collider>();

				// CLEANED
				foreach (var childCollider in __instance._childColliders)
				{
					if (childCollider != null)
					{
						childCollider.gameObject.GetAddComponent<OWCollider>().ListenForParentBodySuspension();
					}
				}
			}

			__instance.RaiseEvent(nameof(__instance.OnSuspendOWRigidbody), __instance);
		}

		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(nameof(OWRigidbody.ChangeSuspensionBody))]
	private static bool ChangeSuspensionBody(OWRigidbody __instance, OWRigidbody newSuspensionBody)
	{
		if (newSuspensionBody == null)
		{
			return false;
		}

		if (__instance._suspended)
		{
			var transform = GetTransform(__instance);
			__instance._cachedRelativeVelocity = Vector3.zero;
			__instance._suspensionBody = newSuspensionBody;

			// ADDED
			if (_setParentQueue.ContainsKey(__instance))
			{
				_setParentQueue[__instance] = newSuspensionBody.transform;
			}
			else
			{
				transform.parent = newSuspensionBody.transform;
			}

			// REMOVED
			// __instance._transform.parent = newSuspensionBody.transform;
		}

		return false;
	}

	[HarmonyPrefix]
	[HarmonyPatch(nameof(OWRigidbody.UnsuspendImmediate))]
	private static bool UnsuspendImmediate(OWRigidbody __instance, bool restoreCachedVelocity)
	{
		if (__instance._suspended)
		{
			var transform = GetTransform(__instance);
			if (__instance.RunningKinematicSimulation())
			{
				if (__instance._kinematicRigidbody != null)
				{
					__instance._kinematicRigidbody.enabled = true;
				}
			}
			else
			{
				if (__instance._rigidbody == null)
				{
					__instance._rigidbody = __instance.GetComponent<Rigidbody>();
				}
				if (__instance._rigidbody != null)
				{
					__instance.MakeNonKinematic();
				}
			}

			__instance.enabled = true;

			// ADDED
			if (_setParentQueue.ContainsKey(__instance))
			{
				_setParentQueue[__instance] = null;
			}
			else
			{
				transform.parent = null;
			}

			// REMOVED
			// __instance._transform.parent = null;

			if (!Physics.autoSyncTransforms)
			{
				Physics.SyncTransforms();
			}

			if (__instance._suspensionBody != null)
			{
				var cachedVelocity = restoreCachedVelocity ? __instance._suspensionBody.transform.TransformDirection(__instance._cachedRelativeVelocity) : Vector3.zero;
				__instance.SetVelocity(__instance._suspensionBody.GetPointVelocity(transform.position) + cachedVelocity);
			}
			else
			{
				__instance.SetVelocity(Vector3.zero);
			}
			__instance.SetAngularVelocity(restoreCachedVelocity ? __instance._cachedAngularVelocity : Vector3.zero);
			__instance._suspended = false;
			__instance._suspensionBody = null;
			__instance.RaiseEvent(nameof(__instance.OnUnsuspendOWRigidbody), __instance);
		}

		return false;
	}
}
