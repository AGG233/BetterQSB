using Mirror;
using QSB.EyeOfTheUniverse.MultiplayerFinale;
using QSB.UI;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
#pragma warning disable CS0162 // The performance switch is a compile-time constant.

namespace QSB.TriggerSync.WorldObjects;

public partial class QSBInflationTrigger
{
	internal const bool EnablePlayerPerformance = false;
	private static readonly Key[] Keys = { Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5, Key.Digit6,
		Key.Digit7 };
	private WhistleTrack _track;
	private AudioSource _voice;

	private TravelerEyeController _selected, _near;
	private ScreenPrompt _interactPrompt;
	private ScreenPrompt _statusPrompt;
	private bool _promptsRegistered;

	private GameObject _recitalCanvas;
	private GameObject _fadePanel;
	private Image _fadeImage;

	private GameObject _dialogueBoxRoot;
	private GameObject _speakerBadge;
	private Text _speakerNameText;
	private Text _dialogueBodyText;
	private GameObject _optionsRoot;
	private readonly List<RecitalOptionRow> _optionRows = new();
	private GameObject _notesRowRoot;
	private readonly List<OWUIKeyBadge> _noteBadges = new();
	private GameObject _progressRowRoot;
	private Text _progressCountText;
	private OWUIKeyBadge _autoBadge;
	private Text _autoHintText;
	private GameObject _continueRowRoot;
	private OWUIKeyBadge _continueBadge;
	private Text _continueLabel;

	private sealed class RecitalOptionRow
	{
		public GameObject Root;
		public OWUIKeyBadge KeyBadge;
		public Text Label;
	}

	private int _next;
	private float _autoSince = -1, _releaseSince = -1;
	private double _nextAuto;
	private bool _seated, _nearSphere;
	private TravelerEyeController _invitation;
	private readonly List<WhistleTrack.Cue> _exercise = new();
	private readonly Dictionary<uint, AudioSource> _notes = new();
	private readonly List<AudioSource> _music = new();
	private static Gamepad Pad => Gamepad.current;
	private static bool Yes => Press(Key.Digit1) || Pad?.buttonSouth.wasPressedThisFrame == true;
	private static bool No => Press(Key.Digit2) || Pad?.buttonEast.wasPressedThisFrame == true;
	private static bool Cancel => Press(Key.Escape) || Pad?.buttonEast.wasPressedThisFrame == true;
	private static bool ChangeKey => Press(Key.R) || Pad?.rightShoulder.wasPressedThisFrame == true;
	private static bool Held => Keyboard.current?[Key.R].isPressed == true || Pad?.rightShoulder.isPressed == true;
	private static bool AutoHeld => Keyboard.current?[Key.Tab].isPressed == true || Pad?.rightTrigger.isPressed == true;
	private static bool Press(Key key) => Keyboard.current != null && Keyboard.current[key].wasPressedThisFrame;

	private static int ReadKey()
	{
		if (!EnablePlayerPerformance) return -1;
		for (var i = 0; i < 7; i++) if (Press(Keys[i])) return i;
		if (Pad == null) return -1;
		if (Pad.dpad.left.wasPressedThisFrame) return 0;
		if (Pad.dpad.up.wasPressedThisFrame) return 1;
		if (Pad.dpad.right.wasPressedThisFrame) return 2;
		if (Pad.dpad.down.wasPressedThisFrame) return 3;
		if (Pad.buttonWest.wasPressedThisFrame) return 4;
		if (Pad.buttonNorth.wasPressedThisFrame) return 5;
		if (Pad.buttonSouth.wasPressedThisFrame) return 6;
		return -1;
	}

	private void PrepareAudio()
	{
		if (!EnablePlayerPerformance) return;
		_voice = new GameObject("QSB Recital").AddComponent<AudioSource>();
		PrepareTrack(Locator.GetAudioManager()?.GetSingleAudioClip(AudioType.TravelerEsker, false));
	}

	private void PrepareTrack(AudioClip whistle)
	{
		if (!EnablePlayerPerformance || whistle == null) return;
		_track = new GameObject("QSB Local Whistle Reader", typeof(AudioSource)).AddComponent<WhistleTrack>();
		_track.Begin(whistle);
	}

	private void ReleasePerformance()
	{
		HidePerformanceUI();
		UnregisterPrompts();
		_props.Reset();
		StopMusic();
		foreach (var pair in _notes)
			if (pair.Value != null) UnityEngine.Object.Destroy(pair.Value.gameObject);
		_notes.Clear();
		if (_recitalCanvas != null) UnityEngine.Object.Destroy(_recitalCanvas);
		if (_track != null) UnityEngine.Object.Destroy(_track.gameObject);
		if (_voice != null) UnityEngine.Object.Destroy(_voice.gameObject);
		_recitalCanvas = null;
		_fadePanel = null;
		_fadeImage = null;
		_dialogueBoxRoot = null;
		_speakerBadge = null;
		_speakerNameText = null;
		_dialogueBodyText = null;
		_optionsRoot = null;
		_optionRows.Clear();
		_notesRowRoot = null;
		_noteBadges.Clear();
		_progressRowRoot = null;
		_progressCountText = null;
		_autoBadge = null;
		_autoHintText = null;
		_continueRowRoot = null;
		_continueBadge = null;
		_continueLabel = null;
		_track = null;
		_voice = null;
		_invitation = null;
		_selected = null;
		_near = null;
		RestoreTravelers();
		_seated = false;
		_exercise.Clear();
		_samples.Clear();
		_noteEnds.Clear();
		_musicEnd = 0;
		_next = 0;
		_autoSince = _releaseSince = -1;
		_nextAuto = 0;
		_nearSphere = false;
	}

	private void RestoreTravelers()
	{
		if (!EnablePlayerPerformance)
		{
			_seated = false;
			return;
		}
		if (_travelers == null || !_seated) return;
		_seated = false;
		foreach (var traveler in _travelers)
			if (traveler != null) traveler.gameObject.SetActive(true);
	}

	internal void Invite(TravelerEyeController traveler)
	{
		if (!EnablePlayerPerformance) return;
		if (_phase == Phase.Jam && TriggerOwner._state == CosmicInflationController.State.ReadyToCollapse)
		{
			_invitation = traveler;
			return;
		}
		if (_phase != Phase.Choose || _travelers == null || !_travelers.Contains(traveler)) return;
		_invitation = traveler;
	}

	private void HideTravelers()
	{
		if (!EnablePlayerPerformance || _travelers == null) return;
		foreach (var traveler in _travelers)
			if (traveler != null) traveler.gameObject.SetActive(false);
		_seated = true;
	}

	private void Seat()
	{
		if (!EnablePlayerPerformance) return;
		HideTravelers();
		if (_travelers == null || _selected == null || _state.Musicians == null) return;
		// Reserve unique first choices before assigning duplicate instruments.
		var seats = new Dictionary<uint, TravelerEyeController>();
		var available = _travelers.ToList();
		foreach (var id in _state.Musicians)
		{
			var seat = Find(Choice(id));
			if (seat != null && available.Remove(seat)) seats[id] = seat;
		}
		var center = TriggerOwner._campfire.transform.position;
		var extra = 0;
		foreach (var id in _state.Musicians)
		{
			if (!seats.TryGetValue(id, out var seat) && available.Count > 0)
			{
				seat = available[0];
				available.RemoveAt(0);
			}
			var point = seat != null ? seat.transform.position :
				center + Quaternion.AngleAxis(137.5f * extra++, Vector3.up) * Vector3.forward * (4f + extra * .12f);
			if (id != Me) continue;
			var body = Locator.GetPlayerBody();
			var inward = Vector3.ProjectOnPlane(center - point, Vector3.up).normalized;
			point.y = center.y + 1.05f;
			body.SetPosition(point + inward * .65f);
			body.SetVelocity(Vector3.zero);
			if (inward.sqrMagnitude > .1f) body.SetRotation(Quaternion.LookRotation(inward));
		}
	}

	private void UpdateInteraction()
	{
		if (!EnablePlayerPerformance) return;
		if (_state.Round == 0) return;
		if (_phase == Phase.TakeSeat)
		{
			var elapsed = NetworkTime.time - _state.StartAt;
			if (elapsed >= 1 && !_seated && !PlayerState.InConversation()) Seat();
			if (_seated && elapsed >= 2.5) Change(Phase.Mode);
			UpdatePerformanceUI();
			return;
		}
		var camera = Locator.GetPlayerCamera();
		if (camera == null) return;
		var delta = TriggerOwner._possibilitySphereRoot.position - camera.transform.position;
		// The sphere floats well above eye height. Measure distance on the
		// camp floor so players need not jump to confirm or remain ready.
		var horizontal = Vector3.ProjectOnPlane(delta, TriggerOwner.transform.up).sqrMagnitude;
		_nearSphere = horizontal <= 12.25f && delta.sqrMagnitude < 64f
			&& (delta.sqrMagnitude < .7f || Vector3.Dot(camera.transform.forward, delta.normalized) > .78f);
		if (Voted && (horizontal > 25f || delta.sqrMagnitude > 100f) && NetworkTime.time > _retryAt)
		{
			Request(RecitalAction.Cancel);
			_retryAt = NetworkTime.time + .5;
		}
		if (_phase == Phase.Replay) AutoStep();
		if (_phase == Phase.Free) PrepareExercise();
		if (!Application.isFocused || OWTime.IsPaused() || PlayerState.InConversation() ||
			QSB.TravelJournal.TravelJournalManager.IsOpen || QSB.HelmetRadio.HelmetRadioManager.MenuOpen)
		{
			_autoSince = _releaseSince = -1;
			HidePerformanceUI();
			return;
		}
		ProcessInteractionInput();
		UpdatePerformanceUI();
	}

	private void ProcessInteractionInput()
	{
		if (!EnablePlayerPerformance) return;
		switch (_phase)
		{
			case Phase.Choose:
			case Phase.Together:
				if (OWInput.GetInputMode() != InputMode.Character || OWInput.IsChangePending()) return;
				if (_invitation != null && _phase == Phase.Choose && _state.Countdown == 0 && _travelers.Contains(_invitation))
				{
					_near = _invitation;
					_invitation = null;
					Change(Phase.Guide);
					return;
				}
				if (_nearSphere && OWInput.IsNewlyPressed(InputLibrary.interact, InputMode.Character)
					&& _state.Stage != RecitalStage.Playing)
				{
					Request(Voted ? RecitalAction.Cancel : RecitalAction.Ready);
					return;
				}
				if (Voted || _state.Countdown > 0 || _state.Stage == RecitalStage.Collapse) return;
				if (_phase == Phase.Together)
				{
					if (_selected != null && ChangeKey) { PrepareExercise(); Change(Phase.Free); }
					return;
				}
				if (ChangeKey) _releaseSince = Time.unscaledTime;
				if (_releaseSince >= 0 && (Time.unscaledTime - _releaseSince >= .65f || !Held))
				{
					if (_selected != null && Time.unscaledTime - _releaseSince >= .65f) Request(RecitalAction.Release);
					else if (_travelers.Length > 0)
					{
						_near = _travelers[(Array.IndexOf(_travelers, _selected) + 1) % _travelers.Length];
						Change(Phase.Guide);
					}
					_releaseSince = -1;
				}
				break;
			case Phase.Guide:
				if (Yes && _near != null)
				{
					Request(RecitalAction.Select, Instrument(_near));
					Change(Phase.Choose);
				}
				else if (No || Cancel) Change(Phase.Choose);
				else if (ChangeKey && _travelers.Length > 0) _near = _travelers[(Array.IndexOf(_travelers, _near) + 1) % _travelers.Length];
				break;
			case Phase.Mode:
				PrepareExercise();
				if (Yes && _exercise.Count > 0) Change(Phase.Manual);
				else if (No) BeginAuto();
				break;
			case Phase.Manual:
			case Phase.Free:
				if (_phase == Phase.Free && (Cancel || ChangeKey)) { Change(Phase.Together); break; }
				if (_phase == Phase.Manual && ChangeKey) { _next = 0; break; }
				if (!AutoHeld) _autoSince = -1;
				else if (_autoSince < 0) _autoSince = Time.unscaledTime;
				else if (_phase == Phase.Manual && Time.unscaledTime - _autoSince >= .55f) { BeginAuto(); break; }
				var key = ReadKey();
				if (key < 0) return;
				Sound(key);
				if (_phase == Phase.Manual && key == _exercise[_next].Key && ++_next == _exercise.Count) Finish();
				break;
		}
	}

	private void BeginAuto()
	{
		if (!EnablePlayerPerformance) return;
		Change(Phase.Replay);
		_nextAuto = NetworkTime.time + PlayKey(Me, AutoExcerpt);
		Request(RecitalAction.Note, AutoExcerpt);
	}

	private void AutoStep()
	{
		if (!EnablePlayerPerformance) return;
		if (NetworkTime.time >= _nextAuto) Finish();
	}

	private void Finish()
	{
		if (!EnablePlayerPerformance) return;
		Request(RecitalAction.Finish);
		Change(Phase.Together);
	}

	private void EnsurePromptsRegistered()
	{
		if (!EnablePlayerPerformance)
		{
			return;
		}

		if (_promptsRegistered)
		{
			return;
		}

		var manager = Locator.GetPromptManager();
		if (manager == null)
		{
			return;
		}

		_interactPrompt ??= new ScreenPrompt(InputLibrary.interact, "");
		_statusPrompt ??= new ScreenPrompt("");
		manager.AddScreenPrompt(_interactPrompt, PromptPosition.Center, false);
		manager.AddScreenPrompt(_statusPrompt, PromptPosition.BottomCenter, false);
		_promptsRegistered = true;
	}

	private void UnregisterPrompts()
	{
		if (!_promptsRegistered)
		{
			return;
		}

		var manager = Locator.GetPromptManager();
		if (manager != null)
		{
			if (_interactPrompt != null) manager.RemoveScreenPrompt(_interactPrompt);
			if (_statusPrompt != null) manager.RemoveScreenPrompt(_statusPrompt);
		}
		_promptsRegistered = false;
	}

	private void HidePerformanceUI()
	{
		if (_interactPrompt != null) _interactPrompt.SetVisibility(false);
		if (_statusPrompt != null) _statusPrompt.SetVisibility(false);
		if (_recitalCanvas != null) _recitalCanvas.SetActive(false);
	}

	private void UpdatePerformanceUI()
	{
		if (!EnablePlayerPerformance) return;
		if (_phase < Phase.Choose || (_phase is Phase.Choose or Phase.Together && QSB.HUD.FinaleHud.Suppressed))
		{
			HidePerformanceUI();
			return;
		}

		EnsurePromptsRegistered();

		if (_phase == Phase.TakeSeat)
		{
			if (_interactPrompt != null) _interactPrompt.SetVisibility(false);
			if (_statusPrompt != null) _statusPrompt.SetVisibility(false);
			EnsureRecitalCanvasBuilt();
			_recitalCanvas.SetActive(true);
			_fadePanel.SetActive(true);
			_dialogueBoxRoot.SetActive(false);
			var elapsed = (float)(NetworkTime.time - _state.StartAt);
			var alpha = Mathf.Clamp01(1.35f - Mathf.Abs(elapsed - 1f) * 2.6f);
			_fadeImage.color = elapsed < 1f ? new Color(1f, .72f, .35f, alpha) : new Color(0f, 0f, 0f, alpha);
			return;
		}

		if (_phase is Phase.Choose or Phase.Together)
		{
			if (_recitalCanvas != null) _recitalCanvas.SetActive(false);
			var pad = Pad != null;
			var change = pad ? "RB" : "R";
			string status = null;
			var voting = _state.Stage != RecitalStage.Playing;
			if (_state.Countdown > 0)
			{
				var left = Mathf.Max(0, Mathf.CeilToInt((float)(_state.Countdown - NetworkTime.time)));
				status = Chinese ? $"我们准备好了  {left}" : $"Ready to depart  {left}";
			}
			else if (_state.Ready.Length > 0 && !Voted)
				status = Chinese ? $"{_state.Ready.Length}/{_state.Members.Length} 位旅人准备出发" : $"{_state.Ready.Length}/{_state.Members.Length} ready to depart";
			else if (!Voted && _phase == Phase.Choose)
				status = _selected == null
					? (Chinese ? $"与旅人交谈借用乐器  [{change}] 选择乐器" : $"Talk to a traveler  [{change}] Choose instrument")
					: (Chinese ? $"{_state.Musicians.Length}/{_state.Members.Length} 位旅人准备演奏  [{change}] 更换  [长按] 放下" : $"{_state.Musicians.Length}/{_state.Members.Length} ready  [{change}] Change  [Hold] Release");
			else if (!voting)
				status = Chinese ? $"{_state.Finished.Length}/{_state.Musicians.Length} 位旅人已完成" : $"{_state.Finished.Length}/{_state.Musicians.Length} finished";
			else if (_selected != null && !Voted)
				status = Chinese ? $"[{change}] 自由演奏" : $"[{change}] Free play";
			ShowScreenPrompts(_nearSphere && voting
				? Voted ? (Chinese ? "取消等待" : "Cancel") : (Chinese ? "触碰新的宇宙" : "Touch the new universe")
				: null, status);
			return;
		}

		// Dialogue, selection, manual play, replay, and waiting use DialogueBoxVer2-styled uGUI.
		if (_interactPrompt != null) _interactPrompt.SetVisibility(false);
		if (_statusPrompt != null) _statusPrompt.SetVisibility(false);

		EnsureRecitalCanvasBuilt();
		_recitalCanvas.SetActive(true);
		_fadePanel.SetActive(false);
		_dialogueBoxRoot.SetActive(true);

		_speakerBadge.SetActive(false);
		_dialogueBodyText.gameObject.SetActive(false);
		_optionsRoot.SetActive(false);
		_notesRowRoot.SetActive(false);
		_progressRowRoot.SetActive(false);
		_continueRowRoot.SetActive(false);

		switch (_phase)
		{
			case Phase.Guide:
				var name = _near._signal.GetName();
				ShowSpeaker(name);
				_dialogueBodyText.gameObject.SetActive(true);
				_dialogueBodyText.text = Invitation(name);
				OWUIFactory.RefreshTextFont(_dialogueBodyText);
				ShowOptions(
					(Key.Digit1, name == SignalName.Traveler_Esker ? (Chinese ? "教我吹口哨" : "Teach me to whistle") : (Chinese ? "借我试试" : "Let me try")),
					(Key.Digit2, Chinese ? "待会儿见" : "See you later"));
				break;

			case Phase.Mode:
				if (_selected != null) ShowSpeaker(_selected._signal.GetName());
				if (_exercise.Count > 0)
				{
					ShowOptions(
						(Key.Digit1, Chinese ? "自己演奏" : "Play by hand"),
						(Key.Digit2, Chinese ? "自动演奏" : "Play automatically"));
				}
				else
				{
					ShowOptions((Key.Digit2, Chinese ? "自动演奏" : "Play automatically"));
				}
				break;

			case Phase.Manual:
				if (_selected != null) ShowSpeaker(_selected._signal.GetName());
				ShowManualNotes();
				break;

			case Phase.Replay:
				if (_selected != null) ShowSpeaker(_selected._signal.GetName());
				_dialogueBodyText.gameObject.SetActive(true);
				_dialogueBodyText.text = Chinese ? "正在演奏……" : "Playing…";
				_dialogueBodyText.color = OWUITheme.WarmGold;
				OWUIFactory.RefreshTextFont(_dialogueBodyText);
				break;

			case Phase.Free:
				_dialogueBodyText.gameObject.SetActive(true);
				_dialogueBodyText.text = Chinese ? "自由演奏  1–7    [R / B] 收起" : "Free play  1–7    [R / B] Exit";
				_dialogueBodyText.color = OWUITheme.WarmGold;
				OWUIFactory.RefreshTextFont(_dialogueBodyText);
				break;
		}
	}

	private void ShowScreenPrompts(string interactText, string statusText)
	{
		if (!EnablePlayerPerformance) return;
		var canInteract = OWInput.GetInputMode() == InputMode.Character;
		if (_promptsRegistered)
		{
			if (!string.IsNullOrEmpty(interactText) && canInteract)
			{
				_interactPrompt.SetText(interactText);
				_interactPrompt.SetVisibility(true);
			}
			else
			{
				_interactPrompt.SetVisibility(false);
			}

			if (!string.IsNullOrEmpty(statusText))
			{
				_statusPrompt.SetText(statusText);
				_statusPrompt.SetVisibility(true);
			}
			else
			{
				_statusPrompt.SetVisibility(false);
			}
			return;
		}

		// Fallback if PromptManager is temporarily unavailable.
		var fallback = !string.IsNullOrEmpty(interactText) ? $"[E] {interactText}" : statusText;
		if (string.IsNullOrEmpty(fallback))
		{
			if (_recitalCanvas != null) _recitalCanvas.SetActive(false);
			return;
		}

		EnsureRecitalCanvasBuilt();
		_recitalCanvas.SetActive(true);
		_fadePanel.SetActive(false);
		_dialogueBoxRoot.SetActive(true);
		_speakerBadge.SetActive(false);
		_optionsRoot.SetActive(false);
		_notesRowRoot.SetActive(false);
		_progressRowRoot.SetActive(false);
		_continueRowRoot.SetActive(false);
		_dialogueBodyText.gameObject.SetActive(true);
		_dialogueBodyText.color = OWUITheme.SoftWhite;
		_dialogueBodyText.text = fallback;
		OWUIFactory.RefreshTextFont(_dialogueBodyText);
	}

	private void ShowSpeaker(SignalName signal)
	{
		if (!EnablePlayerPerformance || _speakerBadge == null || _speakerNameText == null) return;
		string name = null;
		try
		{
			name = AudioSignal.SignalNameToString(signal);
		}
		catch
		{
			name = null;
		}

		if (string.IsNullOrEmpty(name))
		{
			return;
		}

		_speakerBadge.SetActive(true);
		_speakerNameText.text = name;
		OWUIFactory.RefreshTextFont(_speakerNameText);
	}

	private void ShowOptions(params (Key key, string text)[] options)
	{
		if (!EnablePlayerPerformance || _optionsRoot == null) return;
		_dialogueBodyText.color = OWUITheme.SoftWhite;
		_optionsRoot.SetActive(true);

		while (_optionRows.Count < options.Length)
		{
			_optionRows.Add(CreateOptionRow());
		}

		for (var i = 0; i < _optionRows.Count; i++)
		{
			var row = _optionRows[i];
			if (i >= options.Length)
			{
				row.Root.SetActive(false);
				continue;
			}
			row.Root.SetActive(true);
			row.KeyBadge.SetKey(options[i].key);
			row.Label.text = (Pad != null ? (options[i].key == Key.Digit1 ? "[A] " : "[B] ") : "") + options[i].text;
			OWUIFactory.RefreshTextFont(row.Label);
		}
	}

	private void ShowManualNotes()
	{
		if (!EnablePlayerPerformance || _notesRowRoot == null) return;
		_notesRowRoot.SetActive(true);
		_progressRowRoot.SetActive(true);

		var notes = _exercise.Skip(_next).Take(9).ToArray();
		while (_noteBadges.Count < notes.Length)
		{
			var badge = OWUIFactory.CreateKeyBadge(_notesRowRoot.transform, Key.Digit1, 36f);
			_noteBadges.Add(badge);
		}

		for (var i = 0; i < _noteBadges.Count; i++)
		{
			var badge = _noteBadges[i];
			if (i >= notes.Length)
			{
				badge.Root.SetActive(false);
				continue;
			}

			badge.Root.SetActive(true);
			badge.SetKey(Keys[notes[i].Key]);
			var isNext = i == 0;
			badge.Root.transform.localScale = isNext ? new Vector3(1.2f, 1.2f, 1f) : Vector3.one;
			badge.SetTint(isNext
				? OWUITheme.PrimaryAmber
				: new Color(OWUITheme.SoftWhite.r, OWUITheme.SoftWhite.g, OWUITheme.SoftWhite.b, Mathf.Max(0.42f, 0.95f - i * 0.08f)));
		}

		_progressCountText.text = $"{_next} / {_exercise.Count}";
		_autoBadge.SetKey(Key.Tab);
		_autoHintText.text = Chinese ? "长按自动演奏   R 重来   手柄 ← ↑ → ↓ X Y A / RT" : "Hold for auto   R retry   Pad ← ↑ → ↓ X Y A / RT";
		OWUIFactory.RefreshTextFont(_autoHintText);
	}

	private RecitalOptionRow CreateOptionRow()
	{
		var row = OWUIFactory.CreateRect("OptionRow", _optionsRoot.transform);
		var hlg = row.gameObject.AddComponent<HorizontalLayoutGroup>();
		hlg.spacing = 12f;
		hlg.childAlignment = TextAnchor.MiddleLeft;
		hlg.childControlWidth = true;
		hlg.childControlHeight = true;
		hlg.childForceExpandWidth = false;
		hlg.childForceExpandHeight = false;

		var badge = OWUIFactory.CreateKeyBadge(row, Key.Digit1, 28f);
		var label = OWUIFactory.CreateText(row, "OptionLabel", "", 22, OWUITheme.WarmGold);

		return new RecitalOptionRow
		{
			Root = row.gameObject,
			KeyBadge = badge,
			Label = label
		};
	}

	private void EnsureRecitalCanvasBuilt()
	{
		if (!EnablePlayerPerformance) return;
		if (_recitalCanvas != null)
		{
			return;
		}

		_recitalCanvas = OWUIFactory.CreateCanvas("QSB_FinalePerformanceCanvas", 130, false, out _);

		// Fullscreen fade panel
		var fadeRect = OWUIFactory.CreateRect("FadeOverlay", _recitalCanvas.transform);
		OWUIFactory.Stretch(fadeRect);
		_fadeImage = fadeRect.gameObject.AddComponent<Image>();
		_fadeImage.sprite = OWUIKeyIcons.SolidSprite;
		_fadeImage.color = Color.black;
		_fadeImage.raycastTarget = false;
		_fadePanel = fadeRect.gameObject;

		// DialogueBoxVer2-style bottom container
		var box = OWUIFactory.CreateFramedPanel(
			_recitalCanvas.transform,
			"RecitalDialogueBox",
			OWUITheme.DialogueBackground,
			OWUITheme.BorderNormal,
			false,
			out _,
			out _);
		box.anchorMin = new Vector2(0.5f, 0f);
		box.anchorMax = new Vector2(0.5f, 0f);
		box.pivot = new Vector2(0.5f, 0f);
		box.anchoredPosition = new Vector2(0f, 64f);
		box.sizeDelta = new Vector2(960f, 0f);

		var boxVlg = box.gameObject.AddComponent<VerticalLayoutGroup>();
		boxVlg.padding = new RectOffset(34, 34, 22, 22);
		boxVlg.spacing = 14f;
		boxVlg.childAlignment = TextAnchor.UpperLeft;
		boxVlg.childControlWidth = true;
		boxVlg.childControlHeight = true;
		boxVlg.childForceExpandWidth = true;
		boxVlg.childForceExpandHeight = false;

		var boxFitter = box.gameObject.AddComponent<ContentSizeFitter>();
		boxFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
		boxFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

		// Speaker nameplate above box
		var speakerRect = OWUIFactory.CreateFramedPanel(
			box,
			"SpeakerBadge",
			OWUITheme.PanelBackground,
			OWUITheme.PrimaryAmber,
			false,
			out _,
			out _);
		var speakerLayout = speakerRect.gameObject.AddComponent<LayoutElement>();
		speakerLayout.ignoreLayout = true;
		speakerRect.anchorMin = new Vector2(0f, 1f);
		speakerRect.anchorMax = new Vector2(0f, 1f);
		speakerRect.pivot = new Vector2(0f, 0f);
		speakerRect.anchoredPosition = new Vector2(18f, 6f);

		var speakerHlg = speakerRect.gameObject.AddComponent<HorizontalLayoutGroup>();
		speakerHlg.padding = new RectOffset(14, 14, 5, 5);
		speakerHlg.childAlignment = TextAnchor.MiddleCenter;
		speakerHlg.childControlWidth = true;
		speakerHlg.childControlHeight = true;
		speakerHlg.childForceExpandWidth = false;
		speakerHlg.childForceExpandHeight = false;

		var speakerFitter = speakerRect.gameObject.AddComponent<ContentSizeFitter>();
		speakerFitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
		speakerFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

		_speakerNameText = OWUIFactory.CreateText(speakerRect, "SpeakerName", "", 20, OWUITheme.PrimaryAmber, TextAnchor.MiddleCenter, FontStyle.Bold);
		_speakerBadge = speakerRect.gameObject;

		// Main dialogue text
		_dialogueBodyText = OWUIFactory.CreateText(box, "DialogueText", "", 24, OWUITheme.SoftWhite, TextAnchor.MiddleCenter, FontStyle.Normal, wrap: true);

		// Options list
		var optRect = OWUIFactory.CreateRect("Options", box);
		var optVlg = optRect.gameObject.AddComponent<VerticalLayoutGroup>();
		optVlg.spacing = 10f;
		optVlg.childAlignment = TextAnchor.MiddleCenter;
		optVlg.childControlWidth = true;
		optVlg.childControlHeight = true;
		optVlg.childForceExpandWidth = false;
		optVlg.childForceExpandHeight = false;
		_optionsRoot = optRect.gameObject;

		// Manual play notes strip
		var notesRect = OWUIFactory.CreateRect("NoteSequence", box);
		var notesHlg = notesRect.gameObject.AddComponent<HorizontalLayoutGroup>();
		notesHlg.padding = new RectOffset(0, 0, 6, 6);
		notesHlg.spacing = 16f;
		notesHlg.childAlignment = TextAnchor.MiddleCenter;
		notesHlg.childControlWidth = true;
		notesHlg.childControlHeight = true;
		notesHlg.childForceExpandWidth = false;
		notesHlg.childForceExpandHeight = false;
		_notesRowRoot = notesRect.gameObject;

		// Progress & Tab auto-play footer
		var progRect = OWUIFactory.CreateRect("ProgressRow", box);
		var progHlg = progRect.gameObject.AddComponent<HorizontalLayoutGroup>();
		progHlg.spacing = 14f;
		progHlg.childAlignment = TextAnchor.MiddleCenter;
		progHlg.childControlWidth = true;
		progHlg.childControlHeight = true;
		progHlg.childForceExpandWidth = false;
		progHlg.childForceExpandHeight = false;
		_progressCountText = OWUIFactory.CreateText(progRect, "ProgressCount", "", 19, OWUITheme.WarmGold, TextAnchor.MiddleCenter, FontStyle.Bold);
		_autoBadge = OWUIFactory.CreateKeyBadge(progRect, Key.Tab, 24f);
		_autoHintText = OWUIFactory.CreateText(progRect, "AutoHint", "", 18, OWUITheme.MutedText);
		_progressRowRoot = progRect.gameObject;

		// Continue prompt row
		var contRect = OWUIFactory.CreateRect("ContinueRow", box);
		var contHlg = contRect.gameObject.AddComponent<HorizontalLayoutGroup>();
		contHlg.spacing = 8f;
		contHlg.childAlignment = TextAnchor.MiddleRight;
		contHlg.childControlWidth = true;
		contHlg.childControlHeight = true;
		contHlg.childForceExpandWidth = false;
		contHlg.childForceExpandHeight = false;
		_continueBadge = OWUIFactory.CreateKeyBadge(contRect, Key.E, 24f);
		_continueLabel = OWUIFactory.CreateText(contRect, "ContinueLabel", "", 18, OWUITheme.WarmGold);
		_continueRowRoot = contRect.gameObject;

		_dialogueBoxRoot = box.gameObject;
		_recitalCanvas.SetActive(false);
	}

	private static string Invitation(SignalName name) => name switch
	{
		SignalName.Traveler_Esker => Chinese ? "在月球上想念大家的时候，我会吹起口哨。你也想试试吗？" : "I used to whistle when I missed everyone. Want to try?",
		SignalName.Traveler_Chert => Chinese ? "还有时间打几个拍子。鼓槌给你？" : "Time for a few more beats. Want the drumsticks?",
		SignalName.Traveler_Riebeck => Chinese ? "我想听听你们一起演奏的声音。借你我的班卓琴吧？" : "I'd like to hear you all play. Borrow my banjo?",
		SignalName.Traveler_Gabbro => Chinese ? "歇够了，朋友？换你来吹一曲吧。" : "Rested up, pal? Your turn on the flute.",
		SignalName.Traveler_Feldspar => Chinese ? "来，试试这把口琴！让我听听你的本事。" : "Give this harmonica a go! Show me what you've got.",
		SignalName.Traveler_Nomai => Chinese ? "我很好奇，你们会怎样回应彼此？请试试这些琴键。" : "How will you answer one another? Try these keys.",
		_ => Chinese ? "我想听一听，你们会用它奏出怎样的声音。" : "I would like to hear what you play with this."
	};
}
