using QSB.Localization;
using QSB.Utility;
using QSB.WorldSync;
using System;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace QSB.TimeSync;

public class TimeSyncUI : MonoBehaviour, IAddComponentOnStart
{
	private static TimeSyncUI _instance;

	public static float TargetTime;

	private Canvas _canvas;
	private Text _text;
	private float _startTime;
	private bool _isSetUp;
	private bool _desiredActive;
	private TimeSyncType _desiredType;
	private Enum _desiredReason;
	private bool _willRenderSubscribed;
	private TimeSyncType _currentType;
	private Enum _currentReason;

	private void Awake()
	{
		_instance = this;
		enabled = false;

		QSBSceneManager.OnPreSceneLoad += OnPreSceneLoad;
		QSBSceneManager.OnUniverseSceneLoaded += OnUniverseSceneLoad;
	}

	private void OnPreSceneLoad(OWScene oldScene, OWScene newScene)
	{
		_isSetUp = false;
		_desiredActive = false;
		_desiredType = TimeSyncType.None;
		_desiredReason = null;
		_currentType = TimeSyncType.None;
		_currentReason = null;
		enabled = false;
		SetWillRenderSubscribed(false);
		_canvas = null;
		_text = null;
	}

	private void OnUniverseSceneLoad(OWScene oldScene, OWScene newScene)
	{
		var obj = QSBWorldSync.GetUnityObject<SleepTimerUI>();
		if (obj == null)
		{
			return;
		}

		_canvas = obj._canvas;
		_text = obj._text;
		_isSetUp = _canvas != null && _text != null;
		if (!_isSetUp)
		{
			return;
		}

		_canvas.enabled = false;

		var pauseMenu = QSBWorldSync.GetUnityObject<PauseMenuManager>();
		if (pauseMenu != null && pauseMenu.transform.childCount > 0)
		{
			var langController = pauseMenu.transform.GetChild(0).GetComponent<FontAndLanguageController>();
			langController?.AddTextElement(_text);
		}

		if (_desiredActive)
		{
			StartTimeSync(_desiredType, _desiredReason);
		}
	}

	public void OnDestroy()
	{
		QSBSceneManager.OnPreSceneLoad -= OnPreSceneLoad;
		QSBSceneManager.OnUniverseSceneLoaded -= OnUniverseSceneLoad;
		SetWillRenderSubscribed(false);
		if (_instance == this)
		{
			_instance = null;
		}
	}

	private void SetWillRenderSubscribed(bool subscribe)
	{
		if (subscribe == _willRenderSubscribed)
		{
			return;
		}

		if (subscribe)
		{
			Canvas.willRenderCanvases += OnWillRenderCanvases;
		}
		else
		{
			Canvas.willRenderCanvases -= OnWillRenderCanvases;
		}

		_willRenderSubscribed = subscribe;
	}

	public static void Start(TimeSyncType type, Enum reason)
	{
		if (_instance == null)
		{
			return;
		}

		_instance._desiredActive = true;
		_instance._desiredType = type;
		_instance._desiredReason = reason;
		if (_instance._isSetUp)
		{
			_instance.StartTimeSync(type, reason);
		}
	}

	public static void Stop()
	{
		if (_instance == null)
		{
			return;
		}

		_instance._desiredActive = false;
		_instance._desiredType = TimeSyncType.None;
		_instance._desiredReason = null;
		if (_instance._isSetUp)
		{
			_instance.EndTimeSync();
		}
	}

	private void StartTimeSync(TimeSyncType type, Enum reason)
	{
		if (!QSBSceneManager.IsInUniverse)
		{
			DebugLog.ToConsole("Error - Tried to start time sync UI when not in universe!", OWML.Common.MessageType.Error);
			return;
		}

		_currentType = type;
		_currentReason = reason;
		_startTime = Time.timeSinceLevelLoad;
		enabled = true;
		if (_canvas != null)
		{
			_canvas.enabled = true;
		}
		SetWillRenderSubscribed(true);

		// silly hack that shouldnt be in the ui component but oh well
		var playerResources = Locator.GetPlayerTransform()?.GetComponent<PlayerResources>();
		if (playerResources != null)
		{
			playerResources._invincible = true;
		}
		var deathManager = Locator.GetDeathManager();
		if (deathManager != null)
		{
			deathManager._invincible = true;
		}
		var shipDamage = Locator.GetShipTransform()?.GetComponentInChildren<ShipDamageController>();
		if (shipDamage != null)
		{
			shipDamage._invincible = true;
		}
	}

	private void EndTimeSync()
	{
		_currentType = TimeSyncType.None;
		_currentReason = null;
		enabled = false;
		if (_canvas != null)
		{
			_canvas.enabled = false;
		}
		SetWillRenderSubscribed(false);

		// silly hack that shouldnt be in the ui component but oh well
		var playerResources = Locator.GetPlayerTransform()?.GetComponent<PlayerResources>();
		if (playerResources != null)
		{
			playerResources._invincible = false;
		}
		var deathManager = Locator.GetDeathManager();
		if (deathManager != null)
		{
			deathManager._invincible = false;
		}
		var shipDamage = Locator.GetShipTransform()?.GetComponentInChildren<ShipDamageController>();
		if (shipDamage != null)
		{
			shipDamage._invincible = false;
		}
	}

	private void OnWillRenderCanvases()
	{
		if (!_isSetUp || _text == null || _currentReason == null)
		{
			return;
		}

		var text = "";
		switch (_currentType)
		{
			case TimeSyncType.FastForwarding:
				switch ((FastForwardReason)_currentReason)
				{
					case FastForwardReason.TooFarBehind:
						var totalSeconds = Mathf.Max(TargetTime - Time.timeSinceLevelLoad, 0f);
						var minutes = Mathf.FloorToInt(totalSeconds / 60f);
						var seconds = Mathf.FloorToInt(totalSeconds) % 60;
						var milliseconds = totalSeconds % 1 * 1000;
						text = string.Format(QSBLocalization.Current.TimeSyncTooFarBehind, $"{minutes:D2}:{seconds:D2}.{milliseconds:000}");
						break;
				}

				break;

			case TimeSyncType.Pausing:
				switch ((PauseReason)_currentReason)
				{
					case PauseReason.ServerNotStarted:
						text = QSBLocalization.Current.TimeSyncWaitingForStartOfServer;
						break;

					case PauseReason.TooFarAhead:
						var totalSeconds = Mathf.Max(Time.timeSinceLevelLoad - TargetTime, 0f);
						var minutes = Mathf.FloorToInt(totalSeconds / 60f);
						var seconds = Mathf.FloorToInt(totalSeconds) % 60;
						var milliseconds = totalSeconds % 1 * 1000;
						text = string.Format(QSBLocalization.Current.TimeSyncTooFarAhead, $"{minutes:D2}:{seconds:D2}.{milliseconds:000}");
						break;

					case PauseReason.WaitingForAllPlayersToBeReady:
						text = QSBLocalization.Current.TimeSyncWaitForAllToReady;
						break;

					case PauseReason.WaitingForAllPlayersToDie:
						text = QSBLocalization.Current.TimeSyncWaitForAllToDie;
						break;
				}

				break;
		}

		_text.text = text;
	}
}
