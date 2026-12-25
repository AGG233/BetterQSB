using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using OWML.Common;
using QSB.Companion;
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

	private static readonly List<QSBKeyRebindingElement> ActiveRows = new();
	private static readonly List<Text> HeaderLabels = new();
	private static readonly List<(Text Label, MenuOption Option)> ResetButtons = new();
	private static readonly HashSet<Menu> PopulatedModTabs = new();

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

			// 2. Watch for QSB's Mod Options tab being created by OWML so the same native rows appear there too.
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
		HeaderLabels.Clear();
		ResetButtons.Clear();
		PopulatedModTabs.Clear();
		_controlsSubTabMenu = null;
		_controlsSubTabLabel = null;
		_rebindTemplate = null;
		_settingsView = null;
		_optionsMenuManager = null;
		_ownerMod = null;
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
		var optionList = new List<MenuOption>(existingOptions.Length + CompanionKeys.Count + 1);
		for (var i = 0; i < existingOptions.Length; i++)
		{
			if (existingOptions[i] != null)
			{
				optionList.Add(existingOptions[i]);
			}
		}

		Selectable firstAddedSelectable = null;
		for (var i = 0; i < CompanionKeys.Count; i++)
		{
			var row = QSBKeyRebindingElement.CreateFromTemplate(
				_rebindTemplate,
				contentParent,
				i,
				_settingsView,
				tooltipDisplay);
			ActiveRows.Add(row);
			optionList.Add(row);
			firstAddedSelectable ??= row.GetSelectable();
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
				if (!optionList.Contains(resetOption))
				{
					optionList.Add(resetOption);
				}
			}
			ResetButtons.Add((resetText, resetOption));
		}

		var mergedOptions = optionList.ToArray();
		SetPrivateField(targetMenu, "_menuOptions", mergedOptions);

		if (GetPrivateField<Selectable>(targetMenu, "_selectOnActivate") == null && firstAddedSelectable != null)
		{
			SetPrivateField(targetMenu, "_selectOnActivate", firstAddedSelectable);
		}

		if (mergedOptions.Length > 0)
		{
			Menu.SetVerticalNavigation(targetMenu, mergedOptions);
		}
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
		CompanionSession.Chinese ? "多人陪玩快捷键（点击绑定，Esc 取消）" : "Multiplayer Shortcuts (Click to rebind, Esc to cancel)";

	private static string GetResetButtonLabel() =>
		CompanionSession.Chinese ? "恢复默认快捷键" : "Reset Multiplayer Shortcuts";

	private static string GetResetButtonTooltip() =>
		CompanionSession.Chinese
			? "将所有多人陪玩与头盔无线电快捷键恢复为默认按键。"
			: "Restore all multiplayer companion and helmet radio shortcuts to their default keys.";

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
		}
	}
}
