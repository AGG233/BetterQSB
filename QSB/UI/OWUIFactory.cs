using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace QSB.UI;

/// <summary>
/// Keeps a uGUI <see cref="Text"/> synced with Outer Wilds language and font changes,
/// including dynamic CJK fallback when a Latin UI displays CJK player names or notes.
/// </summary>
internal sealed class OWUILocalizedText : MonoBehaviour
{
	public Text Target;
	public bool MatchTranslationSpacing = true;

	private void OnEnable()
	{
		try
		{
			var tt = TextTranslation.Get();
			if (tt != null)
			{
				tt.OnLanguageChanged -= RefreshFont;
				tt.OnLanguageChanged += RefreshFont;
			}
		}
		catch
		{
			// Ignore before TextTranslation initializes.
		}
		RefreshFont();
	}

	private void OnDisable()
	{
		try
		{
			var tt = TextTranslation.Get();
			if (tt != null)
			{
				tt.OnLanguageChanged -= RefreshFont;
			}
		}
		catch
		{
		}
	}

	public void RefreshFont()
	{
		if (Target == null)
		{
			Target = GetComponent<Text>();
		}
		if (Target == null)
		{
			return;
		}

		var font = OWUITheme.GetMenuFont(Target.text);
		if (font != null)
		{
			Target.font = font;
		}
		if (MatchTranslationSpacing)
		{
			Target.lineSpacing = OWUITheme.LineSpacing;
		}
	}
}

/// <summary>
/// Mirrors Outer Wilds' <see cref="UIStyleApplier"/> visual states and
/// <see cref="MenuAudioController"/> audio feedback for runtime-constructed buttons.
/// </summary>
internal sealed class OWUIButtonVisual : MonoBehaviour,
	IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler,
	ISelectHandler, IDeselectHandler, ISubmitHandler, IPointerClickHandler
{
	public Button Button;
	public Image Background;
	public Image Border;
	public Image AccentBar;
	public Text Label;

	public bool Secondary;
	public bool ActiveState;
	public bool DangerState;
	public bool PlayToggleSoundOnClick;

	private bool _hovered;
	private bool _pressed;
	private bool _selected;
	private bool _lastInteractable = true;

	private void Awake()
	{
		if (Button == null)
		{
			Button = GetComponent<Button>();
		}
		_lastInteractable = Button == null || Button.interactable;
	}

	private void OnEnable()
	{
		_hovered = false;
		_pressed = false;
		_selected = false;
		ApplyVisuals();
	}

	private void OnDisable()
	{
		_hovered = false;
		_pressed = false;
		_selected = false;
	}

	private void Update()
	{
		if (Button != null && Button.interactable != _lastInteractable)
		{
			_lastInteractable = Button.interactable;
			ApplyVisuals();
		}
	}

	public void SetActiveState(bool active, bool danger = false)
	{
		ActiveState = active;
		DangerState = danger;
		ApplyVisuals();
	}

	public void ApplyVisuals()
	{
		OWUITheme.RefreshFromScene();
		var interactable = Button == null || Button.interactable;

		Color bg;
		Color fg;
		Color border;

		if (!interactable)
		{
			bg = OWUITheme.ButtonBgDisabled;
			fg = OWUITheme.ButtonFgDisabled;
			border = OWUITheme.BorderSubtle;
		}
		else if (_pressed)
		{
			bg = DangerState ? new Color(0.68f, 0.22f, 0.18f, 1f) : OWUITheme.ButtonBgPressed;
			fg = DangerState ? Color.white : OWUITheme.ButtonFgPressed;
			border = DangerState ? OWUITheme.AlertRed : OWUITheme.BorderHighlight;
		}
		else if (DangerState)
		{
			bg = _hovered || _selected
				? new Color(0.84f, 0.28f, 0.24f, 1f)
				: new Color(0.42f, 0.13f, 0.12f, 0.95f);
			fg = Color.white;
			border = OWUITheme.AlertRed;
		}
		else if (ActiveState)
		{
			bg = _hovered || _selected
				? OWUITheme.ButtonBgHighlighted
				: new Color(0.24f, 0.14f, 0.06f, 0.96f);
			fg = _hovered || _selected ? OWUITheme.ButtonFgHighlighted : OWUITheme.WarmGold;
			border = OWUITheme.PrimaryAmber;
		}
		else if (_selected)
		{
			bg = OWUITheme.ButtonBgHighlighted;
			fg = OWUITheme.ButtonFgHighlighted;
			border = OWUITheme.BorderHighlight;
		}
		else if (_hovered)
		{
			bg = OWUITheme.ButtonBgRollover;
			fg = OWUITheme.ButtonFgRollover;
			border = OWUITheme.PrimaryAmber;
		}
		else
		{
			bg = Secondary ? OWUITheme.PanelSecondaryBackground : OWUITheme.ButtonBgNormal;
			fg = OWUITheme.ButtonFgNormal;
			border = Secondary ? OWUITheme.BorderSubtle : OWUITheme.BorderNormal;
		}

		if (Background != null)
		{
			Background.color = bg;
		}
		if (Border != null)
		{
			Border.color = border;
		}
		if (Label != null)
		{
			Label.color = fg;
		}
		if (AccentBar != null)
		{
			AccentBar.enabled = ActiveState || _selected || _hovered || DangerState;
			AccentBar.color = DangerState
				? OWUITheme.AlertRed
				: (_selected ? fg : OWUITheme.PrimaryAmber);
		}
	}

	public void OnPointerEnter(PointerEventData eventData)
	{
		if (Button != null && !Button.interactable) return;
		_hovered = true;
		OWUITheme.PlayFocus();
		ApplyVisuals();
	}

	public void OnPointerExit(PointerEventData eventData)
	{
		_hovered = false;
		_pressed = false;
		ApplyVisuals();
	}

	public void OnPointerDown(PointerEventData eventData)
	{
		if (Button != null && !Button.interactable) return;
		_pressed = true;
		ApplyVisuals();
	}

	public void OnPointerUp(PointerEventData eventData)
	{
		_pressed = false;
		ApplyVisuals();
	}

	public void OnSelect(BaseEventData eventData)
	{
		if (Button != null && !Button.interactable) return;
		_selected = true;
		OWUITheme.PlayFocus();
		ApplyVisuals();
	}

	public void OnDeselect(BaseEventData eventData)
	{
		_selected = false;
		ApplyVisuals();
	}

	public void OnSubmit(BaseEventData eventData) => PlayClickAudio();

	public void OnPointerClick(PointerEventData eventData) => PlayClickAudio();

	private void PlayClickAudio()
	{
		if (Button != null && !Button.interactable) return;
		if (PlayToggleSoundOnClick)
		{
			OWUITheme.PlayToggle();
		}
		else
		{
			OWUITheme.PlayFocus();
		}
	}
}

/// <summary>
/// Highlights slider track/handle on focus/hover and plays vanilla slider ticks.
/// </summary>
internal sealed class OWUISliderVisual : MonoBehaviour,
	ISelectHandler, IDeselectHandler, IPointerEnterHandler, IPointerExitHandler
{
	public Image Fill;
	public Image Handle;
	public Image Border;

	private bool _hovered;
	private bool _selected;
	private float _lastAudioTime;

	private void OnEnable()
	{
		_hovered = false;
		_selected = false;
		ApplyVisuals();
	}

	public void NotifyValueChanged()
	{
		var now = Time.unscaledTime;
		if (now - _lastAudioTime >= 0.05f)
		{
			_lastAudioTime = now;
			OWUITheme.PlaySlider();
		}
	}

	public void ApplyVisuals()
	{
		var active = _hovered || _selected;
		if (Fill != null)
		{
			Fill.color = active ? OWUITheme.PrimaryAmber : new Color(0.76f, 0.44f, 0.16f, 0.92f);
		}
		if (Handle != null)
		{
			Handle.color = active ? OWUITheme.WarmGold : OWUITheme.SoftWhite;
		}
		if (Border != null)
		{
			Border.color = active ? OWUITheme.BorderHighlight : OWUITheme.BorderSubtle;
		}
	}

	public void OnPointerEnter(PointerEventData eventData)
	{
		_hovered = true;
		OWUITheme.PlayFocus();
		ApplyVisuals();
	}

	public void OnPointerExit(PointerEventData eventData)
	{
		_hovered = false;
		ApplyVisuals();
	}

	public void OnSelect(BaseEventData eventData)
	{
		_selected = true;
		OWUITheme.PlayFocus();
		ApplyVisuals();
	}

	public void OnDeselect(BaseEventData eventData)
	{
		_selected = false;
		ApplyVisuals();
	}
}

internal sealed class OWUIKeyBadge
{
	public GameObject Root;
	public Image IconImage;
	public GameObject FallbackRoot;
	public Text FallbackLabel;
	public LayoutElement Layout;

	private float _height;
	private Key _currentKey;

	internal void Init(float height, Key key)
	{
		_height = height;
		_currentKey = Key.None;
		SetKey(key);
	}

	public void SetKey(Key key)
	{
		if (key == _currentKey && (IconImage.gameObject.activeSelf || FallbackRoot.activeSelf))
		{
			return;
		}

		_currentKey = key;
		if (OWUIKeyIcons.TryGetKeySprite(key, out var sprite))
		{
			FallbackRoot.SetActive(false);
			IconImage.gameObject.SetActive(true);
			IconImage.sprite = sprite;
			IconImage.preserveAspect = true;
			var aspect = sprite.rect.height > 0f ? sprite.rect.width / sprite.rect.height : 1f;
			var width = Mathf.Max(_height, _height * aspect);
			Layout.preferredHeight = _height;
			Layout.preferredWidth = width;
		}
		else
		{
			IconImage.gameObject.SetActive(false);
			FallbackRoot.SetActive(true);
			var text = OWUIKeyIcons.ShortKeyLabel(key);
			FallbackLabel.text = text;
			var width = Mathf.Max(_height + 4f, text.Length * (_height * 0.44f) + 12f);
			Layout.preferredHeight = _height;
			Layout.preferredWidth = width;
		}
	}

	public void SetTint(Color color)
	{
		if (IconImage != null) IconImage.color = color;
		if (FallbackLabel != null) FallbackLabel.color = color;
	}
}

internal sealed class OWUIScrollViewRefs
{
	public ScrollRect ScrollRect;
	public RectTransform Content;
	public RectTransform Viewport;
}

internal sealed class OWUIButtonRefs
{
	public Button Button;
	public Text Label;
	public OWUIButtonVisual Visual;
	public RectTransform Rect;
}

internal static class OWUIFactory
{
	public static GameObject CreateCanvas(string name, int sortingOrder, bool interactive, out CanvasGroup canvasGroup)
	{
		OWUITheme.RefreshFromScene();

		var go = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(CanvasGroup));
		var canvas = go.GetComponent<Canvas>();
		canvas.renderMode = RenderMode.ScreenSpaceOverlay;
		canvas.sortingOrder = sortingOrder;
		canvas.pixelPerfect = false;

		var scaler = go.GetComponent<CanvasScaler>();
		scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
		scaler.referenceResolution = new Vector2(1920f, 1080f);
		scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
		scaler.matchWidthOrHeight = 0.5f;

		canvasGroup = go.GetComponent<CanvasGroup>();
		canvasGroup.blocksRaycasts = interactive;
		canvasGroup.interactable = interactive;

		if (interactive)
		{
			go.AddComponent<GraphicRaycaster>();
		}

		return go;
	}

	public static GameObject EnsureFallbackEventSystemIfMissing()
	{
		if (EventSystem.current != null)
		{
			return null;
		}

		var es = new GameObject("QSB_FallbackEventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
		return es;
	}

	public static RectTransform CreateRect(string name, Transform parent)
	{
		var go = new GameObject(name, typeof(RectTransform));
		var rect = go.GetComponent<RectTransform>();
		rect.SetParent(parent, false);
		rect.localScale = Vector3.one;
		rect.localRotation = Quaternion.identity;
		return rect;
	}

	public static void Stretch(RectTransform rect, float padding = 0f)
	{
		rect.anchorMin = Vector2.zero;
		rect.anchorMax = Vector2.one;
		rect.offsetMin = new Vector2(padding, padding);
		rect.offsetMax = new Vector2(-padding, -padding);
	}

	public static Image CreateBackdropBlocker(Transform parent, Color? color = null)
	{
		var rect = CreateRect("Blocker", parent);
		Stretch(rect);
		var img = rect.gameObject.AddComponent<Image>();
		img.sprite = OWUIKeyIcons.SolidSprite;
		img.color = color ?? OWUITheme.PopupBlocker;
		img.raycastTarget = true;
		return img;
	}

	public static RectTransform CreateFramedPanel(Transform parent, string name, Color bgColor, Color borderColor, bool thickBorder, out Image fillImage, out Image borderImage)
	{
		var panel = CreateRect(name, parent);

		fillImage = panel.gameObject.AddComponent<Image>();
		fillImage.sprite = OWUIKeyIcons.SolidSprite;
		fillImage.color = bgColor;
		fillImage.type = Image.Type.Simple;

		var borderRect = CreateRect("Border", panel);
		Stretch(borderRect);
		var borderLayout = borderRect.gameObject.AddComponent<LayoutElement>();
		borderLayout.ignoreLayout = true;
		borderImage = borderRect.gameObject.AddComponent<Image>();
		borderImage.sprite = thickBorder ? OWUIKeyIcons.Border2PxSprite : OWUIKeyIcons.Border1PxSprite;
		borderImage.type = Image.Type.Sliced;
		borderImage.color = borderColor;
		borderImage.raycastTarget = false;

		return panel;
	}

	public static Text CreateText(
		Transform parent,
		string name,
		string content,
		int fontSize,
		Color color,
		TextAnchor alignment = TextAnchor.MiddleLeft,
		FontStyle style = FontStyle.Normal,
		bool wrap = false,
		bool raycastTarget = false)
	{
		var rect = CreateRect(name, parent);
		var text = rect.gameObject.AddComponent<Text>();
		text.text = content ?? "";
		text.fontSize = fontSize;
		text.color = color;
		text.alignment = alignment;
		text.fontStyle = style;
		text.supportRichText = false;
		text.horizontalOverflow = wrap ? HorizontalWrapMode.Wrap : HorizontalWrapMode.Overflow;
		text.verticalOverflow = VerticalWrapMode.Overflow;
		text.raycastTarget = raycastTarget;

		var loc = rect.gameObject.AddComponent<OWUILocalizedText>();
		loc.Target = text;
		loc.RefreshFont();

		return text;
	}

	public static void RefreshTextFont(Text text)
	{
		if (text == null) return;
		var loc = text.GetComponent<OWUILocalizedText>();
		if (loc != null)
		{
			loc.RefreshFont();
		}
		else
		{
			var font = OWUITheme.GetMenuFont(text.text);
			if (font != null) text.font = font;
		}
	}

	public static Image CreateDivider(Transform parent, Color color, float height = 1.5f)
	{
		var rect = CreateRect("Divider", parent);
		var layout = rect.gameObject.AddComponent<LayoutElement>();
		layout.minHeight = height;
		layout.preferredHeight = height;
		layout.flexibleWidth = 1f;

		var img = rect.gameObject.AddComponent<Image>();
		img.sprite = OWUIKeyIcons.SolidSprite;
		img.color = color;
		img.raycastTarget = false;
		return img;
	}

	public static OWUIKeyBadge CreateKeyBadge(Transform parent, Key key, float height = 26f)
	{
		var root = CreateRect("KeyBadge", parent);
		var layout = root.gameObject.AddComponent<LayoutElement>();
		layout.preferredHeight = height;
		layout.preferredWidth = height;
		layout.minHeight = height;

		var iconRect = CreateRect("Icon", root);
		Stretch(iconRect);
		var iconImage = iconRect.gameObject.AddComponent<Image>();
		iconImage.preserveAspect = true;
		iconImage.raycastTarget = false;

		var fbRect = CreateFramedPanel(root, "Badge", new Color(0.08f, 0.09f, 0.11f, 0.96f), OWUITheme.BorderNormal, false, out var fbFill, out var fbBorder);
		Stretch(fbRect, 1f);
		fbFill.raycastTarget = false;
		var fbLabel = CreateText(fbRect, "KeyText", "", Mathf.RoundToInt(height * 0.56f), OWUITheme.SoftWhite, TextAnchor.MiddleCenter, FontStyle.Bold);
		Stretch(fbLabel.rectTransform, 2f);

		var badge = new OWUIKeyBadge
		{
			Root = root.gameObject,
			IconImage = iconImage,
			FallbackRoot = fbRect.gameObject,
			FallbackLabel = fbLabel,
			Layout = layout
		};
		badge.Init(height, key);
		return badge;
	}

	public static OWUIButtonRefs CreateButton(
		Transform parent,
		string name,
		string labelText,
		UnityAction onClick,
		int fontSize = 20,
		bool secondary = false,
		bool playToggleSound = false,
		TextAnchor alignment = TextAnchor.MiddleCenter,
		bool wrap = false,
		bool showAccentBar = true)
	{
		var rect = CreateFramedPanel(parent, name, OWUITheme.ButtonBgNormal, OWUITheme.BorderNormal, false, out var bg, out var border);

		var button = rect.gameObject.AddComponent<Button>();
		button.transition = Selectable.Transition.None;
		button.targetGraphic = bg;
		if (onClick != null)
		{
			button.onClick.AddListener(onClick);
		}

		Image accent = null;
		if (showAccentBar)
		{
			var barRect = CreateRect("AccentBar", rect);
			var barLayout = barRect.gameObject.AddComponent<LayoutElement>();
			barLayout.ignoreLayout = true;
			barRect.anchorMin = new Vector2(0f, 0f);
			barRect.anchorMax = new Vector2(0f, 1f);
			barRect.pivot = new Vector2(0f, 0.5f);
			barRect.sizeDelta = new Vector2(4f, 0f);
			barRect.anchoredPosition = Vector2.zero;
			accent = barRect.gameObject.AddComponent<Image>();
			accent.sprite = OWUIKeyIcons.SolidSprite;
			accent.color = OWUITheme.PrimaryAmber;
			accent.raycastTarget = false;
			accent.enabled = false;
		}

		var label = CreateText(rect, "Label", labelText, fontSize, OWUITheme.ButtonFgNormal, alignment, FontStyle.Normal, wrap);
		var padLeft = alignment == TextAnchor.MiddleCenter ? 12f : 16f;
		label.rectTransform.anchorMin = Vector2.zero;
		label.rectTransform.anchorMax = Vector2.one;
		label.rectTransform.offsetMin = new Vector2(padLeft, 4f);
		label.rectTransform.offsetMax = new Vector2(-12f, -4f);

		var visual = rect.gameObject.AddComponent<OWUIButtonVisual>();
		visual.Button = button;
		visual.Background = bg;
		visual.Border = border;
		visual.AccentBar = accent;
		visual.Label = label;
		visual.Secondary = secondary;
		visual.PlayToggleSoundOnClick = playToggleSound;
		visual.ApplyVisuals();

		return new OWUIButtonRefs
		{
			Button = button,
			Label = label,
			Visual = visual,
			Rect = rect
		};
	}

	public static Slider CreateSlider(Transform parent, string name, float min, float max, float value, UnityAction<float> onChanged)
	{
		var root = CreateRect(name, parent);
		var bgImage = root.gameObject.AddComponent<Image>();
		bgImage.sprite = OWUIKeyIcons.SolidSprite;
		bgImage.color = new Color(0.06f, 0.07f, 0.09f, 0.95f);

		var borderRect = CreateRect("Border", root);
		Stretch(borderRect);
		var border = borderRect.gameObject.AddComponent<Image>();
		border.sprite = OWUIKeyIcons.Border1PxSprite;
		border.type = Image.Type.Sliced;
		border.color = OWUITheme.BorderSubtle;
		border.raycastTarget = false;

		var fillArea = CreateRect("Fill Area", root);
		Stretch(fillArea, 3f);

		var fillRect = CreateRect("Fill", fillArea);
		fillRect.anchorMin = Vector2.zero;
		fillRect.anchorMax = Vector2.one;
		fillRect.sizeDelta = Vector2.zero;
		var fillImage = fillRect.gameObject.AddComponent<Image>();
		fillImage.sprite = OWUIKeyIcons.SolidSprite;
		fillImage.color = OWUITheme.PrimaryAmber;
		fillImage.raycastTarget = false;

		var handleArea = CreateRect("Handle Slide Area", root);
		handleArea.anchorMin = Vector2.zero;
		handleArea.anchorMax = Vector2.one;
		handleArea.offsetMin = new Vector2(8f, 0f);
		handleArea.offsetMax = new Vector2(-8f, 0f);

		var handleRect = CreateRect("Handle", handleArea);
		handleRect.sizeDelta = new Vector2(12f, 26f);
		var handleImage = handleRect.gameObject.AddComponent<Image>();
		handleImage.sprite = OWUIKeyIcons.SolidSprite;
		handleImage.color = OWUITheme.SoftWhite;

		var slider = root.gameObject.AddComponent<Slider>();
		slider.transition = Selectable.Transition.None;
		slider.fillRect = fillRect;
		slider.handleRect = handleRect;
		slider.targetGraphic = handleImage;
		slider.direction = Slider.Direction.LeftToRight;
		slider.minValue = min;
		slider.maxValue = max;
		slider.SetValueWithoutNotify(value);

		var visual = root.gameObject.AddComponent<OWUISliderVisual>();
		visual.Fill = fillImage;
		visual.Handle = handleImage;
		visual.Border = border;
		visual.ApplyVisuals();

		slider.onValueChanged.AddListener(v =>
		{
			visual.NotifyValueChanged();
			onChanged?.Invoke(v);
		});

		return slider;
	}

	public static OWUIScrollViewRefs CreateScrollView(Transform parent, string name, float spacing = 6f, RectOffset padding = null)
	{
		var root = CreateRect(name, parent);
		var scroll = root.gameObject.AddComponent<ScrollRect>();
		scroll.horizontal = false;
		scroll.vertical = true;
		scroll.movementType = ScrollRect.MovementType.Clamped;
		scroll.scrollSensitivity = 36f;

		const float scrollbarWidth = 10f;

		var viewport = CreateRect("Viewport", root);
		viewport.anchorMin = Vector2.zero;
		viewport.anchorMax = Vector2.one;
		viewport.offsetMin = Vector2.zero;
		viewport.offsetMax = new Vector2(-(scrollbarWidth + 6f), 0f);
		viewport.gameObject.AddComponent<RectMask2D>();
		var vpImg = viewport.gameObject.AddComponent<Image>();
		vpImg.sprite = OWUIKeyIcons.SolidSprite;
		vpImg.color = new Color(0f, 0f, 0f, 0.01f);

		var content = CreateRect("Content", viewport);
		content.anchorMin = new Vector2(0f, 1f);
		content.anchorMax = new Vector2(1f, 1f);
		content.pivot = new Vector2(0.5f, 1f);
		content.anchoredPosition = Vector2.zero;
		content.sizeDelta = new Vector2(0f, 0f);

		var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
		layout.spacing = spacing;
		layout.padding = padding ?? new RectOffset(0, 0, 0, 0);
		layout.childAlignment = TextAnchor.UpperLeft;
		layout.childControlWidth = true;
		layout.childControlHeight = true;
		layout.childForceExpandWidth = true;
		layout.childForceExpandHeight = false;

		var fitter = content.gameObject.AddComponent<ContentSizeFitter>();
		fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
		fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

		var sbRect = CreateRect("Scrollbar", root);
		sbRect.anchorMin = new Vector2(1f, 0f);
		sbRect.anchorMax = new Vector2(1f, 1f);
		sbRect.pivot = new Vector2(1f, 0.5f);
		sbRect.sizeDelta = new Vector2(scrollbarWidth, 0f);
		sbRect.anchoredPosition = Vector2.zero;

		var track = sbRect.gameObject.AddComponent<Image>();
		track.sprite = OWUIKeyIcons.SolidSprite;
		track.color = new Color(0.08f, 0.09f, 0.11f, 0.85f);

		var slidingArea = CreateRect("Sliding Area", sbRect);
		Stretch(slidingArea, 1f);

		var handleRect = CreateRect("Handle", slidingArea);
		handleRect.sizeDelta = Vector2.zero;
		var handle = handleRect.gameObject.AddComponent<Image>();
		handle.sprite = OWUIKeyIcons.SolidSprite;
		handle.color = OWUITheme.BorderNormal;

		var scrollbar = sbRect.gameObject.AddComponent<Scrollbar>();
		scrollbar.transition = Selectable.Transition.None;
		scrollbar.handleRect = handleRect;
		scrollbar.targetGraphic = handle;
		scrollbar.direction = Scrollbar.Direction.BottomToTop;

		scroll.viewport = viewport;
		scroll.content = content;
		scroll.verticalScrollbar = scrollbar;
		scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport;
		scroll.verticalScrollbarSpacing = 6f;

		return new OWUIScrollViewRefs
		{
			ScrollRect = scroll,
			Content = content,
			Viewport = viewport
		};
	}

	public static InputField CreateInputField(Transform parent, string name, string placeholderText, int characterLimit, int fontSize = 20, bool multiline = true)
	{
		var rect = CreateFramedPanel(parent, name, OWUITheme.InputBackground, OWUITheme.BorderNormal, false, out var bg, out var border);

		var textComponent = CreateText(rect, "Text", "", fontSize, OWUITheme.SoftWhite,
			multiline ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft, FontStyle.Normal, wrap: true, raycastTarget: true);
		textComponent.rectTransform.anchorMin = Vector2.zero;
		textComponent.rectTransform.anchorMax = Vector2.one;
		textComponent.rectTransform.offsetMin = new Vector2(14f, 12f);
		textComponent.rectTransform.offsetMax = new Vector2(-14f, -12f);
		textComponent.verticalOverflow = VerticalWrapMode.Truncate;

		var placeholder = CreateText(rect, "Placeholder", placeholderText, fontSize, OWUITheme.MutedText,
			multiline ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft, FontStyle.Italic, wrap: true);
		placeholder.rectTransform.anchorMin = Vector2.zero;
		placeholder.rectTransform.anchorMax = Vector2.one;
		placeholder.rectTransform.offsetMin = new Vector2(14f, 12f);
		placeholder.rectTransform.offsetMax = new Vector2(-14f, -12f);

		var field = rect.gameObject.AddComponent<InputField>();
		field.transition = Selectable.Transition.None;
		field.targetGraphic = bg;
		field.textComponent = textComponent;
		field.placeholder = placeholder;
		field.characterLimit = characterLimit;
		field.lineType = multiline ? InputField.LineType.MultiLineNewline : InputField.LineType.SingleLine;
		field.caretColor = OWUITheme.WarmGold;
		field.customCaretColor = true;
		field.selectionColor = OWUITheme.SelectionTint;
		field.caretWidth = 2;

		return field;
	}

	public static void BindVerticalNavigation(IList<Selectable> items)
	{
		if (items == null || items.Count == 0)
		{
			return;
		}

		var active = new List<Selectable>(items.Count);
		for (var i = 0; i < items.Count; i++)
		{
			if (items[i] != null && items[i].gameObject.activeInHierarchy && items[i].interactable)
			{
				active.Add(items[i]);
			}
		}

		for (var i = 0; i < active.Count; i++)
		{
			var nav = active[i].navigation;
			nav.mode = Navigation.Mode.Explicit;
			nav.selectOnUp = active[(i - 1 + active.Count) % active.Count];
			nav.selectOnDown = active[(i + 1) % active.Count];
			active[i].navigation = nav;
		}
	}

	public static void SelectFirst(Selectable target)
	{
		if (target == null || !target.gameObject.activeInHierarchy)
		{
			return;
		}

		try
		{
			var module = Locator.GetMenuInputModule();
			if (module != null)
			{
				module.SelectOnNextUpdate(target);
				return;
			}
		}
		catch
		{
		}

		if (EventSystem.current != null)
		{
			EventSystem.current.SetSelectedGameObject(target.gameObject);
		}
	}
}
