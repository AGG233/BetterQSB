using Mirror;
using QSB.EyeOfTheUniverse.MultiplayerFinale;
using System;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

namespace QSB.TriggerSync.WorldObjects;

public partial class QSBInflationTrigger
{
	private static readonly Key[] Keys = { Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5, Key.Digit6,
		Key.Digit7, Key.Digit8, Key.Digit9, Key.Digit0, Key.Minus, Key.Equals };
	private const string Labels = "1234567890-=";
	private WhistleTrack _track;
	private AudioSource _voice;
	private AudioSource _instrument;
	private TravelerEyeController _selected, _near, _talking;
	private int _first, _next, _end;
	private float _stopAt, _from, _to;
	private Vector3 _previous;
	private bool _seated;
	private GUIStyle _prompt;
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
		if (_track != null) UnityEngine.Object.Destroy(_track.gameObject);
		if (_voice != null) UnityEngine.Object.Destroy(_voice.gameObject);
		if (_selected != null) _selected.gameObject.SetActive(true);
		if (_travelers == null) return;
		foreach (var t in _travelers)
			if (t != null && t._dialogueTree != null)
				t._dialogueTree.GetComponent<InteractReceiver>()?.EnableInteraction();
	}

	private void UpdateInteraction()
	{
		if (_localTouched || _travelers == null) return;
		var elapsed = Time.time - _since;
		if (_stopAt > 0 && Time.time >= _stopAt)
		{
			_voice.Stop();
			_instrument.Stop();
			_stopAt = 0;
		}

		if (!Application.isFocused || OWTime.IsPaused()) return;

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

	internal void Draw()
	{
		if (_localTouched || _phase < Phase.Choose || Event.current.type != EventType.Repaint) return;
		if (_phase is Phase.TakeSeat or Phase.Return)
		{
			var old = GUI.color;
			GUI.color = new Color(0, 0, 0, Mathf.Clamp01(1.3f - Mathf.Abs(Time.time - _since - .4f) * 3));
			GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
			GUI.color = old;
			return;
		}
		var text = Prompt();
		if (string.IsNullOrEmpty(text)) return;
		_prompt ??= new GUIStyle(GUI.skin.label) { font = TextTranslation.GetFont(true), wordWrap = true,
			alignment = TextAnchor.MiddleCenter, richText = false };
		_prompt.fontSize = Mathf.Max(16, Screen.height / 48);
		_prompt.normal.textColor = new Color(1, .88f, .67f);
		var rect = new Rect(Screen.width * .15f, Screen.height * .81f, Screen.width * .7f, Screen.height * .16f);
		GUI.Box(rect, "");
		GUI.Label(rect, text, _prompt);
	}

	private string Prompt()
	{
		if (_talking != null) return Farewell(_talking._signal.GetName()) + "\n[E]";
		if (_members == null) return Chinese ? "正在搜寻信号……" : "Searching for a signal…";

		switch (_phase)
		{
			case Phase.Choose:
				if (_near == null) return Chinese ? "靠近旅行者，接过一件乐器" : "Approach a traveler to borrow an instrument";
				return _near._signal.GetName() == SignalName.Traveler_Esker
					? (Chinese ? "[E] 与埃斯科交谈" : "[E] Talk to Esker")
					: (Chinese ? "[E] 接过乐器" : "[E] Take the instrument");
			case Phase.Guide:
				return Chinese ? "在月球上想念大家的时候，我会吹起口哨。你也想试试吗？\n[1] 教我吹口哨    [2] 我想试试其他乐器"
					: "When I missed everyone on the moon, I would whistle. Want to try?\n[1] Teach me   [2] I'll try another instrument";
			case Phase.Mode:
				return (_track?.Notes?.Count >= _parts ? (Chinese ? "[1] 自己演奏     " : "[1] Play by hand     ") : "")
					+ (Chinese ? "[2] 自动演奏" : "[2] Play automatically");
			case Phase.Manual:
				var keys = new string(_track.Notes.Skip(_next).Take(Math.Min(9, _end - _next)).Select(n => Labels[n.Key]).ToArray());
				return string.Join("   ", keys.ToCharArray()) + $"\n{_next - _first} / {_end - _first}    [Tab] " + (Chinese ? "自动演奏" : "Auto");
			case Phase.Replay: return Chinese ? "正在演奏……" : "Playing…";
			case Phase.Waiting: return Chinese ? "等待同伴的回应……" : "Listening for the others…";
			default: return _near == null ? "" : (Chinese ? "[E] 交谈" : "[E] Talk");
		}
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
