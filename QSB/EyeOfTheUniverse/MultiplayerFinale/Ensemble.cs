using Mirror;
using QSB.EyeOfTheUniverse.MultiplayerFinale;
using QSB.Player;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
#pragma warning disable CS0162 // The performance switch is a compile-time constant.

namespace QSB.TriggerSync.WorldObjects;

public partial class QSBInflationTrigger
{
	private readonly BorrowedInstruments _props = new();

	internal void PosePlayers()
	{
		if (!EnablePlayerPerformance) return;
		if (_state.Round == 0 || Cinematic) return;
		foreach (var p in QSBPlayerManager.PlayerList)
		{
			var t = Find(Choice(p.PlayerId));
			var active = p.IsLocalPlayer ? Playing : _state.Stage == RecitalStage.Playing && !_state.Finished.Contains(p.PlayerId);
			_props.Show(p, t != null ? t._signal.GetName() : SignalName.Default, active);
		}
	}

	internal static string Memorial { get; private set; }
	internal static void ClearMemorial() => Memorial = null;
	// Reserved event for a continuous excerpt of the local recording.
	private const int AutoExcerpt = -1;
	private double _musicEnd;
	private readonly Dictionary<int, WhistleTrack.Cue> _samples = new();
	private readonly Dictionary<uint, double> _noteEnds = new();

	private static AudioClip Stem(TravelerEyeController traveler) =>
		traveler != null && traveler._signal != null ? traveler._signal.GetOWAudioSource()?.clip : null;

	private void PrepareExercise()
	{
		if (!EnablePlayerPerformance) return;
		if (_exercise.Count != 0 || _track?.Notes == null || _track.Notes.Count == 0) return;
		// Use the first two-bar window of the installed loop. No score or
		// recorded music is distributed with the patch.
		var length = _track.Clip.length / 8f;
		var first = _track.Notes[0].Start;
		foreach (var note in _track.Notes)
		{
			if (note.Start >= first + length) break;
			if (!_samples.ContainsKey(note.Key) && _samples.Count == Keys.Length)
			{
				// A noisy pitch scan must not silently shorten the exercise.
				_samples.Clear();
				_exercise.Clear();
				return;
			}
			_samples[note.Key] = note;
			_exercise.Add(note);
		}
		var keys = _samples.Keys.OrderBy(k => k).ToList();
		_samples.Clear();
		for (var i = 0; i < _exercise.Count; i++)
		{
			var cue = _exercise[i];
			cue.Key = keys.IndexOf(cue.Key);
			_exercise[i] = cue;
			_samples[cue.Key] = cue;
		}
		foreach (var note in _track.Notes)
		{
			if (_samples.Count >= 7) break;
			if (!keys.Contains(note.Key)) { _samples[keys.Count] = note; keys.Add(note.Key); }
		}
	}

	private void Sound(int key)
	{
		if (!EnablePlayerPerformance) return;
		PlayKey(Me, key);
		Request(RecitalAction.Note, key);
	}

	private void Hear(PlayedNote note)
	{
		if (!EnablePlayerPerformance) return;
		if (note.Round != _state.Round || note.Player == Me || Cinematic) return;
		PlayKey(note.Player, note.Key);
	}

	private float PlayKey(uint id, int key)
	{
		if (!EnablePlayerPerformance) return 0;
		var auto = key == AutoExcerpt;
		if (!auto) PrepareExercise();
		if ((!auto && _samples.Count == 0) || !QSBPlayerManager.PlayerExists(id)) return 0;
		var p = QSBPlayerManager.GetPlayer(id);
		if (id != Me && (p.Body == null || p.IsInvisible)) return 0;
		var traveler = Find(Choice(id));
		var drum = traveler != null && traveler._signal.GetName() == SignalName.Traveler_Chert;
		var clip = auto || drum ? Stem(traveler) : null;
		var recording = clip != null ? clip : _track?.Clip;
		if (recording == null || recording.length <= 0) return 0;
		var cue = auto ? default : _samples[((key % _samples.Count) + _samples.Count) % _samples.Count];
		var duration = auto ? recording.length / 8f : Mathf.Clamp(cue.End - cue.Start, .08f, .65f);
		if (!_notes.TryGetValue(id, out var source) || source == null)
		{
			source = new GameObject("QSB Instrument").AddComponent<AudioSource>();
			_notes[id] = source;
			source.spatialBlend = id == Me ? 0f : 1f;
			source.minDistance = 6f;
			source.dopplerLevel = 0;
		}
		if (id != Me) source.transform.position = p.Body.transform.position;
		_props.Pulse(id);
		source.Stop();
		source.clip = recording;
		source.time = auto ? 0 : clip != null ? clip.length * key / 32f : cue.Start;
		source.volume = id == Me ? .65f : .13f;
		source.Play();
		_noteEnds[id] = AudioSettings.dspTime + duration;
		return duration;
	}

	private void StartConcert()
	{
		if (!EnablePlayerPerformance) return;
		var roster = new List<string>();
		var clips = new HashSet<AudioClip>();
		foreach (var id in _state.Musicians)
		{
			var traveler = Find(Choice(id));
			if (traveler == null) continue;
			var clip = Stem(traveler);
			if (clip != null) clips.Add(clip);
			if (QSBPlayerManager.PlayerExists(id))
				roster.Add(QSBPlayerManager.GetPlayer(id).Name + "  ·  " + InstrumentLabel(id));
		}
		if (roster.Count > 0) Memorial = string.Join("\n", roster);
		var delay = _state.StartAt - NetworkTime.time;
		var duration = _state.Duration > 0 ? _state.Duration : clips.Select(c => c.length).DefaultIfEmpty(0).Max();
		if (duration + delay <= .04) return;
		var start = AudioSettings.dspTime + Math.Max(.04, delay);
		_musicEnd = AudioSettings.dspTime + duration + delay;
		foreach (var clip in clips)
		{
			if (clip.length <= 0) continue;
			var source = _voice.gameObject.AddComponent<AudioSource>();
			source.clip = clip;
			source.loop = true;
			source.time = (float)(Math.Max(0, -delay) % clip.length);
			source.volume = .72f / Mathf.Sqrt(clips.Count);
			source.PlayScheduled(start);
			source.SetScheduledEndTime(_musicEnd);
			_music.Add(source);
		}
	}

	private void TickMusic()
	{
		if (!EnablePlayerPerformance) return;
		var now = AudioSettings.dspTime;
		foreach (var pair in _notes)
			if (pair.Value != null && pair.Value.isPlaying && now >= _noteEnds[pair.Key]) pair.Value.Stop();
		if (_music.Count == 0) return;
		var fade = Mathf.Clamp01((float)(_musicEnd - now) / 2f);
		if (_state.Countdown != 0) fade = Mathf.Min(fade, Mathf.Clamp01((float)(_state.Countdown - NetworkTime.time)));
		foreach (var source in _music) source.volume = .72f * fade / Mathf.Sqrt(_music.Count);
		if (now >= _musicEnd) StopMusic();
	}

	private void StopMusic()
	{
		foreach (var source in _music)
		{
			if (source == null) continue;
			source.Stop();
			UnityEngine.Object.Destroy(source);
		}
		_music.Clear();
	}

	internal string InstrumentLabel(uint id)
	{
		if (!EnablePlayerPerformance) return "";
		var t = Find(Choice(id));
		if (t == null) return "";
		return t._signal.GetName() switch
		{
			SignalName.Traveler_Esker => Chinese ? "口哨" : "Whistle",
			SignalName.Traveler_Chert => Chinese ? "鼓" : "Drums",
			SignalName.Traveler_Feldspar => Chinese ? "口琴" : "Harmonica",
			SignalName.Traveler_Gabbro => Chinese ? "长笛" : "Flute",
			SignalName.Traveler_Riebeck => Chinese ? "班卓琴" : "Banjo",
			SignalName.Traveler_Nomai => Chinese ? "钢琴" : "Piano",
			_ => Chinese ? "弦乐" : "Strings"
		};
	}
}
