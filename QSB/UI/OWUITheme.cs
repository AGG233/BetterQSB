using System;
using UnityEngine;

namespace QSB.UI;

/// <summary>
/// Centralized Outer Wilds visual theme extracted from <see cref="UIStyleManager"/>
/// and <see cref="TextTranslation"/>, with cached values so scenes without menus
/// (such as credits/post-credits) retain the exact same look and font fallback.
/// </summary>
internal static class OWUITheme
{
	private static readonly string[] CjkFallbackFonts =
	{
		"Noto Sans CJK SC", "Noto Sans SC", "Source Han Sans SC",
		"WenQuanYi Micro Hei", "WenQuanYi Zen Hei", "Microsoft YaHei",
		"SimHei", "PingFang SC", "Noto Sans CJK JP", "Yu Gothic", "Meiryo",
		"Noto Sans CJK KR", "Malgun Gothic", "Arial Unicode MS", "Arial"
	};

	private static readonly string[] KrFallbackFonts =
	{
		"Malgun Gothic", "Noto Sans CJK KR", "Noto Sans KR",
		"Apple SD Gothic Neo", "NanumGothic", "Noto Sans CJK SC",
		"Microsoft YaHei", "Arial Unicode MS", "Arial"
	};

	private static readonly string[] JpFallbackFonts =
	{
		"Yu Gothic", "Meiryo", "Noto Sans CJK JP", "Noto Sans JP",
		"Hiragino Sans", "Noto Sans CJK SC", "Microsoft YaHei",
		"Arial Unicode MS", "Arial"
	};

	private static bool _cachedFromManager;
	private static Font _cachedLatinFont;
	private static Font _cachedCnFont;
	private static Font _cachedJpFont;
	private static Font _cachedKrFont;
	private static Font _cachedRuFont;
	private static Font _cachedOsCjkFont;
	private static Font _cachedOsKrFont;
	private static Font _cachedOsJpFont;
	private static float _cachedLineSpacing = 1f;

	// Outer Wilds authentic palette (overridden by live UIStyleManager when present).
	public static Color PanelBackground { get; private set; } = new(0.03f, 0.035f, 0.045f, 0.94f);
	public static Color PanelSecondaryBackground { get; private set; } = new(0.055f, 0.062f, 0.078f, 0.94f);
	public static Color HudBackground { get; private set; } = new(0.024f, 0.028f, 0.038f, 0.78f);
	public static Color DialogueBackground { get; private set; } = new(0.02f, 0.024f, 0.03f, 0.90f);
	public static Color InputBackground { get; private set; } = new(0.02f, 0.025f, 0.035f, 0.96f);
	public static Color PopupBlocker { get; private set; } = new(0f, 0f, 0f, 0.65f);

	public static Color PrimaryAmber { get; private set; } = new(1f, 0.56f, 0.16f, 1f);
	public static Color WarmGold { get; private set; } = new(1f, 0.80f, 0.42f, 1f);
	public static Color SoftWhite { get; private set; } = new(0.95f, 0.93f, 0.88f, 1f);
	public static Color MutedText { get; private set; } = new(0.70f, 0.73f, 0.77f, 1f);
	public static Color BorderNormal { get; private set; } = new(0.82f, 0.50f, 0.22f, 0.85f);
	public static Color BorderSubtle { get; private set; } = new(0.46f, 0.42f, 0.36f, 0.70f);
	public static Color BorderHighlight { get; private set; } = new(1f, 0.68f, 0.28f, 1f);

	public static Color ButtonBgNormal { get; private set; } = new(0.06f, 0.068f, 0.085f, 0.92f);
	public static Color ButtonBgRollover { get; private set; } = new(0.18f, 0.12f, 0.07f, 0.96f);
	public static Color ButtonBgHighlighted { get; private set; } = new(0.96f, 0.52f, 0.16f, 1f);
	public static Color ButtonBgPressed { get; private set; } = new(0.78f, 0.38f, 0.10f, 1f);
	public static Color ButtonBgDisabled { get; private set; } = new(0.04f, 0.045f, 0.055f, 0.55f);

	public static Color ButtonFgNormal { get; private set; } = new(0.95f, 0.93f, 0.88f, 1f);
	public static Color ButtonFgRollover { get; private set; } = new(1f, 0.74f, 0.34f, 1f);
	public static Color ButtonFgHighlighted { get; private set; } = new(0.04f, 0.045f, 0.055f, 1f);
	public static Color ButtonFgPressed { get; private set; } = new(0.04f, 0.045f, 0.055f, 1f);
	public static Color ButtonFgDisabled { get; private set; } = new(0.45f, 0.47f, 0.50f, 0.75f);

	// Semantic HUD colors aligned with Outer Wilds HUD & Signalscope.
	public static Color SignalCyan { get; private set; } = new(0.54f, 0.86f, 0.94f, 1f);
	public static Color LiveGreen { get; private set; } = new(0.42f, 0.92f, 0.58f, 1f);
	public static Color AlertRed { get; private set; } = new(0.94f, 0.34f, 0.28f, 1f);
	public static Color PrivateMagenta { get; private set; } = new(0.94f, 0.62f, 0.88f, 1f);
	public static Color SelectionTint { get; private set; } = new(1f, 0.58f, 0.20f, 0.35f);

	public static float LineSpacing
	{
		get
		{
			RefreshFromScene();
			try
			{
				var spacing = TextTranslation.GetDefaultFontSpacing();
				if (spacing > 0.1f)
				{
					_cachedLineSpacing = spacing;
				}
			}
			catch
			{
				// Keep cached value when TextTranslation is not initialized.
			}
			return _cachedLineSpacing;
		}
	}

	public static void RefreshFromScene()
	{
		UIStyleManager style = null;
		try
		{
			style = Locator.GetUIStyleManager();
		}
		catch
		{
			style = null;
		}

		if (style == null)
		{
			return;
		}

		if (style._menuFont != null)
		{
			_cachedLatinFont = style._menuFont;
		}
		if (style._cnMenuFont != null)
		{
			_cachedCnFont = style._cnMenuFont;
		}
		if (style._jpMenuFont != null)
		{
			_cachedJpFont = style._jpMenuFont;
		}
		if (style._krMenuFont != null)
		{
			_cachedKrFont = style._krMenuFont;
		}
		if (style._ruMenuFont != null)
		{
			_cachedRuFont = style._ruMenuFont;
		}

		var blocker = style.GetPopupBlockerColor();
		if (blocker.a > 0.05f)
		{
			PopupBlocker = blocker;
		}

		var fgNormal = style.GetForegroundMenuColor(UIElementState.NORMAL);
		var fgSelected = style.GetForegroundMenuColor(UIElementState.HIGHLIGHTED);
		var fgRollover = style.GetForegroundMenuColor(UIElementState.ROLLOVER_HIGHLIGHT);
		var fgPressed = style.GetForegroundMenuColor(UIElementState.PRESSED);
		var fgDisabled = style.GetForegroundMenuColor(UIElementState.DISABLED);
		var primaryHi = style.GetPrimaryHighlightColor();
		var secondaryHi = style.GetSecondaryHighlightColor();

		if (primaryHi.a > 0.1f)
		{
			PrimaryAmber = primaryHi;
		}
		else if (fgSelected.a > 0.1f)
		{
			PrimaryAmber = fgSelected;
		}

		if (secondaryHi.a > 0.1f)
		{
			WarmGold = secondaryHi;
		}

		if (fgNormal.a > 0.1f)
		{
			SoftWhite = fgNormal;
			BorderNormal = new Color(PrimaryAmber.r, PrimaryAmber.g, PrimaryAmber.b, 0.85f);
		}

		var btnFgNormal = style.GetButtonForegroundMenuColor(UIElementState.NORMAL);
		var btnBgNormal = style.GetButtonBackgroundMenuColor(UIElementState.NORMAL);
		var btnFgSel = style.GetButtonForegroundMenuColor(UIElementState.HIGHLIGHTED);
		var btnBgSel = style.GetButtonBackgroundMenuColor(UIElementState.HIGHLIGHTED);
		var btnFgRoll = style.GetButtonForegroundMenuColor(UIElementState.ROLLOVER_HIGHLIGHT);
		var btnBgRoll = style.GetButtonBackgroundMenuColor(UIElementState.ROLLOVER_HIGHLIGHT);
		var btnFgPress = style.GetButtonForegroundMenuColor(UIElementState.PRESSED);
		var btnBgPress = style.GetButtonBackgroundMenuColor(UIElementState.PRESSED);
		var btnFgDis = style.GetButtonForegroundMenuColor(UIElementState.DISABLED);
		var btnBgDis = style.GetButtonBackgroundMenuColor(UIElementState.DISABLED);

		if (btnFgNormal.a > 0.1f)
		{
			ButtonFgNormal = btnFgNormal;
		}
		if (btnBgNormal.a > 0.25f)
		{
			ButtonBgNormal = btnBgNormal;
		}
		if (btnFgSel.a > 0.1f)
		{
			ButtonFgHighlighted = btnFgSel;
		}
		if (btnBgSel.a > 0.25f)
		{
			ButtonBgHighlighted = btnBgSel;
		}
		else if (fgSelected.a > 0.25f)
		{
			ButtonBgHighlighted = fgSelected;
		}
		if (btnFgRoll.a > 0.1f)
		{
			ButtonFgRollover = btnFgRoll;
		}
		if (btnBgRoll.a > 0.25f)
		{
			ButtonBgRollover = btnBgRoll;
		}
		if (btnFgPress.a > 0.1f)
		{
			ButtonFgPressed = btnFgPress;
		}
		if (btnBgPress.a > 0.25f)
		{
			ButtonBgPressed = btnBgPress;
		}
		if (btnFgDis.a > 0.1f)
		{
			ButtonFgDisabled = btnFgDis;
		}
		else if (fgDisabled.a > 0.1f)
		{
			ButtonFgDisabled = fgDisabled;
		}
		if (btnBgDis.a > 0.15f)
		{
			ButtonBgDisabled = btnBgDis;
		}

		// Ensure readable contrast between highlighted background and foreground.
		if (ColorDistance(ButtonFgHighlighted, ButtonBgHighlighted) < 0.35f)
		{
			ButtonFgHighlighted = Luminance(ButtonBgHighlighted) > 0.45f
				? new Color(0.04f, 0.045f, 0.055f, 1f)
				: SoftWhite;
		}
		if (ColorDistance(ButtonFgPressed, ButtonBgPressed) < 0.35f)
		{
			ButtonFgPressed = Luminance(ButtonBgPressed) > 0.45f
				? new Color(0.04f, 0.045f, 0.055f, 1f)
				: SoftWhite;
		}

		_cachedFromManager = true;
	}

	public static Font GetMenuFont(string sampleText = null)
	{
		RefreshFromScene();

		var language = TextTranslation.Language.ENGLISH;
		try
		{
			var translation = TextTranslation.Get();
			if (translation != null)
			{
				language = translation.GetLanguage();
			}
		}
		catch
		{
			// Ignore before TextTranslation initializes.
		}

		if (ContainsHangul(sampleText))
		{
			return TryGetFontForLanguage(TextTranslation.Language.KOREAN, true)
				?? _cachedKrFont
				?? TryGetFontForLanguage(TextTranslation.Language.KOREAN, false)
				?? GetOrCreateOsKrFont()
				?? GetOrCreateOsCjkFont()
				?? _cachedCnFont
				?? _cachedLatinFont;
		}
		if (ContainsKana(sampleText))
		{
			return TryGetFontForLanguage(TextTranslation.Language.JAPANESE, true)
				?? _cachedJpFont
				?? TryGetFontForLanguage(TextTranslation.Language.JAPANESE, false)
				?? GetOrCreateOsJpFont()
				?? GetOrCreateOsCjkFont()
				?? _cachedCnFont
				?? _cachedLatinFont;
		}
		if (ContainsCjk(sampleText))
		{
			if (language == TextTranslation.Language.JAPANESE)
			{
				var jpFont = TryGetFontForLanguage(TextTranslation.Language.JAPANESE, true)
					?? _cachedJpFont
					?? TryGetFontForLanguage(TextTranslation.Language.JAPANESE, false);
				if (jpFont != null)
				{
					return jpFont;
				}
			}
			if (language == TextTranslation.Language.KOREAN)
			{
				var krFont = TryGetFontForLanguage(TextTranslation.Language.KOREAN, true)
					?? _cachedKrFont
					?? TryGetFontForLanguage(TextTranslation.Language.KOREAN, false);
				if (krFont != null)
				{
					return krFont;
				}
			}
			return TryGetFontForLanguage(TextTranslation.Language.CHINESE_SIMPLE, true)
				?? TryGetFontForLanguage(TextTranslation.Language.CHINESE_SIMPLE, false)
				?? _cachedCnFont
				?? GetOrCreateOsCjkFont()
				?? _cachedLatinFont;
		}
		if (ContainsCyrillic(sampleText))
		{
			return TryGetFontForLanguage(TextTranslation.Language.RUSSIAN, true)
				?? _cachedRuFont
				?? TryGetFontForLanguage(TextTranslation.Language.RUSSIAN, false)
				?? _cachedLatinFont;
		}

		switch (language)
		{
			case TextTranslation.Language.CHINESE_SIMPLE:
				return TryGetTranslationFont(true) ?? _cachedCnFont ?? GetOrCreateOsCjkFont() ?? _cachedLatinFont;
			case TextTranslation.Language.JAPANESE:
				return _cachedJpFont ?? TryGetTranslationFont(true) ?? GetOrCreateOsJpFont() ?? _cachedCnFont ?? GetOrCreateOsCjkFont() ?? _cachedLatinFont;
			case TextTranslation.Language.KOREAN:
				return _cachedKrFont ?? TryGetTranslationFont(true) ?? GetOrCreateOsKrFont() ?? GetOrCreateOsCjkFont() ?? _cachedCnFont ?? _cachedLatinFont;
			case TextTranslation.Language.RUSSIAN:
			case TextTranslation.Language.POLISH:
				return _cachedRuFont ?? TryGetTranslationFont(false) ?? _cachedLatinFont;
			case TextTranslation.Language.TURKISH:
				return TryGetTranslationFont(true) ?? TryGetTranslationFont(false) ?? _cachedLatinFont;
		}

		try
		{
			var style = Locator.GetUIStyleManager();
			if (style != null)
			{
				var menuFont = style.GetMenuFont();
				if (menuFont != null)
				{
					return menuFont;
				}
			}
		}
		catch
		{
			// Fallback below.
		}

		return _cachedLatinFont
			?? TryGetTranslationFont(false)
			?? TryGetTranslationFont(true)
			?? GetOrCreateOsCjkFont();
	}

	private static Font TryGetTranslationFont(bool dynamicFont)
	{
		try
		{
			return TextTranslation.GetFont(dynamicFont);
		}
		catch
		{
			return null;
		}
	}

	private static Font TryGetFontForLanguage(TextTranslation.Language lang, bool dynamicFont)
	{
		try
		{
			var translation = TextTranslation.Get();
			if (translation == null)
			{
				return null;
			}

			var index = (int)lang;
			var fonts = dynamicFont ? translation.m_dynamicFonts : translation.m_fonts;
			if (fonts == null || index < 0 || index >= fonts.Length)
			{
				return null;
			}

			return fonts[index];
		}
		catch
		{
			return null;
		}
	}

	private static Font GetOrCreateOsCjkFont()
	{
		if (_cachedOsCjkFont != null)
		{
			return _cachedOsCjkFont;
		}

		try
		{
			_cachedOsCjkFont = Font.CreateDynamicFontFromOSFont(CjkFallbackFonts, 22);
		}
		catch
		{
			_cachedOsCjkFont = null;
		}
		return _cachedOsCjkFont;
	}

	private static Font GetOrCreateOsKrFont()
	{
		if (_cachedOsKrFont != null)
		{
			return _cachedOsKrFont;
		}

		try
		{
			_cachedOsKrFont = Font.CreateDynamicFontFromOSFont(KrFallbackFonts, 22);
		}
		catch
		{
			_cachedOsKrFont = null;
		}
		return _cachedOsKrFont;
	}

	private static Font GetOrCreateOsJpFont()
	{
		if (_cachedOsJpFont != null)
		{
			return _cachedOsJpFont;
		}

		try
		{
			_cachedOsJpFont = Font.CreateDynamicFontFromOSFont(JpFallbackFonts, 22);
		}
		catch
		{
			_cachedOsJpFont = null;
		}
		return _cachedOsJpFont;
	}

	public static bool ContainsCjk(string text)
	{
		if (string.IsNullOrEmpty(text))
		{
			return false;
		}

		for (var i = 0; i < text.Length; i++)
		{
			var c = text[i];
			if ((c >= 0x2E80 && c <= 0x9FFF)
				|| (c >= 0xAC00 && c <= 0xD7A3)
				|| (c >= 0x1100 && c <= 0x11FF)
				|| (c >= 0x3130 && c <= 0x318F)
				|| (c >= 0xF900 && c <= 0xFAFF)
				|| (c >= 0xFF00 && c <= 0xFFEF))
			{
				return true;
			}
		}
		return false;
	}

	public static bool ContainsHangul(string text)
	{
		if (string.IsNullOrEmpty(text)) return false;
		for (var i = 0; i < text.Length; i++)
		{
			var c = text[i];
			if ((c >= 0xAC00 && c <= 0xD7A3) || (c >= 0x1100 && c <= 0x11FF) || (c >= 0x3130 && c <= 0x318F))
			{
				return true;
			}
		}
		return false;
	}

	public static bool ContainsKana(string text)
	{
		if (string.IsNullOrEmpty(text)) return false;
		for (var i = 0; i < text.Length; i++)
		{
			var c = text[i];
			if (c >= 0x3040 && c <= 0x30FF)
			{
				return true;
			}
		}
		return false;
	}

	public static bool ContainsCyrillic(string text)
	{
		if (string.IsNullOrEmpty(text)) return false;
		for (var i = 0; i < text.Length; i++)
		{
			var c = text[i];
			if (c >= 0x0400 && c <= 0x04FF)
			{
				return true;
			}
		}
		return false;
	}

	private static float Luminance(Color c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;

	private static float ColorDistance(Color a, Color b) =>
		Mathf.Abs(Luminance(a) - Luminance(b));

	// Null-safe vanilla MenuAudioController helpers.
	public static void PlayFocus()
	{
		try { Locator.GetMenuAudioController()?.PlayButtonFocus(); } catch { }
	}

	public static void PlayToggle()
	{
		try { Locator.GetMenuAudioController()?.PlayOptionToggle(); } catch { }
	}

	public static void PlaySlider()
	{
		try { Locator.GetMenuAudioController()?.PlaySliderIncrement(); } catch { }
	}

	public static void PlayOpenMenu()
	{
		try { Locator.GetMenuAudioController()?.PlayOpenPauseMenu(); } catch { }
	}

	public static void PlayCloseMenu()
	{
		try { Locator.GetMenuAudioController()?.PlayClosePauseMenu(); } catch { }
	}

	public static void PlayReset()
	{
		try { Locator.GetMenuAudioController()?.PlayResetDefaults(); } catch { }
	}

	public static void PlayNegative()
	{
		try { Locator.GetMenuAudioController()?.PlayNegativeUISound(); } catch { }
	}

	public static bool HasCachedStyleManager => _cachedFromManager;
}
