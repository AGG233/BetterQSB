using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace QSB.EyeOfTheUniverse.MultiplayerFinale;

// Inspect the installed streaming clip through Unity's mixer. This source
// never reaches the listener. Only the note boundaries survive analysis.
public sealed class WhistleTrack : MonoBehaviour
{
	private AudioSource _reader;
	private float[] _window;
	private int _filled, _rate;
	private volatile int _samples;
	private volatile bool _finished;
	private readonly List<int> _pitches = new(4096);
	internal AudioClip Clip { get; private set; }
	internal List<Cue> Notes { get; private set; }

	internal void Begin(AudioClip clip)
	{
		Clip = clip;
		_rate = AudioSettings.outputSampleRate;
		_window = new float[_rate / 40];
		_reader = GetComponent<AudioSource>();
		_reader.playOnAwake = false;
		_reader.priority = 0;
		_reader.clip = clip;
		_reader.Play();
	}

	private void OnAudioFilterRead(float[] data, int channels)
	{
		if (_window != null && !_finished)
		{
			for (var i = 0; i < data.Length; i += channels)
			{
				_window[_filled++] = data[i];
				if (_filled != _window.Length) continue;
				_pitches.Add(Detect(_window, _rate));
				_samples += _filled;
				_filled = 0;
			}
		}
		Array.Clear(data, 0, data.Length);
	}

	// Estimate the first strong autocorrelation peak, ignoring unpitched gaps.
	internal static int Detect(float[] x, int rate)
	{
		var step = Math.Max(1, rate / 12000);
		var best = .72;
		var period = 0;
		for (var lag = rate / 2200; lag <= rate / 280; lag++)
		{
			double xy = 0, energy = 0;
			for (var i = lag; i < x.Length; i += step)
			{
				xy += x[i] * x[i - lag];
				energy += x[i] * x[i] + x[i - lag] * x[i - lag];
			}
			var correlation = energy < .0001 ? 0 : 2 * xy / energy;
			if (correlation > best)
			{
				best = correlation;
				period = lag;
			}
			else if (best > .88) break;
		}
		return period == 0 ? 0 : (int)Math.Round(69 + 12 * Math.Log(rate / (440d * period), 2));
	}

	private void Update()
	{
		if (_finished || !_reader || _reader.isPlaying || _samples < _rate || AudioListener.pause) return;
		_finished = true;
		_reader.Stop();
		Notes = Extract(_pitches.ToArray(), Clip.length);
	}

	internal struct Cue
	{
		internal float Start, End;
		internal int Key;
	}

	internal static List<Cue> Extract(int[] pitches, float length)
	{
		var cues = new List<Cue>();
		var scale = length / pitches.Length;
		for (int i = 0; i < pitches.Length;)
		{
			var start = i;
			var pitch = pitches[i++];
			if (pitch == 0) continue;
			while (i < pitches.Length && (pitches[i] == pitch || (i + 1 < pitches.Length && pitches[i + 1] == pitch))) i++;
			if (i - start < 4) continue;
			cues.Add(new Cue { Start = start * scale, End = i * scale, Key = pitch });
		}
		var keys = cues.Select(c => c.Key % 12).Distinct().OrderBy(n => n).ToArray();
		// Keep distinct pitches separate, including accidentals. The last
		// two possible pitch classes use minus and equals.
		for (var i = 0; i < cues.Count; i++)
		{
			var cue = cues[i];
			cue.Key = Array.IndexOf(keys, cue.Key % 12);
			cues[i] = cue;
		}
		return cues;
	}

	internal int Boundary(int part, int count)
	{
		if (part <= 0) return 0;
		if (part >= count) return Notes.Count;
		var center = Notes.Count * part / count;
		var spread = Notes.Count / (count * 3);
		return Enumerable.Range(center - spread, 2 * spread + 1)
			.OrderByDescending(i => Notes[i].Start - Notes[i - 1].End).First();
	}
}
