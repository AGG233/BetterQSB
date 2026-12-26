using OWML.Common;
using QSB.HelmetRadio;
using QSB.Player;
using QSB.Player.Messages;
using QSB.ServerSettings;
using QSB.UI;
using QSB.Utility;
using UnityEngine;
using UnityEngine.UI;

namespace QSB.HUD;

[UsedInUnityProject]
public class PlayerBox : MonoBehaviour
{
	public Text PlayerName;
	public Image InfoImage;

	private const int VoiceBarCount = 4;
	private const float MinBarHeight = 4f;
	private const float MaxBarHeight = 20f;
	private static readonly float[] BarWeights = { 0.58f, 1.00f, 0.84f, 0.66f };
	private static readonly float[] BarFreqs = { 13.5f, 17.2f, 15.1f, 11.8f };
	private static readonly float[] BarPhases = { 0.0f, 1.4f, 2.7f, 4.1f };

	private PlayerInfo _player;
	private GameObject _voiceRoot;
	private Image _voiceBorder;
	private RectTransform[] _voiceBarRects;
	private Image[] _voiceBarImages;
	private float _smoothedVoiceLevel;

	public string CurrentPlanet { get; private set; }

	public void AssignPlayer(PlayerInfo player)
	{
		_player = player;
		_player.HUDBox = this;

		if (player.Name != null)
		{
			Delay.RunWhen(
				() => player.Name != null,
				() => PlayerName.text = player.Name.ToUpper());
		}

		InfoImage.sprite = MultiplayerHUDManager.UnknownSprite;
		EnsureVoiceIndicator();

		new RequestStateResyncMessage().Send();
	}

	private void EnsureVoiceIndicator()
	{
		if (_voiceRoot != null)
		{
			return;
		}

		var root = OWUIFactory.CreateFramedPanel(
			transform,
			"VoiceLevelIndicator",
			OWUITheme.HudBackground,
			OWUITheme.BorderSubtle,
			false,
			out _,
			out _voiceBorder);
		root.anchorMin = new Vector2(0f, 0.5f);
		root.anchorMax = new Vector2(0f, 0.5f);
		root.pivot = new Vector2(1f, 0.5f);
		root.anchoredPosition = new Vector2(-8f, 0f);
		root.sizeDelta = new Vector2(30f, 28f);

		var barsContainer = OWUIFactory.CreateRect("Bars", root);
		barsContainer.anchorMin = Vector2.zero;
		barsContainer.anchorMax = Vector2.one;
		barsContainer.offsetMin = new Vector2(4f, 4f);
		barsContainer.offsetMax = new Vector2(-4f, -4f);

		_voiceBarRects = new RectTransform[VoiceBarCount];
		_voiceBarImages = new Image[VoiceBarCount];

		const float barWidth = 4f;
		const float spacing = 2f;
		var totalWidth = VoiceBarCount * barWidth + (VoiceBarCount - 1) * spacing;
		var startX = -totalWidth * 0.5f + barWidth * 0.5f;

		for (var i = 0; i < VoiceBarCount; i++)
		{
			var bar = OWUIFactory.CreateRect("Bar" + i, barsContainer);
			bar.anchorMin = new Vector2(0.5f, 0f);
			bar.anchorMax = new Vector2(0.5f, 0f);
			bar.pivot = new Vector2(0.5f, 0f);
			bar.anchoredPosition = new Vector2(startX + i * (barWidth + spacing), 0f);
			bar.sizeDelta = new Vector2(barWidth, MinBarHeight);

			var img = bar.gameObject.AddComponent<Image>();
			img.sprite = OWUIKeyIcons.SolidSprite;
			img.raycastTarget = false;
			img.color = OWUITheme.SignalCyan;

			_voiceBarRects[i] = bar;
			_voiceBarImages[i] = img;
		}

		_voiceRoot = root.gameObject;
		_voiceRoot.SetActive(false);
	}

	private void UpdateVoiceIndicator()
	{
		if (_player == null)
		{
			return;
		}

		if (_voiceRoot == null)
		{
			EnsureVoiceIndicator();
		}

		if (!HelmetRadioManager.RadioAvailable)
		{
			_smoothedVoiceLevel = 0f;
			if (_voiceRoot.activeSelf)
			{
				_voiceRoot.SetActive(false);
			}
			return;
		}

		var rawLevel = HelmetRadioManager.GetSpeakingLevel(_player.PlayerId);
		var dt = Mathf.Clamp(Time.unscaledDeltaTime, 0.001f, 0.1f);
		var smoothRate = rawLevel > _smoothedVoiceLevel ? 26f : 11f;
		_smoothedVoiceLevel = Mathf.Lerp(_smoothedVoiceLevel, rawLevel, 1f - Mathf.Exp(-smoothRate * dt));
		if (_smoothedVoiceLevel < 0.01f && rawLevel <= 0f)
		{
			_smoothedVoiceLevel = 0f;
		}

		var isLocal = _player.IsLocalPlayer;
		var isSpeaking = _smoothedVoiceLevel > 0.02f;
		var privateChannel = HelmetRadioManager.PrivateChannel;

		if (!isLocal && !isSpeaking)
		{
			if (_voiceRoot.activeSelf)
			{
				_voiceRoot.SetActive(false);
			}
			return;
		}

		if (!_voiceRoot.activeSelf)
		{
			_voiceRoot.SetActive(true);
		}

		Color barColor;
		Color borderColor;
		if (isLocal && RadioSettings.Muted)
		{
			barColor = new Color(OWUITheme.AlertRed.r, OWUITheme.AlertRed.g, OWUITheme.AlertRed.b, 0.55f);
			borderColor = new Color(OWUITheme.AlertRed.r, OWUITheme.AlertRed.g, OWUITheme.AlertRed.b, 0.45f);
		}
		else if (isSpeaking)
		{
			barColor = privateChannel
				? OWUITheme.PrivateMagenta
				: Color.Lerp(OWUITheme.SignalCyan, OWUITheme.LiveGreen, Mathf.Clamp01(_smoothedVoiceLevel * 1.25f));
			borderColor = new Color(barColor.r, barColor.g, barColor.b, 0.65f);
		}
		else
		{
			var idleBase = privateChannel ? OWUITheme.PrivateMagenta : OWUITheme.SignalCyan;
			barColor = new Color(idleBase.r, idleBase.g, idleBase.b, 0.28f);
			borderColor = new Color(idleBase.r, idleBase.g, idleBase.b, 0.25f);
		}

		if (_voiceBorder != null)
		{
			_voiceBorder.color = borderColor;
		}

		var t = Time.unscaledTime;
		for (var i = 0; i < VoiceBarCount; i++)
		{
			float height;
			if (isSpeaking)
			{
				var wave = 0.78f + 0.22f * Mathf.Sin(t * BarFreqs[i] + BarPhases[i]);
				var barLevel = Mathf.Clamp01(_smoothedVoiceLevel * BarWeights[i] * wave);
				height = Mathf.Lerp(MinBarHeight + 1.5f, MaxBarHeight, barLevel);
			}
			else
			{
				height = MinBarHeight;
			}

			var rect = _voiceBarRects[i];
			rect.sizeDelta = new Vector2(rect.sizeDelta.x, height);
			_voiceBarImages[i].color = barColor;
		}
	}

	private void SetSprite(Sprite sprite)
	{
		if (InfoImage.sprite != sprite)
		{
			InfoImage.sprite = sprite;
		}
	}

	void Update()
	{
		if (_player == null)
		{
			return;
		}

		UpdateVoiceIndicator();

		var isDead = _player.IsDead;
		var inShip = _player.IsInShip;
		var currentSprite = InfoImage.sprite;

		if (isDead || (_player.SignalLost && !_player.IsLocalPlayer))
		{
			SetSprite(MultiplayerHUDManager.DeadSprite);
			return;
		}

		if (inShip)
		{
			SetSprite(MultiplayerHUDManager.ShipSprite);
			return;
		}

		var isUnknown = IsUnknown();

		if (isUnknown && !ServerSettingsManager.ServerAlwaysShowPlanetIcons)
		{
			SetSprite(MultiplayerHUDManager.UnknownSprite);
		}
		else
		{
			SetSprite(GetSprite(CurrentPlanet));
		}
	}

	private bool IsUnknown()
	{
		if (ServerSettingsManager.AlwaysShowPlanetIcons)
		{
			return false;
		}

		if (CurrentPlanet is "__UNKNOWN__" or "RingWorld" or "QuantumMoon")
		{
			return true;
		}

		if (_player.IsInBramble)
		{
			return true;
		}

		// TODO : Get NH interference volumes / map restrictions working here

		return false;
	}

	public void UpdateIcon(string planet)
	{
		CurrentPlanet = planet;
	}

	private Sprite GetSprite(string planetName)
	{
		if (planetName == null)
		{
			return MultiplayerHUDManager.UnknownSprite;
		}

		if (MultiplayerHUDManager.Instance.PlanetToSprite.TryGetValue(planetName, out var sprite))
		{
			if (sprite != null)
			{
				return sprite;
			}
			else
			{
				DebugLog.DebugWrite($"Sprite for {planetName} is null.", MessageType.Warning);
			}
		}

		DebugLog.DebugWrite($"No sprite found for {planetName}", MessageType.Warning);
		return MultiplayerHUDManager.UnknownSprite;
	}
}
