using OWML.Common;
using QSB.ClientServerStateSync;
using QSB.Player;
using QSB.Player.TransformSync;
using QSB.TimeSync;
using QSB.Utility;
using QSB.WorldSync;
using System.Linq;
using UnityEngine;

namespace QSB.DeathSync;

/// <summary>
/// makes sure that every client actually rewinds the loop when the loop ends.
/// <para/>
/// this fixes two situations that used to leave clients behind, which in turn froze the whole
/// lobby on the "waiting for all players to be ready" screen forever:
/// <list type="bullet">
/// <item>a player that died earlier (and is waiting in the respawn map) never dies again, so
/// nothing ever rewinds the loop for them.</item>
/// <item>the loop-ending death can arrive while a player is in the middle of another death
/// sequence, in which case <see cref="DeathManager.KillPlayer"/> is silently ignored.</item>
/// </list>
/// </summary>
public class LoopEndManager : MonoBehaviour, IAddComponentOnStart
{
	public static LoopEndManager Instance { get; private set; }

	/// <summary>
	/// small delay between the end of one death sequence and the loop-ending death, so QSB's
	/// respawn map (opened when a non-loop death finishes) can open without landing in the
	/// middle of the new death sequence.
	/// </summary>
	private const float KillRetryDelay = 0.5f;

	private bool _loopEndRequested;
	private bool _killScheduled;
	private float _killTime;

	/// <summary>
	/// loop for which the loop end is already running/finished locally.
	/// </summary>
	private int _handledLoop = -1;

	/// <summary>
	/// loop for which an EndLoopMessage has already passed validation, so duplicate
	/// broadcasts do not repeat the unpatch/broadcast side effects.
	/// </summary>
	private int _acceptedMessageLoop = -1;

	private void Awake()
	{
		Instance = this;
		QSBSceneManager.OnPreSceneLoad += OnPreSceneLoad;
	}

	private void OnDestroy()
	{
		QSBSceneManager.OnPreSceneLoad -= OnPreSceneLoad;
	}

	private void OnPreSceneLoad(OWScene oldScene, OWScene newScene) => ResetLocalState();

	private void ResetLocalState()
	{
		_loopEndRequested = false;
		_killScheduled = false;
		_handledLoop = -1;
		_acceptedMessageLoop = -1;
	}

	/// <summary>
	/// Validate an EndLoopMessage before it performs any side effects. Returns true only
	/// for the first valid message for the current loop in this scene.
	/// </summary>
	public bool TryAcceptLoopEndMessage(int loopCount)
	{
		if (QSBSceneManager.CurrentScene != OWScene.SolarSystem)
		{
			return false;
		}

		var localLoop = TimeLoop.GetLoopCount();
		if (loopCount >= 0 && localLoop != loopCount)
		{
			DebugLog.DebugWrite($"Ignoring loop end from loop {loopCount} (we are in loop {localLoop}).", MessageType.Info);
			return false;
		}

		if (IsLoopEndHandled() || _acceptedMessageLoop == localLoop)
		{
			return false;
		}

		_acceptedMessageLoop = localLoop;
		return true;
	}

	/// <summary>
	/// ask the local client to rewind the loop.
	/// </summary>
	/// <param name="loopCount">
	/// loop the request came from. ignored when we already moved on to another loop,
	/// so late messages can't kill us at the start of a new loop.
	/// </param>
	public void RequestLoopEnd(int loopCount)
	{
		if (QSBSceneManager.CurrentScene != OWScene.SolarSystem)
		{
			return;
		}

		if (loopCount >= 0 && TimeLoop.GetLoopCount() != loopCount)
		{
			DebugLog.DebugWrite($"Ignoring loop end from loop {loopCount} (we are in loop {TimeLoop.GetLoopCount()}).", MessageType.Info);
			return;
		}

		if (IsLoopEndHandled())
		{
			return;
		}

		if (!_loopEndRequested)
		{
			DebugLog.DebugWrite($"Loop end requested for loop {loopCount}.", MessageType.Info);
		}

		_loopEndRequested = true;
	}

	private void Update()
	{
		if (QSBSceneManager.CurrentScene != OWScene.SolarSystem || PlayerTransformSync.LocalInstance == null)
		{
			ResetLocalState();
			return;
		}

		var deathManager = Locator.GetDeathManager();
		if (deathManager == null)
		{
			return;
		}

		if (!_loopEndRequested)
		{
			CheckLoopEnded();
		}

		if (!_loopEndRequested)
		{
			return;
		}

		// we are already past the death sequence, so the flashback (and the loop reset) is running
		if (deathManager.IsPlayerDead())
		{
			MarkLoopEndHandled();
			return;
		}

		// A dying player can still wake in the simulation. Only a completed
		// death (above) or a scene transition confirms the rewind.
		if (deathManager.IsPlayerDying())
		{
			_killScheduled = false;
			return;
		}

		// wait a bit after the death sequence ended before we start a new one - QSB opens the
		// respawn map when a non-loop death finishes, and we don't want to open it mid-death.
		if (!_killScheduled)
		{
			_killScheduled = true;
			_killTime = Time.unscaledTime + KillRetryDelay;
			return;
		}

		if (Time.unscaledTime < _killTime)
		{
			return;
		}

		_killScheduled = false;
		DebugLog.DebugWrite("Loop is ending - rewinding locally.", MessageType.Info);
		deathManager.KillPlayer(DeathType.TimeLoop);
	}

	private static bool HasLivingPlayers() => QSBPlayerManager.PlayerList.Any(p =>
		!p.IsDeadOrAwaitingRespawn && p.State != ClientState.WaitingForOthersToBeReady);

	// The vanilla destruction volume still reaches the body on the respawn map.
	// Only an agreed end or a server catch-up may interrupt this wait.
	internal bool ShouldDeferLoopDeath() => !_loopEndRequested
		&& PlayerTransformSync.LocalInstance != null && QSBPlayerManager.LocalPlayer.IsDead
		&& HasLivingPlayers();

	private void CheckLoopEnded()
	{
		if (!QSBWorldSync.AllObjectsReady || IsLoopEndHandled() || !TimeLoop.IsTimeLoopEnabled())
		{
			return;
		}

		var local = QSBPlayerManager.LocalPlayer;
		var sync = WakeUpSync.LocalInstance;
		var loop = TimeLoop.GetLoopCount();
		// Catch up only in a loop we actually shared. A first time sync on
		// joining a different save must never kill a newly spawned player.
		if (!QSBCore.IsHost && sync != null && sync.HasReceivedServerLoopCount
			&& sync.ServerLoopCount > loop && (local.IsDead || sync.HasSharedCurrentLoop)
			&& local.State != ClientState.WaitingForOthersToBeReady)
		{
			var moon = Locator.GetQuantumMoon();
			if (moon == null || !moon._waitForEyeStateDeath)
			{
				RequestLoopEnd(loop);
			}
			return;
		}

		// TriggerSupernova only starts the waiting phase. Let living players
		// finish their own deaths, including the Moon's delayed death. Players
		// already waiting in the next scene cannot send another death event.
		if (local.IsDead && ServerStateManager.Instance != null
			&& ServerStateManager.Instance.GetServerState() == ServerState.WaitingForAllPlayersToDie
			&& !HasLivingPlayers())
		{
			RequestLoopEnd(loop);
		}
	}

	private bool IsLoopEndHandled() => _handledLoop == TimeLoop.GetLoopCount();

	private void MarkLoopEndHandled()
	{
		_handledLoop = TimeLoop.GetLoopCount();
		_loopEndRequested = false;
		_killScheduled = false;
	}
}
