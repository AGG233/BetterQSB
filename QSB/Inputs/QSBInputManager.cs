using QSB.Utility;
using UnityEngine;

namespace QSB.Inputs;

public class QSBInputManager : MonoBehaviour, IAddComponentOnStart
{
	public static QSBInputManager Instance { get; private set; }

	public void Start()
		=> Instance = this;

	private bool _timeSyncInputsEnabled = true;
	private bool _spectateInputsEnabled = true;

	public bool InputsEnabled => _timeSyncInputsEnabled && _spectateInputsEnabled && !Companion.CompanionSession.Modal;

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