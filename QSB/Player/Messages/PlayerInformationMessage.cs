using Mirror;
using OWML.Common;
using QSB.ClientServerStateSync;
using QSB.EchoesOfTheEye.DreamWorld.Messages;
using QSB.Messaging;
using QSB.Utility;

namespace QSB.Player.Messages;

public class PlayerInformationMessage : QSBMessage
{
	private string PlayerName;
	private bool IsReady;
	private bool FlashlightActive;
	private bool SuitedUp;
	private bool HelmetOn;
	private bool LocalProbeLauncherEquipped;
	private bool SignalscopeEquipped;
	private bool TranslatorEquipped;
	private bool ProbeActive;
	private ClientState ClientState;
	private float FieldOfView;
	private bool IsInShip;
	private bool IsInMoon, IsInShrine, IsAttached;
	private string CurrentPlanet;
	private string SkinType;
	private string JetpackType;
	private bool IsInvisible;
	private bool InDreamWorld;
	private int AssignedSimulationLanternId;
	private DreamSleepPose SleepPose;

	public PlayerInformationMessage()
	{
		var player = QSBPlayerManager.LocalPlayer;
		PlayerName = player.Name;
		IsReady = player.IsReady;
		FlashlightActive = player.FlashlightActive;
		var suit = Locator.GetPlayerSuit();
		SuitedUp = suit != null && suit.IsWearingSuit();
		HelmetOn = suit != null && suit.IsWearingHelmet();
		LocalProbeLauncherEquipped = player.LocalProbeLauncherEquipped;
		SignalscopeEquipped = player.SignalscopeEquipped;
		TranslatorEquipped = player.TranslatorEquipped;
		ProbeActive = player.ProbeActive;
		ClientState = player.State;
		FieldOfView = PlayerData.GetGraphicSettings().fieldOfView;
		IsInShip = player.IsInShip;
		var moon = QSBSceneManager.CurrentScene == OWScene.SolarSystem ? Locator.GetQuantumMoon() : null;
		IsInMoon = moon != null && moon._isPlayerInside && !player.IsDeadOrAwaitingRespawn;
		IsInShrine = IsInMoon && moon.IsPlayerInsideShrine();
		IsAttached = PlayerState.IsAttached();
		CurrentPlanet = player.HUDBox == null ? "__UNKNOWN__" : player.HUDBox.CurrentPlanet;
		SkinType = QSBCore.SkinVariation;
		JetpackType = QSBCore.JetpackVariation;
		IsInvisible = player.ManualInvisible;
		InDreamWorld = player.InDreamWorld;
		AssignedSimulationLanternId = player.AssignedSimulationLantern?.ObjectId ?? -1;
		SleepPose = InDreamWorld ? DreamSleepPose.Capture() : default;
	}

	public override void Serialize(NetworkWriter writer)
	{
		base.Serialize(writer);
		writer.Write(PlayerName);
		writer.Write(IsReady);
		writer.Write(FlashlightActive);
		writer.Write(SuitedUp);
		writer.Write(HelmetOn);
		writer.Write(LocalProbeLauncherEquipped);
		writer.Write(SignalscopeEquipped);
		writer.Write(TranslatorEquipped);
		writer.Write(ProbeActive);
		writer.Write(ClientState);
		writer.Write(FieldOfView);
		writer.Write(IsInShip);
		writer.Write(CurrentPlanet);
		writer.Write(SkinType);
		writer.Write(JetpackType);
		writer.Write(IsInvisible);
		writer.Write(InDreamWorld);
		writer.Write(AssignedSimulationLanternId);
		if (InDreamWorld)
		{
			SleepPose.Write(writer);
		}
		writer.Write(IsInMoon);
		writer.Write(IsInShrine);
		writer.Write(IsAttached);
	}

	public override void Deserialize(NetworkReader reader)
	{
		base.Deserialize(reader);
		PlayerName = reader.ReadString();
		IsReady = reader.Read<bool>();
		FlashlightActive = reader.Read<bool>();
		SuitedUp = reader.Read<bool>();
		HelmetOn = reader.Read<bool>();
		LocalProbeLauncherEquipped = reader.Read<bool>();
		SignalscopeEquipped = reader.Read<bool>();
		TranslatorEquipped = reader.Read<bool>();
		ProbeActive = reader.Read<bool>();
		ClientState = reader.Read<ClientState>();
		FieldOfView = reader.ReadFloat();
		IsInShip = reader.ReadBool();
		CurrentPlanet = reader.Read<string>();
		SkinType = reader.ReadString();
		JetpackType = reader.ReadString();
		// A legacy peer can send state while the version rejection is in flight.
		IsInvisible = reader.Remaining > 0 && reader.Read<bool>();
		InDreamWorld = reader.Remaining > 0 && reader.Read<bool>();
		AssignedSimulationLanternId = reader.Remaining >= 4 ? reader.Read<int>() : -1;
		SleepPose = InDreamWorld ? DreamSleepPose.Read(reader) : default;
		IsInMoon = reader.Remaining > 0 && reader.Read<bool>();
		IsInShrine = reader.Remaining > 0 && reader.Read<bool>();
		IsAttached = reader.Remaining > 0 && reader.Read<bool>();
	}

	public override void OnReceiveRemote()
	{
		RequestStateResyncMessage._waitingForEvent = false;
		if (QSBPlayerManager.PlayerExists(From))
		{
			var player = QSBPlayerManager.GetPlayer(From);
			player.Name = PlayerName;
			player.HudMarker?.UpdateLabel(PlayerName);
			player.IsReady = IsReady;
			player.FlashlightActive = FlashlightActive && !IsInvisible;
			player.SuitedUp = SuitedUp;
			
			player.LocalProbeLauncherEquipped = LocalProbeLauncherEquipped;
			player.SignalscopeEquipped = SignalscopeEquipped;
			player.TranslatorEquipped = TranslatorEquipped;
			player.ProbeActive = ProbeActive;
			player.IsInShip = IsInShip;

			player.SetInvisible(IsInvisible);
			player.SyncRemoteState(ClientState);
			player.IsInMoon = IsInMoon && !player.IsDeadOrAwaitingRespawn;
			player.IsInShrine = player.IsInMoon && IsInShrine;
			player.IsAttached = IsAttached && !player.IsDeadOrAwaitingRespawn;
			if (InDreamWorld)
			{
				player.RestoreRemoteDream(AssignedSimulationLanternId, SleepPose, false);
			}
			else
			{
				player.ExitRemoteDream();
			}

			var scene = QSBSceneManager.SceneRevision;
			var revision = ++player.InformationRevision;
			bool Stale() => scene != QSBSceneManager.SceneRevision || player.InformationRevision != revision
				|| player.TransformSync == null || !QSBPlayerManager.PlayerList.Contains(player);

			Delay.RunWhen(() => Stale() || (player.IsReady && player.Camera != null
				&& player.HelmetAnimator != null && QSBPlayerManager.LocalPlayer?.IsReady == true), () =>
			{
				if (Stale())
				{
					return;
				}

				player.UpdateObjectsFromStates();
				player.HelmetAnimator.SetHelmetInstant(HelmetOn);
				player.Camera.fieldOfView = FieldOfView;
			});

			Delay.RunWhen(() => Stale() || (player.Body != null && player.HelmetAnimator != null
				&& player.HelmetAnimator.FakeHead != null), () =>
			{
				if (Stale())
				{
					return;
				}

				var REMOTE_Traveller_HEA_Player_v2 = player.Body.transform.Find("REMOTE_Traveller_HEA_Player_v2");
				BodyCustomization.BodyCustomizer.Instance.CustomizeRemoteBody(REMOTE_Traveller_HEA_Player_v2.gameObject, player.HelmetAnimator.FakeHead.gameObject, SkinType, JetpackType);
			});

			Delay.RunWhen(() => Stale() || player.HUDBox != null, () =>
			{
				if (Stale())
				{
					return;
				}

				player.HUDBox.PlayerName.text = PlayerName.ToUpper();
				player.HUDBox.UpdateIcon(CurrentPlanet);
			});
		}
		else
		{
			DebugLog.ToConsole($"Warning - got player information message about player that doesnt exist!", MessageType.Warning);
		}
	}
}
