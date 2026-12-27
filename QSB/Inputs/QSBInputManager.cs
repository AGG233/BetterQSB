using QSB.Utility;
using UnityEngine;

namespace QSB.Inputs;

public class QSBInputManager : MonoBehaviour, IAddComponentOnStart
{
	public static QSBInputManager Instance { get; private set; }

	private void Awake()
	{
		Instance = this;
	}

	public void Start()
	{
		Instance = this;
		QSBSceneManager.OnPreSceneLoad += OnPreSceneLoad;
	}

	private void OnDestroy()
	{
		QSBSceneManager.OnPreSceneLoad -= OnPreSceneLoad;
		if (Instance == this)
		{
			Instance = null;
		}
	}

	private void OnPreSceneLoad(OWScene oldScene, OWScene newScene)
	{
		_timeSyncInputsEnabled = true;
		_spectateInputsEnabled = true;
	}

	private bool _timeSyncInputsEnabled = true;
	private bool _spectateInputsEnabled = true;

	public bool InputsEnabled => _timeSyncInputsEnabled && _spectateInputsEnabled && !Companion.CompanionSession.Modal;
	// Only allow UI navigation commands for actual menu modals (journal / radio settings),
	// never during the finale instrument capture state. Keep usable while spectating.
	public bool AllowModalMenuInputs => _timeSyncInputsEnabled
		&& (TravelJournal.TravelJournalManager.IsOpen || HelmetRadio.HelmetRadioManager.MenuOpen);

	/// <summary>
	/// used by the time sync while it fast-forwards or pauses the loop.
	/// </summary>
	public void SetInputsEnabled(bool enabled) => _timeSyncInputsEnabled = enabled;

	/// <summary>
	/// used by the spectator mode. kept separate from the time sync flag so that one ending
	/// can never re-enable the player's controls while the other is still active.
	/// </summary>
	public void SetSpectateInputsEnabled(bool enabled) => _spectateInputsEnabled = enabled;
}