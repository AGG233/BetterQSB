using QSB.Companion;
using QSB.HelmetRadio;
using QSB.UI;
using UnityEngine;
using UnityEngine.UI;

namespace QSB.HUD;

// The original PlayerBox meter, anchored just to the left of a roster item.
internal sealed class VoiceLevelIndicator
{
	private const int VoiceBarCount = 4;
	private const float MinBarHeight = 4f;
	private const float MaxBarHeight = 20f;
	private const float FadeSeconds = 0.2f;
	private static readonly float[] BarWeights = { 0.58f, 1.00f, 0.84f, 0.66f };
	private static readonly float[] BarFreqs = { 13.5f, 17.2f, 15.1f, 11.8f };
	private static readonly float[] BarPhases = { 0.0f, 1.4f, 2.7f, 4.1f };

	private readonly RectTransform _root;
	private readonly CanvasGroup _group;
	private readonly Image _border;
	private readonly RectTransform[] _barRects = new RectTransform[VoiceBarCount];
	private readonly Image[] _barImages = new Image[VoiceBarCount];
	private uint _playerId;
	private bool _privateChannel;
	private float _level;
	private float _fade = 1f;

	internal RectTransform Root => _root;
	internal bool Speaking => _level > 0.02f;

	internal VoiceLevelIndicator(Transform anchor)
	{
		_root = OWUIFactory.CreateFramedPanel(
			anchor,
			"VoiceLevelIndicator",
			OWUITheme.HudBackground,
			OWUITheme.BorderSubtle,
			false,
			out _,
			out _border);
		_root.anchorMin = new Vector2(0f, 0.5f);
		_root.anchorMax = new Vector2(0f, 0.5f);
		_root.pivot = new Vector2(1f, 0.5f);
		_root.anchoredPosition = new Vector2(-8f, 0f);
		_root.sizeDelta = new Vector2(30f, 28f);
		_group = _root.gameObject.AddComponent<CanvasGroup>();
		_group.alpha = 1f;

		var barsContainer = OWUIFactory.CreateRect("Bars", _root);
		barsContainer.anchorMin = Vector2.zero;
		barsContainer.anchorMax = Vector2.one;
		barsContainer.offsetMin = new Vector2(4f, 4f);
		barsContainer.offsetMax = new Vector2(-4f, -4f);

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

			_barRects[i] = bar;
			_barImages[i] = img;
		}

		_root.gameObject.SetActive(false);
	}

	internal void Hide()
	{
		if (_root.gameObject.activeSelf)
		{
			_root.gameObject.SetActive(false);
		}
		_group.alpha = 1f;
		_fade = 1f;
		_level = 0f;
		_playerId = 0;
		_privateChannel = false;
	}

	internal void Tick(uint playerId)
	{
		if (!HelmetRadioManager.RadioAvailable)
		{
			Hide();
			return;
		}

		var isLocal = playerId == CompanionSession.LocalId;
		var privateChannel = HelmetRadioManager.PrivateChannel;
		var muted = isLocal
			? RadioSettings.Muted
			: RadioSettings.IsPlayerSilent(playerId);
		// A reused row, a channel switch or muting must not carry a voice level over.
		if (_playerId != playerId || _privateChannel != privateChannel || muted)
		{
			_level = 0f;
		}
		_playerId = playerId;
		_privateChannel = privateChannel;

		var rawLevel = muted ? 0f : HelmetRadioManager.GetSpeakingLevel(playerId);
		var dt = Mathf.Clamp(Time.unscaledDeltaTime, 0.001f, 0.1f);
		var smoothRate = rawLevel > _level ? 26f : 11f;
		_level = Mathf.Lerp(_level, rawLevel, 1f - Mathf.Exp(-smoothRate * dt));
		if (_level < 0.01f && rawLevel <= 0f)
		{
			_level = 0f;
		}

		var isSpeaking = Speaking;
		if (isLocal || isSpeaking)
		{
			_fade = 1f;
			if (!_root.gameObject.activeSelf)
			{
				_root.gameObject.SetActive(true);
			}
		}
		else if (_root.gameObject.activeSelf)
		{
			if (muted)
			{
				Hide();
				return;
			}
			_fade = Mathf.MoveTowards(_fade, 0f, dt / FadeSeconds);
			if (_fade <= 0f)
			{
				Hide();
				return;
			}
		}
		else
		{
			return;
		}

		_group.alpha = _fade;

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
				: Color.Lerp(OWUITheme.SignalCyan, OWUITheme.LiveGreen, Mathf.Clamp01(_level * 1.25f));
			borderColor = new Color(barColor.r, barColor.g, barColor.b, 0.65f);
		}
		else
		{
			var idleBase = privateChannel ? OWUITheme.PrivateMagenta : OWUITheme.SignalCyan;
			barColor = new Color(idleBase.r, idleBase.g, idleBase.b, 0.28f);
			borderColor = new Color(idleBase.r, idleBase.g, idleBase.b, 0.25f);
		}

		if (_border != null)
		{
			_border.color = borderColor;
		}

		var t = Time.unscaledTime;
		for (var i = 0; i < VoiceBarCount; i++)
		{
			float height;
			if (isSpeaking)
			{
				var wave = 0.78f + 0.22f * Mathf.Sin(t * BarFreqs[i] + BarPhases[i]);
				var barLevel = Mathf.Clamp01(_level * BarWeights[i] * wave);
				height = Mathf.Lerp(MinBarHeight + 1.5f, MaxBarHeight, barLevel);
			}
			else
			{
				height = MinBarHeight;
			}

			var rect = _barRects[i];
			rect.sizeDelta = new Vector2(rect.sizeDelta.x, height);
			_barImages[i].color = barColor;
		}
	}
}
