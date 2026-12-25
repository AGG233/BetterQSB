using Mirror;
using QSB.EyeOfTheUniverse.MultiplayerFinale;
using QSB.UI;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace QSB.TriggerSync.WorldObjects;

public partial class QSBInflationTrigger
{
	private static readonly Key[] Keys = { Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5, Key.Digit6,
		Key.Digit7, Key.Digit8, Key.Digit9, Key.Digit0, Key.Minus, Key.Equals };
	private WhistleTrack _track;
	private AudioSource _voice;
	private AudioSource _instrument;
	private TravelerEyeController _selected, _near, _talking;
	private int _first, _next, _end;
	private float _stopAt, _from, _to;
	private Vector3 _previous;
	private bool _seated;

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

	private static bool Press(Key key) => Keyboard.current != null && Keyboard.current[key].wasPressedThisFrame;

	private void PrepareAudio()
	{
		var go = new GameObject("QSB Recital");
		_voice = go.AddComponent<AudioSource>();
		_instrument = go.AddComponent<AudioSource>();
		PrepareTrack(Locator.GetAudioManager()?.GetSingleAudioClip(AudioType.TravelerEsker, false));
	}

	private void PrepareTrack(AudioClip whistle)
	{
		if (whistle == null) return;
		_track = new GameObject("QSB Local Whistle Reader", typeof(AudioSource)).AddComponent<WhistleTrack>();
		_track.Begin(whistle);
	}

	private void ReleasePerformance()
	{
		HidePerformanceUI();
		UnregisterPrompts();
		if (_recitalCanvas != null)
		{
			UnityEngine.Object.Destroy(_recitalCanvas);
			_recitalCanvas = null;
		}
		_optionRows.Clear();
		_noteBadges.Clear();
		if (_track != null) UnityEngine.Object.Destroy(_track.gameObject);
		if (_voice != null) UnityEngine.Object.Destroy(_voice.gameObject);
		if (_instrument != null) UnityEngine.Object.Destroy(_instrument.gameObject);
		if (_selected != null) _selected.gameObject.SetActive(true);
		if (_travelers == null) return;
		foreach (var t in _travelers)
			if (t != null && t._dialogueTree != null)
				t._dialogueTree.GetComponent<InteractReceiver>()?.EnableInteraction();
	}

	private void UpdateInteraction()
	{
		if (_localTouched || _travelers == null)
		{
			HidePerformanceUI();
			return;
		}
		var elapsed = Time.time - _since;
		if (_stopAt > 0 && Time.time >= _stopAt)
		{
			_voice.Stop();
			_instrument.Stop();
			_stopAt = 0;
		}

		if (!Application.isFocused || OWTime.IsPaused())
		{
			HidePerformanceUI();
			return;
		}

		ProcessInteractionInput(elapsed);
		UpdatePerformanceUI();
	}

	private void ProcessInteractionInput(float elapsed)
	{
		switch (_phase)
		{
			case Phase.Choose:
			case Phase.Growing:
			case Phase.Together:
				if (_members == null) return;
				if (_talking != null)
				{
					if (Press(Key.E) || Press(Key.Escape)) _talking = null;
					return;
				}
				_near = FindTraveler();
				if (_travelers.Length == 0)
				{
					if (_phase == Phase.Choose) Finish();
					return;
				}
				if (_near == null || !Press(Key.E) || OWInput.GetInputMode() != InputMode.Character) return;
				if (_phase != Phase.Choose) _talking = _near;
				else if (_near._signal.GetName() == SignalName.Traveler_Esker) Change(Phase.Guide);
				else Select(_near);
				break;
			case Phase.Guide:
				if (Press(Key.Digit1)) Select(_near);
				else if (Press(Key.Digit2) || Press(Key.Escape)) Change(Phase.Choose);
				break;
			case Phase.TakeSeat:
				if (!_seated && elapsed >= .4f) Seat();
				if (elapsed >= .85f) Change(Phase.Mode);
				break;
			case Phase.Mode:
				if (Press(Key.Digit1) && _track?.Notes?.Count >= _parts)
				{
					AssignPart();
					Change(Phase.Manual);
				}
				else if (Press(Key.Digit2))
				{
					AssignPart();
					Replay();
				}
				break;
			case Phase.Manual:
				if (Press(Key.Tab)) Replay();
				else if (_next >= _end)
				{
					if (_stopAt <= 0) Replay();
				}
				else
				{
					var note = _track.Notes[_next];
					if (!Press(Keys[note.Key])) return;
					Play(_voice, _track.Clip, note.Start);
					_stopAt = Time.time + note.End - note.Start;
					_next++;
				}
				break;
			case Phase.Replay:
				if (_stopAt <= 0) Finish();
				break;
			case Phase.Return:
				if (_seated && elapsed >= .4f)
				{
					Locator.GetPlayerBody().SetPosition(TriggerOwner.transform.TransformPoint(_previous));
					_selected.gameObject.SetActive(true);
					_seated = false;
				}
				if (elapsed >= .85f)
				{
					foreach (var smoke in TriggerOwner._smokeStreamRenderers) smoke.SetActivation(true);
					Change(Phase.Growing);
				}
				break;
		}
	}

	private TravelerEyeController FindTraveler()
	{
		var camera = Locator.GetPlayerCamera().transform;
		var score = .35f;
		TravelerEyeController nearest = null;
		foreach (var t in _travelers)
		{
			if (!t || !t.gameObject.activeInHierarchy) continue;
			var delta = t.transform.position + Vector3.up - camera.position;
			if (delta.sqrMagnitude > 12.25f) continue;
			var facing = Vector3.Dot(camera.forward, delta.normalized);
			if (facing < score) continue;
			nearest = t;
			score = facing;
		}
		return nearest;
	}

	private void Select(TravelerEyeController traveler)
	{
		_selected = traveler;
		NetworkClient.Send(new RecitalRequest { Round = _round, Instrument = (int)traveler._signal.GetName() });
		Change(Phase.TakeSeat);
	}

	private void Seat()
	{
		var body = Locator.GetPlayerBody();
		_previous = TriggerOwner.transform.InverseTransformPoint(body.GetPosition());
		var seat = _selected.transform.position;
		var inward = Vector3.ProjectOnPlane(TriggerOwner._campfire.transform.position - seat, Vector3.up).normalized;
		var index = Array.IndexOf(_members, Me);
		var offset = (index % 2 == 0 ? 1 : -1) * ((index + 1) / 2) * .55f;
		var point = seat + inward * .75f + Vector3.Cross(Vector3.up, inward) * offset;
		point.y = body.GetPosition().y;
		_selected.gameObject.SetActive(false);
		body.SetPosition(point);
		body.SetVelocity(Vector3.zero);
		if (inward.sqrMagnitude > .1f) body.SetRotation(Quaternion.LookRotation(inward));
		_seated = true;
	}

	private void AssignPart()
	{
		var part = Array.IndexOf(_members, Me) % _parts;
		var length = _track != null ? _track.Clip.length : _selected._signal.GetOWAudioSource()?.clip?.length ?? 0;
		_from = length * part / _parts;
		_to = length * (part + 1) / _parts;
		if (_track?.Notes?.Count < _parts || _track?.Notes == null) return;
		_next = _first = _track.Boundary(part, _parts);
		_end = _track.Boundary(part + 1, _parts);
		if (_first > 0) _from = _track.Notes[_first].Start;
		if (_end < _track.Notes.Count) _to = _track.Notes[_end].Start;
	}

	private static void Play(AudioSource source, AudioClip clip, float start)
	{
		source.Stop();
		source.clip = clip;
		source.time = start;
		source.volume = .65f;
		source.Play();
	}

	private void Replay()
	{
		var stem = _selected._signal.GetOWAudioSource()?.clip;
		var lead = _track != null ? _track.Clip : stem;
		if (lead == null) { Finish(); return; }
		Play(_voice, lead, _from);
		if (stem != null && stem != lead && Mathf.Abs(stem.length - lead.length) < .2f)
			Play(_instrument, stem, _from);
		_stopAt = Time.time + _to - _from;
		Change(Phase.Replay);
	}

	private void Finish()
	{
		NetworkClient.Send(new RecitalRequest { Round = _round, Completed = true });
		Change(Phase.Waiting);
	}

	private void EnsurePromptsRegistered()
	{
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
		if (_localTouched || _phase < Phase.Choose)
		{
			HidePerformanceUI();
			return;
		}

		EnsurePromptsRegistered();

		if (_phase is Phase.TakeSeat or Phase.Return)
		{
			if (_interactPrompt != null) _interactPrompt.SetVisibility(false);
			if (_statusPrompt != null) _statusPrompt.SetVisibility(false);
			EnsureRecitalCanvasBuilt();
			_recitalCanvas.SetActive(true);
			_fadePanel.SetActive(true);
			_dialogueBoxRoot.SetActive(false);
			var alpha = Mathf.Clamp01(1.3f - Mathf.Abs(Time.time - _since - .4f) * 3f);
			_fadeImage.color = new Color(0f, 0f, 0f, alpha);
			return;
		}

		// Passive / world interaction prompts use vanilla ScreenPrompt + PromptManager.
		if (_talking == null && _phase is Phase.Choose or Phase.Growing or Phase.Together)
		{
			if (_recitalCanvas != null) _recitalCanvas.SetActive(false);

			if (_members == null)
			{
				ShowScreenPrompts(interactText: null, statusText: Chinese ? "正在搜寻信号……" : "Searching for a signal…");
				return;
			}

			if (_phase == Phase.Choose)
			{
				if (_near == null)
				{
					ShowScreenPrompts(interactText: null, statusText: Chinese ? "靠近旅行者，接过一件乐器" : "Approach a traveler to borrow an instrument");
				}
				else
				{
					var label = _near._signal.GetName() == SignalName.Traveler_Esker
						? (Chinese ? "与埃斯科交谈" : "Talk to Esker")
						: (Chinese ? "接过乐器" : "Take the instrument");
					ShowScreenPrompts(interactText: label, statusText: null);
				}
				return;
			}

			if (_near != null)
			{
				ShowScreenPrompts(interactText: Chinese ? "交谈" : "Talk", statusText: null);
			}
			else
			{
				ShowScreenPrompts(interactText: null, statusText: null);
			}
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

		if (_talking != null)
		{
			ShowSpeaker(_talking._signal.GetName());
			_dialogueBodyText.gameObject.SetActive(true);
			_dialogueBodyText.text = Farewell(_talking._signal.GetName());
			OWUIFactory.RefreshTextFont(_dialogueBodyText);

			_continueRowRoot.SetActive(true);
			_continueBadge.SetKey(Key.E);
			_continueLabel.text = Chinese ? "继续" : "Continue";
			OWUIFactory.RefreshTextFont(_continueLabel);
			return;
		}

		switch (_phase)
		{
			case Phase.Guide:
				ShowSpeaker(SignalName.Traveler_Esker);
				_dialogueBodyText.gameObject.SetActive(true);
				_dialogueBodyText.text = Chinese
					? "在月球上想念大家的时候，我会吹起口哨。你也想试试吗？"
					: "When I missed everyone on the moon, I would whistle. Want to try?";
				OWUIFactory.RefreshTextFont(_dialogueBodyText);
				ShowOptions(
					(Key.Digit1, Chinese ? "教我吹口哨" : "Teach me"),
					(Key.Digit2, Chinese ? "我想试试其他乐器" : "I'll try another instrument"));
				break;

			case Phase.Mode:
				if (_selected != null) ShowSpeaker(_selected._signal.GetName());
				if (_track?.Notes?.Count >= _parts)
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

			case Phase.Waiting:
				_dialogueBodyText.gameObject.SetActive(true);
				_dialogueBodyText.text = Chinese ? "等待同伴的回应……" : "Listening for the others…";
				_dialogueBodyText.color = OWUITheme.WarmGold;
				OWUIFactory.RefreshTextFont(_dialogueBodyText);
				break;
		}
	}

	private void ShowScreenPrompts(string interactText, string statusText)
	{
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
			row.Label.text = options[i].text;
			OWUIFactory.RefreshTextFont(row.Label);
		}
	}

	private void ShowManualNotes()
	{
		_notesRowRoot.SetActive(true);
		_progressRowRoot.SetActive(true);

		var notes = _track.Notes.Skip(_next).Take(Math.Min(9, _end - _next)).ToArray();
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

		_progressCountText.text = $"{_next - _first} / {_end - _first}";
		_autoBadge.SetKey(Key.Tab);
		_autoHintText.text = Chinese ? "自动演奏" : "Auto";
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

	private static string Farewell(SignalName name) => name switch
	{
		SignalName.Traveler_Esker => Chinese ? "听见了吗？这一次，大家都在篝火旁。" : "Hear that? This time we're all by the fire.",
		SignalName.Traveler_Chert => Chinese ? "星星熄灭以后，我还听见你们在打拍子。" : "Even after the stars went out, you kept the beat.",
		SignalName.Traveler_Riebeck => Chinese ? "刚才我有点害怕。听见你们一个接一个回来，就好多了。" : "I was scared. Hearing you come back one by one helped.",
		SignalName.Traveler_Gabbro => Chinese ? "宇宙都结束了，你们还有空聚一聚。真好。" : "You found time to meet up at the end of everything. Nice.",
		SignalName.Traveler_Feldspar => Chinese ? "连宇宙尽头都能找到彼此！你们真有一手！" : "Finding one another all the way out here! Quite a feat!",
		SignalName.Traveler_Nomai => Chinese ? "你们共同见证了终点。现在，请一起观察开端。" : "You witnessed the end together. Now observe the beginning.",
		_ => Chinese ? "原来，隔了这么久，依然有人回应。" : "After all this time, someone still answers."
	};
}
