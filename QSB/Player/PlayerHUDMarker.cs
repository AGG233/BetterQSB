using QSB.ServerSettings;
using QSB.Utility;
using UnityEngine;

namespace QSB.Player;

[UsedInUnityProject]
public class PlayerHUDMarker : HUDDistanceMarker
{
	private PlayerInfo _player;
	private HUD.VoiceStatusIcon _microphone;
	private bool _needsInitializing;
	private bool _isReady;

	public override void InitCanvasMarker()
	{
		_markerRadius = 2f;

		_markerTarget = new GameObject().transform;
		_markerTarget.parent = transform;

		_markerTarget.localPosition = Vector3.up * 0.25f;
	}

	public void Init(PlayerInfo player)
	{
		_player = player;
		_player.HudMarker = this;
		_needsInitializing = true;
	}

	private bool ShouldBeVisible()
	{ 
		if (_player == null)
		{
			return false;
		}

		var localPlayer = QSBPlayerManager.LocalPlayer;
		if (localPlayer == null)
		{
			return false;
		}

		if (HUD.FinaleHud.Suppressed || !ServerSettingsManager.ShowPlayerNames)
		{
			return false;
		}

		return _player.IsReady &&
		       !_player.IsDead &&
		       _player.Visible &&
		       _player.InDreamWorld == localPlayer.InDreamWorld && // TODO: check for same dreamworld zone
		       _player.IsInMoon == localPlayer.IsInMoon &&
		       !_player.IsInBramble && // TODO: players in the same bramble node should be able to see their markers
		       ShouldBeVisibleEye();
	}

	private bool ShouldBeVisibleEye()
	{
		if (QSBSceneManager.CurrentScene != OWScene.EyeOfTheUniverse)
		{
			return true;
		}

		var localPlayer = QSBPlayerManager.LocalPlayer;
		if (localPlayer == null)
		{
			return false;
		}

		// Hide players who aren't in the mask sequence
		if (_player.OnSolanumsWildRide != localPlayer.OnSolanumsWildRide)
		{
			return false;
		}

		var localState = localPlayer.EyeState;

		if (localState 
			    is EyeState.AboardVessel 
			    or EyeState.WarpedToSurface 
		    && _player.EyeState 
			    is EyeState.AboardVessel 
			    or EyeState.WarpedToSurface)
		{
			return true;
		}

		if (localState == EyeState.Observatory && _player.EyeState == EyeState.Observatory)
		{
			return true;
		}

		if (localState
			    is EyeState.ForestOfGalaxies
			    or EyeState.ForestIsDark
		    && _player.EyeState
				is EyeState.ForestOfGalaxies
				or EyeState.ForestIsDark)
		{
			return true;
		}

		if (localState
			    is EyeState.InstrumentHunt
			    or EyeState.JamSession or EyeState.BigBang
		    && _player.EyeState
			    is EyeState.InstrumentHunt
				or EyeState.JamSession or EyeState.BigBang)
		{
			return true;
		}

		return false;
	}

	private void Update()
	{
		if (_needsInitializing)
		{
			Initialize();
		}

		if (!_isReady)
		{
			return;
		}

		if (_canvasMarker != null)
		{
			var shouldBeVisible = ShouldBeVisible();
			if (shouldBeVisible && _canvasMarker._mainTextField != null)
			{
				if (_microphone == null || !_microphone.Valid)
					_microphone = new HUD.VoiceStatusIcon(_canvasMarker._mainTextField);
				_microphone.Tick(_player.PlayerId);
			}
			else _microphone?.Hide();
			var isVisible = _canvasMarker.IsVisible();

			if (shouldBeVisible != isVisible)
			{
				_canvasMarker.SetVisibility(shouldBeVisible);
			}
		}
		else
		{
			_isReady = false;
			_needsInitializing = true;
		}
	}

	public void UpdateLabel(string playerName)
	{
		if (string.IsNullOrEmpty(playerName))
		{
			return;
		}

		_markerLabel = playerName.ToUpper();
		_canvasMarker?.SetLabel(_markerLabel);
	}

	private void Initialize()
	{
		if (_player == null || string.IsNullOrEmpty(_player.Name) || Locator.GetMarkerManager() == null)
		{
			_needsInitializing = true;
			return;
		}

		_microphone = null;
		_markerLabel = _player.Name.ToUpper();
		base.InitCanvasMarker();

		if (_canvasMarker == null)
		{
			_needsInitializing = true;
			_isReady = false;
			return;
		}

		_needsInitializing = false;
		_isReady = true;
	}

	public void Remove()
	{
		_isReady = false;
		// do N O T destroy the parent - it completely breaks the ENTIRE GAME
		if (_canvasMarker != null)
		{
			_canvasMarker.DestroyMarker();
		}

		if (_markerTarget != null)
		{
			Destroy(_markerTarget.gameObject);
		}

		Destroy(this);
	}
}