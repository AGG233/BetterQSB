using HarmonyLib;
using QSB.EchoesOfTheEye.SlideProjectors.Messages;
using QSB.EchoesOfTheEye.SlideProjectors.WorldObjects;
using QSB.Messaging;
using QSB.Patches;
using QSB.WorldSync;

namespace QSB.EchoesOfTheEye.SlideProjectors.Patches;

[HarmonyPatch(typeof(SlideProjector))]
public class SlideProjectorPatches : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnClientConnect;

	[HarmonyPrefix]
	[HarmonyPatch(nameof(SlideProjector.OnPressInteract))]
	public static void OnPressInteract(SlideProjector __instance)
	{
		if (!QSBWorldSync.AllObjectsReady)
		{
			return;
		}
		__instance.GetWorldObject<QSBSlideProjector>().SendMessage(new UseSlideProjectorMessage(true));
	}

	[HarmonyPrefix]
	[HarmonyPatch(nameof(SlideProjector.CancelInteraction))]
	public static void CancelInteraction(SlideProjector __instance)
	{
		if (!QSBWorldSync.AllObjectsReady)
		{
			return;
		}
		__instance.GetWorldObject<QSBSlideProjector>().SendMessage(new UseSlideProjectorMessage(false));
	}

	[HarmonyPrefix]
	[HarmonyPatch(nameof(SlideProjector.NextSlide))]
	public static void NextSlidePrefix(SlideProjector __instance, out int __state)
	{
		__state = __instance._slideItem != null ? __instance._slideItem.slidesContainer.slideIndex : -1;
	}

	[HarmonyPostfix]
	[HarmonyPatch(nameof(SlideProjector.NextSlide))]
	public static void NextSlidePostfix(SlideProjector __instance, int __state)
	{
		if (Remote || !QSBWorldSync.AllObjectsReady || __instance._slideItem == null)
		{
			return;
		}
		var newIndex = __instance._slideItem.slidesContainer.slideIndex;
		if (newIndex != __state)
		{
			__instance.GetWorldObject<QSBSlideProjector>().SendMessage(new SetSlideIndexMessage(newIndex, true, true));
		}
	}

	[HarmonyPrefix]
	[HarmonyPatch(nameof(SlideProjector.PreviousSlide))]
	public static void PreviousSlidePrefix(SlideProjector __instance, out int __state)
	{
		__state = __instance._slideItem != null ? __instance._slideItem.slidesContainer.slideIndex : -1;
	}

	[HarmonyPostfix]
	[HarmonyPatch(nameof(SlideProjector.PreviousSlide))]
	public static void PreviousSlidePostfix(SlideProjector __instance, int __state)
	{
		if (Remote || !QSBWorldSync.AllObjectsReady || __instance._slideItem == null)
		{
			return;
		}
		var newIndex = __instance._slideItem.slidesContainer.slideIndex;
		if (newIndex != __state)
		{
			__instance.GetWorldObject<QSBSlideProjector>().SendMessage(new SetSlideIndexMessage(newIndex, false, true));
		}
	}
}
