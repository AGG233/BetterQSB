using QSB.Spectate;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace QSB.TravelJournal;

public partial class TravelJournalManager
{
	private const float VirtualWidth = 1280f;
	private const float VirtualHeight = 760f;

	private Vector2 _listScroll;
	private Vector2 _editScroll;
	private Vector2 _memorialScroll;
	private string _memorialSavedPath = "";
	private string _memorialKey;
	private string _memorialJourney;

	private GUIStyle _labelStyle;
	private GUIStyle _wrapStyle;
	private GUIStyle _smallStyle;
	private GUIStyle _titleStyle;
	private GUIStyle _buttonStyle;
	private GUIStyle _rowStyle;
	private GUIStyle _fieldStyle;
	private GUIStyle _boxStyle;
	private GUIStyle _cardStyle;
	private GUIStyle _toggleStyle;
	private GUIStyle _selectedToggleStyle;

	private void OnGUI()
	{
		if (Instance != this)
		{
			return;
		}
		if (!_memorialShowing && !IsOpen)
		{
			if (LoadManager.GetCurrentScene() == OWScene.Credits_Final && Companion.CompanionSession.Enabled && _sessionBound)
			{
				EnsureStyles();
				var hotkey = Inputs.CompanionKeys.Get(UnityEngine.InputSystem.Key.N);
				var hint = TravelJournalText.L($"[{hotkey}] Choose journal entries to share", $"[{hotkey}] 选择公开哪些旅行笔记");
				GUI.Label(new Rect(24, Screen.height - 56, 420, 40), hint, _smallStyle);
			}
			return;
		}

		EnsureStyles();
		var previousMatrix = GUI.matrix;
		var previousColor = GUI.color;
		try
		{
			GUI.color = new Color(0f, 0f, 0f, 0.58f);
			GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);
			GUI.color = Color.white;

			var scale = Mathf.Max(0.5f, Mathf.Min(Screen.width / VirtualWidth, Screen.height / VirtualHeight));
			var offsetX = (Screen.width - VirtualWidth * scale) * 0.5f;
			var offsetY = (Screen.height - VirtualHeight * scale) * 0.5f;
			GUI.matrix = Matrix4x4.TRS(new Vector3(offsetX, offsetY, 0f), Quaternion.identity, new Vector3(scale, scale, 1f));

			if (_memorialShowing)
			{
				DrawMemorial();
			}
			else if (IsOpen)
			{
				DrawEditor();
			}
		}
		finally
		{
			GUI.matrix = previousMatrix;
			GUI.color = previousColor;
			GUI.backgroundColor = Color.white;
			GUI.enabled = true;
		}
	}

	private void EnsureStyles()
	{
		if (_labelStyle != null)
		{
			return;
		}

		Font font = null;
		try
		{
			font = TextTranslation.GetFont(true);
		}
		catch (Exception)
		{
			font = null;
		}
		if (font == null)
		{
			try
			{
				font = Font.CreateDynamicFontFromOSFont(new[]
				{
					"Noto Sans CJK SC", "Noto Sans SC", "Source Han Sans SC",
					"WenQuanYi Micro Hei", "WenQuanYi Zen Hei", "Microsoft YaHei",
					"SimHei", "PingFang SC", "Arial Unicode MS", "Arial"
				}, 17);
			}
			catch (Exception)
			{
				font = null;
			}
		}

		_labelStyle = new GUIStyle(GUI.skin.label)
		{
			fontSize = 17,
			wordWrap = false,
			richText = false,
			normal = { textColor = new Color(0.93f, 0.95f, 1f) }
		};
		_wrapStyle = new GUIStyle(_labelStyle) { wordWrap = true, fontSize = 17 };
		_smallStyle = new GUIStyle(_labelStyle) { fontSize = 14, wordWrap = true, normal = { textColor = new Color(0.74f, 0.8f, 0.9f) } };
		_titleStyle = new GUIStyle(_labelStyle) { fontSize = 28, fontStyle = FontStyle.Bold, normal = { textColor = Color.white } };
		_buttonStyle = new GUIStyle(GUI.skin.button)
		{
			fontSize = 16,
			wordWrap = false,
			richText = false,
			padding = new RectOffset(12, 12, 7, 7)
		};
		_rowStyle = new GUIStyle(_buttonStyle)
		{
			wordWrap = true,
			alignment = TextAnchor.UpperLeft,
			fontSize = 15,
			padding = new RectOffset(12, 10, 7, 7)
		};
		_fieldStyle = new GUIStyle(GUI.skin.textArea)
		{
			fontSize = 17,
			wordWrap = true,
			richText = false,
			padding = new RectOffset(12, 12, 10, 10)
		};
		_boxStyle = new GUIStyle(GUI.skin.box);
		_cardStyle = new GUIStyle(GUI.skin.box);
		_toggleStyle = new GUIStyle(GUI.skin.toggle)
		{
			fontSize = 16,
			richText = false
		};
		_selectedToggleStyle = new GUIStyle(_toggleStyle)
		{
			fontStyle = FontStyle.Bold,
			normal = { textColor = new Color(1f, 0.86f, 0.48f) }
		};
		if (font != null)
		{
			_labelStyle.font = font;
			_wrapStyle.font = font;
			_smallStyle.font = font;
			_titleStyle.font = font;
			_buttonStyle.font = font;
			_rowStyle.font = font;
			_fieldStyle.font = font;
			_toggleStyle.font = font;
			_selectedToggleStyle.font = font;
		}
	}

	private void DrawBackdrop()
	{
		GUI.color = new Color(0.035f, 0.05f, 0.085f, 0.97f);
		GUI.DrawTexture(new Rect(0f, 0f, VirtualWidth, VirtualHeight), Texture2D.whiteTexture);
		GUI.color = Color.white;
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
		if (line.Length > 34)
		{
			line = line.Substring(0, 34) + "…";
		}
		return line;
	}

	private void SetAllPublic(bool publish)
	{
		foreach (var note in _entries) _publication.Select(note, publish);
	}

	private void DrawEditor()
	{
		var e = Event.current;
		if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
		{
			e.Use();
			CloseJournalInternal();
			return;
		}

		DrawBackdrop();
		var credits = LoadManager.GetCurrentScene() == OWScene.Credits_Final;
		var spectating = SpectateManager.Instance != null && SpectateManager.Instance.IsSpectating;

		GUI.Label(new Rect(56f, 34f, 420f, 40f), TravelJournalText.L("Travel Journal", "旅行笔记"), _titleStyle);

		var status = _synced
			? TravelJournalText.L("Synced with companions", "已与陪玩同伴同步")
			: TravelJournalText.L("Local / syncing", "本地 / 同步中");
		if (spectating)
		{
			status += TravelJournalText.L("   ·   spectating", "   ·   观战中");
		}
		GUI.Label(new Rect(430f, 42f, 520f, 26f), status, _smallStyle);

		if (GUI.Button(new Rect(1000f, 38f, 150f, 36f), TravelJournalText.L("New Note", "新建笔记"), _buttonStyle))
		{
			CreateNewEntry();
		}
		if (GUI.Button(new Rect(1162f, 38f, 62f, 36f), "X", _buttonStyle))
		{
			CloseJournalInternal();
			return;
		}

		var ownCount = _entries.Count(x => x != null && !x.Deleted && x.LocalOwner);
		var totalCount = _entries.Count(x => x != null && !x.Deleted);
		GUI.Label(new Rect(56f, 84f, 1140f, 22f),
			TravelJournalText.L(
				$"My notes: {ownCount}   ·   Visible notes: {totalCount}   ·   Private by default. Only the author can edit or delete.",
				$"我的笔记：{ownCount}   ·   可见笔记：{totalCount}   ·   默认私密，只有作者能编辑或删除。"),
			_smallStyle);

		if (credits)
		{
			GUI.color = new Color(1f, 0.84f, 0.5f);
			GUI.Label(new Rect(56f, 106f, 875f, 24f),
				TravelJournalText.L(
					"Select notes for the memorial. You can change your choices until the credits end.",
					"字幕结束时，只有勾选「收入纪念册」的笔记才会向全队公开。"),
				_smallStyle);
			GUI.color = Color.white;
		}

		if (credits)
		{
			if (GUI.Button(new Rect(950, 100, 130, 34), TravelJournalText.L("Publish all", "全部公开"), _buttonStyle))
				SetAllPublic(true);
			if (GUI.Button(new Rect(1090, 100, 130, 34), TravelJournalText.L("Publish none", "取消全部公开"), _buttonStyle))
				SetAllPublic(false);
		}
		var listTop = credits ? 136f : 112f;
		DrawEntryList(new Rect(56f, listTop, 372f, 706f - listTop));
		DrawEntryEditor(new Rect(448f, listTop, 776f, 706f - listTop));

		GUI.Label(new Rect(56f, 720f, 900f, 24f),
			TravelJournalText.L("Esc to close   ·   Also available while spectating", "Esc 关闭   ·   观战时也可编辑"),
			_smallStyle);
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

	private void DrawEntryList(Rect view)
	{
		var entries = VisibleEntriesForList();
		GUI.Box(view, GUIContent.none, _boxStyle);
		if (entries.Count == 0)
		{
			GUI.Label(new Rect(view.x + 16f, view.y + 16f, view.width - 32f, 60f),
				TravelJournalText.L("No notes yet. Select New Note to record this moment.", "还没有笔记。点击“新建笔记”记下此刻。"),
				_smallStyle);
			return;
		}

		var inner = new Rect(view.x + 8f, view.y + 8f, view.width - 16f, view.height - 16f);
		var rowHeight = 68f;
		var content = new Rect(0f, 0f, inner.width - 18f, entries.Count * (rowHeight + 6f) + 4f);
		_listScroll = GUI.BeginScrollView(inner, _listScroll, content, false, true);
		var y = 0f;
		foreach (var entry in entries)
		{
			var selected = entry.Id == _selectedId;
			var label = $"{Snippet(entry)}\n{TravelJournalText.AuthorLabel(entry)}  ·  {TravelJournalText.LoopLabel(entry.LoopCount)}  ·  {TravelJournalText.TagLabel(entry.Visibility)}";
			GUI.backgroundColor = selected
				? new Color(0.42f, 0.62f, 0.98f, 1f)
				: (entry.LocalOwner ? new Color(0.55f, 0.62f, 0.74f, 1f) : new Color(0.44f, 0.48f, 0.56f, 1f));
			if (GUI.Button(new Rect(0f, y, content.width, rowHeight), label, _rowStyle))
			{
				CommitDirtyText();
				_selectedId = entry.Id;
				_editScroll = Vector2.zero;
				_deleteConfirmId = null;
				GUIUtility.keyboardControl = 0;
			}
			GUI.backgroundColor = Color.white;
			y += rowHeight + 6f;
		}
		GUI.EndScrollView();
	}

	private void DrawEntryEditor(Rect rect)
	{
		GUI.Box(rect, GUIContent.none, _boxStyle);
		var entry = FindEntry(_selectedId);
		if (entry == null || entry.Deleted)
		{
			GUI.Label(new Rect(rect.x + 24f, rect.y + 24f, rect.width - 48f, 80f),
				TravelJournalText.L(
					"Select a note on the left or create a new one.\nLoop number, time, location, spectate target and author are recorded automatically.",
					"在左侧选择笔记，或新建一条。\n循环编号、时间、地点、观战目标与作者会自动记录。"),
				_wrapStyle);
			return;
		}

		var own = entry.LocalOwner;
		var x = rect.x + 22f;
		var width = rect.width - 44f;
		var y = rect.y + 16f;

		var authorText = TravelJournalText.AuthorLabel(entry) +
			(own ? TravelJournalText.L("  (me)", "  （我）") : TravelJournalText.L("  (companion)", "  （陪玩同伴）"));
		GUI.Label(new Rect(x, y, width - 120f, 28f), authorText, _labelStyle);
		GUI.Label(new Rect(x + width - 116f, y + 2f, 116f, 24f), TravelJournalText.TagLabel(entry.Visibility), _smallStyle);
		y += 30f;

		GUI.Label(new Rect(x, y, width, 24f), TravelJournalText.MetaLine(entry), _smallStyle);
		y += 28f;

		var created = TravelJournalText.FormatSavedTime(entry.CreatedTicks);
		if (!string.IsNullOrEmpty(created))
		{
			GUI.Label(new Rect(x, y, width, 22f),
				TravelJournalText.L("Recorded: " + created, "记录于：" + created), _smallStyle);
			y += 24f;
		}

		GUI.enabled = own;
		GUI.Label(new Rect(x, y + 5f, 88f, 26f),
			TravelJournalText.L("Visibility", "可见范围"), _smallStyle);
		var toggleX = x + 92f;
		if (LoadManager.GetCurrentScene() == OWScene.Credits_Final)
		{
			var selected = _publication.Includes(entry);
			var publish = GUI.Toggle(new Rect(toggleX, y, 172f, 28f), selected,
				TravelJournalText.L("In memorial", "收入纪念册"), selected ? _selectedToggleStyle : _toggleStyle);
			if (publish != selected) _publication.Select(entry, publish);
			toggleX += 178f;
		}
		var allChecked = GUI.Toggle(new Rect(toggleX, y, 108f, 28f), entry.Visibility == JournalVisibility.All,
			TravelJournalText.L("Companions", "陪玩共享"), entry.Visibility == JournalVisibility.All ? _selectedToggleStyle : _toggleStyle);
		if (allChecked && entry.Visibility != JournalVisibility.All)
		{
			SetEntryVisibility(entry, JournalVisibility.All);
		}
		toggleX += 112f;
		var privateChecked = GUI.Toggle(new Rect(toggleX, y, 108f, 28f), entry.Visibility == JournalVisibility.Private,
			TravelJournalText.L("Private", "私密"), entry.Visibility == JournalVisibility.Private ? _selectedToggleStyle : _toggleStyle);
		if (privateChecked && entry.Visibility != JournalVisibility.Private)
		{
			SetEntryVisibility(entry, JournalVisibility.Private);
		}
		GUI.enabled = true;
		y += 32f;

		GUI.Label(new Rect(x, y, width, 40f),
			TravelJournalText.L(
				"Live sharing applies only to companions. Select memorial notes separately during credits.",
				"陪玩共享只对同房间的陪玩者生效。字幕期间可单独勾选要收入纪念册的笔记。"),
			_smallStyle);
		y += 44f;

		var footerHeight = 44f;
		var editHeight = Mathf.Max(160f, rect.yMax - y - footerHeight - 14f);
		var viewRect = new Rect(x, y, width, editHeight);

		if (own)
		{
			var textValue = entry.Text ?? "";
			var calcHeight = Mathf.Max(editHeight - 20f, _fieldStyle.CalcHeight(new GUIContent(textValue), width - 42f) + 24f);
			var content = new Rect(0f, 0f, width - 20f, calcHeight);
			_editScroll = GUI.BeginScrollView(viewRect, _editScroll, content, false, true);
			var newText = GUI.TextArea(new Rect(0f, 0f, content.width - 4f, calcHeight), textValue, JournalLimits.MaxTextLength, _fieldStyle);
			if (newText != textValue)
			{
				entry.Text = newText;
				MarkTextDirty(entry);
			}
			GUI.EndScrollView();
		}
		else
		{
			var textValue = entry.Text ?? "";
			var calcHeight = Mathf.Max(editHeight - 20f, _wrapStyle.CalcHeight(new GUIContent(textValue), width - 42f) + 24f);
			var content = new Rect(0f, 0f, width - 20f, calcHeight);
			_editScroll = GUI.BeginScrollView(viewRect, _editScroll, content, false, true);
			GUI.Label(new Rect(6f, 4f, content.width - 12f, calcHeight - 8f), textValue, _wrapStyle);
			GUI.EndScrollView();
		}

		var footerY = rect.yMax - 40f;
		if (own)
		{
			var deleteRect = new Rect(rect.xMax - 190f, footerY, 168f, 32f);
			var confirming = _deleteConfirmId == entry.Id && Time.unscaledTime < _deleteConfirmAt + 3f;
			if (confirming)
			{
				GUI.backgroundColor = new Color(0.78f, 0.3f, 0.28f, 1f);
			}
			if (GUI.Button(deleteRect, confirming
					? TravelJournalText.L("Delete this note?", "确认删除？")
					: TravelJournalText.L("Delete note", "删除笔记"), _buttonStyle))
			{
				if (confirming)
				{
					DeleteEntry(entry);
					_deleteConfirmId = null;
					_deleteConfirmAt = 0f;
				}
				else
				{
					_deleteConfirmId = entry.Id;
					_deleteConfirmAt = Time.unscaledTime;
				}
			}
			GUI.backgroundColor = Color.white;
			GUI.Label(new Rect(x, footerY + 5f, width - 200f, 24f),
				TravelJournalText.L($"{(entry.Text ?? "").Length} / {JournalLimits.MaxTextLength} characters",
					$"{(entry.Text ?? "").Length} / {JournalLimits.MaxTextLength} 字"), _smallStyle);
		}
		else
		{
			GUI.Label(new Rect(x, footerY + 5f, width, 24f),
				TravelJournalText.L("Read-only: only the author can edit or delete this note.",
					"只读：只有作者可以编辑或删除这条笔记。"), _smallStyle);
		}
	}

	private void DrawMemorial()
	{
		DrawBackdrop();
		var entries = SortEntries(_finalPublic).ToList();

		GUI.Label(new Rect(60f, 30f, 700f, 44f), TravelJournalText.L("Travel Memorial", "旅行纪念册"), _titleStyle);
		GUI.Label(new Rect(60f, 78f, 1100f, 26f),
			TravelJournalText.L("Companions' public notes from this journey, ordered by loop time and author.",
				"本次旅程中陪玩同伴公开的笔记，按循环时间与作者排列。"), _smallStyle);

		var viewRect = new Rect(60f, 112f, 1160f, 536f);
		GUI.Box(viewRect, GUIContent.none, _boxStyle);
		var inner = new Rect(viewRect.x + 10f, viewRect.y + 10f, viewRect.width - 20f, viewRect.height - 20f);
		var contentWidth = inner.width - 18f;
		var y = 0f;
		var heights = new List<float>(entries.Count);
		foreach (var entry in entries)
		{
			var text = entry.Text ?? "";
			var textHeight = Mathf.Max(26f, _wrapStyle.CalcHeight(new GUIContent(text), contentWidth - 32f));
			var height = 30f + 24f + textHeight + 24f;
			heights.Add(height);
		}

		var totalHeight = Mathf.Max(inner.height - 2f, heights.Sum() + 10f);
		_memorialScroll = GUI.BeginScrollView(inner, _memorialScroll, new Rect(0f, 0f, contentWidth, totalHeight), false, true);
		for (var i = 0; i < entries.Count; i++)
		{
			var entry = entries[i];
			var cardHeight = heights[i];
			GUI.Box(new Rect(0f, y, contentWidth, cardHeight), GUIContent.none, _cardStyle);
			GUI.Label(new Rect(16f, y + 8f, contentWidth - 32f, 26f),
				$"{TravelJournalText.AuthorLabel(entry)}   ·   #{i + 1}", _labelStyle);
			GUI.Label(new Rect(16f, y + 36f, contentWidth - 32f, 22f), TravelJournalText.MetaLine(entry), _smallStyle);
			GUI.Label(new Rect(16f, y + 62f, contentWidth - 32f, cardHeight - 78f), entry.Text ?? "", _wrapStyle);
			y += cardHeight + 10f;
		}
		GUI.EndScrollView();

		GUI.Label(new Rect(60f, 660f, 420f, 24f),
			TravelJournalText.L($"{entries.Count} public note(s)", $"共 {entries.Count} 条公开笔记"), _smallStyle);

		if (GUI.Button(new Rect(60f, 690f, 230f, 42f), TravelJournalText.L("Save Memorial Locally", "保存纪念册到本地"), _buttonStyle))
		{
			SaveMemorialToDisk();
		}
		if (GUI.Button(new Rect(1000f, 690f, 220f, 42f), TravelJournalText.L("Continue to Title", "继续前往标题画面"), _buttonStyle))
		{
			ContinueFromMemorial();
		}

		if (!string.IsNullOrEmpty(_memorialSavedPath))
		{
			GUI.Label(new Rect(310f, 688f, 660f, 44f),
				TravelJournalText.L("Saved to: ", "已保存到：") + _memorialSavedPath, _smallStyle);
		}
	}
}
