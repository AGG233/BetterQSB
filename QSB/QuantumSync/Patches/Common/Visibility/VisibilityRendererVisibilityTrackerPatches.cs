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

        __result = players.Any(x =>
        {
            var camera = QuantumManager.GetPlayerCamera(x);
            return camera != null
                && GeometryUtility.TestPlanesAABB(camera.GetFrustumPlanes(), __instance._renderer.bounds)
                && (!__instance._checkFrustumOcclusion || !__instance.IsOccludedFromPosition(camera.transform.position));
        });
        return false;
    }
}
