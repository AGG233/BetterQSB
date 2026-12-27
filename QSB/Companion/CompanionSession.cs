using Mirror;
using QSB.EyeOfTheUniverse.MultiplayerFinale;
using QSB.HelmetRadio;
using QSB.Inputs;
using QSB.Player;
using QSB.Player.TransformSync;
using QSB.SaveSync;
using QSB.Spectate;
using QSB.TravelJournal;
using QSB.TriggerSync.WorldObjects;
using QSB.WorldSync;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace QSB.Companion;

internal struct RoleRequest : NetworkMessage
{
	public bool Enabled;
}

internal struct RoleSnapshot : NetworkMessage
{
	public uint Player;
	public bool Enabled;
	public string Journey;
}

internal static class CompanionSession
{
	private const string ActiveKey = "QSB.Companion.Active";
	private static readonly Dictionary<uint, bool> Roles = new();
	private static bool? _sent;
	private static bool? _confirmedRole;
	private static float _nextRoleRetryAt;
	private static bool _warned;

	public static uint LocalId => PlayerTransformSync.LocalInstance != null ? PlayerTransformSync.LocalInstance.netId : 0;
	public static bool Enabled => CompanionCode.Unlocked && PlayerPrefs.GetInt(ActiveKey) == 1;
	public static string JourneyId { get; private set; }
	public static bool Chinese => TextTranslation.Get()?.GetLanguage() == TextTranslation.Language.CHINESE_SIMPLE;
	public static bool FinaleActive => QSBInflationTrigger.Current?.FinaleStarted == true;
	public static bool CanContact(uint a, uint b) => QSBInflationTrigger.Current?.CanContact(a, b) ?? true;
	public static bool CanType => QSBCore.IsInMultiplayer && QSBWorldSync.AllObjectsReady && Application.isFocused
		&& !OWTime.IsPaused() && OWInput.GetInputMode() == InputMode.Character && !OWInput.IsChangePending()
		&& !PlayerState.IsDead();
	public static bool Modal => TravelJournalManager.IsOpen || HelmetRadioManager.MenuOpen
		|| QSBInflationTrigger.Current?.CapturesInput == true;
	public static bool BlockShortcuts => Modal || FinaleActive;
	public static bool IsCompanion(uint id) => id != 0 && (id == LocalId ? Enabled : Roles.TryGetValue(id, out var value) && value);

	private static string JourneyKey
	{
		get
		{
			if (QSBCore.ProfileManager is QSBStandaloneProfileManager standalone)
			{
				var stableId = standalone.GetOrCreateCompanionProfileId();
				if (!string.IsNullOrEmpty(stableId))
				{
					var newKey = "QSB.Journey." + stableId;
					if (!PlayerPrefs.HasKey(newKey))
					{
						var legacyName = standalone.currentProfile?.profileName;
						if (!string.IsNullOrEmpty(legacyName))
						{
							var legacyKey = "QSB.Journey." + legacyName;
							var legacyVal = PlayerPrefs.GetString(legacyKey);
							if (!string.IsNullOrEmpty(legacyVal))
							{
								PlayerPrefs.SetString(newKey, legacyVal);
								PlayerPrefs.Save();
							}
						}
					}
					return newKey;
				}
				var name = standalone.currentProfile?.profileName;
				return "QSB.Journey." + (string.IsNullOrEmpty(name) ? "default" : name);
			}
			var msName = (QSBCore.ProfileManager as QSBMSStoreProfileManager)?.userDisplayName;
			return "QSB.Journey." + (string.IsNullOrEmpty(msName) ? "default" : msName);
		}
	}

	public static void NewJourney()
	{
		var id = Guid.NewGuid().ToString("N");
		PlayerPrefs.SetString(JourneyKey, id);
		PlayerPrefs.Save();
		JourneyId = id;
		_sent = null;
	}

	public static void Register()
	{
		QSBPlayerManager.OnRemovePlayer += Remove;
		if (NetworkServer.active)
		{
			JourneyId = PlayerPrefs.GetString(JourneyKey);
			if (string.IsNullOrEmpty(JourneyId)) NewJourney();
			NetworkServer.RegisterHandler<RoleRequest>(Receive);
		}
		NetworkClient.RegisterHandler<RoleSnapshot>(snapshot =>
		{
			if (NetworkServer.active) return; // Local loopback may contain an earlier role.
			JourneyId = snapshot.Journey;
			Roles[snapshot.Player] = snapshot.Enabled;
			if (snapshot.Player == LocalId)
			{
				_confirmedRole = snapshot.Enabled;
			}
		});
		HelmetRadioManager.Register();
		RadioEnvironment.Register();
		RadioBeacon.Register();
		TravelJournalManager.Register();
		QSBInflationTrigger.Register();
	}

	private static void Remove(PlayerInfo player) => Roles.Remove(player.PlayerId);

	private static void Receive(NetworkConnectionToClient conn, RoleRequest msg)
	{
		if (conn.identity == null) return;
		var id = conn.identity.netId;
		foreach (var pair in Roles)
			conn.Send(new RoleSnapshot { Player = pair.Key, Enabled = pair.Value, Journey = JourneyId });
		Roles[id] = msg.Enabled;
		NetworkServer.SendToAll(new RoleSnapshot { Player = id, Enabled = msg.Enabled, Journey = JourneyId });
	}

	public static void SetEnabled(bool enabled)
	{
		PlayerPrefs.SetInt(ActiveKey, enabled ? 1 : 0);
		PlayerPrefs.Save();
		if (!enabled)
		{
			SpectateManager.Instance?.StopSpectating();
			if (QSBInvisibility.IsInvisible) QSBInvisibility.SetInvisible(false);
		}
		_sent = null;
	}

	public static void Tick()
	{
		if (!NetworkClient.active || LocalId == 0) return;
		var needRetry = !NetworkServer.active
			&& (string.IsNullOrEmpty(JourneyId) || _confirmedRole != Enabled)
			&& Time.unscaledTime >= _nextRoleRetryAt;
		if (_sent != Enabled || needRetry)
		{
			_sent = Enabled;
			_nextRoleRetryAt = Time.unscaledTime + 1.5f;
			NetworkClient.Send(new RoleRequest { Enabled = Enabled });
		}
		if (QSBWorldSync.AllObjectsReady) CampfireArrival.NotifyFailure();
		if (!QSBWorldSync.AllObjectsReady || !Enabled || FinaleActive)
		{
			_warned = false;
			return;
		}
		var all = QSBPlayerManager.PlayerList.All(p => IsCompanion(p.PlayerId));
		if (all && !_warned)
			PlayerStatusHUD.Notify(Chinese ? "全员处于无剧透模式，至少一人关闭后才能推进线索" : "All players are in spoiler-free mode. Disable one for discoveries.");
		_warned = all;
	}

	public static void ResetSession()
	{
		QSBPlayerManager.OnRemovePlayer -= Remove;
		HUD.FinaleHud.ResetSession();
		CampfireArrival.ResetSession();
		QSBInflationTrigger.ClearMemorial();
		HelmetRadioManager.ResetSession();
		RadioEnvironment.ResetSession();
		RadioBeacon.ResetSession();
		TravelJournalManager.ResetSession();
		SpectateManager.ResetSession();
		PlayerStatusHUD.ResetSession();
		VoiceCodec.Reset();
		KnowledgeProgressPolicy.ResetConversationSandbox();
		Roles.Clear();
		JourneyId = null;
		_sent = null;
		_confirmedRole = null;
		_nextRoleRetryAt = 0f;
		_warned = false;
	}
}
