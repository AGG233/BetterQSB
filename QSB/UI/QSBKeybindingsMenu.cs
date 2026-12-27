using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using OWML.Common;
using QSB.Companion;
using QSB.HelmetRadio;
using QSB.Inputs;
using QSB.Utility;
using UnityEngine;
using UnityEngine.UI;

namespace QSB.UI;

/// <summary>
/// Integrates native Outer Wilds key rebinding rows for all 14 companion shortcuts into:
/// 1) The vanilla Controls menu (<c>Options -> Controls -> Multiplayer / 多人联机</c> sub-tab), and
/// 2) QSB's own Mod Options tab (<c>Options -> Mods -> Quantum Space Buddies</c>),
/// replacing the legacy comma-separated <c>companionBindings</c> text entry.
/// </summary>
internal static class QSBKeybindingsMenu
{
	private static readonly BindingFlags AnyInstance =
		BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

	private sealed class TrackedMenu
	{
		public Menu Menu;
		public readonly List<MenuOption> AllOptions = new();
		public readonly List<QSBKeyRebindingElement> KeybindRows = new();
		public readonly List<GameObject> CompanionConfigObjects = new();
	}

	private static readonly List<QSBKeyRebindingElement> ActiveRows = new();
	private static readonly List<TrackedMenu> TrackedMenus = new();
	private static readonly List<Text> HeaderLabels = new();
	private static readonly List<(Text Label, MenuOption Option)> ResetButtons = new();
	private static readonly List<(Text Label, MenuOption Option)> RadioButtons = new();
	private static readonly HashSet<Menu> PopulatedModTabs = new();
	private static readonly HashSet<Menu> PopulatedAudioMenus = new();

	private static IModBehaviour _ownerMod;
	private static IOptionsMenuManager _optionsMenuManager;
	private static GameObject _rebindTemplate;
	private static SettingsMenuView _settingsView;
	private static Menu _controlsSubTabMenu;
	private static Text _controlsSubTabLabel;
	private static SubmitAction _vanillaResetByButton;
	private static SubmitAction _vanillaResetByCommand;
	private static ModOptionsKeybindsWatcher _watcher;
	private static bool _languageHooked;
	private static bool _lastCompanionUnlocked;

	public static void Setup(IModBehaviour ownerMod, IOptionsMenuManager optionsMenuManager)
	{
		Cleanup();
		_ownerMod = ownerMod;
		_optionsMenuManager = optionsMenuManager;
		if (ownerMod == null || optionsMenuManager == null)
		{
			return;
		}

		try
		{
			var inputMenu = FindActiveInputMenu();
			if (inputMenu == null)
			{
				DebugLog.DebugWrite("QSBKeybindingsMenu: InputMenu TabbedSubMenu not found in scene.", MessageType.Warning);
				return;
			}

			var templateTransform = inputMenu.transform.Find("MenuGeneral/UIElement-Pause");
			if (templateTransform == null)
			{
				DebugLog.DebugWrite("QSBKeybindingsMenu: MenuGeneral/UIElement-Pause template not found.", MessageType.Warning);
				return;
			}

			_rebindTemplate = templateTransform.gameObject;
			_settingsView = inputMenu.GetComponentInParent<SettingsMenuView>()
				?? Resources.FindObjectsOfTypeAll<SettingsMenuView>()
					.FirstOrDefault(v => v != null && v.gameObject.scene == inputMenu.gameObject.scene);

			// 1. Add native "Multiplayer / 多人联机" sub-tab inside vanilla Options -> Controls.
			var (controlsMenu, tabButton) = optionsMenuManager.AddSubTab(inputMenu, GetControlsSubTabText());
			_controlsSubTabMenu = controlsMenu;
			_controlsSubTabLabel = tabButton != null ? tabButton.GetComponentInChildren<Text>(true) : null;
			if (_controlsSubTabLabel != null)
			{
				OWUIFactory.RefreshTextFont(_controlsSubTabLabel);
			}

			PopulateKeybindRows(controlsMenu, includeHeader: false);

			// Hook vanilla Controls "Reset to Defaults" while our sub-tab is active.
			if (_settingsView != null)
			{
				_vanillaResetByButton = GetPrivateField<SubmitAction>(_settingsView, "_resetSettingsAction");
				_vanillaResetByCommand = GetPrivateField<SubmitAction>(_settingsView, "_resetSettingsActionByCommand");
				if (_vanillaResetByButton != null)
				{
					_vanillaResetByButton.OnSubmitAction += OnVanillaResetSubmitted;
				}
				if (_vanillaResetByCommand != null)
				{
					_vanillaResetByCommand.OnSubmitAction += OnVanillaResetSubmitted;
				}
			}

			// 2. Inject Helmet Radio button into vanilla Options -> Audio & Language.
			TryPopulateAudioMenu();

			// 3. Watch for QSB's Mod Options tab being created by OWML so the same native rows appear there too.
			_lastCompanionUnlocked = CompanionCode.Unlocked;
			var watcherHost = _settingsView != null ? _settingsView.gameObject : inputMenu.gameObject;
			_watcher = watcherHost.AddComponent<ModOptionsKeybindsWatcher>();

			if (!_languageHooked && TextTranslation.Get() != null)
			{
				TextTranslation.Get().OnLanguageChanged += OnLanguageChanged;
				_languageHooked = true;
			}
		}
		catch (Exception ex)
		{
			DebugLog.ToConsole($"QSBKeybindingsMenu setup failed: {ex.Message}", MessageType.Warning);
		}
	}

	public static void Cleanup()
	{
		if (_languageHooked && TextTranslation.Get() != null)
		{
			TextTranslation.Get().OnLanguageChanged -= OnLanguageChanged;
			_languageHooked = false;
		}

		if (_vanillaResetByButton != null)
		{
			_vanillaResetByButton.OnSubmitAction -= OnVanillaResetSubmitted;
			_vanillaResetByButton = null;
		}

		if (_vanillaResetByCommand != null)
		{
			_vanillaResetByCommand.OnSubmitAction -= OnVanillaResetSubmitted;
			_vanillaResetByCommand = null;
		}

		if (_watcher != null)
		{
			UnityEngine.Object.Destroy(_watcher);
			_watcher = null;
		}

		ActiveRows.Clear();
		TrackedMenus.Clear();
		HeaderLabels.Clear();
		ResetButtons.Clear();
		RadioButtons.Clear();
		PopulatedModTabs.Clear();
		PopulatedAudioMenus.Clear();
		_controlsSubTabMenu = null;
		_controlsSubTabLabel = null;
		_rebindTemplate = null;
		_settingsView = null;
		_optionsMenuManager = null;
		_ownerMod = null;
		_lastCompanionUnlocked = false;
	}

	private static void TryPopulateAudioMenu()
	{
		if (_optionsMenuManager == null)
		{
			return;
		}

		var audioMenu = FindAudioLanguageMenu();
		if (audioMenu == null || !PopulatedAudioMenus.Add(audioMenu))
		{
			return;
		}

		try
		{
			var tooltipDisplay = GetPrivateField<TooltipDisplay>(audioMenu, "_tooltipDisplay")
				?? (_settingsView != null ? _settingsView.GetComponentInChildren<TooltipDisplay>(true) : null);

			_optionsMenuManager.AddSeparator(audioMenu, false);
			var radioAction = _optionsMenuManager.CreateButton(
				audioMenu,
				GetRadioButtonLabel(),
				GetRadioButtonTooltip(),
				MenuSide.LEFT);
			if (radioAction == null)
			{
				return;
			}

			radioAction.OnSubmitAction += OpenRadioSettings;
			var radioText = radioAction.GetComponentInChildren<Text>(true);
			if (radioText != null)
			{
				OWUIFactory.RefreshTextFont(radioText);
			}

			var radioOption = radioAction.GetComponent<MenuOption>()
				?? radioAction.GetComponentInParent<MenuOption>();
			if (radioOption != null && tooltipDisplay != null)
			{
				radioOption.SetTooltipDisplay(tooltipDisplay);
			}
			RadioButtons.Add((radioText, radioOption));

			var existingOptions = GetPrivateField<MenuOption[]>(audioMenu, "_menuOptions") ?? Array.Empty<MenuOption>();
			var optionList = new List<MenuOption>(existingOptions.Length + 1);
			for (var i = 0; i < existingOptions.Length; i++)
			{
				if (existingOptions[i] != null)
				{
					optionList.Add(existingOptions[i]);
				}
			}
			if (radioOption != null && !optionList.Contains(radioOption))
			{
				optionList.Add(radioOption);
			}

			var mergedOptions = optionList.ToArray();
			SetPrivateField(audioMenu, "_menuOptions", mergedOptions);
			if (radioOption != null)
			{
				RegisterAddedSelectables(audioMenu, new[] { radioOption });
			}
			if (mergedOptions.Length > 0)
			{
				Menu.SetVerticalNavigation(audioMenu, mergedOptions);
			}
		}
		catch (Exception ex)
		{
			DebugLog.ToConsole($"QSBKeybindingsMenu: failed to populate Audio & Language menu: {ex.Message}", MessageType.Warning);
		}
	}

	private static Menu FindAudioLanguageMenu()
	{
		if (_settingsView != null)
		{
			var fromView = GetPrivateField<Menu>(_settingsView, "_audioLangMenu");
			if (fromView != null)
			{
				return fromView;
			}
		}

		var settingsManager = _settingsView != null
			? _settingsView.GetComponent<SettingsManager>() ?? _settingsView.GetComponentInParent<SettingsManager>()
			: null;
		if (settingsManager == null)
		{
			settingsManager = Resources.FindObjectsOfTypeAll<SettingsManager>()
				.FirstOrDefault(m => m != null && m.gameObject.scene.IsValid());
		}
		if (settingsManager != null)
		{
			var fromManager = GetPrivateField<Menu>(settingsManager, "_textAudioMenu");
			if (fromManager != null)
			{
				return fromManager;
			}
		}

		return Resources.FindObjectsOfTypeAll<Menu>()
			.FirstOrDefault(m => m != null && m.gameObject.scene.IsValid()
				&& (_settingsView == null || m.gameObject.scene == _settingsView.gameObject.scene)
				&& (m.name == "AudioLangMenu" || m.name == "TextAudioMenu"));
	}

	private static void TryPopulateModSettingsTab()
	{
		if (_optionsMenuManager == null || _rebindTemplate == null || _ownerMod == null)
		{
			return;
		}

		var menuHelper = QSBCore.Helper?.MenuHelper;
		if (menuHelper == null)
		{
			return;
		}

		var field = menuHelper.GetType().GetField(
			"ModSettingsMenus",
			BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
		if (field?.GetValue(null) is not List<(IModBehaviour, Menu)> list)
		{
			return;
		}

		for (var i = 0; i < list.Count; i++)
		{
			var (mod, menu) = list[i];
			if (!ReferenceEquals(mod, _ownerMod) || menu == null || PopulatedModTabs.Contains(menu))
			{
				continue;
			}

			PopulatedModTabs.Add(menu);
			PopulateKeybindRows(menu, includeHeader: true);
		}
	}

	private static void PopulateKeybindRows(Menu targetMenu, bool includeHeader)
	{
		if (targetMenu == null || _rebindTemplate == null || _optionsMenuManager == null)
		{
			return;
		}

		var contentParent = GetContentParent(targetMenu);
		var tooltipDisplay = GetPrivateField<TooltipDisplay>(targetMenu, "_tooltipDisplay")
			?? (_settingsView != null ? _settingsView.GetComponentInChildren<TooltipDisplay>(true) : null);

		var tracked = new TrackedMenu { Menu = targetMenu };
		if (includeHeader)
		{
			CollectCompanionConfigObjects(contentParent, tracked.CompanionConfigObjects);
		}

		if (includeHeader)
		{
			_optionsMenuManager.AddSeparator(targetMenu, false);
			_optionsMenuManager.CreateLabel(targetMenu, GetSectionHeaderText(), MenuSide.LEFT);
			var headerText = contentParent.childCount > 0
				? contentParent.GetChild(contentParent.childCount - 1).GetComponentInChildren<Text>(true)
				: null;
			if (headerText != null)
			{
				OWUIFactory.RefreshTextFont(headerText);
				HeaderLabels.Add(headerText);
			}
		}

		var existingOptions = GetPrivateField<MenuOption[]>(targetMenu, "_menuOptions") ?? Array.Empty<MenuOption>();
		for (var i = 0; i < existingOptions.Length; i++)
		{
			if (existingOptions[i] != null)
			{
				tracked.AllOptions.Add(existingOptions[i]);
			}
		}

		var addedOptions = new List<MenuOption>(CompanionKeys.Count + 1);
		for (var i = 0; i < CompanionKeys.Count; i++)
		{
			var row = QSBKeyRebindingElement.CreateFromTemplate(
				_rebindTemplate,
				contentParent,
				i,
				_settingsView,
				tooltipDisplay);
			ActiveRows.Add(row);
			tracked.KeybindRows.Add(row);
			tracked.AllOptions.Add(row);
			addedOptions.Add(row);
		}

		_optionsMenuManager.AddSeparator(targetMenu, false);
		var resetAction = _optionsMenuManager.CreateButton(
			targetMenu,
			GetResetButtonLabel(),
			GetResetButtonTooltip(),
			MenuSide.LEFT);
		if (resetAction != null)
		{
			resetAction.OnSubmitAction += ResetAllShortcuts;
			var resetText = resetAction.GetComponentInChildren<Text>(true);
			if (resetText != null)
			{
				OWUIFactory.RefreshTextFont(resetText);
			}
			var resetOption = resetAction.GetComponent<MenuOption>()
				?? resetAction.GetComponentInParent<MenuOption>();
			if (resetOption != null)
			{
				if (tooltipDisplay != null)
				{
					resetOption.SetTooltipDisplay(tooltipDisplay);
				}
				if (!tracked.AllOptions.Contains(resetOption))
				{
					tracked.AllOptions.Add(resetOption);
				}
				addedOptions.Add(resetOption);
			}
			ResetButtons.Add((resetText, resetOption));
		}

		RegisterAddedSelectables(targetMenu, addedOptions);
		TrackedMenus.Add(tracked);
		ApplyCompanionVisibility(tracked, CompanionCode.Unlocked);
	}

	private static void RegisterAddedSelectables(Menu targetMenu, IEnumerable<MenuOption> addedOptions)
	{
		if (targetMenu == null || addedOptions == null || !GetPrivateField<bool>(targetMenu, "_initialized"))
		{
			return;
		}

		var existing = GetPrivateField<Selectable[]>(targetMenu, "_listSelectables") ?? Array.Empty<Selectable>();
		var selectables = new List<Selectable>(existing.Length + 16);
		var seen = new HashSet<Selectable>();
		for (var i = 0; i < existing.Length; i++)
		{
			if (existing[i] != null && seen.Add(existing[i]))
			{
				selectables.Add(existing[i]);
			}
		}

		var onSelectedMethod = typeof(Menu).GetMethod("OnMenuItemSelected", AnyInstance);
		var onSelectedDelegate = onSelectedMethod != null
			? (Menu.MenuSelectHandler.SelectableSelectedEvent)Delegate.CreateDelegate(
				typeof(Menu.MenuSelectHandler.SelectableSelectedEvent),
				targetMenu,
				onSelectedMethod,
				throwOnBindFailure: false)
			: null;

		var changed = false;
		foreach (var option in addedOptions)
		{
			if (option == null)
			{
				continue;
			}

			var optionSelectables = option.GetComponentsInChildren<Selectable>(true);
			for (var s = 0; s < optionSelectables.Length; s++)
			{
				var sel = optionSelectables[s];
				if (sel == null || !seen.Add(sel))
				{
					continue;
				}

				selectables.Add(sel);
				changed = true;
				if (onSelectedDelegate != null && sel.gameObject.GetComponent<Menu.MenuSelectHandler>() == null)
				{
					sel.gameObject.AddComponent<Menu.MenuSelectHandler>().OnSelectableSelected += onSelectedDelegate;
				}
			}
		}

		if (changed)
		{
			SetPrivateField(targetMenu, "_listSelectables", selectables.ToArray());
		}
	}

	private static void CollectCompanionConfigObjects(Transform contentParent, List<GameObject> results)
	{
		if (contentParent == null)
		{
			return;
		}

		for (var i = 0; i < contentParent.childCount; i++)
		{
			var child = contentParent.GetChild(i);
			if (child == null)
			{
				continue;
			}

			var valueOpt = child.GetComponent<IOWMLMenuValueOption>()
				?? child.GetComponentInChildren<IOWMLMenuValueOption>(true);
			if (valueOpt == null || !string.Equals(valueOpt.ModSettingKey, "spectateFollowView", StringComparison.Ordinal))
			{
				continue;
			}

			results.Add(child.gameObject);

			// Hide any immediately preceding Spectate separator/header so no orphan divider or label remains.
			for (var prevIdx = i - 1; prevIdx >= 0; prevIdx--)
			{
				var prev = contentParent.GetChild(prevIdx);
				if (prev == null || !IsSpectateSectionHeaderOrSeparator(prev))
				{
					break;
				}
				if (!results.Contains(prev.gameObject))
				{
					results.Add(prev.gameObject);
				}
			}
		}
	}

	private static bool IsSpectateSectionHeaderOrSeparator(Transform item)
	{
		if (item == null
			|| item.GetComponent<IOWMLMenuValueOption>() != null
			|| item.GetComponentInChildren<IOWMLMenuValueOption>(true) != null
			|| item.GetComponent<MenuOption>() != null
			|| item.GetComponentInChildren<MenuOption>(true) != null)
		{
			return false;
		}

		if (item.name.IndexOf("separator", StringComparison.OrdinalIgnoreCase) >= 0)
		{
			return true;
		}

		var texts = item.GetComponentsInChildren<Text>(true);
		for (var t = 0; t < texts.Length; t++)
		{
			var raw = texts[t]?.text?.Trim();
			if (string.IsNullOrEmpty(raw))
			{
				continue;
			}
			if (string.Equals(raw, "观战设置", StringComparison.Ordinal)
				|| string.Equals(raw, "观战与陪玩", StringComparison.Ordinal)
				|| string.Equals(raw, "Spectate", StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}

		return false;
	}

	private static void RefreshAllCompanionVisibility(bool unlocked)
	{
		for (var i = TrackedMenus.Count - 1; i >= 0; i--)
		{
			var tracked = TrackedMenus[i];
			if (tracked.Menu == null)
			{
				TrackedMenus.RemoveAt(i);
				continue;
			}
			ApplyCompanionVisibility(tracked, unlocked);
		}
	}

	private static void ApplyCompanionVisibility(TrackedMenu tracked, bool unlocked)
	{
		if (tracked?.Menu == null)
		{
			return;
		}

		for (var i = 0; i < tracked.CompanionConfigObjects.Count; i++)
		{
			var go = tracked.CompanionConfigObjects[i];
			if (go != null)
			{
				go.SetActive(unlocked);
			}
		}

		for (var i = 0; i < tracked.KeybindRows.Count; i++)
		{
			var row = tracked.KeybindRows[i];
			if (row != null && row.IsCompanionOnly)
			{
				row.gameObject.SetActive(unlocked);
			}
		}

		var visibleOptions = new List<MenuOption>(tracked.AllOptions.Count);
		Selectable firstVisibleSelectable = null;
		for (var i = 0; i < tracked.AllOptions.Count; i++)
		{
			var opt = tracked.AllOptions[i];
			if (opt == null || !opt.gameObject.activeSelf)
			{
				continue;
			}

			visibleOptions.Add(opt);
			if (firstVisibleSelectable == null)
			{
				firstVisibleSelectable = opt.GetSelectable();
			}
		}

		var mergedOptions = visibleOptions.ToArray();
		SetPrivateField(tracked.Menu, "_menuOptions", mergedOptions);

		var selectOnActivate = GetPrivateField<Selectable>(tracked.Menu, "_selectOnActivate");
		if ((selectOnActivate == null || !selectOnActivate.gameObject.activeSelf) && firstVisibleSelectable != null)
		{
			SetPrivateField(tracked.Menu, "_selectOnActivate", firstVisibleSelectable);
		}

		if (mergedOptions.Length > 0)
		{
			Menu.SetVerticalNavigation(tracked.Menu, mergedOptions);
		}
	}

	private static void OpenRadioSettings()
	{
		HelmetRadioManager.OpenSettings();
	}

	private static void ResetAllShortcuts()
	{
		CompanionKeys.ResetDefaults();
		CompanionKeyStore.Save();
		OWUITheme.PlayReset();
	}

	private static void OnVanillaResetSubmitted()
	{
		if (_controlsSubTabMenu != null && _controlsSubTabMenu.IsMenuEnabled())
		{
			CompanionKeys.ResetDefaults();
			CompanionKeyStore.Save();
		}
	}

	private static void OnLanguageChanged()
	{
		if (_controlsSubTabLabel != null)
		{
			_controlsSubTabLabel.text = GetControlsSubTabText();
			OWUIFactory.RefreshTextFont(_controlsSubTabLabel);
		}

		var headerText = GetSectionHeaderText();
		for (var i = HeaderLabels.Count - 1; i >= 0; i--)
		{
			var label = HeaderLabels[i];
			if (label == null)
			{
				HeaderLabels.RemoveAt(i);
				continue;
			}
			label.text = headerText;
			OWUIFactory.RefreshTextFont(label);
		}

		var resetLabel = GetResetButtonLabel();
		var resetTooltip = GetResetButtonTooltip();
		for (var i = ResetButtons.Count - 1; i >= 0; i--)
		{
			var (label, option) = ResetButtons[i];
			if (label == null && option == null)
			{
				ResetButtons.RemoveAt(i);
				continue;
			}
			if (label != null)
			{
				label.text = resetLabel;
				OWUIFactory.RefreshTextFont(label);
			}
			if (option != null)
			{
				SetPrivateField(option, "_overrideTooltipText", resetTooltip);
			}
		}

		var radioLabel = GetRadioButtonLabel();
		var radioTooltip = GetRadioButtonTooltip();
		for (var i = RadioButtons.Count - 1; i >= 0; i--)
		{
			var (label, option) = RadioButtons[i];
			if (label == null && option == null)
			{
				RadioButtons.RemoveAt(i);
				continue;
			}
			if (label != null)
			{
				label.text = radioLabel;
				OWUIFactory.RefreshTextFont(label);
			}
			if (option != null)
			{
				SetPrivateField(option, "_overrideTooltipText", radioTooltip);
			}
		}

		for (var i = ActiveRows.Count - 1; i >= 0; i--)
		{
			var row = ActiveRows[i];
			if (row == null)
			{
				ActiveRows.RemoveAt(i);
				continue;
			}
			row.RefreshLanguageAndTooltip();
		}
	}

	private static TabbedSubMenu FindActiveInputMenu()
	{
		var all = Resources.FindObjectsOfTypeAll<TabbedSubMenu>();
		TabbedSubMenu fallback = null;
		for (var i = 0; i < all.Length; i++)
		{
			var candidate = all[i];
			if (candidate == null || candidate.name != "InputMenu" || !candidate.gameObject.scene.IsValid())
			{
				continue;
			}
			if (candidate.transform.Find("MenuGeneral/UIElement-Pause") != null)
			{
				return candidate;
			}
			fallback ??= candidate;
		}
		return fallback;
	}

	private static Transform GetContentParent(Menu menu)
	{
		var scroll = menu.transform.Find("Scroll View/Viewport/Content");
		if (scroll != null)
		{
			return scroll;
		}
		var content = menu.transform.Find("Content");
		return content != null ? content : menu.transform;
	}

	private static string GetControlsSubTabText() =>
		CompanionSession.Chinese ? "多人联机" : "MULTIPLAYER";

	private static string GetSectionHeaderText() =>
		CompanionSession.Chinese ? "多人联机快捷键（点击绑定，Esc 取消）" : "Multiplayer Shortcuts (Click to rebind, Esc to cancel)";

	private static string GetResetButtonLabel() =>
		CompanionSession.Chinese ? "恢复默认快捷键" : "Reset Multiplayer Shortcuts";

	private static string GetResetButtonTooltip() =>
		CompanionSession.Chinese
			? "将所有多人联机与头盔无线电快捷键恢复为默认按键。"
			: "Restore all multiplayer and helmet radio shortcuts to their default keys.";

	private static string GetRadioButtonLabel() =>
		CompanionSession.Chinese ? "头盔无线电与麦克风测试" : "Helmet Radio & Mic Test";

	private static string GetRadioButtonTooltip() =>
		CompanionSession.Chinese
			? "打开头盔无线电设置面板，可切换降噪引擎、实时监听或录制 5 秒音频对比降噪后与原声效果。"
			: "Open the Helmet Radio panel to choose a noise suppressor, live-monitor, or record a 5s sample comparing denoised vs raw voice.";

	private static T GetPrivateField<T>(object target, string fieldName)
	{
		var type = target.GetType();
		while (type != null)
		{
			var field = type.GetField(fieldName, AnyInstance);
			if (field != null)
			{
				var val = field.GetValue(target);
				return val is T typed ? typed : default;
			}
			type = type.BaseType;
		}
		return default;
	}

	private static void SetPrivateField(object target, string fieldName, object value)
	{
		var type = target.GetType();
		while (type != null)
		{
			var field = type.GetField(fieldName, AnyInstance);
			if (field != null)
			{
				field.SetValue(target, value);
				return;
			}
			type = type.BaseType;
		}
	}

	private sealed class ModOptionsKeybindsWatcher : MonoBehaviour
	{
		private void Update()
		{
			TryPopulateModSettingsTab();
			var unlocked = CompanionCode.Unlocked;
			if (unlocked != _lastCompanionUnlocked)
			{
				_lastCompanionUnlocked = unlocked;
				RefreshAllCompanionVisibility(unlocked);
			}
		}
	}
}
