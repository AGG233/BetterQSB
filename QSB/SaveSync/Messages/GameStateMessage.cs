using Mirror;
using OWML.Common;
using QSB.Menus;
using QSB.Messaging;
using QSB.Utility;
using System.Collections.Generic;
using QSB.TimeSync.Patches;
using UnityEngine;

namespace QSB.SaveSync.Messages;

/// <summary>
/// always sent by host
/// </summary>
public class GameStateMessage : QSBMessage
{
	private bool WarpedToTheEye;
	private bool JoinCampfire;
	private float SecondsRemainingOnWarp;
	private bool LaunchCodesGiven;
	private int LoopCount;
	private bool[] KnownFrequencies;
	private Dictionary<int, bool> KnownSignals;
	private bool ReducedFrights;
	private bool IsLoopAfterStatue;
	private Quaternion StatueRotation;
	private Vector3 PlayerPosition;
	private Quaternion PlayerRotation;

	public GameStateMessage(uint toId)
	{
		To = toId;
		var gameSave = PlayerData._currentGameSave;
		WarpedToTheEye = gameSave.warpedToTheEye;
		JoinCampfire = TriggerSync.WorldObjects.QSBInflationTrigger.JoinCampfireFor(toId);
		SecondsRemainingOnWarp = gameSave.secondsRemainingOnWarp;
		LaunchCodesGiven = PlayerData.KnowsLaunchCodes();
		LoopCount = gameSave.loopCount;
		KnownFrequencies = gameSave.knownFrequencies;
		KnownSignals = gameSave.knownSignals;
		ReducedFrights = PlayerData.GetReducedFrights();
		IsLoopAfterStatue = TimeLoopPatches.IsLoopAfterStatue;
		StatueRotation = MemoryUplinkTrigger._savedStatueRotation;
		PlayerPosition = PlayerSpawner._localResetPos;
		PlayerRotation = PlayerSpawner._localResetRotation;
	}

	public override void Serialize(NetworkWriter writer)
	{
		base.Serialize(writer);
		writer.Write(WarpedToTheEye);
		writer.Write(JoinCampfire);
		writer.Write(SecondsRemainingOnWarp);
		writer.Write(LaunchCodesGiven);
		writer.Write(LoopCount);

		writer.Write(KnownFrequencies ?? new bool[0]);

		var signalsCount = KnownSignals?.Count ?? 0;
		writer.Write(signalsCount);
		if (KnownSignals != null)
		{
			foreach (var (name, discovered) in KnownSignals)
			{
				writer.Write(name);
				writer.Write(discovered);
			}
		}

		writer.Write(ReducedFrights);
		writer.Write(IsLoopAfterStatue);
		writer.Write(StatueRotation);
		writer.Write(PlayerPosition);
		writer.Write(PlayerRotation);
	}

	public override void Deserialize(NetworkReader reader)
	{
		base.Deserialize(reader);
		WarpedToTheEye = reader.Read<bool>();
		JoinCampfire = reader.Read<bool>();
		SecondsRemainingOnWarp = reader.Read<float>();
		LaunchCodesGiven = reader.Read<bool>();
		LoopCount = reader.Read<int>();

		KnownFrequencies = reader.Read<bool[]>();

		var signalsLength = reader.Read<int>();
		if (signalsLength < 0 || signalsLength > 10000)
		{
			throw new System.IO.InvalidDataException($"Invalid KnownSignals length: {signalsLength}");
		}
		KnownSignals = new Dictionary<int, bool>(signalsLength);
		for (var i = 0; i < signalsLength; i++)
		{
			var key = reader.Read<int>();
			var value = reader.Read<bool>();
			KnownSignals[key] = value;
		}

		ReducedFrights = reader.Read<bool>();
		IsLoopAfterStatue = reader.Read<bool>();
		StatueRotation = reader.ReadQuaternion();
		PlayerPosition = reader.ReadVector3();
		PlayerRotation = reader.ReadQuaternion();
	}

	public override bool AllowRelay(bool fromHost) => fromHost;

	public override void OnReceiveRemote()
	{
		if (QSBSceneManager.CurrentScene != OWScene.TitleScreen)
		{
			DebugLog.ToConsole($"Error - Tried to handle GameStateEvent when not in TitleScreen!", MessageType.Error);
			return;
		}

		PlayerData.ResetGame();

		var gameSave = PlayerData._currentGameSave;
		gameSave.loopCount = LoopCount;
		gameSave.knownFrequencies = KnownFrequencies ?? gameSave.knownFrequencies;
		gameSave.knownSignals = KnownSignals ?? gameSave.knownSignals;
		gameSave.warpedToTheEye = WarpedToTheEye;
		gameSave.secondsRemainingOnWarp = SecondsRemainingOnWarp;

		PlayerData.SetPersistentCondition("LAUNCH_CODES_GIVEN", LaunchCodesGiven);
		PlayerData._settingsSave.reducedFrights = ReducedFrights;

		TimeLoop._startTimeLoopOnReload = IsLoopAfterStatue;

		MemoryUplinkTrigger._savedStatueRotation = StatueRotation;
		PlayerSpawner._localResetPos = PlayerPosition;
		PlayerSpawner._localResetRotation = PlayerRotation;

		PlayerData.SaveCurrentGame();

		EyeOfTheUniverse.MultiplayerFinale.CampfireArrival.Admission.Begin(JoinCampfire);
		MenuManager.Instance.LoadGame(WarpedToTheEye || JoinCampfire);
	}
}
