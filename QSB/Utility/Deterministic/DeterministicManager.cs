using HarmonyLib;
using OWML.Common;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace QSB.Utility.Deterministic;

/// <summary>
/// holds parenting information used for reliably sorting objects based on path.
///
/// NOTE: sibling indexes MAY be slightly different between vendors because of extra switch optimization gameobjects,
/// but the order is still the same, so sorting is still deterministic 
/// </summary>
public static class DeterministicManager
{
	private static readonly Harmony _harmony = new(typeof(DeterministicRigidbodyPatches).FullName);
	private static bool _patched;
	private static bool _cleanupNeeded;

	public static bool IsPatched => _patched || _cleanupNeeded;
	
	public static readonly Dictionary<Transform, (int SiblingIndex, Transform Parent)> ParentCache = new();

	public static void Init()
	{
		QSBSceneManager.OnPreSceneLoad += (_, _) =>
		{
			DebugLog.DebugWrite("cleared deterministic parent cache");
			ParentCache.Clear();

			if (_cleanupNeeded)
			{
				if (!TryUnpatch())
				{
					return;
				}

				_patched = false;
				_cleanupNeeded = false;
			}

			if (!_patched)
			{
				try
				{
					_harmony.PatchAll(typeof(DeterministicRigidbodyPatches));
					_patched = true;
					DebugLog.DebugWrite("patched deterministic rigidbodies");
				}
				catch (Exception ex)
				{
					DebugLog.ToConsole($"Error while patching deterministic rigidbodies: {ex}", MessageType.Error);

					// PatchAll can fail after installing some methods. Remove whatever
					// this Harmony instance already installed; if cleanup fails, retry
					// it before the next install instead of pretending we are clean.
					_patched = false;
					_cleanupNeeded = !TryUnpatch();
				}
			}
		};
	}

	private static bool TryUnpatch()
	{
		try
		{
			_harmony.UnpatchSelf();
			return true;
		}
		catch (Exception ex)
		{
			DebugLog.ToConsole($"Error while unpatching deterministic rigidbodies: {ex}", MessageType.Error);
			return false;
		}
	}

	/// <summary>
	/// unpatch DeterministicRigidbodyPatches so rigidbodies added/activated later dont get counted towards the cache.
	/// also breaks with e.g. QuantumInstrument since transform is added to the cache twice (once by body and once by instrument)
	/// </summary>
	public static void OnWorldObjectsAdded()
	{
		if (!_patched && !_cleanupNeeded)
		{
			return;
		}

		if (TryUnpatch())
		{
			_patched = false;
			_cleanupNeeded = false;
		}
		else
		{
			// Keep the installed state and retry cleanup on the next scene/init.
			// Setting _patched = false here would make the next PatchAll stack a
			// second set of patches on top of the ones that failed to remove.
			_cleanupNeeded = true;
		}
	}

	/// <summary>
	/// only world object managers call this, to do it as early as possible to capture parents before they change
	/// </summary>
	public static string DeterministicPath(this Component component)
	{
		var sb = new StringBuilder();
		var transform = component.transform;
		while (true)
		{
			if (!ParentCache.TryGetValue(transform, out var data))
			{
				data = (transform.GetSiblingIndex(), transform.parent);
				ParentCache.Add(transform, data);
			}

			if (!data.Parent)
			{
				break;
			}

			sb.Append(transform.name);
			sb.Append(' ');
			sb.Append(data.SiblingIndex);
			sb.Append(' ');
			transform = data.Parent;
		}

		sb.Append(transform.name);
		return sb.ToString();
	}

	/// <summary>
	/// only world object managers call this, to do it as early as possible to capture parents before they change
	/// </summary>
	public static IEnumerable<T> SortDeterministic<T>(this IEnumerable<T> components) where T : Component
		=> components.OrderBy(DeterministicPath);
}
