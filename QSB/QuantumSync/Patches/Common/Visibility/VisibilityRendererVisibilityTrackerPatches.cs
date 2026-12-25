using HarmonyLib;
using QSB.Patches;
using QSB.Player;
using System.Linq;
using UnityEngine;

namespace QSB.QuantumSync.Patches.Common.Visibility;

[HarmonyPatch(typeof(RendererVisibilityTracker))]
public class VisibilityRendererVisibilityTrackerPatches : QSBPatch
{
    public override QSBPatchTypes Type => QSBPatchTypes.OnClientConnect;

    [HarmonyPrefix]
    [HarmonyPatch(typeof(RendererVisibilityTracker), nameof(RendererVisibilityTracker.IsVisibleUsingCameraFrustum))]
    public static bool RendererVisibilityTracker_IsVisibleUsingCameraFrustum(RendererVisibilityTracker __instance, out bool __result)
    {
        // only quantum objects ignore invisible players - every other mechanism still sees them
        var players = QSBPlayerManager.GetPlayersWithCameras(
            excludeInvisible: QuantumManager.IsQuantumVisibilityTracker(__instance));

        __result = players.Any(x => GeometryUtility.TestPlanesAABB(x.Camera.GetFrustumPlanes(), __instance._renderer.bounds))
                   && (!__instance._checkFrustumOcclusion || players
                       .Any(x => !__instance.IsOccludedFromPosition(x.Camera.transform.position)));
        return false;
    }
}
