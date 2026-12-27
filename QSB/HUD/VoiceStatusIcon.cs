using QSB.Companion;
using QSB.HelmetRadio;
using QSB.UI;
using UnityEngine;
using UnityEngine.UI;

namespace QSB.HUD;

// Child of the name label so its visibility always follows the parent marker.
internal sealed class VoiceStatusIcon
{
	private readonly Text _label;
	private readonly RectTransform _root;
	private readonly Image _mic;
	private readonly Image _slash;
	private readonly Image[] _bars = new Image[3];
	private static Sprite _microphone, _speaker;
	private float _lastSpeech = -10;
	private float _level;
	private bool _private;
	internal bool Speaking { get; private set; }
	internal bool Valid => _root != null;

	internal void Hide()
	{
		if (Valid) _root.gameObject.SetActive(false);
		_lastSpeech = -10;
		Speaking = false;
	}

	internal VoiceStatusIcon(Text label)
	{
		_label = label;
		_root = OWUIFactory.CreateRect("QSB Microphone", label.transform);
		_root.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
		_root.anchorMin = _root.anchorMax = _root.pivot = new Vector2(0f, .5f);
		_root.sizeDelta = new Vector2(32, 22);
		_mic = Part("Mic", 10, 21, 21);
		_slash = Part("Slash", 10, 2, 25);
		_slash.rectTransform.localRotation = Quaternion.Euler(0, 0, -42f);
		for (int i = 0; i < 3; i++) _bars[i] = Part("Wave", 21 + i * 4, 2, 8);
		if (_microphone == null) _microphone = Draw(false);
		if (_speaker == null) _speaker = Draw(true);
	}

	private Image Part(string name, float x, float width, float height)
	{
		var rect = OWUIFactory.CreateRect(name, _root);
		rect.anchorMin = rect.anchorMax = new Vector2(0, .5f);
		rect.anchoredPosition = new Vector2(x, 0);
		rect.sizeDelta = new Vector2(width, height);
		var img = rect.gameObject.AddComponent<Image>();
		img.raycastTarget = false;
		img.sprite = OWUIKeyIcons.SolidSprite;
		return img;
	}

	private static Sprite Draw(bool speaker)
	{
		var tex = new Texture2D(48, 48, TextureFormat.RGBA32, false);
		for (int y = 0; y < 48; y++)
		for (int x = 0; x < 48; x++)
		{
			var dx = Mathf.Abs(x - 24);
			var dy = y - 21;
			var r = dx * dx + dy * dy;
			var end = y - Mathf.Clamp(y, 21, 35);
			bool ink = speaker
				? (x >= 5 && x < 17 && Mathf.Abs(y - 24) < 7) || (x >= 17 && x < 33 && Mathf.Abs(y - 24) <= x - 11)
				: dx * dx + end * end <= 64 || (dy <= 0 && r <= 245 && r >= 145)
					|| (dx <= 15 && dx >= 12 && dy >= 0 && dy < 5) || (dx < 2 && y <= 8) || (dx <= 8 && y < 4);
			tex.SetPixel(x, y, ink ? Color.white : Color.clear);
		}
		tex.Apply(false, true);
		return Sprite.Create(tex, new Rect(0, 0, 48, 48), Vector2.one * .5f);
	}

	internal void Tick(uint id)
	{
		var local = id == CompanionSession.LocalId;
		var mic = local ? HelmetRadioManager.MicrophoneState : RadioEnvironment.Microphone(id);
		var muted = !local && RadioSettings.IsPlayerSilent(id);
		var lost = RadioEnvironment.IsCutOff(id) || RadioEnvironment.IsCutOff(CompanionSession.LocalId);
		var channel = HelmetRadioManager.PrivateChannel;
		var level = HelmetRadioManager.GetSpeakingLevel(id);
		if (!HelmetRadioManager.RadioAvailable || (mic == 0 && !muted && level == 0 && !lost))
		{
			_root.gameObject.SetActive(false);
			Speaking = false;
			return;
		}
		_root.gameObject.SetActive(true);
		var now = Time.unscaledTime;
		if (_private != channel || muted || lost || mic == 2 || mic == 3) _lastSpeech = -10;
		_private = channel;
		if (!muted && !lost && mic != 2 && mic != 3 && level > .02f) _lastSpeech = now;
		Speaking = now - _lastSpeech < .3f;
		_level = Mathf.Lerp(_level, level, 1f - Mathf.Exp(-18f * Time.unscaledDeltaTime));
		var color = lost ? Color.gray : muted ? OWUITheme.PrimaryAmber : mic == 2 || mic == 3 ? OWUITheme.AlertRed :
			Speaking ? (channel ? OWUITheme.PrivateMagenta : OWUITheme.LiveGreen)
			: RadioEnvironment.Interference(id) ? Color.Lerp(OWUITheme.WarmGold, Color.white, Mathf.PingPong(now * 2, 1))
			: OWUITheme.MutedText;
		_mic.sprite = muted ? _speaker : _microphone;
		_mic.color = _slash.color = color;
		_slash.enabled = lost || muted || mic == 2 || mic == 3;
		for (int i = 0; i < _bars.Length; i++)
		{
			var bar = _bars[i];
			bar.enabled = Speaking;
			if (!Speaking) continue;
			bar.color = color;
			bar.rectTransform.sizeDelta = new Vector2(2, 3 + _level * (12 + 6 * Mathf.Sin(now * 16 + i * 2)));
		}
		var scale = Mathf.Max(12, _label.fontSize) * .85f / 21;
		_root.localScale = Vector3.one * scale;
		var align = (int)_label.alignment % 3;
		var left = align == 0 ? 0 : (_label.rectTransform.rect.width - _label.preferredWidth) * align * .5f;
		_root.anchoredPosition = new Vector2(left - 36 * scale, 0);
	}
}
