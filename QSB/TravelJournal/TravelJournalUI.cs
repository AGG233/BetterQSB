using QSB.Inputs;
using QSB.Spectate;
using QSB.UI;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace QSB.TravelJournal;

public partial class TravelJournalManager
{
	private string _memorialSavedPath = "";
	private bool _memorialSaveFailed;
	private string _memorialKey;
	private string _memorialJourney;
	private bool _wasComposing;
	private bool _editorFocused;
	private bool _editorReady;
	private GameObject _editorPreviousSelection;

	// Credits hint pill
	private GameObject _creditsHintCanvas;
	private OWUIKeyBadge _creditsHintBadge;
	private Text _creditsHintText;

	// Editor modal
	private GameObject _editorCanvas;
	private GameObject _fallbackEventSystem;
	private Text _editorTitle;
	private Text _editorStatus;
	private OWUIButtonRefs _newNoteBtn;
	private OWUIButtonRefs _closeEditorBtn;
	private Text _editorSummaryText;

	private GameObject _creditsBar;
	private Text _creditsBannerText;
	private OWUIButtonRefs _publishAllBtn;
	private OWUIButtonRefs _publishNoneBtn;

	private OWUIScrollViewRefs _listScrollView;
	private Text _listEmptyText;
	private readonly List<JournalListRowUI> _listRows = new();

	private GameObject _detailEmptyRoot;
	private Text _detailEmptyText;
	private GameObject _detailContentRoot;
	private Text _authorText;
	private Text _visibilityTagText;
	private Text _metaLineText;
	private Text _recordedTimeText;

	private Text _visibilityHeaderLabel;
	private OWUIButtonRefs _inMemorialBtn;
	private OWUIButtonRefs _companionsVisBtn;
	private OWUIButtonRefs _privateVisBtn;
	private Text _visibilityHelpText;

	private OWUIScrollViewRefs _editorScrollView;
	private InputField _noteInputField;
	private LayoutElement _noteInputLayout;
	private Text _readonlyBodyText;

	private Text _footerInfoText;
	private OWUIButtonRefs _deleteBtn;
	private OWUIKeyBadge _escFooterBadge;
	private Text _escFooterText;

	private string _boundEntryId;
	private bool _syncingInput;

	// Memorial modal
	private GameObject _memorialCanvas;
	private Text _memorialTitle;
	private Text _memorialSubtitle;
	private OWUIScrollViewRefs _memorialScrollView;
	private Text _memorialWaitingText;
	private readonly List<MemorialCardUI> _memorialCards = new();
	private Text _memorialCountText;
	private Text _memorialSavedText;
	private OWUIButtonRefs _saveMemorialBtn;
	private OWUIButtonRefs _continueMemorialBtn;

	private sealed class JournalListRowUI
	{
		public OWUIButtonRefs Button;
		public Text TitleText;
		public Text MetaText;
		public string BoundId;
		public string RenderKey;
	}

	private sealed class MemorialCardUI
	{
		public GameObject Root;
		public Text HeaderText;
		public Text MetaText;
		public Text BodyText;
	}

	private void TickJournalEscape()
	{
		if (!IsOpen)
		{
			_wasComposing = false;
			return;
		}

		var composingNow = !string.IsNullOrEmpty(Input.compositionString);
		if (Keyboard.current != null && Keyboard.current[Key.Escape].wasPressedThisFrame)
		{
			if (IsTextInputFocused())
			{
				if (!composingNow && !_wasComposing)
				{
					CommitDirtyText();
					ClearTextFocus();
				}
			}
			else
			{
				CloseJournalInternal();
			}
		}

		_wasComposing = IsOpen && IsTextInputFocused() && composingNow;
	}

	private void TickJournalUI()
	{
		var showCreditsHint = !HUD.FinaleHud.Suppressed && !_memorialShowing && !IsOpen
			&& LoadManager.GetCurrentScene() == OWScene.Credits_Final
			&& Companion.CompanionSession.Enabled && _sessionBound;

		UpdateCreditsHintUI(showCreditsHint);

		if (_memorialShowing)
		{
			HideEditorUI();
			RefreshMemorialUI();
			TickMemorialInput();
			return;
		}

		HideMemorialUI();

		if (IsOpen)
		{
			if (IsTextInputFocused() && !string.IsNullOrEmpty(Input.compositionString))
			{
				_wasComposing = true;
			}
			RefreshEditorUI(forceScrollReset: false);
			TickEditorInput();
		}
		else
		{
			HideEditorUI();
		}
	}

	private bool IsTextInputFocused() => _noteInputField != null && _noteInputField.isFocused;
	internal static bool IsTextFocused => Instance != null && IsOpen && Instance.IsTextInputFocused();
	private Selectable _lastValidEditorSelection;
	private GameObject _lastMemorialSelection;

	private void ClearTextFocus()
	{
		if (_noteInputField != null && _noteInputField.isFocused)
		{
			_noteInputField.DeactivateInputField();
		}
	}

	private void ResetEditorScroll()
	{
		if (_editorScrollView?.ScrollRect != null)
		{
			_editorScrollView.ScrollRect.verticalNormalizedPosition = 1f;
		}
	}

	private void ResetMemorialScroll()
	{
		if (_memorialScrollView?.ScrollRect != null)
		{
			_memorialScrollView.ScrollRect.verticalNormalizedPosition = 1f;
		}
	}

	private void HideEditorUI()
	{
		if (_editorFocused)
		{
			var events = EventSystem.current;
			if (events != null && events.currentSelectedGameObject != null && _editorCanvas != null
				&& events.currentSelectedGameObject.transform.IsChildOf(_editorCanvas.transform))
				events.SetSelectedGameObject(_editorPreviousSelection != null ? _editorPreviousSelection : null);
			_editorFocused = _editorReady = false;
			_editorPreviousSelection = null;
		}
		if (_editorCanvas != null)
		{
			_editorCanvas.SetActive(false);
		}
		ReleaseFallbackEventSystemIfUnused();
	}

	private void HideMemorialUI()
	{
		if (_memorialFocused)
		{
			var events = UnityEngine.EventSystems.EventSystem.current;
			if (events != null && events.currentSelectedGameObject != null && _memorialCanvas != null
				&& events.currentSelectedGameObject.transform.IsChildOf(_memorialCanvas.transform))
				events.SetSelectedGameObject(_previousSelection != null ? _previousSelection : null);
			_memorialFocused = _memorialReady = false;
			_previousSelection = null;
		}
		if (_memorialCanvas != null)
		{
			_memorialCanvas.SetActive(false);
		}
		ReleaseFallbackEventSystemIfUnused();
	}

	private void ReleaseFallbackEventSystemIfUnused()
	{
		var editorActive = _editorCanvas != null && _editorCanvas.activeSelf;
		var memorialActive = _memorialCanvas != null && _memorialCanvas.activeSelf;
		if (!editorActive && !memorialActive && _fallbackEventSystem != null)
		{
			Destroy(_fallbackEventSystem);
			_fallbackEventSystem = null;
		}
	}

	private void DestroyJournalUI()
	{
		if (_creditsHintCanvas != null) { Destroy(_creditsHintCanvas); _creditsHintCanvas = null; }
		if (_editorCanvas != null) { Destroy(_editorCanvas); _editorCanvas = null; }
		if (_memorialCanvas != null) { Destroy(_memorialCanvas); _memorialCanvas = null; }
		if (_fallbackEventSystem != null) { Destroy(_fallbackEventSystem); _fallbackEventSystem = null; }
		_listRows.Clear();
		_memorialCards.Clear();
		_boundEntryId = null;
		_editorFocused = false;
		_editorReady = false;
		_editorPreviousSelection = null;
		_lastValidEditorSelection = null;
		_memorialFocused = false;
		_memorialReady = false;
		_previousSelection = null;
		_lastMemorialSelection = null;
	}

	private void UpdateCreditsHintUI(bool visible)
	{
		if (!visible)
		{
			if (_creditsHintCanvas != null)
			{
				_creditsHintCanvas.SetActive(false);
			}
			return;
		}

		if (_creditsHintCanvas == null)
		{
			_creditsHintCanvas = OWUIFactory.CreateCanvas("QSB_CreditsJournalHint", 60, false, out _);
			_creditsHintCanvas.transform.SetParent(transform, false);

			var pill = OWUIFactory.CreateFramedPanel(
				_creditsHintCanvas.transform,
				"HintPill",
				OWUITheme.HudBackground,
				OWUITheme.BorderNormal,
				false,
				out _,
				out _);
			pill.anchorMin = Vector2.zero;
			pill.anchorMax = Vector2.zero;
			pill.pivot = Vector2.zero;
			pill.anchoredPosition = new Vector2(28f, 28f);

			var hlg = pill.gameObject.AddComponent<HorizontalLayoutGroup>();
			hlg.padding = new RectOffset(14, 16, 8, 8);
			hlg.spacing = 10f;
			hlg.childAlignment = TextAnchor.MiddleLeft;
			hlg.childControlWidth = true;
			hlg.childControlHeight = true;
			hlg.childForceExpandWidth = false;
			hlg.childForceExpandHeight = false;

			var fitter = pill.gameObject.AddComponent<ContentSizeFitter>();
			fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
			fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

			_creditsHintBadge = OWUIFactory.CreateKeyBadge(pill, CompanionKeys.Get(Key.N), 24f);
			_creditsHintText = OWUIFactory.CreateText(pill, "HintText", "", 19, OWUITheme.WarmGold);
		}

		_creditsHintCanvas.SetActive(true);
		_creditsHintBadge.SetKey(CompanionKeys.Get(Key.N));
		_creditsHintText.text = TravelJournalText.L("Choose journal entries to share", "选择公开哪些旅行笔记");
		OWUIFactory.RefreshTextFont(_creditsHintText);
	}

	private static bool IsWideChar(char c)
	{
		return (c >= 0x1100 && c <= 0x115F)
			|| (c >= 0x2E80 && c <= 0x9FFF)
			|| (c >= 0xAC00 && c <= 0xD7A3)
			|| (c >= 0xF900 && c <= 0xFAFF)
			|| (c >= 0xFE10 && c <= 0xFE19)
			|| (c >= 0xFE30 && c <= 0xFE6F)
			|| (c >= 0xFF00 && c <= 0xFF60)
			|| (c >= 0xFFE0 && c <= 0xFFE6);
	}

	private static string Snippet(JournalEntry entry)
	{
		var text = (entry.Text ?? "").Replace("\r", "").Trim();
		if (text.Length == 0)
		{
			return TravelJournalText.L("(empty note)", "（空笔记）");
		}
		var line = text.Split('\n')[0].Trim();
		if (line.Length == 0)
		{
			line = text;
		}
		const int maxDisplayWidth = 22;
		var width = 0;
		for (var i = 0; i < line.Length; )
		{
			var isSurrogatePair = char.IsHighSurrogate(line[i])
				&& i + 1 < line.Length
				&& char.IsLowSurrogate(line[i + 1]);
			var step = isSurrogatePair ? 2 : 1;
			var charWidth = isSurrogatePair || IsWideChar(line[i]) ? 2 : 1;
			if (width + charWidth > maxDisplayWidth)
			{
				return line.Substring(0, i) + "…";
			}
			width += charWidth;
			i += step;
		}
		return line;
	}

	private void SetAllPublic(bool publish)
	{
		foreach (var note in _entries) _publication.Select(note, publish);
	}

	private List<JournalEntry> VisibleEntriesForList()
	{
		return _entries
			.Where(x => x != null && !x.Deleted)
			.OrderByDescending(x => x.LoopCount)
			.ThenByDescending(x => x.LoopTime)
			.ThenBy(x => x.LocalOwner ? 0 : 1)
			.ThenByDescending(x => x.CreatedTicks)
			.ToList();
	}

	#region Journal Editor UI

	private void RefreshEditorUI(bool forceScrollReset)
	{
		EnsureEditorBuilt();
		if (_fallbackEventSystem == null)
		{
			_fallbackEventSystem = OWUIFactory.EnsureFallbackEventSystemIfMissing();
		}
		if (!_editorFocused)
		{
			var events = EventSystem.current;
			_editorFocused = true;
			_editorReady = false;
			_editorPreviousSelection = events != null ? events.currentSelectedGameObject : null;
		}
		_editorCanvas.SetActive(true);
		if (forceScrollReset)
		{
			ResetEditorScroll();
		}

		var credits = LoadManager.GetCurrentScene() == OWScene.Credits_Final;
		var spectating = SpectateManager.Instance != null && SpectateManager.Instance.IsSpectating;

		_editorTitle.text = TravelJournalText.L("Travel Journal", "旅行笔记");
		OWUIFactory.RefreshTextFont(_editorTitle);

		var status = _synced
			? TravelJournalText.L("Synced with companions", "已与陪玩同伴同步")
			: TravelJournalText.L("Local / syncing", "本地 / 同步中");
		if (spectating)
		{
			status += TravelJournalText.L("   ·   spectating", "   ·   观战中");
		}
		_editorStatus.text = status;
		_editorStatus.color = _synced ? OWUITheme.LiveGreen : OWUITheme.WarmGold;
		OWUIFactory.RefreshTextFont(_editorStatus);

		_newNoteBtn.Label.text = TravelJournalText.L("New Note", "新建笔记");
		OWUIFactory.RefreshTextFont(_newNoteBtn.Label);
		_closeEditorBtn.Label.text = TravelJournalText.L("Close", "关闭");
		OWUIFactory.RefreshTextFont(_closeEditorBtn.Label);

		var ownCount = _entries.Count(x => x != null && !x.Deleted && x.LocalOwner);
		var totalCount = _entries.Count(x => x != null && !x.Deleted);
		_editorSummaryText.text = TravelJournalText.L(
			$"My notes: {ownCount}   ·   Visible notes: {totalCount}   ·   Private by default. Only the author can edit or delete.",
			$"我的笔记：{ownCount}   ·   可见笔记：{totalCount}   ·   默认私密，只有作者能编辑或删除。");
		OWUIFactory.RefreshTextFont(_editorSummaryText);

		_creditsBar.SetActive(credits);
		if (credits)
		{
			_creditsBannerText.text = TravelJournalText.L(
				"Select notes for the memorial. You can change your choices until the credits end.",
				"字幕结束时，只有勾选「收入纪念册」的笔记才会向全队公开。");
			OWUIFactory.RefreshTextFont(_creditsBannerText);

			_publishAllBtn.Label.text = TravelJournalText.L("Publish all", "全部公开");
			OWUIFactory.RefreshTextFont(_publishAllBtn.Label);
			_publishNoneBtn.Label.text = TravelJournalText.L("Publish none", "取消全部公开");
			OWUIFactory.RefreshTextFont(_publishNoneBtn.Label);
		}

		RefreshEntryListUI();
		RefreshEntryDetailUI(credits);

		_escFooterBadge.SetKey(Key.Escape);
		_escFooterText.text = TravelJournalText.L("Close   ·   Also available while spectating", "关闭   ·   观战时也可编辑");
		OWUIFactory.RefreshTextFont(_escFooterText);
		EnsureEditorSelection();
	}

	private static bool IsNativeMenuInput(EventSystem events)
	{
		if (events == null || !events.sendNavigationEvents)
		{
			return false;
		}
		if (events.currentInputModule is UnityEngine.InputSystem.UI.InputSystemUIInputModule fallbackModule
			&& fallbackModule.isActiveAndEnabled)
		{
			return true;
		}
		return events.currentInputModule is OWMenuInputModule module
			&& module.isActiveAndEnabled
			&& OWInput.IsInputMode(InputMode.Menu | InputMode.KeyboardInput);
	}

	private bool IsValidEditorSelection(GameObject selected)
	{
		if (selected == null || _editorCanvas == null || !_editorCanvas.activeInHierarchy)
		{
			return false;
		}
		if (!selected.activeInHierarchy || !selected.transform.IsChildOf(_editorCanvas.transform))
		{
			return false;
		}
		var selectable = selected.GetComponent<Selectable>();
		return selectable != null && (selectable is Button || selectable is InputField) && selectable.IsInteractable();
	}

	private void AddEditorControl(List<Selectable> controls, Selectable control)
	{
		if (control == null || !control.gameObject.activeInHierarchy || !control.IsInteractable())
		{
			return;
		}
		if (control.navigation.mode == Navigation.Mode.None || controls.Contains(control))
		{
			return;
		}
		controls.Add(control);
	}

	private void CollectEditorControls(List<Selectable> controls)
	{
		AddEditorControl(controls, _newNoteBtn?.Button);
		AddEditorControl(controls, _closeEditorBtn?.Button);
		if (_creditsBar != null && _creditsBar.activeInHierarchy)
		{
			AddEditorControl(controls, _publishAllBtn?.Button);
			AddEditorControl(controls, _publishNoneBtn?.Button);
		}
		for (var i = 0; i < _listRows.Count; i++)
		{
			AddEditorControl(controls, _listRows[i]?.Button?.Button);
		}
		AddEditorControl(controls, _inMemorialBtn?.Button);
		AddEditorControl(controls, _companionsVisBtn?.Button);
		AddEditorControl(controls, _privateVisBtn?.Button);
		AddEditorControl(controls, _noteInputField);
		AddEditorControl(controls, _deleteBtn?.Button);
	}

	private Selectable FindFirstEditorControl()
	{
		var controls = new List<Selectable>();
		CollectEditorControls(controls);
		return controls.Count > 0 ? controls[0] : null;
	}

	private void SelectEditorControl(Selectable target, bool immediate = false)
	{
		if (target == null || !target.gameObject.activeInHierarchy)
		{
			return;
		}
		var events = EventSystem.current;
		if (events == null)
		{
			return;
		}
		if (!immediate)
		{
			// Same selection path as OWUIFactory.SelectFirst, but queued on the active
			// module so a fallback EventSystem cannot stall behind another module.
			var module = events.currentInputModule as OWMenuInputModule;
			if (module != null && module.isActiveAndEnabled)
			{
				module.SelectOnNextUpdate(target);
				return;
			}
		}
		events.SetSelectedGameObject(target.gameObject);
	}

	private bool IsEditorScrollbar(GameObject go)
	{
		if (go == null) return false;
		var sb = go.GetComponent<Scrollbar>();
		if (sb == null) return false;
		return sb == _listScrollView?.ScrollRect?.verticalScrollbar
			|| sb == _editorScrollView?.ScrollRect?.verticalScrollbar;
	}

	private void EnsureEditorSelection(bool forceFromScrollbar = false)
	{
		if (_editorCanvas == null || !_editorCanvas.activeInHierarchy)
		{
			return;
		}
		var events = EventSystem.current;
		if (events == null)
		{
			return;
		}
		var selected = events.currentSelectedGameObject;
		if (IsValidEditorSelection(selected))
		{
			_lastValidEditorSelection = selected.GetComponent<Selectable>();
			return;
		}
		if (!forceFromScrollbar && IsEditorScrollbar(selected))
		{
			// Don't hijack focus to New Note while the user clicks/drags a scrollbar.
			return;
		}
		var target = (_lastValidEditorSelection != null
			&& IsValidEditorSelection(_lastValidEditorSelection.gameObject)
			&& _lastValidEditorSelection.navigation.mode != Navigation.Mode.None)
			? _lastValidEditorSelection
			: FindFirstEditorControl();
		if (target != null)
		{
			SelectEditorControl(target);
		}
	}

	private static MoveDirection ReadEditorMoveDirection(Keyboard kb, Gamepad pad)
	{
		if (kb != null)
		{
			if (kb.upArrowKey.wasPressedThisFrame) return MoveDirection.Up;
			if (kb.downArrowKey.wasPressedThisFrame) return MoveDirection.Down;
			if (kb.leftArrowKey.wasPressedThisFrame) return MoveDirection.Left;
			if (kb.rightArrowKey.wasPressedThisFrame) return MoveDirection.Right;
		}
		if (pad != null)
		{
			if (pad.dpad.up.wasPressedThisFrame || pad.leftStick.up.wasPressedThisFrame) return MoveDirection.Up;
			if (pad.dpad.down.wasPressedThisFrame || pad.leftStick.down.wasPressedThisFrame) return MoveDirection.Down;
			if (pad.dpad.left.wasPressedThisFrame || pad.leftStick.left.wasPressedThisFrame) return MoveDirection.Left;
			if (pad.dpad.right.wasPressedThisFrame || pad.leftStick.right.wasPressedThisFrame) return MoveDirection.Right;
		}
		return MoveDirection.None;
	}

	private static void DispatchEditorMove(EventSystem events, GameObject selected, MoveDirection direction)
	{
		if (events == null || selected == null)
		{
			return;
		}
		var data = new AxisEventData(events)
		{
			moveDir = direction,
			moveVector = direction switch
			{
				MoveDirection.Up => Vector2.up,
				MoveDirection.Down => Vector2.down,
				MoveDirection.Left => Vector2.left,
				MoveDirection.Right => Vector2.right,
				_ => Vector2.zero
			}
		};
		ExecuteEvents.Execute(selected, data, ExecuteEvents.moveHandler);
	}

	private void MoveEditorTab(int direction)
	{
		var events = EventSystem.current;
		if (events == null)
		{
			return;
		}
		var controls = new List<Selectable>();
		CollectEditorControls(controls);
		if (controls.Count == 0)
		{
			return;
		}
		var current = events.currentSelectedGameObject;
		var index = controls.FindIndex(c => c.gameObject == current);
		if (index < 0)
		{
			index = direction > 0 ? controls.Count - 1 : 0;
		}
		var next = (index + direction + controls.Count) % controls.Count;
		SelectEditorControl(controls[next], immediate: true);
	}

	private void TickEditorInput()
	{
		if (_editorCanvas == null || !_editorCanvas.activeInHierarchy)
		{
			return;
		}
		var events = EventSystem.current;
		if (events == null)
		{
			return;
		}
		if (!Application.isFocused)
		{
			_editorReady = false;
			return;
		}
		var selected = events.currentSelectedGameObject;
		var kb = Keyboard.current;
		var pad = Gamepad.current;
		var navOrConfirmPressed = ReadEditorMoveDirection(kb, pad) != MoveDirection.None
			|| kb?.tabKey.wasPressedThisFrame == true
			|| kb?.enterKey.wasPressedThisFrame == true
			|| kb?.numpadEnterKey.wasPressedThisFrame == true
			|| pad?.buttonSouth.wasPressedThisFrame == true;
		if (IsEditorScrollbar(selected))
		{
			if (navOrConfirmPressed)
			{
				EnsureEditorSelection(forceFromScrollbar: true);
			}
			return;
		}
		if (!IsValidEditorSelection(selected))
		{
			EnsureEditorSelection();
			_editorReady = false;
			return;
		}
		if (!_editorReady)
		{
			_editorReady = true;
			return; // Don't consume the key that opened the journal.
		}

		if (IsTextInputFocused())
		{
			if (pad?.buttonEast.wasPressedThisFrame == true)
			{
				CommitDirtyText();
				ClearTextFocus();
			}
			return;
		}
		if (pad?.buttonEast.wasPressedThisFrame == true)
		{
			CloseJournalInternal();
			return;
		}

		var nativeMenu = IsNativeMenuInput(events);
		var direction = ReadEditorMoveDirection(kb, pad);
		if (direction != MoveDirection.None)
		{
			if (!nativeMenu)
			{
				DispatchEditorMove(events, selected, direction);
			}
			return;
		}
		if (kb?.tabKey.wasPressedThisFrame == true)
		{
			var backward = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
			MoveEditorTab(backward ? -1 : 1);
			return;
		}

		var keyboardConfirm = kb != null && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame);
		var gamepadConfirm = pad?.buttonSouth.wasPressedThisFrame == true;
		if (selected.GetComponent<Selectable>() is InputField)
		{
			// OWMenuInputModule only submits input fields with Enter; InputSystemUIInputModule handles gamepad A itself.
			var usingFallbackModule = events.currentInputModule is UnityEngine.InputSystem.UI.InputSystemUIInputModule fb && fb.isActiveAndEnabled;
			if ((!usingFallbackModule && gamepadConfirm) || (!nativeMenu && keyboardConfirm))
			{
				ExecuteEvents.Execute(selected, new BaseEventData(events), ExecuteEvents.submitHandler);
			}
			return;
		}
		if (!nativeMenu && (keyboardConfirm || gamepadConfirm))
		{
			ExecuteEvents.Execute(selected, new BaseEventData(events), ExecuteEvents.submitHandler);
		}
	}

	private void RefreshEntryListUI()
	{
		var entries = VisibleEntriesForList();
		_listEmptyText.gameObject.SetActive(entries.Count == 0);
		if (entries.Count == 0)
		{
			_listEmptyText.text = TravelJournalText.L(
				"No notes yet. Select New Note to record this moment.",
				"还没有笔记。点击“新建笔记”记下此刻。");
			OWUIFactory.RefreshTextFont(_listEmptyText);
		}

		while (_listRows.Count < entries.Count)
		{
			_listRows.Add(CreateJournalListRow());
		}

		for (var i = 0; i < _listRows.Count; i++)
		{
			var row = _listRows[i];
			if (i >= entries.Count)
			{
				row.Button.Rect.gameObject.SetActive(false);
				continue;
			}

			var entry = entries[i];
			var selected = entry.Id == _selectedId;
			row.Button.Rect.gameObject.SetActive(true);
			row.Button.Visual.SetActiveState(selected);

			var title = Snippet(entry);
			var meta = $"{TravelJournalText.AuthorLabel(entry)} · {TravelJournalText.LoopLabel(entry.LoopCount)} · {TravelJournalText.TagLabel(entry.Visibility)}";
			var lang = Companion.CompanionSession.Chinese ? "zh" : "en";
			var renderKey = $"{entry.Id}|{selected}|{entry.LocalOwner}|{lang}|{title}|{meta}";
			if (row.RenderKey != renderKey)
			{
				row.RenderKey = renderKey;
				row.TitleText.text = title;
				row.TitleText.color = selected
					? OWUITheme.WarmGold
					: (entry.LocalOwner ? OWUITheme.SoftWhite : OWUITheme.SignalCyan);
				OWUIFactory.RefreshTextFont(row.TitleText);

				row.MetaText.text = meta;
				row.MetaText.color = selected ? OWUITheme.SoftWhite : OWUITheme.MutedText;
				OWUIFactory.RefreshTextFont(row.MetaText);
			}

			if (row.BoundId != entry.Id)
			{
				var capturedId = entry.Id;
				row.BoundId = capturedId;
				row.Button.Button.onClick.RemoveAllListeners();
				row.Button.Button.onClick.AddListener(() =>
				{
					CommitDirtyText();
					_selectedId = capturedId;
					_deleteConfirmId = null;
					_deleteConfirmAt = 0f;
					ClearTextFocus();
					ResetEditorScroll();
					RefreshEditorUI(forceScrollReset: false);
				});
			}
		}
	}

	private void RefreshEntryDetailUI(bool credits)
	{
		var entry = FindEntry(_selectedId);
		if (entry == null || entry.Deleted)
		{
			_detailEmptyRoot.SetActive(true);
			_detailContentRoot.SetActive(false);
			_detailEmptyText.text = TravelJournalText.L(
				"Select a note on the left or create a new one.\nLoop number, time, location, spectate target and author are recorded automatically.",
				"在左侧选择笔记，或新建一条。\n循环编号、时间、地点、观战目标与作者会自动记录。");
			OWUIFactory.RefreshTextFont(_detailEmptyText);
			_boundEntryId = null;
			return;
		}

		_detailEmptyRoot.SetActive(false);
		_detailContentRoot.SetActive(true);

		var own = entry.LocalOwner;
		_authorText.text = TravelJournalText.AuthorLabel(entry) +
			(own ? TravelJournalText.L("  (me)", "  （我）") : TravelJournalText.L("  (companion)", "  （陪玩同伴）"));
		_authorText.color = own ? OWUITheme.WarmGold : OWUITheme.SignalCyan;
		OWUIFactory.RefreshTextFont(_authorText);

		_visibilityTagText.text = TravelJournalText.TagLabel(entry.Visibility);
		_visibilityTagText.color = entry.Visibility == JournalVisibility.All ? OWUITheme.PrimaryAmber : OWUITheme.MutedText;
		OWUIFactory.RefreshTextFont(_visibilityTagText);

		_metaLineText.text = TravelJournalText.MetaLine(entry);
		OWUIFactory.RefreshTextFont(_metaLineText);

		var created = TravelJournalText.FormatSavedTime(entry.CreatedTicks);
		_recordedTimeText.gameObject.SetActive(!string.IsNullOrEmpty(created));
		if (!string.IsNullOrEmpty(created))
		{
			_recordedTimeText.text = TravelJournalText.L("Recorded: " + created, "记录于：" + created);
			OWUIFactory.RefreshTextFont(_recordedTimeText);
		}

		_visibilityHeaderLabel.text = TravelJournalText.L("Visibility", "可见范围");
		OWUIFactory.RefreshTextFont(_visibilityHeaderLabel);

		_inMemorialBtn.Rect.gameObject.SetActive(credits);
		if (credits)
		{
			var inMem = _publication.Includes(entry);
			_inMemorialBtn.Label.text = TravelJournalText.L("In memorial", "收入纪念册");
			OWUIFactory.RefreshTextFont(_inMemorialBtn.Label);
			_inMemorialBtn.Button.interactable = own;
			_inMemorialBtn.Visual.SetActiveState(inMem);
		}

		_companionsVisBtn.Label.text = TravelJournalText.L("Companions", "陪玩共享");
		OWUIFactory.RefreshTextFont(_companionsVisBtn.Label);
		_companionsVisBtn.Button.interactable = own;
		_companionsVisBtn.Visual.SetActiveState(entry.Visibility == JournalVisibility.All);

		_privateVisBtn.Label.text = TravelJournalText.L("Private", "私密");
		OWUIFactory.RefreshTextFont(_privateVisBtn.Label);
		_privateVisBtn.Button.interactable = own;
		_privateVisBtn.Visual.SetActiveState(entry.Visibility == JournalVisibility.Private);

		_visibilityHelpText.text = TravelJournalText.L(
			"Live sharing applies only to companions. Select memorial notes separately during credits.",
			"陪玩共享只对同房间的陪玩者生效。字幕期间可单独勾选要收入纪念册的笔记。");
		OWUIFactory.RefreshTextFont(_visibilityHelpText);

		_noteInputField.gameObject.SetActive(own);
		_readonlyBodyText.gameObject.SetActive(!own);

		var textValue = entry.Text ?? "";
		if (own)
		{
			if (_boundEntryId != entry.Id || (!_noteInputField.isFocused && _noteInputField.text != textValue))
			{
				_syncingInput = true;
				_noteInputField.SetTextWithoutNotify(textValue);
				_syncingInput = false;
				_boundEntryId = entry.Id;
			}
			OWUIFactory.RefreshTextFont(_noteInputField.textComponent);
			OWUIFactory.RefreshTextFont(_noteInputField.placeholder as Text);
			UpdateEditableBodyHeight();
		}
		else
		{
			_boundEntryId = entry.Id;
			_readonlyBodyText.text = textValue;
			OWUIFactory.RefreshTextFont(_readonlyBodyText);
		}

		_deleteBtn.Rect.gameObject.SetActive(own);
		if (own)
		{
			var confirming = _deleteConfirmId == entry.Id && Time.unscaledTime < _deleteConfirmAt + 3f;
			_deleteBtn.Label.text = confirming
				? TravelJournalText.L("Delete this note?", "确认删除？")
				: TravelJournalText.L("Delete note", "删除笔记");
			OWUIFactory.RefreshTextFont(_deleteBtn.Label);
			_deleteBtn.Visual.SetActiveState(false, danger: confirming);

			_footerInfoText.text = TravelJournalText.L(
				$"{textValue.Length} / {JournalLimits.MaxTextLength} characters",
				$"{textValue.Length} / {JournalLimits.MaxTextLength} 字");
			OWUIFactory.RefreshTextFont(_footerInfoText);
		}
		else
		{
			_footerInfoText.text = TravelJournalText.L(
				"Read-only: only the author can edit or delete this note.",
				"只读：只有作者可以编辑或删除这条笔记。");
			OWUIFactory.RefreshTextFont(_footerInfoText);
		}
	}

	private void UpdateEditableBodyHeight()
	{
		if (_noteInputLayout == null || _noteInputField == null || _editorScrollView?.Viewport == null)
		{
			return;
		}
		var viewportHeight = Mathf.Max(220f, _editorScrollView.Viewport.rect.height);
		var preferred = _noteInputField.textComponent.preferredHeight + 32f;
		_noteInputLayout.minHeight = viewportHeight;
		_noteInputLayout.preferredHeight = Mathf.Max(viewportHeight, preferred);
	}

	private JournalListRowUI CreateJournalListRow()
	{
		var btn = OWUIFactory.CreateButton(
			_listScrollView.Content,
			"EntryRow",
			"",
			null,
			19,
			secondary: true,
			playToggleSound: true,
			alignment: TextAnchor.UpperLeft,
			wrap: true);
		btn.Label.gameObject.SetActive(false);

		var layout = btn.Rect.gameObject.AddComponent<LayoutElement>();
		layout.minHeight = 82f;
		layout.preferredHeight = 82f;

		var col = OWUIFactory.CreateRect("TextColumn", btn.Rect);
		OWUIFactory.Stretch(col);
		col.gameObject.AddComponent<RectMask2D>();
		var vlg = col.gameObject.AddComponent<VerticalLayoutGroup>();
		vlg.padding = new RectOffset(16, 12, 10, 10);
		vlg.spacing = 4f;
		vlg.childAlignment = TextAnchor.UpperLeft;
		vlg.childControlWidth = true;
		vlg.childControlHeight = true;
		vlg.childForceExpandWidth = true;
		vlg.childForceExpandHeight = false;

		var title = OWUIFactory.CreateText(col, "Snippet", "", 19, OWUITheme.SoftWhite, TextAnchor.UpperLeft, FontStyle.Bold);
		title.horizontalOverflow = HorizontalWrapMode.Overflow;
		title.verticalOverflow = VerticalWrapMode.Truncate;
		title.gameObject.AddComponent<LayoutElement>().preferredHeight = 28f;

		var meta = OWUIFactory.CreateText(col, "Meta", "", 15, OWUITheme.MutedText, TextAnchor.UpperLeft, FontStyle.Normal, wrap: true);
		meta.gameObject.AddComponent<LayoutElement>().preferredHeight = 30f;

		return new JournalListRowUI
		{
			Button = btn,
			TitleText = title,
			MetaText = meta
		};
	}

	private void EnsureEditorBuilt()
	{
		if (_editorCanvas != null)
		{
			return;
		}

		_editorCanvas = OWUIFactory.CreateCanvas("QSB_TravelJournalCanvas", 110, true, out _);
		_editorCanvas.transform.SetParent(transform, false);
		OWUIFactory.CreateBackdropBlocker(_editorCanvas.transform);

		var panel = OWUIFactory.CreateFramedPanel(
			_editorCanvas.transform,
			"JournalWindow",
			OWUITheme.PanelBackground,
			OWUITheme.PrimaryAmber,
			true,
			out _,
			out _);
		panel.anchorMin = new Vector2(0.5f, 0.5f);
		panel.anchorMax = new Vector2(0.5f, 0.5f);
		panel.pivot = new Vector2(0.5f, 0.5f);
		panel.sizeDelta = new Vector2(1540f, 900f);

		var rootVlg = panel.gameObject.AddComponent<VerticalLayoutGroup>();
		rootVlg.padding = new RectOffset(32, 32, 24, 20);
		rootVlg.spacing = 10f;
		rootVlg.childAlignment = TextAnchor.UpperLeft;
		rootVlg.childControlWidth = true;
		rootVlg.childControlHeight = true;
		rootVlg.childForceExpandWidth = true;
		rootVlg.childForceExpandHeight = false;

		// Header row
		var header = CreateSimpleRow(panel, 46f, 14f);
		var badgeDot = OWUIFactory.CreateRect("TitleAccent", header);
		badgeDot.gameObject.AddComponent<LayoutElement>().preferredWidth = 14f;
		var dotImg = badgeDot.gameObject.AddComponent<Image>();
		dotImg.sprite = OWUIKeyIcons.DiamondSprite;
		dotImg.color = OWUITheme.PrimaryAmber;
		dotImg.preserveAspect = true;
		dotImg.raycastTarget = false;

		_editorTitle = OWUIFactory.CreateText(header, "Title", "", 30, OWUITheme.PrimaryAmber, TextAnchor.MiddleLeft, FontStyle.Bold);
		_editorTitle.gameObject.AddComponent<LayoutElement>().preferredWidth = 240f;

		_editorStatus = OWUIFactory.CreateText(header, "SyncStatus", "", 18, OWUITheme.LiveGreen);
		_editorStatus.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

		_newNoteBtn = OWUIFactory.CreateButton(header, "NewNote", "", () =>
		{
			CreateNewEntry();
			RefreshEditorUI(forceScrollReset: true);
		}, 19, playToggleSound: true);
		_newNoteBtn.Rect.gameObject.AddComponent<LayoutElement>().preferredWidth = 175f;

		_closeEditorBtn = OWUIFactory.CreateButton(header, "CloseEditor", "", () => CloseJournalInternal(), 19, secondary: true);
		_closeEditorBtn.Rect.gameObject.AddComponent<LayoutElement>().preferredWidth = 120f;

		_editorSummaryText = OWUIFactory.CreateText(panel, "Summary", "", 16, OWUITheme.MutedText);
		_editorSummaryText.gameObject.AddComponent<LayoutElement>().preferredHeight = 24f;

		// Credits bar
		var creditsPanel = OWUIFactory.CreateFramedPanel(panel, "CreditsBar", OWUITheme.PanelSecondaryBackground, OWUITheme.BorderNormal, false, out _, out _);
		creditsPanel.gameObject.AddComponent<LayoutElement>().preferredHeight = 46f;
		var creditsHlg = creditsPanel.gameObject.AddComponent<HorizontalLayoutGroup>();
		creditsHlg.padding = new RectOffset(14, 10, 6, 6);
		creditsHlg.spacing = 10f;
		creditsHlg.childAlignment = TextAnchor.MiddleLeft;
		creditsHlg.childControlWidth = true;
		creditsHlg.childControlHeight = true;
		creditsHlg.childForceExpandWidth = false;
		creditsHlg.childForceExpandHeight = true;

		_creditsBannerText = OWUIFactory.CreateText(creditsPanel, "CreditsNote", "", 17, OWUITheme.WarmGold);
		_creditsBannerText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

		_publishAllBtn = OWUIFactory.CreateButton(creditsPanel, "PublishAll", "", () =>
		{
			SetAllPublic(true);
			RefreshEditorUI(forceScrollReset: false);
		}, 17, playToggleSound: true, showAccentBar: false);
		_publishAllBtn.Rect.gameObject.AddComponent<LayoutElement>().preferredWidth = 148f;

		_publishNoneBtn = OWUIFactory.CreateButton(creditsPanel, "PublishNone", "", () =>
		{
			SetAllPublic(false);
			RefreshEditorUI(forceScrollReset: false);
		}, 17, secondary: true, playToggleSound: true, showAccentBar: false);
		_publishNoneBtn.Rect.gameObject.AddComponent<LayoutElement>().preferredWidth = 165f;
		_creditsBar = creditsPanel.gameObject;

		OWUIFactory.CreateDivider(panel, OWUITheme.BorderNormal, 1.5f);

		// Main split area
		var split = OWUIFactory.CreateRect("SplitBody", panel);
		split.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
		var splitHlg = split.gameObject.AddComponent<HorizontalLayoutGroup>();
		splitHlg.spacing = 18f;
		splitHlg.childAlignment = TextAnchor.UpperLeft;
		splitHlg.childControlWidth = true;
		splitHlg.childControlHeight = true;
		splitHlg.childForceExpandWidth = false;
		splitHlg.childForceExpandHeight = true;

		// Left list container
		var leftBox = OWUIFactory.CreateFramedPanel(split, "ListPane", OWUITheme.PanelSecondaryBackground, OWUITheme.BorderSubtle, false, out _, out _);
		leftBox.gameObject.AddComponent<LayoutElement>().preferredWidth = 450f;
		var leftVlg = leftBox.gameObject.AddComponent<VerticalLayoutGroup>();
		leftVlg.padding = new RectOffset(10, 10, 10, 10);
		leftVlg.spacing = 6f;
		leftVlg.childAlignment = TextAnchor.UpperLeft;
		leftVlg.childControlWidth = true;
		leftVlg.childControlHeight = true;
		leftVlg.childForceExpandWidth = true;
		leftVlg.childForceExpandHeight = false;

		_listEmptyText = OWUIFactory.CreateText(leftBox, "ListEmpty", "", 18, OWUITheme.MutedText, TextAnchor.UpperLeft, FontStyle.Normal, wrap: true);
		_listEmptyText.gameObject.AddComponent<LayoutElement>().preferredHeight = 72f;

		_listScrollView = OWUIFactory.CreateScrollView(leftBox, "EntryListScroll", 8f);
		_listScrollView.ScrollRect.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
		_listScrollView.ScrollRect.gameObject.AddComponent<ScrollRectAutoScroller>();

		// Right detail container
		var rightBox = OWUIFactory.CreateFramedPanel(split, "DetailPane", OWUITheme.PanelSecondaryBackground, OWUITheme.BorderSubtle, false, out _, out _);
		rightBox.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

		_detailEmptyRoot = OWUIFactory.CreateRect("DetailEmpty", rightBox).gameObject;
		OWUIFactory.Stretch(_detailEmptyRoot.GetComponent<RectTransform>(), 28f);
		_detailEmptyText = OWUIFactory.CreateText(_detailEmptyRoot.transform, "EmptyGuide", "", 21, OWUITheme.MutedText, TextAnchor.UpperLeft, FontStyle.Normal, wrap: true);
		OWUIFactory.Stretch(_detailEmptyText.rectTransform);

		_detailContentRoot = OWUIFactory.CreateRect("DetailContent", rightBox).gameObject;
		OWUIFactory.Stretch(_detailContentRoot.GetComponent<RectTransform>(), 22f);
		var detailVlg = _detailContentRoot.AddComponent<VerticalLayoutGroup>();
		detailVlg.spacing = 8f;
		detailVlg.childAlignment = TextAnchor.UpperLeft;
		detailVlg.childControlWidth = true;
		detailVlg.childControlHeight = true;
		detailVlg.childForceExpandWidth = true;
		detailVlg.childForceExpandHeight = false;

		var authorRow = CreateSimpleRow(_detailContentRoot.transform, 32f, 12f);
		_authorText = OWUIFactory.CreateText(authorRow, "Author", "", 23, OWUITheme.WarmGold, TextAnchor.MiddleLeft, FontStyle.Bold);
		_authorText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
		_visibilityTagText = OWUIFactory.CreateText(authorRow, "VisTag", "", 18, OWUITheme.MutedText, TextAnchor.MiddleRight);
		_visibilityTagText.gameObject.AddComponent<LayoutElement>().preferredWidth = 160f;

		_metaLineText = OWUIFactory.CreateText(_detailContentRoot.transform, "MetaLine", "", 17, OWUITheme.MutedText);
		_metaLineText.gameObject.AddComponent<LayoutElement>().preferredHeight = 24f;

		_recordedTimeText = OWUIFactory.CreateText(_detailContentRoot.transform, "RecordedTime", "", 16, OWUITheme.MutedText);
		_recordedTimeText.gameObject.AddComponent<LayoutElement>().preferredHeight = 22f;

		var visRow = CreateSimpleRow(_detailContentRoot.transform, 36f, 10f);
		_visibilityHeaderLabel = OWUIFactory.CreateText(visRow, "VisLabel", "", 18, OWUITheme.SoftWhite);
		_visibilityHeaderLabel.gameObject.AddComponent<LayoutElement>().preferredWidth = 110f;

		_inMemorialBtn = OWUIFactory.CreateButton(visRow, "InMemorialBtn", "", () =>
		{
			var entry = FindEntry(_selectedId);
			if (entry != null && entry.LocalOwner)
			{
				_publication.Select(entry, !_publication.Includes(entry));
				RefreshEditorUI(forceScrollReset: false);
			}
		}, 17, secondary: true, playToggleSound: true, showAccentBar: false);
		_inMemorialBtn.Rect.gameObject.AddComponent<LayoutElement>().preferredWidth = 185f;

		_companionsVisBtn = OWUIFactory.CreateButton(visRow, "CompanionsBtn", "", () =>
		{
			var entry = FindEntry(_selectedId);
			if (entry != null && entry.LocalOwner && entry.Visibility != JournalVisibility.All)
			{
				SetEntryVisibility(entry, JournalVisibility.All);
				RefreshEditorUI(forceScrollReset: false);
			}
		}, 17, secondary: true, playToggleSound: true, showAccentBar: false);
		_companionsVisBtn.Rect.gameObject.AddComponent<LayoutElement>().preferredWidth = 148f;

		_privateVisBtn = OWUIFactory.CreateButton(visRow, "PrivateBtn", "", () =>
		{
			var entry = FindEntry(_selectedId);
			if (entry != null && entry.LocalOwner && entry.Visibility != JournalVisibility.Private)
			{
				SetEntryVisibility(entry, JournalVisibility.Private);
				RefreshEditorUI(forceScrollReset: false);
			}
		}, 17, secondary: true, playToggleSound: true, showAccentBar: false);
		_privateVisBtn.Rect.gameObject.AddComponent<LayoutElement>().preferredWidth = 130f;

		_visibilityHelpText = OWUIFactory.CreateText(_detailContentRoot.transform, "VisHelp", "", 15, OWUITheme.MutedText, TextAnchor.MiddleLeft, FontStyle.Normal, wrap: true);
		_visibilityHelpText.gameObject.AddComponent<LayoutElement>().preferredHeight = 36f;

		// Scrollable editor / reader body
		_editorScrollView = OWUIFactory.CreateScrollView(_detailContentRoot.transform, "BodyScroll", 0f);
		_editorScrollView.ScrollRect.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;

		_noteInputField = OWUIFactory.CreateInputField(_editorScrollView.Content, "NoteInput", "", JournalLimits.MaxTextLength, 20, multiline: true);
		_noteInputField.shouldActivateOnSelect = false;
		_noteInputLayout = _noteInputField.gameObject.AddComponent<LayoutElement>();
		_noteInputLayout.minHeight = 320f;
		_noteInputLayout.preferredHeight = 320f;
		_noteInputField.onValueChanged.AddListener(val =>
		{
			if (_syncingInput) return;
			var entry = FindEntry(_selectedId);
			if (entry != null && entry.LocalOwner && !entry.Deleted && entry.Text != val)
			{
				entry.Text = val;
				MarkTextDirty(entry);
				OWUIFactory.RefreshTextFont(_noteInputField.textComponent);
				UpdateEditableBodyHeight();
				RefreshEntryListUI();
				_footerInfoText.text = TravelJournalText.L(
					$"{val.Length} / {JournalLimits.MaxTextLength} characters",
					$"{val.Length} / {JournalLimits.MaxTextLength} 字");
			}
		});

		_readonlyBodyText = OWUIFactory.CreateText(_editorScrollView.Content, "ReadonlyBody", "", 20, OWUITheme.SoftWhite, TextAnchor.UpperLeft, FontStyle.Normal, wrap: true);
		DisableScrollbarNavigation(_listScrollView);
		DisableScrollbarNavigation(_editorScrollView);

		// Detail footer
		var detailFooter = CreateSimpleRow(_detailContentRoot.transform, 38f, 12f);
		_footerInfoText = OWUIFactory.CreateText(detailFooter, "FooterInfo", "", 16, OWUITheme.MutedText);
		_footerInfoText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

		_deleteBtn = OWUIFactory.CreateButton(detailFooter, "DeleteBtn", "", () =>
		{
			var entry = FindEntry(_selectedId);
			if (entry == null || !entry.LocalOwner) return;
			var confirming = _deleteConfirmId == entry.Id && Time.unscaledTime < _deleteConfirmAt + 3f;
			if (confirming)
			{
				DeleteEntry(entry);
				_deleteConfirmId = null;
				_deleteConfirmAt = 0f;
				OWUITheme.PlayNegative();
			}
			else
			{
				_deleteConfirmId = entry.Id;
				_deleteConfirmAt = Time.unscaledTime;
			}
			RefreshEditorUI(forceScrollReset: false);
		}, 17, secondary: true, playToggleSound: true, showAccentBar: false);
		_deleteBtn.Rect.gameObject.AddComponent<LayoutElement>().preferredWidth = 190f;

		// Window bottom hint bar
		var bottomHint = CreateSimpleRow(panel, 28f, 8f);
		_escFooterBadge = OWUIFactory.CreateKeyBadge(bottomHint, Key.Escape, 22f);
		_escFooterText = OWUIFactory.CreateText(bottomHint, "EscHint", "", 16, OWUITheme.MutedText);

		_editorCanvas.SetActive(false);
	}

	private static void DisableScrollbarNavigation(OWUIScrollViewRefs scrollView)
	{
		var scrollbar = scrollView?.ScrollRect?.verticalScrollbar;
		if (scrollbar == null)
		{
			return;
		}
		var navigation = scrollbar.navigation;
		navigation.mode = Navigation.Mode.None;
		scrollbar.navigation = navigation;
	}

	#endregion

	#region Travel Memorial UI

	private bool _memorialReady;
	private GameObject _previousSelection;
	private bool _memorialFocused;

	private void TickMemorialInput()
	{
		var events = UnityEngine.EventSystems.EventSystem.current;
		var next = _continueMemorialBtn.Button;
		var save = _saveMemorialBtn.Button;
		if (!_memorialFocused)
		{
			_previousSelection = events?.currentSelectedGameObject;
			_memorialFocused = true;
		}
		if (!next.interactable || !Application.isFocused)
		{
			_memorialReady = false;
			return;
		}
		var selected = events?.currentSelectedGameObject;
		var kb = Keyboard.current;
		var pad = Gamepad.current;
		var pointerDown = UnityEngine.InputSystem.Mouse.current?.leftButton.isPressed == true;
		var onMemorialScrollbar = selected != null
			&& selected.GetComponent<Scrollbar>() == _memorialScrollView?.ScrollRect?.verticalScrollbar;
		if (selected == next.gameObject || selected == save.gameObject)
		{
			_lastMemorialSelection = selected;
		}
		else if (!onMemorialScrollbar || !pointerDown)
		{
			var target = (_lastMemorialSelection == save.gameObject && save.interactable)
				? save.gameObject
				: next.gameObject;
			if (events != null)
			{
				var targetSelectable = target.GetComponent<Selectable>();
				if (events.currentInputModule is OWMenuInputModule mod && mod.isActiveAndEnabled && targetSelectable != null)
				{
					mod.SelectOnNextUpdate(targetSelectable);
				}
				else
				{
					events.SetSelectedGameObject(target);
				}
			}
			selected = target;
		}
		if (!_memorialReady)
		{
			_memorialReady = true;
			return; // Don't consume the key that closed the credits.
		}

		var scroll = (pad?.rightStick.y.ReadValue() ?? 0f)
			+ (kb?.pageUpKey.isPressed == true ? 1 : 0) - (kb?.pageDownKey.isPressed == true ? 1 : 0);
		if (scroll != 0 && _memorialScrollView?.ScrollRect != null)
		{
			var view = _memorialScrollView.ScrollRect;
			view.verticalNormalizedPosition = Mathf.Clamp01(view.verticalNormalizedPosition + scroll * Time.unscaledDeltaTime);
		}
		if (kb?.escapeKey.wasPressedThisFrame == true || pad?.buttonEast.wasPressedThisFrame == true)
		{
			ContinueFromMemorial();
			return;
		}
		// Post-credits can run without the game's menu input module.
		var nativeMenu = IsNativeMenuInput(events);
		if (kb?.tabKey.wasPressedThisFrame == true || (!nativeMenu &&
			(kb?.leftArrowKey.wasPressedThisFrame == true || kb?.rightArrowKey.wasPressedThisFrame == true
			|| pad?.dpad.left.wasPressedThisFrame == true || pad?.dpad.right.wasPressedThisFrame == true
			|| pad?.leftStick.left.wasPressedThisFrame == true || pad?.leftStick.right.wasPressedThisFrame == true)))
		{
			events?.SetSelectedGameObject(save.interactable && selected != save.gameObject ? save.gameObject : next.gameObject);
		}
		else if (!nativeMenu && (kb?.enterKey.wasPressedThisFrame == true || kb?.numpadEnterKey.wasPressedThisFrame == true
			|| pad?.buttonSouth.wasPressedThisFrame == true))
		{
			(selected == save.gameObject && save.interactable ? save : next).onClick.Invoke();
		}
	}

	private void RefreshMemorialUI()
	{
		EnsureMemorialBuilt();
		if (_fallbackEventSystem == null)
		{
			_fallbackEventSystem = OWUIFactory.EnsureFallbackEventSystemIfMissing();
		}
		_memorialCanvas.SetActive(true);

		var entries = SortEntries(_finalPublic).ToList();
		var pending = IsMemorialPending;

		_memorialTitle.text = TravelJournalText.L("Travel Memorial", "旅行纪念册");
		OWUIFactory.RefreshTextFont(_memorialTitle);

		_memorialSubtitle.text = TravelJournalText.L(
			"Companions' public notes from this journey, ordered by loop time and author.",
			"本次旅程中陪玩同伴公开的笔记，按循环时间与作者排列。");
		OWUIFactory.RefreshTextFont(_memorialSubtitle);

		var waiting = entries.Count == 0 && pending;
		_memorialWaitingText.gameObject.SetActive(waiting);
		if (waiting)
		{
			_memorialWaitingText.text = TravelJournalText.L(
				"Waiting for companions to submit their final notes...",
				"正在等待同伴提交纪念册内容……");
			OWUIFactory.RefreshTextFont(_memorialWaitingText);
		}

		var concert = TriggerSync.WorldObjects.QSBInflationTrigger.Memorial;
		var showConcert = !string.IsNullOrEmpty(concert) && entries.Count > 0;
		while (_memorialCards.Count < entries.Count + (showConcert ? 1 : 0))
		{
			_memorialCards.Add(CreateMemorialCard());
		}

		for (var i = 0; i < _memorialCards.Count; i++)
		{
			var card = _memorialCards[i];
			if (showConcert && i == entries.Count)
			{
				card.Root.SetActive(true);
				card.HeaderText.text = TravelJournalText.L("One Last Ensemble", "最后一次合奏");
				card.HeaderText.color = OWUITheme.WarmGold;
				OWUIFactory.RefreshTextFont(card.HeaderText);
				card.MetaText.text = TravelJournalText.L("Together at the end of the universe", "我们曾在宇宙的尽头，一起演奏。");
				OWUIFactory.RefreshTextFont(card.MetaText);
				card.BodyText.text = concert;
				OWUIFactory.RefreshTextFont(card.BodyText);
				continue;
			}
			if (i >= entries.Count)
			{
				card.Root.SetActive(false);
				continue;
			}

			var entry = entries[i];
			card.Root.SetActive(true);

			var isLocalAuthor = entry.LocalOwner
				|| (entry.AuthorId != 0 && entry.AuthorId == Companion.CompanionSession.LocalId);
			card.HeaderText.text = $"{TravelJournalText.AuthorLabel(entry)}   ·   #{i + 1}";
			card.HeaderText.color = isLocalAuthor ? OWUITheme.WarmGold : OWUITheme.SignalCyan;
			OWUIFactory.RefreshTextFont(card.HeaderText);

			card.MetaText.text = TravelJournalText.MetaLine(entry);
			OWUIFactory.RefreshTextFont(card.MetaText);

			card.BodyText.text = entry.Text ?? "";
			OWUIFactory.RefreshTextFont(card.BodyText);
		}

		_memorialCountText.text = TravelJournalText.L($"{entries.Count} public note(s)", $"共 {entries.Count} 条公开笔记");
		OWUIFactory.RefreshTextFont(_memorialCountText);

		_saveMemorialBtn.Button.interactable = !pending && entries.Count > 0;
		_saveMemorialBtn.Label.text = TravelJournalText.L("Save Memorial Locally", "保存纪念册到本地");
		OWUIFactory.RefreshTextFont(_saveMemorialBtn.Label);

		_continueMemorialBtn.Button.interactable = !pending;
		_continueMemorialBtn.Label.text = TravelJournalText.L("Continue to Title", "继续前往标题画面");
		OWUIFactory.RefreshTextFont(_continueMemorialBtn.Label);

		_memorialSavedText.gameObject.SetActive(!string.IsNullOrEmpty(_memorialSavedPath));
		if (!string.IsNullOrEmpty(_memorialSavedPath))
		{
			_memorialSavedText.text = _memorialSaveFailed
				? _memorialSavedPath
				: TravelJournalText.L("Saved to: ", "已保存到：") + _memorialSavedPath;
			_memorialSavedText.color = _memorialSaveFailed ? OWUITheme.AlertRed : OWUITheme.LiveGreen;
			OWUIFactory.RefreshTextFont(_memorialSavedText);
		}
	}

	private MemorialCardUI CreateMemorialCard()
	{
		var cardRect = OWUIFactory.CreateFramedPanel(
			_memorialScrollView.Content,
			"MemorialCard",
			OWUITheme.PanelSecondaryBackground,
			OWUITheme.BorderNormal,
			false,
			out _,
			out _);

		var hlg = cardRect.gameObject.AddComponent<HorizontalLayoutGroup>();
		hlg.padding = new RectOffset(0, 18, 0, 0);
		hlg.spacing = 14f;
		hlg.childAlignment = TextAnchor.UpperLeft;
		hlg.childControlWidth = true;
		hlg.childControlHeight = true;
		hlg.childForceExpandWidth = true;
		hlg.childForceExpandHeight = true;

		var barRect = OWUIFactory.CreateRect("CardAccent", cardRect);
		var barLayout = barRect.gameObject.AddComponent<LayoutElement>();
		barLayout.preferredWidth = 4f;
		barLayout.minWidth = 4f;
		var barImg = barRect.gameObject.AddComponent<Image>();
		barImg.sprite = OWUIKeyIcons.SolidSprite;
		barImg.color = OWUITheme.PrimaryAmber;
		barImg.raycastTarget = false;

		var bodyCol = OWUIFactory.CreateRect("CardContent", cardRect);
		var vlg = bodyCol.gameObject.AddComponent<VerticalLayoutGroup>();
		vlg.padding = new RectOffset(0, 0, 14, 14);
		vlg.spacing = 6f;
		vlg.childAlignment = TextAnchor.UpperLeft;
		vlg.childControlWidth = true;
		vlg.childControlHeight = true;
		vlg.childForceExpandWidth = true;
		vlg.childForceExpandHeight = false;

		var header = OWUIFactory.CreateText(bodyCol, "AuthorHeader", "", 22, OWUITheme.WarmGold, TextAnchor.MiddleLeft, FontStyle.Bold);
		var meta = OWUIFactory.CreateText(bodyCol, "Meta", "", 16, OWUITheme.MutedText);
		var body = OWUIFactory.CreateText(bodyCol, "Body", "", 20, OWUITheme.SoftWhite, TextAnchor.UpperLeft, FontStyle.Normal, wrap: true);

		return new MemorialCardUI
		{
			Root = cardRect.gameObject,
			HeaderText = header,
			MetaText = meta,
			BodyText = body
		};
	}

	private void EnsureMemorialBuilt()
	{
		if (_memorialCanvas != null)
		{
			return;
		}

		_memorialCanvas = OWUIFactory.CreateCanvas("QSB_TravelMemorialCanvas", 115, true, out _);
		_memorialCanvas.transform.SetParent(transform, false);
		OWUIFactory.CreateBackdropBlocker(_memorialCanvas.transform);

		var panel = OWUIFactory.CreateFramedPanel(
			_memorialCanvas.transform,
			"MemorialWindow",
			OWUITheme.PanelBackground,
			OWUITheme.PrimaryAmber,
			true,
			out _,
			out _);
		panel.anchorMin = new Vector2(0.5f, 0.5f);
		panel.anchorMax = new Vector2(0.5f, 0.5f);
		panel.pivot = new Vector2(0.5f, 0.5f);
		panel.sizeDelta = new Vector2(1420f, 880f);

		var vlg = panel.gameObject.AddComponent<VerticalLayoutGroup>();
		vlg.padding = new RectOffset(36, 36, 26, 24);
		vlg.spacing = 12f;
		vlg.childAlignment = TextAnchor.UpperLeft;
		vlg.childControlWidth = true;
		vlg.childControlHeight = true;
		vlg.childForceExpandWidth = true;
		vlg.childForceExpandHeight = false;

		_memorialTitle = OWUIFactory.CreateText(panel, "Title", "", 34, OWUITheme.PrimaryAmber, TextAnchor.MiddleLeft, FontStyle.Bold);
		_memorialTitle.gameObject.AddComponent<LayoutElement>().preferredHeight = 44f;

		_memorialSubtitle = OWUIFactory.CreateText(panel, "Subtitle", "", 18, OWUITheme.MutedText);
		_memorialSubtitle.gameObject.AddComponent<LayoutElement>().preferredHeight = 26f;

		OWUIFactory.CreateDivider(panel, OWUITheme.BorderNormal, 1.5f);

		_memorialWaitingText = OWUIFactory.CreateText(panel, "Waiting", "", 21, OWUITheme.WarmGold);
		_memorialWaitingText.gameObject.AddComponent<LayoutElement>().preferredHeight = 36f;

		_memorialScrollView = OWUIFactory.CreateScrollView(panel, "MemorialScroll", 12f);
		_memorialScrollView.ScrollRect.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
		DisableScrollbarNavigation(_memorialScrollView);

		_memorialCountText = OWUIFactory.CreateText(panel, "Count", "", 16, OWUITheme.MutedText);
		_memorialCountText.gameObject.AddComponent<LayoutElement>().preferredHeight = 24f;

		var footer = CreateSimpleRow(panel, 46f, 16f);
		_saveMemorialBtn = OWUIFactory.CreateButton(footer, "SaveLocal", "", () =>
		{
			SaveMemorialToDisk();
			OWUITheme.PlayToggle();
			RefreshMemorialUI();
		}, 19, secondary: true);
		_saveMemorialBtn.Rect.gameObject.AddComponent<LayoutElement>().preferredWidth = 260f;

		_memorialSavedText = OWUIFactory.CreateText(footer, "SavedPath", "", 16, OWUITheme.LiveGreen, TextAnchor.MiddleLeft, FontStyle.Normal, wrap: true);
		_memorialSavedText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

		_continueMemorialBtn = OWUIFactory.CreateButton(footer, "ContinueBtn", "", () =>
		{
			OWUITheme.PlayToggle();
			ContinueFromMemorial();
		}, 19);
		_continueMemorialBtn.Rect.gameObject.AddComponent<LayoutElement>().preferredWidth = 250f;

		_memorialCanvas.SetActive(false);
	}

	private static Transform CreateSimpleRow(Transform parent, float height, float spacing)
	{
		var row = OWUIFactory.CreateRect("Row", parent);
		var le = row.gameObject.AddComponent<LayoutElement>();
		le.preferredHeight = height;
		le.minHeight = height;

		var hlg = row.gameObject.AddComponent<HorizontalLayoutGroup>();
		hlg.spacing = spacing;
		hlg.childAlignment = TextAnchor.MiddleLeft;
		hlg.childControlWidth = true;
		hlg.childControlHeight = true;
		hlg.childForceExpandWidth = false;
		hlg.childForceExpandHeight = true;
		return row;
	}

	#endregion
}
