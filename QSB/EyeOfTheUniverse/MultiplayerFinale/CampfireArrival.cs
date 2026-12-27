using HarmonyLib;
using QSB.Companion;
using QSB.Patches;
using QSB.Messaging;
using QSB.Player;
using QSB.Player.Messages;
using QSB.Player.TransformSync;
using QSB.Utility;
using UnityEngine;

namespace QSB.EyeOfTheUniverse.MultiplayerFinale;

// Only the connecting client takes this route. Never change the saved Vessel
// checkpoint to select a temporary spawn for this connection.
[HarmonyPatch]
public sealed class CampfireArrival : QSBPatch
{
	public override QSBPatchTypes Type => QSBPatchTypes.OnClientConnect;
	internal static CampfireAdmission Admission { get; private set; } = new();

	internal static void ResetSession() => Admission = new CampfireAdmission();

	internal static void NotifyFailure()
	{
		if (Admission.Error == CampfireAdmission.Failure.None || NotificationManager.SharedInstance == null) return;
		switch (Admission.TakeFailure())
		{
			case CampfireAdmission.Failure.Rejected:
				PlayerStatusHUD.Notify(CompanionSession.Chinese
					? "终局准入已超时或主机已离开，请返回标题画面重新加入"
					: "Finale admission expired or host left. Return to title to rejoin.");
				break;
			case CampfireAdmission.Failure.TimedOut:
				PlayerStatusHUD.Notify(CompanionSession.Chinese
					? "未能连上主机终局，请返回标题画面重新加入"
					: "Could not reach host finale. Return to title to rejoin.");
				break;
		}
	}

	[HarmonyPostfix, HarmonyPatch(typeof(EyeStateManager), nameof(EyeStateManager.Awake))]
	private static void EnterCamp(EyeStateManager __instance)
	{
		if (!Admission.PendingPlacement) return;
		foreach (var point in Resources.FindObjectsOfTypeAll<EyeSpawnPoint>())
		{
			if (point.GetEyeState() != EyeState.BigBang || point.name != "SPAWN_Campfire" || point.gameObject.scene != __instance.gameObject.scene) continue;
			var spawner = GameObject.FindWithTag("Player")?.GetComponent<PlayerSpawner>();
			if (spawner == null) break;
			__instance._initialState = EyeState.BigBang;
			spawner.SetInitialSpawnPoint(point);
			return;
		}
		Admission.FinishPlacement();
	}

	[HarmonyPostfix, HarmonyPatch(typeof(PlayerSpawner), nameof(PlayerSpawner.SpawnPlayer))]
	private static void EquipAtCamp(PlayerSpawner __instance)
	{
		if ((!Admission.PendingPlacement && Admission.Error != CampfireAdmission.Failure.Rejected)
			|| QSBSceneManager.CurrentScene != OWScene.EyeOfTheUniverse
			|| __instance.GetInitialSpawnPoint()?.name != "SPAWN_Campfire") return;
		var revision = QSBSceneManager.SceneRevision;
		Delay.RunWhen(() => revision != QSBSceneManager.SceneRevision || !QSBCore.IsInMultiplayer ||
			(Locator.GetPlayerSuit() != null && PlayerTransformSync.LocalInstance?.Player != null), () =>
		{
			if (revision != QSBSceneManager.SceneRevision || !QSBCore.IsInMultiplayer) return;
			var suit = Locator.GetPlayerSuit();
			if (!suit.IsWearingSuit()) suit.SuitUp(false, true);
			new PlayerInformationMessage().Send();
			// The host's ServerTimeMessage supplies the current time remaining.
			// Never register a campfire spawn as a Vessel bridge occupant.
		});
	}

	[HarmonyPostfix, HarmonyPatch(typeof(PlayerData), nameof(PlayerData.GetWarpedToTheEye))]
	private static void SkipVesselPlacement(ref bool __result)
	{
		if (Admission.PendingPlacement && LoadManager.GetCurrentScene() == OWScene.EyeOfTheUniverse) __result = false;
	}
}
