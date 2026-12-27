using QSB.Localization;
using QSB.Messaging;
using QSB.ShipSync;
using QSB.Utility;
using UnityEngine;

namespace QSB.RespawnSync;

public class ShipRecoveryPoint : MonoBehaviour
{
	private MultipleInteractionVolume _interactVolume;
	private PlayerResources _playerResources;
	private PlayerAudioController _playerAudioController;
	private bool _recovering;
	private bool _refillingFuel;
	private bool _refillingHealth;
	private int _refillIndex;
	private int _respawnIndex;
	private UITextType _respawnPlayerText;

	private void Awake()
	{
		_respawnPlayerText = UIHelper.AddToUITable(QSBLocalization.Current.RespawnPlayer);

		_interactVolume = this.GetRequiredComponent<MultipleInteractionVolume>();
		_interactVolume.OnPressInteract += OnPressInteract;
		_interactVolume.OnGainFocus += OnGainFocus;

		_refillIndex = _interactVolume.AddInteraction(InputLibrary.interact, InputMode.Character, UITextType.None, true, true);
		_respawnIndex = _interactVolume.AddInteraction(InputLibrary.interactSecondary, InputMode.Character, _respawnPlayerText, true, true);
	}

	private void Start()
	{
		_playerResources = Locator.GetPlayerTransform()?.GetComponent<PlayerResources>();
		_playerAudioController = Locator.GetPlayerAudioController();
	}

	private void OnDisable()
	{
		StopRecovery();
	}

	private void OnDestroy()
	{
		StopRecovery();
		if (_interactVolume != null)
		{
			_interactVolume.OnPressInteract -= OnPressInteract;
			_interactVolume.OnGainFocus -= OnGainFocus;
		}
	}

	private void StopRecovery()
	{
		if (!_recovering)
		{
			return;
		}

		_recovering = false;
		_refillingFuel = false;
		_refillingHealth = false;
		if (_playerResources != null)
		{
			_playerResources.StopRefillResources();
		}
	}

	private void OnGainFocus()
	{
		if (_playerResources == null)
		{
			_playerResources = Locator.GetPlayerTransform()?.GetComponent<PlayerResources>();
		}

		if (RespawnManager.Instance != null && RespawnManager.Instance.RespawnNeeded
			&& ShipManager.Instance != null && !ShipManager.Instance.IsShipWrecked)
		{
			_interactVolume.EnableSingleInteraction(true, _respawnIndex);
			_interactVolume.SetKeyCommandVisible(true, _respawnIndex);
			_interactVolume.GetInteractionAt(_respawnIndex).cachedScreenPrompt.SetDisplayState(ScreenPrompt.DisplayState.Attention);
		}
		else
		{
			_interactVolume.EnableSingleInteraction(false, _respawnIndex);
			_interactVolume.SetKeyCommandVisible(false, _respawnIndex);
			_interactVolume.GetInteractionAt(_respawnIndex).cachedScreenPrompt.SetDisplayState(ScreenPrompt.DisplayState.GrayedOut);
		}

		var wearingSuit = PlayerState.IsWearingSuit();
		var needsHealing = _playerResources != null && _playerResources.GetHealthFraction() < 1f;
		var needsRefueling = wearingSuit && _playerResources != null && _playerResources.GetFuelFraction() < 1f;

		UITextType uiTextType;
		bool keyCommandVisible;
		if (needsHealing && needsRefueling)
		{
			uiTextType = UITextType.RefillPrompt_0;
			keyCommandVisible = true;
		}
		else if (needsHealing)
		{
			uiTextType = UITextType.RefillPrompt_2;
			keyCommandVisible = true;
		}
		else if (needsRefueling)
		{
			uiTextType = UITextType.RefillPrompt_4;
			keyCommandVisible = true;
		}
		else
		{
			uiTextType = UITextType.RefillPrompt_7;
			keyCommandVisible = false;
		}

		_interactVolume.ChangePrompt(uiTextType, _refillIndex);

		if (wearingSuit || needsHealing)
		{
			_interactVolume.EnableSingleInteraction(true, _refillIndex);
			_interactVolume.SetKeyCommandVisible(keyCommandVisible, _refillIndex);
			_interactVolume.GetInteractionAt(_refillIndex).cachedScreenPrompt.SetDisplayState(ScreenPrompt.DisplayState.Normal);
		}
		else
		{
			_interactVolume.EnableSingleInteraction(false, _refillIndex);
			_interactVolume.SetKeyCommandVisible(false, _refillIndex);
			_interactVolume.GetInteractionAt(_refillIndex).cachedScreenPrompt.SetDisplayState(ScreenPrompt.DisplayState.GrayedOut);
		}
	}

	private void OnPressInteract(IInputCommands inputCommand)
	{
		if (inputCommand == _interactVolume.GetInteractionAt(_refillIndex).inputCommand)
		{
			if (_recovering)
			{
				return;
			}

			HandleRecovery();
		}
		else if (inputCommand == _interactVolume.GetInteractionAt(_respawnIndex).inputCommand)
		{
			if (RespawnManager.Instance == null || !RespawnManager.Instance.RespawnNeeded
				|| ShipManager.Instance == null || ShipManager.Instance.IsShipWrecked)
			{
				return;
			}

			RespawnManager.Instance.RespawnSomePlayer();
			_interactVolume.ResetInteraction();
			if (_interactVolume._focused)
			{
				OnGainFocus();
			}
		}
		else
		{
			// the fuck????
		}
	}

	private void HandleRecovery()
	{
		if (_recovering)
		{
			return;
		}

		if (_playerResources == null)
		{
			_playerResources = Locator.GetPlayerTransform()?.GetComponent<PlayerResources>();
		}
		if (_playerAudioController == null)
		{
			_playerAudioController = Locator.GetPlayerAudioController();
		}
		if (_playerResources == null)
		{
			_interactVolume.ResetInteraction();
			return;
		}

		var wearingSuit = PlayerState.IsWearingSuit();
		var needsRefueling = wearingSuit && _playerResources.GetFuelFraction() < 1f;
		var needsHealing = _playerResources.GetHealthFraction() < 1f;

		if (needsRefueling || needsHealing)
		{
			_refillingFuel = needsRefueling;
			_refillingHealth = needsHealing;
			_playerResources.StartRefillResources(_refillingFuel, _refillingHealth);

			if (_playerAudioController != null)
			{
				if (_refillingFuel)
				{
					_playerAudioController.PlayRefuel();
				}

				if (_refillingHealth)
				{
					_playerAudioController.PlayMedkit();
				}
			}

			_recovering = true;
			enabled = true;
			return;
		}

		_interactVolume.ResetInteraction();
	}

	private void Update()
	{
		if (_recovering)
		{
			if (_playerResources == null)
			{
				StopRecovery();
			}
			else
			{
				var doneRecovering = true;
				if (_refillingFuel && PlayerState.IsWearingSuit() && _playerResources.GetFuelFraction() < 1f)
				{
					doneRecovering = false;
				}

				if (_refillingHealth && _playerResources.GetHealthFraction() < 1f)
				{
					doneRecovering = false;
				}

				if (doneRecovering)
				{
					StopRecovery();
					if (_interactVolume != null)
					{
						_interactVolume.ResetInteraction();
						if (_interactVolume._focused)
						{
							OnGainFocus();
						}
					}
				}
			}
		}

		if (!_recovering)
		{
			enabled = false;
		}
	}
}
