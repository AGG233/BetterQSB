using QSB.Inputs;
using Mirror;
using QSB.Companion;
using QSB.Player;
using QSB.Player.TransformSync;
using QSB.Spectate;
using QSB.UI;
using QSB.Utility;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

namespace QSB.TravelJournal;

/// <summary>
/// Shared travel notes for companions. Local authored notes are persisted per JourneyId;
/// the host only relays note data to companion connections and only after validating the
/// sender from conn.identity.netId.
/// </summary>
public partial class TravelJournalManager : MonoBehaviour, IAddComponentOnStart
{
	public const int Protocol = 1;
	public const float FinalWaitSeconds = 15f;
	private const float MaxFinalTotalSeconds = 25f;
	private const float FinalClientWaitTimeout = 15f;
	private const int MaxRelayTombstonesPerAuthor = 32;
	private const int MaxRelayTombstonesTotal = 128;
	private const float TextCommitDelay = 0.5f;
	private const float SyncRetryInterval = 3f;
	private const float FinalOfferDelay = 1.5f;
	private const float FinalOfferInterval = 2f;

	internal static bool ShowingMemorial => Instance != null && Instance._memorialShowing;
	public static bool IsOpen { get; private set; }
	public static TravelJournalManager Instance { get; private set; }

	private static bool _serverHandlersRegistered;
	private static bool _sessionBound;
	private static int _sessionEpoch;

	private readonly List<JournalEntry> _entries = new();
	private readonly JournalPublication _publication = new();
	private readonly Dictionary<string, JournalEntry> _relay = new();
	private readonly Dictionary<uint, Dictionary<string, JournalEntry>> _finalIncoming = new();
	private readonly Dictionary<string, uint> _finalIdOwners = new();
	private readonly HashSet<uint> _finalExpected = new();
	private readonly HashSet<uint> _finalDone = new();
	private readonly List<JournalEntry> _finalPublic = new();
	private readonly Dictionary<string, JournalEntry> _incomingFinal = new();
	private readonly HashSet<string> _dirtyEntries = new();

	private string _storeKey;
	private string _storeJourney;
	private string _selectedId;
	private float _lastTextEditAt;
	private string _deleteConfirmId;
	private float _deleteConfirmAt;

	private bool _wasEnabled;
	private bool _sessionLost;
	private bool _synced;
	private int _helloEpoch = -1;
	private string _helloJourney;
	private float _lastHelloAt = -999f;
	private float _lastSyncAt;
	private int _versionBumpedEpoch = -1;
	private float _nextPruneAt;

	private string _relayJourney;
	private bool _finalizationActive;
	private bool _finalRoundStarted;
	private int _finalRound;
	private float _finalDeadline;
	private float _finalHardDeadline;
	private bool _finalCompletedForJourney;
	private string _finalCompletedJourney;

	private int _serverFinalRound;
	private int _submittedRound;
	private int _resultRound = -1;
	private bool _finalResultReceived;
	private int _finalSubmitAttemptRound;
	private float _lastFinalSubmitAt;
	private string _finalRequestJourney;
	private float _clientFinalRequestAt;
	private float _clientLeftCreditsAt;
	private float _clientFinalOfferAt;
	private float _awaitFinalStartTime = -1f;
	private bool _leftCreditsFinal;

	private bool _memorialShowing;
	private bool _memorialDismissed;
	private bool _bypassMemorialHold;
	private LoadManager.FadeType _pendingFadeType = LoadManager.FadeType.ToBlack;
	private float _pendingFadeLength = 0.5f;
	private bool _pendingPauseDuringFade = true;
	private bool _pauseLocked;
	private bool _hasSavedInput;
	private InputMode _savedInputMode;
	private bool _hasSavedCursor;
	private CursorLockMode _savedCursorLock;
	private bool _savedCursorVisible;

	private void Awake()
	{
		Instance = this;
		QSBSceneManager.OnPreSceneLoad += OnPreSceneLoad;
		QSBSceneManager.OnPostSceneLoad += OnPostSceneLoad;
	}

	private void OnDestroy()
	{
		FlushForExit();
		QSBSceneManager.OnPreSceneLoad -= OnPreSceneLoad;
		QSBSceneManager.OnPostSceneLoad -= OnPostSceneLoad;
		if (Instance == this)
		{
			Instance = null;
		}
		CloseJournalInternal();
		DestroyJournalUI();
		IsOpen = false;
	}

	private void OnApplicationQuit()
	{
		FlushForExit();
	}

	private void FlushForExit()
	{
		try
		{
			CommitDirtyText();
			if (_storeKey != null)
			{
				SaveStore();
			}
		}
		catch (Exception ex)
		{
			Debug.LogWarning("[TravelJournal] Exit save failed: " + ex.Message);
		}
	}

	public static void Register()
	{
		RegisterSessionHandlers();
		_sessionBound = true;
		_sessionEpoch++;
		Instance?.OnSessionRegistered();
	}

	public static void ResetSession()
	{
		UnregisterSessionHandlers();
		_sessionBound = false;
		_sessionEpoch++;
		Instance?.OnSessionReset();
	}

	private void Update()
	{
		if (Instance != this || !_sessionBound)
		{
			return;
		}

		EnsureServerHandlers();

		EnsureStore();
		TickConnectionGuards();
		TickServerPrune();
		TickSync();
		TickFinalization();
		TickDirty();
		TickHotkey();
	}

	private void LateUpdate()
	{
		if (Instance != this)
		{
			return;
		}

		TickJournalUI();
	}

	private static void RegisterSessionHandlers()
	{
		NetworkClient.UnregisterHandler<JournalSnapshotEntry>();
		NetworkClient.UnregisterHandler<JournalSnapshotDone>();
		NetworkClient.UnregisterHandler<JournalForward>();
		NetworkClient.UnregisterHandler<JournalFinalRequest>();
		NetworkClient.UnregisterHandler<JournalFinalResultEntry>();
		NetworkClient.UnregisterHandler<JournalFinalResultDone>();
		NetworkClient.UnregisterHandler<JournalFinalAck>();
		NetworkClient.RegisterHandler<JournalSnapshotEntry>(msg => Instance?.ClientOnSnapshotEntry(msg));
		NetworkClient.RegisterHandler<JournalSnapshotDone>(msg => Instance?.ClientOnSnapshotDone(msg));
		NetworkClient.RegisterHandler<JournalForward>(msg => Instance?.ClientOnForward(msg));
		NetworkClient.RegisterHandler<JournalFinalRequest>(msg => Instance?.ClientOnFinalRequest(msg));
		NetworkClient.RegisterHandler<JournalFinalResultEntry>(msg => Instance?.ClientOnFinalResultEntry(msg));
		NetworkClient.RegisterHandler<JournalFinalResultDone>(msg => Instance?.ClientOnFinalResultDone(msg));
		NetworkClient.RegisterHandler<JournalFinalAck>(msg => Instance?.ClientOnFinalAck(msg));

		if (NetworkServer.active && !_serverHandlersRegistered)
		{
			NetworkServer.UnregisterHandler<JournalHello>();
			NetworkServer.UnregisterHandler<JournalUpsert>();
			NetworkServer.UnregisterHandler<JournalRetract>();
			NetworkServer.UnregisterHandler<JournalFinalOffer>();
			NetworkServer.UnregisterHandler<JournalFinalEntry>();
			NetworkServer.UnregisterHandler<JournalFinalDone>();
			NetworkServer.RegisterHandler<JournalHello>((conn, msg) => Instance?.ServerOnHello(conn, msg));
			NetworkServer.RegisterHandler<JournalUpsert>((conn, msg) => Instance?.ServerOnUpsert(conn, msg));
			NetworkServer.RegisterHandler<JournalRetract>((conn, msg) => Instance?.ServerOnRetract(conn, msg));
			NetworkServer.RegisterHandler<JournalFinalOffer>((conn, msg) => Instance?.ServerOnFinalOffer(conn, msg));
			NetworkServer.RegisterHandler<JournalFinalEntry>((conn, msg) => Instance?.ServerOnFinalEntry(conn, msg));
			NetworkServer.RegisterHandler<JournalFinalDone>((conn, msg) => Instance?.ServerOnFinalDone(conn, msg));
			_serverHandlersRegistered = true;
		}
	}

	private static void UnregisterSessionHandlers()
	{
		NetworkClient.UnregisterHandler<JournalSnapshotEntry>();
		NetworkClient.UnregisterHandler<JournalSnapshotDone>();
		NetworkClient.UnregisterHandler<JournalForward>();
		NetworkClient.UnregisterHandler<JournalFinalRequest>();
		NetworkClient.UnregisterHandler<JournalFinalResultEntry>();
		NetworkClient.UnregisterHandler<JournalFinalResultDone>();
		NetworkClient.UnregisterHandler<JournalFinalAck>();
		NetworkServer.UnregisterHandler<JournalHello>();
		NetworkServer.UnregisterHandler<JournalUpsert>();
		NetworkServer.UnregisterHandler<JournalRetract>();
		NetworkServer.UnregisterHandler<JournalFinalOffer>();
		NetworkServer.UnregisterHandler<JournalFinalEntry>();
		NetworkServer.UnregisterHandler<JournalFinalDone>();
		_serverHandlersRegistered = false;
	}

	private static void EnsureServerHandlers()
	{
		if (!NetworkServer.active || _serverHandlersRegistered)
		{
			return;
		}
		NetworkServer.UnregisterHandler<JournalHello>();
		NetworkServer.UnregisterHandler<JournalUpsert>();
		NetworkServer.UnregisterHandler<JournalRetract>();
		NetworkServer.UnregisterHandler<JournalFinalOffer>();
		NetworkServer.UnregisterHandler<JournalFinalEntry>();
		NetworkServer.UnregisterHandler<JournalFinalDone>();
		NetworkServer.RegisterHandler<JournalHello>((conn, msg) => Instance?.ServerOnHello(conn, msg));
		NetworkServer.RegisterHandler<JournalUpsert>((conn, msg) => Instance?.ServerOnUpsert(conn, msg));
		NetworkServer.RegisterHandler<JournalRetract>((conn, msg) => Instance?.ServerOnRetract(conn, msg));
		NetworkServer.RegisterHandler<JournalFinalOffer>((conn, msg) => Instance?.ServerOnFinalOffer(conn, msg));
		NetworkServer.RegisterHandler<JournalFinalEntry>((conn, msg) => Instance?.ServerOnFinalEntry(conn, msg));
		NetworkServer.RegisterHandler<JournalFinalDone>((conn, msg) => Instance?.ServerOnFinalDone(conn, msg));
		_serverHandlersRegistered = true;
	}

	private void OnSessionRegistered()
	{
		try
		{
			CommitDirtyText();
			if (_storeKey != null)
			{
				SaveStore();
			}
		}
		catch (Exception ex)
		{
			Debug.LogWarning("[TravelJournal] Session flush failed: " + ex.Message);
		}

		CloseJournalInternal();
		_entries.Clear();
		_relay.Clear();
		_incomingFinal.Clear();
		_finalPublic.Clear();
		_finalIncoming.Clear();
		_finalIdOwners.Clear();
		_finalExpected.Clear();
		_finalDone.Clear();
		_dirtyEntries.Clear();
		_storeKey = null;
		_storeJourney = null;
		_selectedId = null;
		_relayJourney = null;
		_synced = false;
		_helloEpoch = -1;
		_helloJourney = null;
		_lastHelloAt = -999f;
		_lastSyncAt = 0f;
		_versionBumpedEpoch = -1;
		_sessionLost = false;
		_wasEnabled = CompanionSession.Enabled;
		_finalizationActive = false;
		_finalRoundStarted = false;
		_finalRound = 0;
		_finalDeadline = 0f;
		_finalHardDeadline = 0f;
		_finalCompletedForJourney = false;
		_finalCompletedJourney = null;
		_serverFinalRound = 0;
		_submittedRound = 0;
		_resultRound = -1;
		_finalResultReceived = false;
		_finalSubmitAttemptRound = 0;
		_lastFinalSubmitAt = 0f;
		_finalRequestJourney = null;
		_awaitFinalStartTime = -1f;
		_leftCreditsFinal = false;
		_memorialShowing = false;
		_memorialDismissed = false;
		_memorialSavedPath = "";
		_memorialKey = null;
		_memorialJourney = null;
		_bypassMemorialHold = false;
	}

	private void OnSessionReset()
	{
		try
		{
			CommitDirtyText();
			if (_storeKey != null)
			{
				SaveStore();
			}
		}
		catch (Exception ex)
		{
			Debug.LogWarning("[TravelJournal] Reset save failed: " + ex.Message);
		}

		CloseJournalInternal();
		_entries.Clear();
		_relay.Clear();
		_incomingFinal.Clear();
		_finalIncoming.Clear();
		_finalIdOwners.Clear();
		_finalExpected.Clear();
		_finalDone.Clear();
		_dirtyEntries.Clear();
		_storeKey = null;
		_storeJourney = null;
		_selectedId = null;
		_relayJourney = null;
		_synced = false;
		_helloEpoch = -1;
		_helloJourney = null;
		_lastHelloAt = -999f;
		_versionBumpedEpoch = -1;
		_sessionLost = false;
		_finalizationActive = false;
		_finalRoundStarted = false;
		_finalExpected.Clear();
		_finalDone.Clear();
		_finalIncoming.Clear();
		_serverFinalRound = 0;
		_submittedRound = 0;
		_resultRound = -1;
		_finalResultReceived = false;
		_finalSubmitAttemptRound = 0;
		_lastFinalSubmitAt = 0f;
		_finalRequestJourney = null;
		_leftCreditsFinal = false;
		_bypassMemorialHold = false;
	}

	#region store

	private void EnsureStore()
	{
		var journey = CompanionSession.JourneyId;
		string targetJourney;
		string targetKey;
		if (!string.IsNullOrEmpty(journey))
		{
			targetJourney = journey;
			targetKey = TravelJournalStore.SanitizeKey(journey);
		}
		else if (!NetworkClient.active && !NetworkServer.active)
		{
			targetJourney = "local";
			targetKey = "local";
		}
		else
		{
			// A client receives the JourneyId with its role snapshot. Do not mix
			// another Journey's notes into the window while that is pending.
			return;
		}

		if (_storeKey == targetKey && _storeJourney == targetJourney)
		{
			return;
		}

		CommitDirtyText();
		if (_storeKey != null)
		{
			SaveStore();
		}

		if (NetworkServer.active && _relayJourney != targetJourney)
		{
			_relay.Clear();
			_finalizationActive = false;
			_finalExpected.Clear();
			_finalDone.Clear();
			_finalIncoming.Clear();
			_finalIdOwners.Clear();
		}

		_storeKey = targetKey;
		_storeJourney = targetJourney;
		LoadStore();
		ResetClientSync();
		_incomingFinal.Clear();
		if (LoadManager.GetCurrentScene() != OWScene.PostCreditsScene)
		{
			_finalPublic.Clear();
			_memorialShowing = false;
			_memorialDismissed = false;
		}
		if (NetworkServer.active)
		{
			_finalizationActive = false;
			_finalRoundStarted = false;
			_finalExpected.Clear();
			_finalDone.Clear();
			_finalIncoming.Clear();
			_finalIdOwners.Clear();
		}
	}

	private void LoadStore()
	{
		_publication.Reset();
		_entries.Clear();
		_dirtyEntries.Clear();
		_selectedId = null;
		var loaded = TravelJournalStore.Load(_storeKey, _storeJourney);
		foreach (var entry in loaded)
		{
			entry.LocalOwner = true;
			if (entry.Visibility != JournalVisibility.Private)
			{
				entry.EverShared = true;
			}
			if (_entries.Count >= JournalLimits.MaxTotalEntries)
			{
				break;
			}
			if (_entries.Any(e => e.Id == entry.Id))
			{
				continue;
			}
			_entries.Add(entry);
		}
	}

	private void SaveStore()
	{
		if (_storeKey == null)
		{
			return;
		}

		var own = _entries.Where(e => e.LocalOwner).Select(e => e.Clone()).ToList();
		foreach (var entry in own)
			if (entry.Visibility == JournalVisibility.Public) entry.Visibility = JournalVisibility.All;
		TravelJournalStore.Save(_storeKey, _storeJourney, own);
	}

	private void ResetClientSync()
	{
		_synced = false;
		_helloEpoch = -1;
		_helloJourney = null;
		_lastHelloAt = -999f;
		_lastSyncAt = 0f;
		_serverFinalRound = 0;
		_submittedRound = 0;
		_resultRound = -1;
		_finalResultReceived = false;
		_finalSubmitAttemptRound = 0;
		_lastFinalSubmitAt = 0f;
		_finalRequestJourney = null;
		_incomingFinal.Clear();
		_leftCreditsFinal = false;
	}

	#endregion

	#region scene and guards

	private void OnPreSceneLoad(OWScene oldScene, OWScene newScene)
	{
		CommitDirtyText();
		CloseJournalInternal();

		if (oldScene == OWScene.Credits_Final && newScene == OWScene.PostCreditsScene)
		{
			_leftCreditsFinal = true;
			_clientLeftCreditsAt = Time.unscaledTime;
			if (_awaitFinalStartTime < 0f)
			{
				_awaitFinalStartTime = Time.unscaledTime;
			}
			_clientFinalOfferAt = 0f;
			if (NetworkServer.active)
			{
				BeginFinalization();
			}
			TrySubmitFinal();
		}
	}

	private void OnPostSceneLoad(OWScene oldScene, OWScene newScene)
	{
		if (newScene == OWScene.Credits_Final)
		{
			_publication.Reset();
			_leftCreditsFinal = false;
			_awaitFinalStartTime = -1f;
			_serverFinalRound = 0;
			_submittedRound = 0;
			_resultRound = -1;
			_finalResultReceived = false;
			_finalSubmitAttemptRound = 0;
			_lastFinalSubmitAt = 0f;
			_finalRequestJourney = null;
			_incomingFinal.Clear();
			_finalPublic.Clear();
			_memorialShowing = false;
			_memorialDismissed = false;
			_memorialSavedPath = "";
			_memorialKey = null;
			_memorialJourney = null;
			if (NetworkServer.active)
			{
				_finalizationActive = false;
				_finalRoundStarted = false;
				_finalExpected.Clear();
				_finalDone.Clear();
				_finalIncoming.Clear();
				_finalIdOwners.Clear();
			}
		}
		else if (newScene == OWScene.PostCreditsScene)
		{
			_memorialShowing = false;
			_memorialDismissed = false;
			_memorialSavedPath = "";
		}
		else if (newScene == OWScene.TitleScreen)
		{
			_finalPublic.Clear();
			_incomingFinal.Clear();
			_memorialShowing = false;
			_memorialDismissed = false;
			_memorialSavedPath = "";
			_memorialKey = null;
			_memorialJourney = null;
			CloseJournalInternal();
		}
	}

	private void TickConnectionGuards()
	{
		var enabled = CompanionSession.Enabled;
		if (_wasEnabled && !enabled)
		{
			CommitDirtyText();
			CloseJournalInternal();
			ClearRemoteEntries();
			ResetClientSync();
			_serverFinalRound = 0;
			_submittedRound = 0;
			_finalResultReceived = false;
			_incomingFinal.Clear();
		}
		_wasEnabled = enabled;

		if (!enabled)
		{
			if (IsOpen)
			{
				CloseJournalInternal();
			}
		}

		if (_sessionBound && !NetworkClient.active)
		{
			if (!_sessionLost)
			{
				_sessionLost = true;
				CommitDirtyText();
				CloseJournalInternal();
				_synced = false;
				_helloEpoch = -1;
				_finalizationActive = false;
				_finalExpected.Clear();
				_finalDone.Clear();
				_finalIncoming.Clear();
				_finalIdOwners.Clear();
				_serverFinalRound = 0;
				_submittedRound = 0;
				_finalResultReceived = false;
				_incomingFinal.Clear();
			}
		}
		else
		{
			_sessionLost = false;
		}

		if (IsOpen)
		{
			if (!enabled)
			{
				CloseJournalInternal();
			}
			else if (_sessionBound && (!NetworkClient.active || CompanionSession.LocalId == 0))
			{
				CloseJournalInternal();
			}
			else if (CompanionSession.FinaleActive
				&& LoadManager.GetCurrentScene() != OWScene.Credits_Final)
			{
				// Closing on finale start also covers losing contact mid-recital.
				CloseJournalInternal();
			}
		}
	}

	private bool CanOpenJournal()
	{
		if (!CompanionSession.Enabled || !Application.isFocused)
		{
			return false;
		}
		var scene = LoadManager.GetCurrentScene();
		var credits = scene == OWScene.Credits_Final;
		if (credits && (!NetworkClient.active || CompanionSession.LocalId == 0))
		{
			return false;
		}
		if (!credits)
		{
			if (CompanionSession.FinaleActive || CompanionSession.BlockShortcuts || OWTime.IsPaused())
			{
				return false;
			}
		}
		var spectating = SpectateManager.Instance != null && SpectateManager.Instance.IsSpectating;
		if (!(CompanionSession.CanType || spectating || credits))
		{
			return false;
		}
		if (!credits && (OWInput.GetInputMode() == InputMode.None || OWInput.IsChangePending()))
		{
			return false;
		}
		if (_sessionBound && NetworkClient.active && string.IsNullOrEmpty(CompanionSession.JourneyId))
		{
			return false;
		}
		return true;
	}

	private void OpenJournalInternal()
	{
		if (_storeKey == null)
		{
			return;
		}
		if (IsOpen)
		{
			return;
		}
		IsOpen = true;
		_deleteConfirmId = null;
		_deleteConfirmAt = 0f;
		ClearTextFocus();
		if (string.IsNullOrEmpty(_selectedId) || FindEntry(_selectedId) is not { Deleted: false })
		{
			var own = _entries
				.Where(e => !e.Deleted && e.LocalOwner)
				.OrderByDescending(e => e.CreatedTicks)
				.FirstOrDefault();
			_selectedId = own?.Id;
		}

		_savedCursorLock = Cursor.lockState;
		_savedCursorVisible = Cursor.visible;
		_hasSavedCursor = true;
		Cursor.lockState = CursorLockMode.None;
		Cursor.visible = true;

		if (!_pauseLocked)
		{
			try
			{
				Locator.GetPauseCommandListener()?.AddPauseCommandLock();
				_pauseLocked = true;
			}
			catch
			{
			}
		}

		try
		{
			if (OWInput.SharedInputManager != null)
			{
				_savedInputMode = OWInput.GetInputMode();
				_hasSavedInput = true;
				if (!OWInput.IsInputMode(InputMode.KeyboardInput))
				{
					OWInput.ChangeInputMode(InputMode.KeyboardInput);
				}
			}
		}
		catch
		{
		}

		OWUITheme.PlayOpenMenu();
		RefreshEditorUI(forceScrollReset: true);
	}

	private void CloseJournalInternal()
	{
		var wasOpen = IsOpen;
		try
		{
			CommitDirtyText();
		}
		catch (Exception ex)
		{
			Debug.LogWarning("[TravelJournal] Commit on close failed: " + ex.Message);
		}
		IsOpen = false;
		_journalKeyArmed = false;
		_deleteConfirmId = null;
		_deleteConfirmAt = 0f;
		ClearTextFocus();

		if (_pauseLocked)
		{
			_pauseLocked = false;
			try
			{
				Locator.GetPauseCommandListener()?.RemovePauseCommandLock();
			}
			catch
			{
			}
		}

		if (_hasSavedInput)
		{
			_hasSavedInput = false;
			try
			{
				if (OWInput.SharedInputManager != null)
				{
					OWInput.ChangeInputMode(_savedInputMode);
				}
			}
			catch
			{
			}
		}

		if (_hasSavedCursor)
		{
			_hasSavedCursor = false;
			Cursor.lockState = _savedCursorLock;
			Cursor.visible = _savedCursorVisible;
		}

		if (wasOpen)
		{
			OWUITheme.PlayCloseMenu();
		}
		HideEditorUI();
	}

	private bool _journalKeyArmed;

	private void TickHotkey()
	{
		var keyboard = Keyboard.current;
		if (!CompanionSession.Enabled || keyboard == null || !Application.isFocused || CompanionCode.Chord)
		{
			_journalKeyArmed = false;
			return;
		}
		var boundKey = CompanionKeys.Get(Key.N);
		var ctrlBlocked = keyboard.ctrlKey.isPressed && boundKey is not (Key.LeftCtrl or Key.RightCtrl);
		var altBlocked = keyboard.altKey.isPressed && boundKey is not (Key.LeftAlt or Key.RightAlt);
		if (ctrlBlocked || altBlocked)
		{
			_journalKeyArmed = false;
			return;
		}
		// Decide on release, but require an eligible press. Releasing all three
		// unlock keys at once must not also open the journal.
		var key = keyboard[boundKey];
		if (key.wasPressedThisFrame) _journalKeyArmed = IsOpen || CanOpenJournal();
		if (!key.wasReleasedThisFrame || !_journalKeyArmed) return;
		_journalKeyArmed = false;

		if (IsOpen)
		{
			if (IsTextInputFocused())
			{
				return;
			}
			CloseJournalInternal();
			return;
		}

		if (CanOpenJournal())
		{
			OpenJournalInternal();
		}
	}

	#endregion

	#region editing and metadata

	private void CommitDirtyText()
	{
		if (_dirtyEntries.Count == 0)
		{
			return;
		}

		var ids = _dirtyEntries.ToList();
		_dirtyEntries.Clear();
		_lastTextEditAt = 0f;
		var changed = new List<JournalEntry>();
		foreach (var id in ids)
		{
			var entry = FindEntry(id);
			if (entry == null || !entry.LocalOwner || entry.Deleted)
			{
				continue;
			}
			entry.Version = Mathf.Max(1, entry.Version) + 1;
			entry.UpdatedTicks = DateTime.UtcNow.Ticks;
			changed.Add(entry);
		}
		if (changed.Count == 0)
		{
			return;
		}
		SaveStore();
		foreach (var entry in changed)
		{
			SendEntryChange(entry, retractIfPrivate: false);
		}
	}

	private void TickDirty()
	{
		if (_dirtyEntries.Count > 0 && Time.unscaledTime - _lastTextEditAt >= TextCommitDelay)
		{
			CommitDirtyText();
		}
	}

	public void MarkTextDirty(JournalEntry entry)
	{
		if (entry == null || !entry.LocalOwner || entry.Deleted)
		{
			return;
		}
		_dirtyEntries.Add(entry.Id);
		_lastTextEditAt = Time.unscaledTime;
	}

	private void CreateNewEntry()
	{
		CommitDirtyText();
		if (_storeKey == null || _entries.Count(e => e.LocalOwner && !e.Deleted) >= JournalLimits.MaxEntriesPerAuthor) return;

		var entry = BuildNewEntry();
		_entries.Add(entry);
		_selectedId = entry.Id;
		ResetEditorScroll();
		_deleteConfirmId = null;
		_deleteConfirmAt = 0f;
		SaveStore();
		// A brand new private note must not be sent to the host at all.
	}

	private JournalEntry BuildNewEntry()
	{
		var now = DateTime.UtcNow.Ticks;
		var entry = new JournalEntry
		{
			Id = Guid.NewGuid().ToString("N"),
			AuthorId = CompanionSession.LocalId,
			AuthorName = DetectLocalName(),
			LoopCount = DetectLoopCount(),
			LoopTime = DetectLoopTime(),
			Location = DetectLocation(),
			Visibility = JournalVisibility.Private,
			Version = 1,
			CreatedTicks = now,
			UpdatedTicks = now,
			LocalOwner = true
		};

		try
		{
			var spectate = SpectateManager.Instance;
			if (spectate != null && spectate.IsSpectating && spectate.SpectateTarget != null)
			{
				entry.SpectateTargetId = spectate.SpectateTarget.PlayerId;
				entry.SpectateTargetName = SpectateManager.GetDisplayName(spectate.SpectateTarget);
			}
		}
		catch (Exception)
		{
			// Metadata must never block creating a note.
		}

		return entry;
	}

	private static string DetectLocalName()
	{
		try
		{
			var local = PlayerTransformSync.LocalInstance;
			if (local != null && local.Player != null && !string.IsNullOrEmpty(local.Player.Name))
			{
				return local.Player.Name;
			}
		}
		catch (Exception)
		{
			// Fall through to a generic author name.
		}
		return CompanionSession.Chinese ? "我" : "Me";
	}

	private static int DetectLoopCount()
	{
		try
		{
			return Mathf.Max(0, TimeLoop.GetLoopCount());
		}
		catch (Exception)
		{
			return 0;
		}
	}

	private static float DetectLoopTime()
	{
		try
		{
			var elapsed = TimeLoop.GetSecondsElapsed();
			if (elapsed <= 0f || float.IsNaN(elapsed) || float.IsInfinity(elapsed))
			{
				elapsed = Time.timeSinceLevelLoad;
			}
			return Mathf.Max(0f, elapsed);
		}
		catch (Exception)
		{
			return 0f;
		}
	}

	private static string DetectLocation()
	{
		try
		{
			var scene = LoadManager.GetCurrentScene();
			if (scene == OWScene.EyeOfTheUniverse)
			{
				return "Eye";
			}
			if (scene == OWScene.Credits_Final)
			{
				return "Credits";
			}
			if (scene != OWScene.SolarSystem)
			{
				return "Space";
			}
			if (PlayerState.InDreamWorld())
			{
				return "DreamWorld";
			}

			ReferenceFrame frame = null;
			var body = Locator.GetPlayerBody();
			if (body != null)
			{
				frame = body.GetReferenceFrame();
			}
			frame ??= Locator.GetReferenceFrame(ignorePassiveFrame: false);
			var astro = frame?.GetAstroObject();
			if (astro != null)
			{
				var name = astro.GetAstroObjectName();
				if (name != AstroObject.Name.None && name != AstroObject.Name.DreamWorld)
				{
					return name.ToString();
				}
			}
			return "Space";
		}
		catch (Exception)
		{
			return "Space";
		}
	}

	public void SetEntryVisibility(JournalEntry entry, int visibility)
	{
		if (entry == null || !entry.LocalOwner || entry.Deleted) return;
		if (visibility != JournalVisibility.All && visibility != JournalVisibility.Private) return;
		if (entry.Visibility == visibility)
		{
			return;
		}

		// The current text is already in the entry. Save it once under the new
		// policy without flushing a pending edit through the old channel.
		_dirtyEntries.Remove(entry.Id);
		entry.Visibility = visibility;
		if (visibility != JournalVisibility.Private)
		{
			entry.EverShared = true;
		}
		entry.Version = Mathf.Max(1, entry.Version) + 1;
		entry.UpdatedTicks = DateTime.UtcNow.Ticks;
		SaveStore();
		SendEntryChange(entry, retractIfPrivate: visibility == JournalVisibility.Private);
	}

	public void DeleteEntry(JournalEntry entry)
	{
		if (entry == null || !entry.LocalOwner || entry.Deleted)
		{
			return;
		}

		_dirtyEntries.Remove(entry.Id);
		_publication.Select(entry, false);
		var previousVisibility = entry.Visibility;
		entry.Deleted = true;
		entry.Text = "";
		entry.SpectateTargetId = 0;
		entry.SpectateTargetName = "";
		entry.Version = Mathf.Max(1, entry.Version) + 1;
		entry.UpdatedTicks = DateTime.UtcNow.Ticks;
		if (_selectedId == entry.Id)
		{
			_selectedId = null;
		}
		SaveStore();
		if (previousVisibility != JournalVisibility.Private || entry.EverShared)
		{
			SendEntryChange(entry, retractIfPrivate: false);
		}
	}

	private void ClearRemoteEntries()
	{
		_entries.RemoveAll(e => !e.LocalOwner);
		if (!string.IsNullOrEmpty(_selectedId) && FindEntry(_selectedId) == null)
		{
			_selectedId = null;
		}
	}

	private JournalEntry FindEntry(string id)
	{
		if (string.IsNullOrEmpty(id))
		{
			return null;
		}
		foreach (var entry in _entries)
		{
			if (entry != null && entry.Id == id)
			{
				return entry;
			}
		}
		return null;
	}

	#endregion

	#region network sync

	private bool CanSendToServer()
	{
		return NetworkClient.active
			&& _sessionBound
			&& CompanionSession.Enabled
			&& CompanionSession.LocalId != 0
			&& !string.IsNullOrEmpty(CompanionSession.JourneyId)
			&& _storeKey != null;
	}

	private static bool TrySend<T>(T message) where T : struct, NetworkMessage
	{
		try
		{
			if (!NetworkClient.active)
			{
				return false;
			}
			NetworkClient.Send(message);
			return true;
		}
		catch (Exception ex)
		{
			Debug.LogWarning("[TravelJournal] Send failed: " + ex.Message);
			return false;
		}
	}

	private void TickSync()
	{
		if (!CanSendToServer())
		{
			if (_synced)
			{
				_synced = false;
			}
			_helloEpoch = -1;
			return;
		}

		if (_helloEpoch != _sessionEpoch || _helloJourney != CompanionSession.JourneyId)
		{
			if (_versionBumpedEpoch != _sessionEpoch)
			{
				BumpOwnVersions();
				_versionBumpedEpoch = _sessionEpoch;
			}
			_helloEpoch = _sessionEpoch;
			_helloJourney = CompanionSession.JourneyId;
			_lastHelloAt = Time.unscaledTime;
			_synced = false;
			SendHelloAndOwnState();
			return;
		}

		if (!_synced && Time.unscaledTime - _lastHelloAt >= SyncRetryInterval)
		{
			_lastHelloAt = Time.unscaledTime;
			SendHelloAndOwnState();
		}
	}

	private void BumpOwnVersions()
	{
		CommitDirtyText();
		var localId = CompanionSession.LocalId;
		var any = false;
		foreach (var entry in _entries)
		{
			if (entry == null || !entry.LocalOwner)
			{
				continue;
			}
			entry.Version = Mathf.Max(1, entry.Version) + 1;
			entry.UpdatedTicks = DateTime.UtcNow.Ticks;
			if (localId != 0)
			{
				entry.AuthorId = localId;
			}
			any = true;
		}
		if (any)
		{
			SaveStore();
		}
	}

	private void SendHelloAndOwnState()
	{
		if (!CanSendToServer())
		{
			return;
		}
		var journey = CompanionSession.JourneyId;
		TrySend(new JournalHello { JourneyId = journey, Protocol = Protocol });

		var localId = CompanionSession.LocalId;
		foreach (var entry in _entries.Where(e => e != null && e.LocalOwner).ToList())
		{
			if (localId != 0)
			{
				entry.AuthorId = localId;
			}
			if (entry.Deleted)
			{
				if (entry.Visibility != JournalVisibility.Private || entry.EverShared)
				{
					SendUpsert(entry);
				}
				continue;
			}
			if (entry.Visibility == JournalVisibility.Private)
			{
				// No private text crosses the wire. The retract only invalidates
				// a previously shared copy the host may still cache.
				if (entry.EverShared)
				{
					SendTombstone(entry);
				}
				continue;
			}
			SendUpsert(entry);
		}
	}

	private void SendEntryChange(JournalEntry entry, bool retractIfPrivate)
	{
		if (!CanSendToServer() || entry == null || !entry.LocalOwner)
		{
			return;
		}
		var journey = CompanionSession.JourneyId;
		if (entry.Deleted)
		{
			if (entry.Visibility != JournalVisibility.Private || entry.EverShared)
			{
				SendUpsert(entry);
			}
			return;
		}
		if (entry.Visibility == JournalVisibility.Private)
		{
			if (retractIfPrivate)
			{
				TrySend(new JournalRetract { JourneyId = journey, Id = entry.Id, Version = entry.Version });
			}
			return;
		}
		SendUpsert(entry);
	}

	private void SendUpsert(JournalEntry entry)
	{
		if (entry == null || !entry.LocalOwner || (!entry.Deleted && entry.Visibility == JournalVisibility.Private))
		{
			return;
		}
		var copy = entry.Clone();
		copy.LocalOwner = false;
		TrySend(new JournalUpsert { JourneyId = CompanionSession.JourneyId, EntryJson = JournalWire.Pack(copy) });
	}

	private void SendTombstone(JournalEntry entry)
	{
		if (entry == null || !entry.LocalOwner)
		{
			return;
		}
		var copy = entry.Clone();
		copy.LocalOwner = false;
		copy.Deleted = true;
		copy.Visibility = JournalVisibility.Private;
		copy.Text = "";
		copy.SpectateTargetId = 0;
		copy.SpectateTargetName = "";
		TrySend(new JournalUpsert { JourneyId = CompanionSession.JourneyId, EntryJson = JournalWire.Pack(copy) });
	}

	private void ClientOnSnapshotEntry(JournalSnapshotEntry msg)
	{
		if (!CompanionSession.Enabled || !_sessionBound || !NetworkClient.active)
		{
			return;
		}
		if (!JourneyMatches(msg.JourneyId) || !JournalWire.TryUnpack(msg.EntryJson, out var entry, fromRemote: true))
		{
			return;
		}
		AcceptRemoteEntry(entry);
	}

	private void ClientOnSnapshotDone(JournalSnapshotDone msg)
	{
		if (!CompanionSession.Enabled || !_sessionBound || !JourneyMatches(msg.JourneyId))
		{
			return;
		}
		if (msg.Protocol != Protocol)
		{
			return;
		}
		_synced = true;
		_lastSyncAt = Time.unscaledTime;
	}

	private void ClientOnForward(JournalForward msg)
	{
		if (!CompanionSession.Enabled || !_sessionBound || !NetworkClient.active)
		{
			return;
		}
		if (!JourneyMatches(msg.JourneyId) || !JournalWire.TryUnpack(msg.EntryJson, out var entry, fromRemote: true))
		{
			return;
		}
		AcceptRemoteEntry(entry);
	}

	private bool JourneyMatches(string journey)
	{
		var current = CompanionSession.JourneyId;
		return !string.IsNullOrEmpty(journey) && !string.IsNullOrEmpty(current) && journey == current;
	}

	private void AcceptRemoteEntry(JournalEntry incoming)
	{
		if (incoming == null || incoming.AuthorId == 0)
		{
			return;
		}
		if (!incoming.Deleted && incoming.Visibility == JournalVisibility.Private)
		{
			// Private content never leaves its author. Reject it even if a peer
			// with a modified client tries to relay it.
			return;
		}
		if (incoming.AuthorId != CompanionSession.LocalId
			&& !CompanionSession.CanContact(CompanionSession.LocalId, incoming.AuthorId))
		{
			return;
		}

		MergeRemoteEntry(incoming);
	}

	private void MergeRemoteEntry(JournalEntry incoming)
	{
		if (incoming == null || string.IsNullOrEmpty(incoming.Id))
		{
			return;
		}
		var existing = FindEntry(incoming.Id);
		if (existing != null)
		{
			if (existing.LocalOwner)
			{
				// The author's local copy is authoritative.
				return;
			}
			if (incoming.Version <= existing.Version)
			{
				return;
			}
			existing.AuthorId = incoming.AuthorId;
			existing.AuthorName = incoming.AuthorName;
			existing.LoopCount = incoming.LoopCount;
			existing.LoopTime = incoming.LoopTime;
			existing.Location = incoming.Location;
			existing.SpectateTargetId = incoming.SpectateTargetId;
			existing.SpectateTargetName = incoming.SpectateTargetName;
			existing.Text = incoming.Text;
			existing.Visibility = incoming.Visibility;
			existing.Version = incoming.Version;
			existing.CreatedTicks = incoming.CreatedTicks;
			existing.UpdatedTicks = incoming.UpdatedTicks;
			existing.Deleted = incoming.Deleted;
			existing.LocalOwner = false;
		}
		else
		{
			if (_entries.Count >= JournalLimits.MaxTotalEntries)
			{
				return;
			}
			incoming.LocalOwner = false;
			_entries.Add(incoming);
		}

		if (incoming.Deleted && _selectedId == incoming.Id)
		{
			_selectedId = null;
		}
	}

	private void TickServerPrune()
	{
		if (!NetworkServer.active)
		{
			return;
		}
		if (Time.unscaledTime < _nextPruneAt)
		{
			return;
		}
		_nextPruneAt = Time.unscaledTime + 1f;
		var journey = CompanionSession.JourneyId;
		if (!string.IsNullOrEmpty(journey))
		{
			PruneRelay(journey);
		}
	}

	private void PruneRelay(string journey)
	{
		if (_relayJourney != journey)
		{
			_relay.Clear();
			_relayJourney = journey;
		}
		if (!NetworkServer.active)
		{
			return;
		}
		var online = new HashSet<uint>();
		var localId = CompanionSession.LocalId;
		if (localId != 0)
		{
			online.Add(localId);
		}
		foreach (var pair in NetworkServer.connections)
		{
			var conn = pair.Value;
			if (conn != null && conn.identity != null && conn.identity.netId != 0)
			{
				online.Add(conn.identity.netId);
			}
		}
		if (NetworkServer.localConnection != null && NetworkServer.localConnection.identity != null)
		{
			var id = NetworkServer.localConnection.identity.netId;
			if (id != 0)
			{
				online.Add(id);
			}
		}

		var stale = _relay.Values.Where(e => e != null && (!online.Contains(e.AuthorId) || !CompanionSession.IsCompanion(e.AuthorId))).Select(e => e.Id).ToList();
		foreach (var id in stale)
		{
			_relay.Remove(id);
		}
	}

	private bool IsAuthorOnline(uint authorId)
	{
		if (authorId == 0)
		{
			return false;
		}
		if (authorId == CompanionSession.LocalId)
		{
			return true;
		}
		foreach (var pair in NetworkServer.connections)
		{
			var conn = pair.Value;
			if (conn != null && conn.identity != null && conn.identity.netId == authorId)
			{
				return true;
			}
		}
		if (NetworkServer.localConnection != null && NetworkServer.localConnection.identity != null
			&& NetworkServer.localConnection.identity.netId == authorId)
		{
			return true;
		}
		return false;
	}

	private static bool GetSender(NetworkConnectionToClient conn, out uint senderId)
	{
		senderId = 0;
		if (!NetworkServer.active || conn == null || conn.identity == null)
		{
			return false;
		}
		senderId = conn.identity.netId;
		return senderId != 0;
	}

	private bool ValidateServerMessage(NetworkConnectionToClient conn, string journey, out uint senderId)
	{
		senderId = 0;
		if (!GetSender(conn, out senderId))
		{
			return false;
		}
		if (!CompanionSession.IsCompanion(senderId))
		{
			return false;
		}
		var current = CompanionSession.JourneyId;
		return !string.IsNullOrEmpty(current) && journey == current;
	}

	private void ServerOnHello(NetworkConnectionToClient conn, JournalHello msg)
	{
		if (!ValidateServerMessage(conn, msg.JourneyId, out var senderId))
		{
			return;
		}
		if (msg.Protocol != Protocol)
		{
			return;
		}

		var journey = CompanionSession.JourneyId;
		PruneRelay(journey);
		var count = 0;
		var candidates = _relay.Values
			.Where(entry => entry != null && entry.AuthorId != senderId
				&& CompanionSession.IsCompanion(entry.AuthorId)
				&& IsAuthorOnline(entry.AuthorId)
				&& (entry.Deleted || entry.Visibility != JournalVisibility.Private)
				&& CompanionSession.CanContact(entry.AuthorId, senderId))
			.ToList();

		// Send live entries before tombstones so deleted history can never crowd out real notes.
		for (var pass = 0; pass < 2 && count < JournalLimits.MaxTotalEntries; pass++)
		{
			var sendDeleted = pass == 1;
			foreach (var entry in candidates)
			{
				if (entry.Deleted != sendDeleted)
				{
					continue;
				}
				conn.Send(new JournalSnapshotEntry
				{
					JourneyId = journey,
					EntryJson = JournalWire.Pack(entry)
				});
				count++;
				if (count >= JournalLimits.MaxTotalEntries)
				{
					break;
				}
			}
		}
		conn.Send(new JournalSnapshotDone { JourneyId = journey, Count = count, Protocol = Protocol });
	}

	private void ServerOnUpsert(NetworkConnectionToClient conn, JournalUpsert msg)
	{
		if (!ValidateServerMessage(conn, msg.JourneyId, out var senderId))
		{
			return;
		}
		var journey = CompanionSession.JourneyId;
		PruneRelay(journey);
		if (!JournalWire.TryUnpack(msg.EntryJson, out var entry, fromRemote: true))
		{
			return;
		}
		if (entry.AuthorId != 0 && entry.AuthorId != senderId)
		{
			// Sender identity comes from the connection, never from the payload.
			return;
		}
		if (!entry.Deleted && entry.Visibility == JournalVisibility.Private)
		{
			return;
		}
		entry.AuthorId = senderId;
		entry.LocalOwner = false;
		if (entry.Deleted)
		{
			entry.Text = "";
			entry.SpectateTargetId = 0;
			entry.SpectateTargetName = "";
			entry.Visibility = JournalVisibility.Private;
		}

		if (_relay.TryGetValue(entry.Id, out var existing))
		{
			if (existing.AuthorId != senderId)
			{
				return;
			}
			if (entry.Version <= existing.Version)
			{
				return;
			}
		}
		else
		{
			if (JournalWire.CountLiveShares(_relay.Values, senderId) >= JournalLimits.MaxEntriesPerAuthor)
			{
				return;
			}
			if (entry.Version < 1)
			{
				return;
			}
		}

		_relay[entry.Id] = entry.Clone();
		if (entry.Deleted)
		{
			PruneRelayTombstones(senderId);
		}
		ForwardEntryToContacts(entry, senderId);
	}

	private void ServerOnRetract(NetworkConnectionToClient conn, JournalRetract msg)
	{
		if (!ValidateServerMessage(conn, msg.JourneyId, out var senderId))
		{
			return;
		}
		var journey = CompanionSession.JourneyId;
		PruneRelay(journey);
		var id = JournalWire.Clean(msg.Id, JournalLimits.MaxIdLength);
		if (id.Length == 0 || msg.Version < 1)
		{
			return;
		}
		if (!_relay.TryGetValue(id, out var existing))
		{
			return;
		}
		if (existing.AuthorId != senderId || msg.Version <= existing.Version)
		{
			return;
		}
		var tombstone = existing.Clone();
		tombstone.AuthorId = senderId;
		tombstone.Deleted = true;
		tombstone.Text = "";
		tombstone.SpectateTargetId = 0;
		tombstone.SpectateTargetName = "";
		tombstone.Visibility = JournalVisibility.Private;
		tombstone.Version = msg.Version;
		tombstone.UpdatedTicks = DateTime.UtcNow.Ticks;
		tombstone.LocalOwner = false;
		_relay[id] = tombstone;
		PruneRelayTombstones(senderId);
		ForwardEntryToContacts(tombstone, senderId);
	}

	private void PruneRelayTombstones(uint authorId)
	{
		var authorTombstones = _relay
			.Where(p => p.Value != null && p.Value.Deleted && p.Value.AuthorId == authorId)
			.OrderBy(p => p.Value.UpdatedTicks)
			.ThenBy(p => p.Value.CreatedTicks)
			.ThenBy(p => p.Key, StringComparer.Ordinal)
			.ToList();
		var dropAuthor = authorTombstones.Count - MaxRelayTombstonesPerAuthor;
		for (var i = 0; i < dropAuthor; i++)
		{
			_relay.Remove(authorTombstones[i].Key);
		}

		var allTombstones = _relay
			.Where(p => p.Value != null && p.Value.Deleted)
			.OrderBy(p => p.Value.UpdatedTicks)
			.ThenBy(p => p.Value.CreatedTicks)
			.ThenBy(p => p.Key, StringComparer.Ordinal)
			.ToList();
		var dropTotal = allTombstones.Count - MaxRelayTombstonesTotal;
		for (var i = 0; i < dropTotal; i++)
		{
			_relay.Remove(allTombstones[i].Key);
		}
	}

	private void ForwardEntryToContacts(JournalEntry entry, uint senderId)
	{
		if (entry == null)
		{
			return;
		}
		var journey = CompanionSession.JourneyId;
		if (string.IsNullOrEmpty(journey))
		{
			return;
		}
		var msg = new JournalForward { JourneyId = journey, EntryJson = JournalWire.Pack(entry) };

		foreach (var pair in NetworkServer.connections)
		{
			var conn = pair.Value;
			if (conn == null || conn.identity == null)
			{
				continue;
			}
			var target = conn.identity.netId;
			if (target == 0 || target == senderId || target == CompanionSession.LocalId)
			{
				continue;
			}
			if (!CompanionSession.IsCompanion(target) || !CompanionSession.CanContact(senderId, target))
			{
				continue;
			}
			conn.Send(msg);
		}

		var localConn = NetworkServer.localConnection;
		if (localConn != null)
		{
			var localId = CompanionSession.LocalId;
			if (localId != 0 && localId != senderId
				&& CompanionSession.IsCompanion(localId)
				&& CompanionSession.CanContact(senderId, localId))
			{
				localConn.Send(msg);
			}
		}
	}

	#endregion

	#region finale

	private void BeginFinalization()
	{
		if (!NetworkServer.active || _finalizationActive || _finalRoundStarted)
		{
			return;
		}
		CommitDirtyText();
		var journey = CompanionSession.JourneyId;
		if (string.IsNullOrEmpty(journey))
		{
			return;
		}

		PruneRelay(journey);
		_finalRound++;
		_finalRoundStarted = true;
		_finalizationActive = true;
		_finalHardDeadline = Time.unscaledTime + MaxFinalTotalSeconds;
		TouchFinalization();
		_finalExpected.Clear();
		_finalDone.Clear();
		_finalIncoming.Clear();
		_finalIdOwners.Clear();

		foreach (var pair in NetworkServer.connections)
		{
			var conn = pair.Value;
			if (conn == null || conn is LocalConnectionToClient || conn.identity == null)
			{
				continue;
			}
			var id = conn.identity.netId;
			if (id == 0 || id == CompanionSession.LocalId || !CompanionSession.IsCompanion(id))
			{
				continue;
			}
			_finalExpected.Add(id);
			conn.Send(new JournalFinalRequest
			{
				JourneyId = journey,
				Round = _finalRound,
				Timeout = FinalWaitSeconds
			});
		}
	}

	private void TouchFinalization()
	{
		var target = Time.unscaledTime + FinalWaitSeconds;
		_finalDeadline = _finalHardDeadline > 0f ? Mathf.Min(_finalHardDeadline, target) : target;
	}

	private bool HasFinalWaitTimedOut() =>
		_awaitFinalStartTime > 0f && Time.unscaledTime - _awaitFinalStartTime >= FinalClientWaitTimeout;

	private void TickFinalization()
	{
		if (NetworkServer.active && _finalizationActive)
		{
			var journey = CompanionSession.JourneyId;
			if (string.IsNullOrEmpty(journey))
			{
				_finalizationActive = false;
				return;
			}
			PruneRelay(journey);

			foreach (var id in _finalExpected.ToList())
			{
				if (!IsAuthorOnline(id) || !CompanionSession.IsCompanion(id))
				{
					_finalExpected.Remove(id);
				}
			}

			var allDone = _finalExpected.All(id => _finalDone.Contains(id));
			if (allDone || Time.unscaledTime >= _finalDeadline)
			{
				CompleteFinalization();
			}
		}

		if (!NetworkServer.active && _sessionBound && CompanionSession.Enabled
			&& NetworkClient.active && CompanionSession.LocalId != 0)
		{
			if (_leftCreditsFinal && !_finalResultReceived && HasFinalWaitTimedOut())
			{
				_finalResultReceived = true;
			}
			var journey = CompanionSession.JourneyId;
			if (!string.IsNullOrEmpty(journey) && !_leftCreditsFinal && _serverFinalRound > 0 && !_finalResultReceived
				&& Time.unscaledTime - _clientFinalOfferAt >= FinalOfferInterval)
			{
				// Still in Credits_Final. Keep the host's collection window open
				// until this client can submit its final selection.
				_clientFinalOfferAt = Time.unscaledTime;
				TrySend(new JournalFinalOffer { JourneyId = journey });
			}
			else if (_leftCreditsFinal && _synced && _serverFinalRound == 0
				&& !_finalResultReceived
				&& LoadManager.GetCurrentScene() != OWScene.Credits_Final)
			{
				if (Time.unscaledTime - _clientLeftCreditsAt >= FinalOfferDelay
					&& Time.unscaledTime - _clientFinalOfferAt >= FinalOfferInterval)
				{
					_clientFinalOfferAt = Time.unscaledTime;
					TrySend(new JournalFinalOffer { JourneyId = journey });
				}
			}
			TrySubmitFinal();
		}
	}

	private void CompleteFinalization()
	{
		if (!_finalizationActive)
		{
			return;
		}
		_finalizationActive = false;
		_finalRoundStarted = true;

		var byId = new Dictionary<string, JournalEntry>();
		var localId = CompanionSession.LocalId;
		if (localId != 0 && CompanionSession.Enabled)
		{
			foreach (var entry in _entries)
			{
				var copy = _publication.Export(entry, localId);
				if (copy == null) continue;
				if (string.IsNullOrEmpty(copy.AuthorName)) copy.AuthorName = DetectLocalName();
				if (JournalWire.Normalize(copy, fromRemote: false, out _))
				{
					JournalWire.AddFinalCandidate(byId, copy);
				}
			}
		}

		foreach (var pair in _finalIncoming)
		{
			var authorId = pair.Key;
			if (!_finalDone.Contains(authorId) || !CompanionSession.IsCompanion(authorId))
			{
				// An author that never finished its final submission inside the
				// host's wait window contributes nothing to the memorial.
				continue;
			}
			foreach (var entry in pair.Value.Values)
			{
				if (entry == null || entry.Deleted || entry.AuthorId != authorId
					|| entry.Visibility != JournalVisibility.Public)
				{
					continue;
				}
				var copy = entry.Clone();
				copy.AuthorId = authorId;
				copy.LocalOwner = false;
				if (JournalWire.Normalize(copy, fromRemote: false, out _))
				{
					JournalWire.AddFinalCandidate(byId, copy);
				}
			}
		}

		_finalPublic.Clear();
		_finalPublic.AddRange(SortEntries(byId.Values).Take(JournalLimits.MaxTotalEntries));

		var journey = CompanionSession.JourneyId ?? "";
		_memorialJourney = journey;
		_memorialKey = _storeKey ?? TravelJournalStore.SanitizeKey(journey);
		_finalCompletedForJourney = true;
		_finalCompletedJourney = journey;
		foreach (var pair in NetworkServer.connections)
		{
			var conn = pair.Value;
			if (conn == null || conn is LocalConnectionToClient || conn.identity == null)
			{
				continue;
			}
			var id = conn.identity.netId;
			if (id == 0 || id == localId || !CompanionSession.IsCompanion(id))
			{
				continue;
			}
			SendFinalResultTo(conn, journey);
		}

		_finalIncoming.Clear();
		_finalDone.Clear();
		_finalExpected.Clear();
		_finalIdOwners.Clear();
	}

	private static IEnumerable<JournalEntry> SortEntries(IEnumerable<JournalEntry> entries)
	{
		return entries
			.Where(e => e != null)
			.OrderBy(e => e.LoopCount)
			.ThenBy(e => e.LoopTime)
			.ThenBy(e => e.AuthorName ?? "", StringComparer.OrdinalIgnoreCase)
			.ThenBy(e => e.AuthorId)
			.ThenBy(e => e.CreatedTicks)
			.ThenBy(e => e.Id, StringComparer.Ordinal);
	}

	private void SendFinalResultTo(NetworkConnectionToClient conn, string journey)
	{
		foreach (var entry in _finalPublic)
		{
			conn.Send(new JournalFinalResultEntry
			{
				JourneyId = journey,
				Round = _finalRound,
				EntryJson = JournalWire.Pack(entry)
			});
		}
		conn.Send(new JournalFinalResultDone
		{
			JourneyId = journey,
			Round = _finalRound,
			Count = _finalPublic.Count
		});
	}

	private void ServerOnFinalOffer(NetworkConnectionToClient conn, JournalFinalOffer msg)
	{
		if (!ValidateServerMessage(conn, msg.JourneyId, out var senderId)) return;
		if (!_finalizationActive)
		{
			if (_finalCompletedForJourney && _finalCompletedJourney == CompanionSession.JourneyId
				&& CompanionSession.IsCompanion(senderId))
			{
				SendFinalResultTo(conn, _finalCompletedJourney);
			}
			return;
		}
		if (_finalDone.Contains(senderId)) return;
		if (_finalExpected.Add(senderId))
		{
			TouchFinalization();
		}
		conn.Send(new JournalFinalRequest
		{
			JourneyId = CompanionSession.JourneyId,
			Round = _finalRound,
			Timeout = Mathf.Max(0f, _finalDeadline - Time.unscaledTime)
		});
	}

	private void ServerOnFinalEntry(NetworkConnectionToClient conn, JournalFinalEntry msg)
	{
		if (!ValidateServerMessage(conn, msg.JourneyId, out var senderId))
		{
			return;
		}
		if (!_finalizationActive || msg.Round != _finalRound || !_finalExpected.Contains(senderId) || _finalDone.Contains(senderId))
		{
			return;
		}
		if (!JournalWire.TryUnpack(msg.EntryJson, out var entry, fromRemote: true))
		{
			return;
		}
		if (entry.AuthorId != 0 && entry.AuthorId != senderId)
		{
			return;
		}
		if (entry.Deleted || entry.Visibility != JournalVisibility.Public)
		{
			// Only content explicitly public in the final submission is kept.
			return;
		}
		if (_relay.TryGetValue(entry.Id, out var relayed) && relayed != null && relayed.AuthorId != senderId)
		{
			return;
		}
		if (_finalIdOwners.TryGetValue(entry.Id, out var idOwner) && idOwner != senderId)
		{
			return;
		}
		entry.AuthorId = senderId;
		entry.LocalOwner = false;
		if (!_finalIncoming.TryGetValue(senderId, out var list))
		{
			if (_finalDone.Contains(senderId))
			{
				return;
			}
			list = new Dictionary<string, JournalEntry>();
			_finalIncoming[senderId] = list;
		}
		if (list.TryGetValue(entry.Id, out var existing))
		{
			if (entry.Version <= existing.Version)
			{
				return;
			}
		}
		else if (list.Count >= JournalLimits.MaxEntriesPerAuthor)
		{
			return;
		}
		_finalIdOwners[entry.Id] = senderId;
		list[entry.Id] = entry.Clone();
		TouchFinalization();
	}

	private void ServerOnFinalDone(NetworkConnectionToClient conn, JournalFinalDone msg)
	{
		if (!ValidateServerMessage(conn, msg.JourneyId, out var senderId))
		{
			return;
		}
		if (!_finalizationActive || msg.Round != _finalRound || !_finalExpected.Contains(senderId))
		{
			return;
		}
		var count = _finalIncoming.TryGetValue(senderId, out var entries) ? entries.Count : 0;
		if (msg.Count != count) return;
		_finalDone.Add(senderId);
		TouchFinalization();
		conn.Send(new JournalFinalAck { JourneyId = msg.JourneyId, Round = msg.Round, Count = count });
	}

	private void ClientOnFinalRequest(JournalFinalRequest msg)
	{
		if (!CompanionSession.Enabled || !_sessionBound || !JourneyMatches(msg.JourneyId))
		{
			return;
		}
		if (msg.Round <= 0)
		{
			return;
		}
		_serverFinalRound = msg.Round;
		_finalRequestJourney = msg.JourneyId;
		_clientFinalRequestAt = Time.unscaledTime;
		TrySubmitFinal();
	}

	private void TrySubmitFinal()
	{
		if (NetworkServer.active)
		{
			return;
		}
		if (!CompanionSession.Enabled || !_sessionBound || !NetworkClient.active || _finalResultReceived)
		{
			return;
		}
		var localId = CompanionSession.LocalId;
		if (localId == 0 || _serverFinalRound <= 0 || _submittedRound >= _serverFinalRound)
		{
			return;
		}
		if (_finalSubmitAttemptRound == _serverFinalRound
			&& Time.unscaledTime - _lastFinalSubmitAt < FinalOfferInterval)
		{
			return;
		}
		var journey = CompanionSession.JourneyId;
		if (string.IsNullOrEmpty(journey) || journey != _finalRequestJourney)
		{
			return;
		}
		if (!_leftCreditsFinal)
		{
			return;
		}

		CommitDirtyText();
		var entries = _entries.Where(_publication.Includes).Take(JournalLimits.MaxEntriesPerAuthor).ToList();
		var round = _serverFinalRound;
		var ok = true;
		foreach (var entry in entries)
		{
			var copy = _publication.Export(entry, localId);
			ok &= TrySend(new JournalFinalEntry
			{
				JourneyId = journey,
				Round = round,
				EntryJson = JournalWire.Pack(copy)
			});
		}
		ok &= TrySend(new JournalFinalDone { JourneyId = journey, Round = round, Count = entries.Count });
		if (ok)
		{
			// The host has only queued the data so far. Mark the round as submitted
			// when its JournalFinalAck confirms that the entries were actually kept.
			_finalSubmitAttemptRound = round;
			_lastFinalSubmitAt = Time.unscaledTime;
		}
	}

	private void ClientOnFinalAck(JournalFinalAck msg)
	{
		if (!_sessionBound || !JourneyMatches(msg.JourneyId))
		{
			return;
		}
		if (msg.Round <= 0 || msg.Round > _serverFinalRound || msg.Count < 0)
		{
			return;
		}
		if (msg.Round >= _submittedRound)
		{
			_submittedRound = msg.Round;
		}
	}

	private void ClientOnFinalResultEntry(JournalFinalResultEntry msg)
	{
		if (!CompanionSession.Enabled || !_sessionBound || !JourneyMatches(msg.JourneyId))
		{
			return;
		}
		if (msg.Round <= 0 || !JournalWire.TryUnpack(msg.EntryJson, out var entry, fromRemote: true))
		{
			return;
		}
		if (entry.Deleted || entry.Visibility != JournalVisibility.Public || entry.AuthorId == 0)
		{
			return;
		}
		if (msg.Round < _resultRound)
		{
			return;
		}
		if (msg.Round != _resultRound)
		{
			_resultRound = msg.Round;
			_incomingFinal.Clear();
		}
		if (_incomingFinal.TryGetValue(entry.Id, out var existing))
		{
			if (entry.Version <= existing.Version)
			{
				return;
			}
		}
		else if (_incomingFinal.Count >= JournalLimits.MaxTotalEntries)
		{
			return;
		}
		_incomingFinal[entry.Id] = entry;
	}

	private void ClientOnFinalResultDone(JournalFinalResultDone msg)
	{
		if (!CompanionSession.Enabled || !_sessionBound || !JourneyMatches(msg.JourneyId) || msg.Round <= 0)
		{
			return;
		}
		if (msg.Round < _resultRound)
		{
			return;
		}
		if (msg.Round != _resultRound)
		{
			// A round with no public notes has no result entries before its done
			// message, so the done message itself establishes the round.
			_resultRound = msg.Round;
			_incomingFinal.Clear();
		}
		_finalResultReceived = true;
		if (msg.Round >= _submittedRound)
		{
			_submittedRound = msg.Round;
		}
		if (msg.Count != _incomingFinal.Count)
		{
			Debug.LogWarning($"[TravelJournal] Final result count mismatch: host {msg.Count}, received {_incomingFinal.Count}.");
		}
		_finalPublic.Clear();
		_finalPublic.AddRange(SortEntries(_incomingFinal.Values)
			.Where(e => !e.Deleted && e.Visibility == JournalVisibility.Public)
			.Take(JournalLimits.MaxTotalEntries));
		_incomingFinal.Clear();
		_memorialJourney = CompanionSession.JourneyId ?? "";
		_memorialKey = _storeKey ?? TravelJournalStore.SanitizeKey(_memorialJourney);
		_memorialDismissed = false;
		_memorialSavedPath = "";
	}

	#endregion

	#region memorial hold

	private bool IsAwaitingFinalResult => !NetworkServer.active && _sessionBound && NetworkClient.active
		&& CompanionSession.Enabled && _leftCreditsFinal && !_finalResultReceived
		&& !HasFinalWaitTimedOut()
		&& !string.IsNullOrEmpty(CompanionSession.JourneyId);

	private bool IsMemorialPending => _finalizationActive || IsAwaitingFinalResult;

	public static bool HoldTitleScreenLoad(OWScene scene, LoadManager.FadeType fadeType, float fadeLength, bool pauseDuringFade)
	{
		var instance = Instance;
		return instance != null && instance.TryHoldTitleScreenLoad(scene, fadeType, fadeLength, pauseDuringFade);
	}

	private bool TryHoldTitleScreenLoad(OWScene scene, LoadManager.FadeType fadeType, float fadeLength, bool pauseDuringFade)
	{
		if (!CompanionSession.Enabled || scene != OWScene.TitleScreen || _bypassMemorialHold || _memorialDismissed)
		{
			return false;
		}
		if (_finalPublic.Count == 0 && !_finalizationActive && !IsAwaitingFinalResult)
		{
			return false;
		}
		if (LoadManager.GetCurrentScene() != OWScene.PostCreditsScene)
		{
			return false;
		}

		_pendingFadeType = fadeType;
		_pendingFadeLength = fadeLength;
		_pendingPauseDuringFade = pauseDuringFade;
		_memorialShowing = true;
		ResetMemorialScroll();
		CloseJournalInternal();
		RefreshMemorialUI();
		return true;
	}

	public void ContinueFromMemorial()
	{
		if (!_memorialShowing)
		{
			return;
		}
		_memorialShowing = false;
		_memorialDismissed = true;
		_bypassMemorialHold = true;
		try
		{
			LoadManager.LoadScene(OWScene.TitleScreen, _pendingFadeType, _pendingFadeLength, _pendingPauseDuringFade);
		}
		catch (Exception ex)
		{
			Debug.LogWarning("[TravelJournal] Continuing from memorial failed: " + ex.Message);
			_memorialShowing = true;
			_memorialDismissed = false;
		}
		finally
		{
			_bypassMemorialHold = false;
		}
	}

	public void SaveMemorialToDisk()
	{
		if (_finalPublic.Count == 0)
		{
			_memorialSavedPath = "";
			return;
		}
		try
		{
			var text = BuildMemorialText();
			var key = _memorialKey ?? _storeKey ?? TravelJournalStore.SanitizeKey(CompanionSession.JourneyId ?? "local");
			if (TravelJournalStore.SaveMemorial(key, text))
			{
				_memorialSavedPath = TravelJournalStore.MemorialPath(key);
			}
			else
			{
				_memorialSavedPath = TravelJournalText.L("Save failed", "保存失败");
			}
		}
		catch (Exception ex)
		{
			_memorialSavedPath = TravelJournalText.L("Save failed", "保存失败");
			Debug.LogWarning("[TravelJournal] SaveMemorial failed: " + ex.Message);
		}
	}

	private string BuildMemorialText()
	{
		var chinese = CompanionSession.Chinese;
		var builder = new System.Text.StringBuilder();
		builder.AppendLine(chinese ? "旅行纪念册" : "Travel Memorial");
		builder.AppendLine((chinese ? "旅程：" : "Journey: ") + (_memorialJourney ?? CompanionSession.JourneyId ?? "local"));
		builder.AppendLine((chinese ? "导出时间：" : "Exported: ") + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
		builder.AppendLine((chinese ? "条目数：" : "Entries: ") + _finalPublic.Count);
		builder.AppendLine();
		var index = 1;
		foreach (var entry in SortEntries(_finalPublic))
		{
			builder.AppendLine($"[{index}] {TravelJournalText.AuthorLabel(entry)}");
			builder.AppendLine(TravelJournalText.MetaLine(entry));
			builder.AppendLine(entry.Text ?? "");
			builder.AppendLine("----------------------------------------");
			builder.AppendLine();
			index++;
		}
		return builder.ToString();
	}

	#endregion
}
