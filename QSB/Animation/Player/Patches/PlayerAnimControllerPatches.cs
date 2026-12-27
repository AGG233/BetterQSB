using HarmonyLib;
using QSB.Patches;
using System;
using UnityEngine;

namespace QSB.Animation.Player.Patches;

[HarmonyPatch(typeof(PlayerAnimController))]
public class PlayerAnimControllerPatches : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnModStart;

	/*
	 * These patches preserve layer weights between animatorcontroller changes.
	 * No idea if this is intended Unity behaviour,
	 * but when changing the controller the layer weights get
	 * reset back to 0 - even if their default is not 0.
	 */

	[HarmonyPrefix]
	[HarmonyPatch(nameof(PlayerAnimController.OnPutOnSuit))]
	public static void OnPutOnSuitPrefix(PlayerAnimController __instance, out float[] __state)
	{
		__state = SnapshotLayerWeights(__instance._animator);
	}

	[HarmonyPostfix]
	[HarmonyPatch(nameof(PlayerAnimController.OnPutOnSuit))]
	public static void OnPutOnSuitPostfix(PlayerAnimController __instance, float[] __state)
	{
		RestoreLayerWeights(__instance._animator, __state);
	}

	[HarmonyPrefix]
	[HarmonyPatch(nameof(PlayerAnimController.OnRemoveSuit))]
	public static void OnRemoveSuitPrefix(PlayerAnimController __instance, out float[] __state)
	{
		__state = SnapshotLayerWeights(__instance._animator);
	}

	[HarmonyPostfix]
	[HarmonyPatch(nameof(PlayerAnimController.OnRemoveSuit))]
	public static void OnRemoveSuitPostfix(PlayerAnimController __instance, float[] __state)
	{
		RestoreLayerWeights(__instance._animator, __state);
	}

	private static float[] SnapshotLayerWeights(Animator animator)
	{
		if (animator == null)
		{
			return null;
		}

		var layerCount = animator.layerCount;
		var layerWeights = new float[layerCount];
		for (var i = 0; i < layerCount; i++)
		{
			layerWeights[i] = animator.GetLayerWeight(i);
		}

		return layerWeights;
	}

	private static void RestoreLayerWeights(Animator animator, float[] layerWeights)
	{
		if (animator == null || layerWeights == null)
		{
			return;
		}

		var count = Math.Min(layerWeights.Length, animator.layerCount);
		for (var i = 0; i < count; i++)
		{
			animator.SetLayerWeight(i, layerWeights[i]);
		}
	}
}
