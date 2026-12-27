using System.Reflection;
using QSB.Companion;
using QSB.Inputs;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace QSB.UI;

/// <summary>
/// Native Outer Wilds key rebinding row cloned from vanilla <c>UIElement-Pause</c>.
/// Preserves the exact vanilla layout, <see cref="UIStyleApplier"/> states, bottom tooltip bar,
/// <see cref="ButtonPromptLibrary"/> keycap textures, audio feedback, and InputMode.Rebinding flow,
/// while routing storage and conflict/chord rules through <see cref="CompanionKeys"/>.
/// </summary>
[RequireComponent(typeof(Selectable))]
internal class QSBKeyRebindingElement : MenuOption,
	ISubmitHandler, IMoveHandler, ICancelHandler
{
	private enum RebindElementState
	{
		Standby,
		Selected,
		Rebinding
	}

	private static readonly BindingFlags MemberFlags =
		BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

	private int _actionIndex;
	public int ActionIndex => _actionIndex;
	public bool IsCompanionOnly => CompanionKeys.Actions[_actionIndex].CompanionOnly;
	private SettingsMenuView _settingsView;

	private Button _labelButton;
	private Button _controlButton;
	private float _referenceButtonImageHeight = 40f;

	private GameObject _keyboardMouseBindingBlockObj;
	private GameObject _keyboardMouseBindingImage1Obj;
	private Image _keyboardMouseBindingImage1;
	private LayoutElement _keyboardMouseBindingImage1Layout;
	private Text _fallbackKeyText;

	private Selectable _rowSelectable;
	private UIStyleApplier _controlButtonStyleApplier;
	private InputEventListener _controlButtonEventListener;

	private RebindElementState _currentState = RebindElementState.Standby;
	private int _rebindEnteredFrame;
	private float _rebindEnteredTime;
	private string _transientStatusTooltip;
	private float _transientTooltipUntil;

	public static QSBKeyRebindingElement CreateFromTemplate(
		GameObject template,
		Transform parent,
		int actionIndex,
		SettingsMenuView settingsView,
		TooltipDisplay tooltipDisplay)
	{
		var clone = Instantiate(template, parent);
		clone.transform.localScale = Vector3.one;
		clone.transform.localPosition = Vector3.zero;
		clone.transform.localRotation = Quaternion.identity;
		clone.name = $"UIElement-QSBKey-{CompanionKeys.Actions[actionIndex].Id}";

		foreach (var loc in clone.GetComponentsInChildren<LocalizedText>(true))
		{
			DestroyImmediate(loc);
		}

		// Extract serialized references from the vanilla KeyRebindingElement before removing it.
		var origRebind = clone.GetComponent<KeyRebindingElement>();
		Text labelText = null;
		Button labelButton = null;
		Button controlButton = null;
		float refHeight = 40f;
		GameObject gamepadImg1Obj = null;
		GameObject gamepadImg2Obj = null;
		GameObject kbBlockObj = null;
		GameObject kbImg1Obj = null;
		GameObject kbImg2Obj = null;
		Image kbImg1 = null;

		if (origRebind != null)
		{
			labelText = GetField<Text>(origRebind, "_label");
			labelButton = GetField<Button>(origRebind, "_labelButton");
			controlButton = GetField<Button>(origRebind, "_controlButton");
			var h = GetField<float>(origRebind, "_referenceButtonImageHeight");
			if (h > 4f)
			{
				refHeight = h;
			}
			gamepadImg1Obj = GetField<GameObject>(origRebind, "_gamepadBindingImage1Obj");
			gamepadImg2Obj = GetField<GameObject>(origRebind, "_gamepadBindingImage2Obj");
			kbBlockObj = GetField<GameObject>(origRebind, "_keyboardMouseBindingBlockObj");
			kbImg1Obj = GetField<GameObject>(origRebind, "_keyboardMouseBindingImage1Obj");
			kbImg2Obj = GetField<GameObject>(origRebind, "_keyboardMouseBindingImage2Obj");
			kbImg1 = GetField<Image>(origRebind, "_keyboardMouseBindingImage1");
			DestroyImmediate(origRebind);
		}

		if (labelText == null)
		{
			labelText = labelButton != null
				? labelButton.GetComponentInChildren<Text>(true)
				: clone.GetComponentInChildren<Text>(true);
		}

		// Match OWML CreateRebinding layout widths so labels fit comfortably in both Controls & Mod Options tabs.
		var labelBlock = clone.transform.Find("HorizontalLayoutGroup/LabelBlock");
		if (labelBlock != null)
		{
			var labelLayout = labelBlock.GetComponent<LayoutElement>();
			if (labelLayout != null)
			{
				labelLayout.minWidth = 860f;
				labelLayout.preferredWidth = -1f;
			}
		}

		var controlBlock = clone.transform.Find("HorizontalLayoutGroup/ControlBlock");
		if (controlBlock != null)
		{
			var controlLayout = controlBlock.GetComponent<LayoutElement>();
			if (controlLayout != null)
			{
				controlLayout.flexibleWidth = 1f;
				controlLayout.preferredWidth = -1f;
			}
		}

		// Companion shortcuts are keyboard-only: hide gamepad icons and secondary keycap image.
		if (gamepadImg1Obj != null) gamepadImg1Obj.SetActive(false);
		if (gamepadImg2Obj != null) gamepadImg2Obj.SetActive(false);
		if (kbImg2Obj != null) kbImg2Obj.SetActive(false);
		if (kbBlockObj != null) kbBlockObj.SetActive(true);

		var elem = clone.AddComponent<QSBKeyRebindingElement>();
		elem._settingId = SettingsID.REBINDABLE_OPTION;
		elem._label = labelText;
		elem._labelButton = labelButton;
		elem._controlButton = controlButton;
		elem._referenceButtonImageHeight = refHeight;
		elem._keyboardMouseBindingBlockObj = kbBlockObj;
		elem._keyboardMouseBindingImage1Obj = kbImg1Obj;
		elem._keyboardMouseBindingImage1 = kbImg1;
		elem._actionIndex = actionIndex;
		elem._settingsView = settingsView;
		elem._tooltipTextType = UITextType.None;
		elem.SetTooltipDisplay(tooltipDisplay);
		elem.SetupInternal();
		return elem;
	}

	private void SetupInternal()
	{
		base.Initialize();
		_rowSelectable = GetSelectable();

		if (_keyboardMouseBindingImage1Obj != null)
		{
			_keyboardMouseBindingImage1Layout = _keyboardMouseBindingImage1Obj.GetComponent<LayoutElement>();
		}

		// Create a fallback text element inside the keyboard binding block for "Press any key..."
		// and keys without a dedicated ButtonPromptLibrary texture (e.g. CapsLock).
		var textHost = _keyboardMouseBindingBlockObj != null
			? _keyboardMouseBindingBlockObj.transform
			: (_controlButton != null ? _controlButton.transform : transform);
		var textGo = new GameObject("QSBKeyText", typeof(RectTransform), typeof(Text), typeof(LayoutElement));
		textGo.transform.SetParent(textHost, false);
		_fallbackKeyText = textGo.GetComponent<Text>();
		_fallbackKeyText.alignment = TextAnchor.MiddleCenter;
		_fallbackKeyText.horizontalOverflow = HorizontalWrapMode.Overflow;
		_fallbackKeyText.verticalOverflow = VerticalWrapMode.Overflow;
		_fallbackKeyText.fontSize = 24;
		_fallbackKeyText.raycastTarget = false;
		_fallbackKeyText.color = OWUITheme.SoftWhite;
		OWUIFactory.RefreshTextFont(_fallbackKeyText);
		var textLayout = textGo.GetComponent<LayoutElement>();
		textLayout.minHeight = _referenceButtonImageHeight;
		textLayout.flexibleWidth = 0f;
		textGo.SetActive(false);

		if (_labelButton != null)
		{
			_labelButton.onClick.AddListener(OnPointerUpInLabelButton);
		}

		if (_controlButton != null)
		{
			_controlButtonStyleApplier = _controlButton.GetComponent<UIStyleApplier>();
			if (_controlButtonStyleApplier != null)
			{
				_controlButtonStyleApplier.SetAutoInputStateChangesEnabled(false);
				_controlButtonStyleApplier.ChangeState(UIElementState.NORMAL);
			}

			_controlButtonEventListener = _controlButton.gameObject.GetAddComponent<InputEventListener>();
			_controlButtonEventListener.OnPointerEnterEvent += OnPointerEnterKeyBinderButton;
			_controlButtonEventListener.OnPointerExitEvent += OnPointerExitKeyBinderButton;
			_controlButtonEventListener.OnPointerUpEvent += OnPointerUpInKeyBinderButton;
		}

		CompanionKeys.BindingsChanged += RefreshDisplay;
		RefreshLanguageAndTooltip();
		RefreshDisplay();
	}

	public void RefreshLanguageAndTooltip()
	{
		var action = CompanionKeys.Actions[_actionIndex];
		var chinese = CompanionSession.Chinese;
		if (_label != null)
		{
			_label.text = chinese ? action.ChineseLabel : action.EnglishLabel;
			OWUIFactory.RefreshTextFont(_label);
		}

		_overrideTooltipText = chinese ? action.ChineseTooltip : action.EnglishTooltip;

		if (_currentState == RebindElementState.Rebinding)
		{
			RefreshDisplay();
		}
		else if (_isSelected)
		{
			DisplayTooltipText(false);
		}
	}

	public void RefreshDisplay()
	{
		if (this == null)
		{
			return;
		}

		if (_currentState == RebindElementState.Rebinding)
		{
			if (_keyboardMouseBindingImage1Obj != null)
			{
				_keyboardMouseBindingImage1Obj.SetActive(false);
			}
			if (_fallbackKeyText != null)
			{
				_fallbackKeyText.gameObject.SetActive(true);
				_fallbackKeyText.text = CompanionSession.Chinese ? "请按任意键…" : "Press any key…";
				_fallbackKeyText.color = OWUITheme.PrimaryAmber;
				OWUIFactory.RefreshTextFont(_fallbackKeyText);
			}
			return;
		}

		var key = CompanionKeys.GetAt(_actionIndex);
		if (_keyboardMouseBindingImage1 != null && OWUIKeyIcons.TryGetKeySprite(key, out var sprite))
		{
			if (_keyboardMouseBindingImage1Obj != null)
			{
				_keyboardMouseBindingImage1Obj.SetActive(true);
			}
			_keyboardMouseBindingImage1.sprite = sprite;
			_keyboardMouseBindingImage1.enabled = true;
			if (_keyboardMouseBindingImage1Layout != null && sprite.texture != null)
			{
				_keyboardMouseBindingImage1Layout.minHeight = ButtonPromptLibrary
					.AdjustButtonImageSize(sprite.texture, _referenceButtonImageHeight, reduceAxisImages: true).y;
			}
			if (_fallbackKeyText != null)
			{
				_fallbackKeyText.gameObject.SetActive(false);
			}
		}
		else
		{
			if (_keyboardMouseBindingImage1Obj != null)
			{
				_keyboardMouseBindingImage1Obj.SetActive(false);
			}
			if (_fallbackKeyText != null)
			{
				_fallbackKeyText.gameObject.SetActive(true);
				_fallbackKeyText.text = OWUIKeyIcons.ShortKeyLabel(key);
				_fallbackKeyText.color = OWUITheme.SoftWhite;
				OWUIFactory.RefreshTextFont(_fallbackKeyText);
			}
		}
	}

	public override void Update()
	{
		if (_currentState == RebindElementState.Rebinding)
		{
			UpdateRebindingCapture();
			return;
		}

		if (!string.IsNullOrEmpty(_transientStatusTooltip) && Time.realtimeSinceStartup >= _transientTooltipUntil)
		{
			_transientStatusTooltip = null;
			if (_isSelected)
			{
				DisplayTooltipText(false);
			}
		}

		if (string.IsNullOrEmpty(_transientStatusTooltip))
		{
			base.Update();
		}
	}

	private void UpdateRebindingCapture()
	{
		if (InputLibrary.cancel != null)
		{
			InputLibrary.cancel.BlockNextRelease();
		}
		if (InputLibrary.setDefaults != null)
		{
			InputLibrary.setDefaults.BlockNextRelease();
		}

		if (_fallbackKeyText != null)
		{
			var pulse = 0.65f + 0.35f * Mathf.Sin(Time.realtimeSinceStartup * 7f);
			var c = OWUITheme.PrimaryAmber;
			c.a = pulse;
			_fallbackKeyText.color = c;
		}

		// Allow Esc and Right Click to cancel immediately, even during the 0.12s bind debounce.
		if (Gamepad.current?.buttonEast.wasPressedThisFrame == true
			|| Mouse.current?.rightButton.wasPressedThisFrame == true)
		{
			CancelRebinding();
			return;
		}

		var keyboard = Keyboard.current;
		if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
		{
			CancelRebinding();
			return;
		}

		// Ignore the keypress / click that triggered rebinding so it isn't immediately bound.
		if (Time.frameCount <= _rebindEnteredFrame || Time.realtimeSinceStartup - _rebindEnteredTime < 0.12f)
		{
			return;
		}

		if (keyboard == null)
		{
			return;
		}

		var allKeys = keyboard.allKeys;
		for (var i = 0; i < allKeys.Count; i++)
		{
			var control = allKeys[i];
			if (control == null || !control.wasPressedThisFrame)
			{
				continue;
			}

			var pressed = control.keyCode;
			if (!IsBindableKey(pressed))
			{
				continue;
			}

			ApplyCandidateKey(pressed);
			return;
		}
	}

	private static bool IsBindableKey(Key key) => CompanionKeys.IsBindableKey(key);

	private void ApplyCandidateKey(Key pressed)
	{
		var result = CompanionKeys.TryRebind(_actionIndex, pressed, out var swappedWith);
		var chinese = CompanionSession.Chinese;

		switch (result)
		{
			case CompanionRebindResult.Applied:
				CompanionKeyStore.Save();
				Locator.GetMenuAudioController()?.PlayRebindKey();
				ExitRebindingState();
				ShowTransientTooltip(chinese
					? $"已绑定为 {OWUIKeyIcons.ShortKeyLabel(pressed)}。"
					: $"Bound to {OWUIKeyIcons.ShortKeyLabel(pressed)}.");
				break;

			case CompanionRebindResult.Swapped:
				CompanionKeyStore.Save();
				Locator.GetMenuAudioController()?.PlayRebindKey();
				ExitRebindingState();
				var other = CompanionKeys.Actions[swappedWith];
				if (other.CompanionOnly && !CompanionCode.Unlocked)
				{
					ShowTransientTooltip(chinese
						? $"已绑定为 {OWUIKeyIcons.ShortKeyLabel(pressed)}。"
						: $"Bound to {OWUIKeyIcons.ShortKeyLabel(pressed)}.");
				}
				else
				{
					var otherName = chinese ? other.ChineseLabel : other.EnglishLabel;
					ShowTransientTooltip(chinese
						? $"已绑定为 {OWUIKeyIcons.ShortKeyLabel(pressed)}，并与「{otherName}」互换按键。"
						: $"Bound to {OWUIKeyIcons.ShortKeyLabel(pressed)} and swapped with \"{otherName}\".");
				}
				break;

			case CompanionRebindResult.RejectedReservedChord:
				OWUITheme.PlayNegative();
				ExitRebindingState();
				ShowTransientTooltip(chinese
					? "该按键已被系统保留，无法绑定到此操作。"
					: "This key is reserved and cannot be bound to this action.");
				break;

			default:
				OWUITheme.PlayNegative();
				ExitRebindingState();
				break;
		}
	}

	private void ShowTransientTooltip(string message)
	{
		_transientStatusTooltip = message;
		_transientTooltipUntil = Time.realtimeSinceStartup + 3.5f;
		if (_menuTooltipDisplay != null)
		{
			_menuTooltipDisplay.SetTooltipText(message);
		}
	}

	private void EnterRebindingState()
	{
		if (_currentState == RebindElementState.Rebinding)
		{
			return;
		}

		_currentState = RebindElementState.Rebinding;
		_rebindEnteredFrame = Time.frameCount;
		_rebindEnteredTime = Time.realtimeSinceStartup;
		_transientStatusTooltip = null;

		OWInput.ChangeInputMode(InputMode.Rebinding);
		if (_settingsView != null)
		{
			_settingsView.EnableRaycastBlocker(true);
		}

		UpdateRebindingButtonColors();
		RefreshDisplay();

		if (_menuTooltipDisplay != null)
		{
			_menuTooltipDisplay.SetTooltipText(CompanionSession.Chinese
				? "请按下新的键盘按键（按 Esc 或右键取消）。"
				: "Press a new keyboard key (Esc or Right Click to cancel).");
		}
	}

	private void ExitRebindingState()
	{
		if (_currentState != RebindElementState.Rebinding)
		{
			return;
		}

		_currentState = RebindElementState.Selected;
		if (_settingsView != null)
		{
			_settingsView.EnableRaycastBlocker(false);
		}

		OWInput.RestorePreviousInputs();
		if (Locator.GetMenuInputModule() != null && _rowSelectable != null)
		{
			Locator.GetMenuInputModule().SelectOnNextUpdate(_rowSelectable);
		}

		UpdateRebindingButtonColors();
		RefreshDisplay();
	}

	public void CancelRebinding()
	{
		if (_currentState != RebindElementState.Rebinding)
		{
			return;
		}

		OWUITheme.PlayCloseMenu();
		ExitRebindingState();
		if (_isSelected)
		{
			DisplayTooltipText(false);
		}
	}

	public override void OnSelect(BaseEventData eventData)
	{
		base.OnSelect(eventData);
		if (_currentState == RebindElementState.Standby)
		{
			_currentState = RebindElementState.Selected;
		}
		UpdateRebindingButtonColors();
	}

	public override void OnDeselect(BaseEventData eventData)
	{
		base.OnDeselect(eventData);
		if (_currentState == RebindElementState.Selected)
		{
			if (eventData is PointerEventData pointer && pointer.pointerPressRaycast.gameObject != null
				&& pointer.pointerPressRaycast.gameObject.transform.IsChildOf(transform))
			{
				_selectable.Select();
				return;
			}

			_currentState = RebindElementState.Standby;
			_controlButtonStyleApplier?.ChangeState(UIElementState.NORMAL);
		}
	}

	public void OnMove(AxisEventData eventData)
	{
		if (_currentState == RebindElementState.Rebinding)
		{
			eventData.Use();
		}
	}

	public void OnCancel(BaseEventData eventData)
	{
		if (_currentState == RebindElementState.Rebinding)
		{
			eventData.Use();
			CancelRebinding();
			return;
		}

		_controlButtonStyleApplier?.ChangeState(UIElementState.NORMAL);
	}

	public void OnSubmit(BaseEventData eventData)
	{
		eventData.Use();
		if (_currentState == RebindElementState.Selected)
		{
			Locator.GetMenuAudioController()?.PlayOptionToggle();
			EnterRebindingState();
		}
	}

	private void OnPointerUpInLabelButton()
	{
		if (_currentState == RebindElementState.Standby)
		{
			_rowSelectable?.Select();
		}
		else if (_currentState == RebindElementState.Selected)
		{
			Locator.GetMenuAudioController()?.PlayOptionToggle();
			EnterRebindingState();
		}
	}

	private void OnPointerUpInKeyBinderButton(PointerEventData eventData, Selectable selectable)
	{
		if (_currentState == RebindElementState.Rebinding
			|| (eventData != null && eventData.button != PointerEventData.InputButton.Left))
		{
			return;
		}

		eventData.Use();
		_rowSelectable?.Select();
		_currentState = RebindElementState.Selected;
		Locator.GetMenuAudioController()?.PlayOptionToggle();
		EnterRebindingState();
	}

	private void OnPointerEnterKeyBinderButton(PointerEventData eventData, Selectable selectable)
	{
		if (_currentState != RebindElementState.Rebinding)
		{
			_controlButtonStyleApplier?.ChangeState(UIElementState.HIGHLIGHTED);
		}
	}

	private void OnPointerExitKeyBinderButton(PointerEventData eventData, Selectable selectable)
	{
		UpdateRebindingButtonColors();
	}

	private void UpdateRebindingButtonColors()
	{
		if (_controlButtonStyleApplier == null)
		{
			return;
		}

		_controlButtonStyleApplier.ChangeState(_currentState switch
		{
			RebindElementState.Rebinding => UIElementState.INTERMEDIATELY_HIGHLIGHTED,
			RebindElementState.Selected => UIElementState.HIGHLIGHTED,
			_ => UIElementState.NORMAL
		});
	}

	private void OnDisable()
	{
		if (_currentState == RebindElementState.Rebinding)
		{
			CancelRebinding();
		}
		else
		{
			_currentState = RebindElementState.Standby;
			_controlButtonStyleApplier?.ChangeState(UIElementState.NORMAL);
		}
	}

	private void OnDestroy()
	{
		if (_currentState == RebindElementState.Rebinding)
		{
			CancelRebinding();
		}

		CompanionKeys.BindingsChanged -= RefreshDisplay;
		if (_labelButton != null)
		{
			_labelButton.onClick.RemoveListener(OnPointerUpInLabelButton);
		}
		if (_controlButtonEventListener != null)
		{
			_controlButtonEventListener.OnPointerEnterEvent -= OnPointerEnterKeyBinderButton;
			_controlButtonEventListener.OnPointerExitEvent -= OnPointerExitKeyBinderButton;
			_controlButtonEventListener.OnPointerUpEvent -= OnPointerUpInKeyBinderButton;
		}
	}

	private static T GetField<T>(object target, string fieldName)
	{
		var type = target.GetType();
		while (type != null)
		{
			var field = type.GetField(fieldName, MemberFlags);
			if (field != null)
			{
				var val = field.GetValue(target);
				return val is T typed ? typed : default;
			}
			type = type.BaseType;
		}
		return default;
	}
}
