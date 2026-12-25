using OWML.Common;
using QSB.Companion;
using QSB.Utility;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace QSB.HelmetRadio;

/// <summary>
/// Events whose radio effects get less startling as the local player experiences them.
/// </summary>
public enum RadioEvent
{
	BlackHole = 0,
	Impact = 1,
	NormalDeath = 2,
	Bramble = 3,
	QuantumWarp = 4,
	Dream = 5,
	Supernova = 6,
	GiantsDeep = 7
}

/// <summary>
/// Per-journey exposure counts for the helmet radio effects. Counts are local to this
/// machine and are only written under a non-empty journey id.
/// </summary>
public class RadioHabituation : MonoBehaviour, IAddComponentOnStart
{
	public const int EventCount = 8;

	private const string SaveFileName = "RadioHabituation.json";
	private const string BackupFileName = "RadioHabituation.backup.json";
	private const float RepeatGuardSeconds = 30f;

	// Experience counts and the corresponding effect percentage. The first
	// exposure stays at full strength; in between these points the decay is linear.
	private static readonly int[] CountsAt = { 1, 3, 5, 10, 20, 30 };
	private static readonly float[] StrengthAt = { 1f, 0.80f, 0.65f, 0.45f, 0.30f, 0.20f };

	// Lower limits for the effect strength, indexed by RadioEvent.
	private static readonly float[] Floors =
	{
		0.15f, // BlackHole (black hole travel / impact deaths)
		0.15f, // Impact
		0.20f, // NormalDeath
		0.25f, // Bramble
		0.25f, // QuantumWarp
		0.35f, // Dream
		0.40f, // Supernova
		0.20f  // GiantsDeep (no explicit floor in the design, treated as an ordinary scare)
	};

	public static RadioHabituation Instance { get; private set; }

	private static Dictionary<string, int[]> _journeys;
	private static int[] _active;
	private static int[] _ephemeral = new int[EventCount];
	private static string _journey;
	private static bool _loaded;
	private static bool _registered;
	private static readonly float[] LastRecorded = new float[EventCount];

	static RadioHabituation()
	{
		ResetTimers();
	}

	private void Awake()
	{
		Instance = this;
		ResetTimers();
	}

	private void OnDestroy()
	{
		if (Instance == this)
		{
			Instance = null;
		}
	}

	/// <summary>
	/// Called by the session owner after QSBMessageManager.Init. Safe to call twice.
	/// </summary>
	public static void Register()
	{
		if (_registered)
		{
			RefreshJourney();
			return;
		}

		_registered = true;
		ResetTimers();
		Load();
		RefreshJourney();
	}

	/// <summary>
	/// Called when the network session ends. Saved counts stay on disk.
	/// </summary>
	public static void ResetSession()
	{
		_registered = false;
		_loaded = false;
		_journeys = null;
		_active = null;
		_journey = null;
		_ephemeral = new int[EventCount];
		ResetTimers();
	}

	/// <summary>
	/// A new loop/scene is a new exposure window. Counts survive, the short
	/// duplicate guard does not carry across the reload.
	/// </summary>
	public static void OnSceneChanged()
	{
		ResetTimers();
	}

	/// <summary>
	/// Final effect strength for an event, including its lower limit. 1 is the
	/// full first-time effect.
	/// </summary>
	public static float Strength(RadioEvent radioEvent)
	{
		var strength = Attenuation(radioEvent);
		return Mathf.Clamp(Mathf.Max(strength, Floor(radioEvent)), 0f, 1f);
	}

	/// <summary>
	/// The raw smooth decay curve without the per-event lower limit.
	/// </summary>
	public static float Attenuation(RadioEvent radioEvent)
	{
		return AttenuationForCount(CountOf(radioEvent));
	}

	public static float AttenuationForCount(int count)
	{
		if (count <= CountsAt[0])
		{
			return StrengthAt[0];
		}

		var last = CountsAt.Length - 1;
		if (count >= CountsAt[last])
		{
			return StrengthAt[last];
		}

		for (var i = 0; i < last; i++)
		{
			if (count >= CountsAt[i + 1])
			{
				continue;
			}

			var span = CountsAt[i + 1] - CountsAt[i];
			var t = (count - CountsAt[i]) / (float)span;
			return Mathf.Lerp(StrengthAt[i], StrengthAt[i + 1], t);
		}

		return StrengthAt[last];
	}

	public static float Floor(RadioEvent radioEvent)
	{
		var index = (int)radioEvent;
		return index >= 0 && index < Floors.Length ? Floors[index] : 0.20f;
	}

	public static int CountOf(RadioEvent radioEvent)
	{
		RefreshJourney();
		var index = (int)radioEvent;
		if (_active == null || index < 0 || index >= EventCount)
		{
			return 0;
		}

		return _active[index];
	}

	/// <summary>
	/// Records one exposure. Returns false when the same event was already
	/// recorded within the 30 second duplicate guard.
	/// </summary>
	public static bool Record(RadioEvent radioEvent)
	{
		var index = (int)radioEvent;
		if (index < 0 || index >= EventCount)
		{
			return false;
		}

		RefreshJourney();
		var now = Time.unscaledTime;
		if (now - LastRecorded[index] < RepeatGuardSeconds)
		{
			return false;
		}

		if (_active == null)
		{
			_active = _ephemeral;
		}

		LastRecorded[index] = now;
		if (_active[index] < int.MaxValue)
		{
			_active[index]++;
		}

		if (!string.IsNullOrEmpty(_journey) && _journeys != null)
		{
			Save();
		}

		return true;
	}

	public static int TimeSinceRecord(RadioEvent radioEvent)
	{
		var index = (int)radioEvent;
		if (index < 0 || index >= EventCount)
		{
			return int.MaxValue;
		}

		var elapsed = Time.unscaledTime - LastRecorded[index];
		if (float.IsInfinity(elapsed) || float.IsNaN(elapsed) || elapsed < 0f)
		{
			return int.MaxValue;
		}

		return (int)elapsed;
	}

	private static void ResetTimers()
	{
		for (var i = 0; i < LastRecorded.Length; i++)
		{
			LastRecorded[i] = float.NegativeInfinity;
		}
	}

	private static void Load()
	{
		if (_loaded)
		{
			return;
		}

		if (QSBCore.Helper == null || QSBCore.Helper.Storage == null)
		{
			return;
		}

		_loaded = true;
		_journeys = TryLoad(SaveFileName);
		if (_journeys != null)
		{
			return;
		}

		_journeys = TryLoad(BackupFileName);
		if (_journeys != null)
		{
			// The primary file was truncated or corrupt. Restore it from the
			// last good copy instead of silently replacing it with empty data.
			Save();
			return;
		}

		_journeys = new Dictionary<string, int[]>();
	}

	private static Dictionary<string, int[]> TryLoad(string fileName)
	{
		try
		{
			return QSBCore.Helper.Storage.Load<Dictionary<string, int[]>>(fileName);
		}
		catch (Exception ex)
		{
			// A missing or old file must not stop the radio from working.
			DebugLog.ToConsole($"Warning - Could not load radio habituation {fileName}: {ex.Message}", MessageType.Warning);
			return null;
		}
	}

	private static void Save()
	{
		try
		{
			// Write the backup first: an interrupted primary write can then be
			// recovered, while an interrupted backup write leaves the primary good.
			QSBCore.Helper?.Storage?.Save(_journeys, BackupFileName);
		}
		catch (Exception ex)
		{
			DebugLog.ToConsole($"Warning - Could not save radio habituation backup: {ex.Message}", MessageType.Warning);
		}
		try
		{
			QSBCore.Helper?.Storage?.Save(_journeys, SaveFileName);
		}
		catch (Exception ex)
		{
			DebugLog.ToConsole($"Warning - Could not save radio habituation: {ex.Message}", MessageType.Warning);
		}
	}

	private static void RefreshJourney()
	{
		if (!_loaded)
		{
			Load();
		}

		var id = CompanionSession.JourneyId;
		if (_active != null && id == _journey)
		{
			return;
		}

		_journey = id;
		ResetTimers();
		if (string.IsNullOrEmpty(id))
		{
			_active = _ephemeral;
			return;
		}

		if (_journeys == null)
		{
			_journeys = new Dictionary<string, int[]>();
		}

		if (!_journeys.TryGetValue(id, out var counts) || counts == null || counts.Length != EventCount)
		{
			var replacement = new int[EventCount];
			if (counts != null)
			{
				Array.Copy(counts, replacement, Mathf.Min(counts.Length, EventCount));
			}

			_journeys[id] = replacement;
			counts = replacement;
		}

		_active = counts;
	}
}
