using QSB.Companion;
using UnityEngine;

namespace QSB.TravelJournal;

public static class TravelJournalText
{
	public static bool Chinese => CompanionSession.Chinese;

	public static string L(string english, string chinese) => Chinese ? chinese : english;

	public static string VisibilityLabel(int visibility)
	{
		switch (visibility)
		{
			case JournalVisibility.All:
				return L("Companions", "陪玩共享");
			case JournalVisibility.Public:
				return L("Public", "公开");
			default:
				return L("Private", "私密");
		}
	}

	public static string TagLabel(int visibility) => "[" + VisibilityLabel(visibility) + "]";

	public static string LocationDisplay(string key)
	{
		var chinese = Chinese;
		switch (key)
		{
			case "Sun": return chinese ? "太阳" : "The Sun";
			case "CaveTwin": return chinese ? "余烬双星" : "Ember Twin";
			case "TowerTwin": return chinese ? "灰烬双星" : "Ash Twin";
			case "TimberHearth": return chinese ? "木炉星" : "Timber Hearth";
			case "BrittleHollow": return chinese ? "碎空星" : "Brittle Hollow";
			case "GiantsDeep": return chinese ? "深巨星" : "Giant's Deep";
			case "DarkBramble": return chinese ? "黑棘星" : "Dark Bramble";
			case "Comet": return chinese ? "入侵者" : "The Interloper";
			case "WhiteHole": return chinese ? "白洞" : "White Hole";
			case "WhiteHoleTarget": return chinese ? "白洞出口" : "White Hole Exit";
			case "QuantumMoon": return chinese ? "量子月亮" : "Quantum Moon";
			case "RingWorld": return chinese ? "异星站" : "The Stranger";
			case "ProbeCannon": return chinese ? "轨道探测炮" : "Orbital Probe Cannon";
			case "TimberMoon": return chinese ? "木炉卫星" : "Attlerock";
			case "VolcanicMoon": return chinese ? "空心灯" : "Hollow's Lantern";
			case "Eye": return chinese ? "宇宙之眼" : "Eye of the Universe";
			case "HourglassTwins": return chinese ? "沙漏双星" : "Hourglass Twins";
			case "SunStation": return chinese ? "太阳站" : "Sun Station";
			case "DreamWorld": return chinese ? "梦境世界" : "Dream World";
			case "Credits": return chinese ? "片尾字幕" : "End Credits";
			case "Space": return chinese ? "深空" : "Deep Space";
			case "MapSatellite": return chinese ? "地图卫星" : "Map Satellite";
			case "CustomString":
			case "":
			case null:
				return chinese ? "未知地点" : "Unknown Place";
			default:
				if (key.StartsWith("Custom:"))
				{
					return key.Substring("Custom:".Length);
				}
				return key;
		}
	}

	public static string LoopLabel(int loopCount) =>
		Chinese ? $"第 {Mathf.Max(0, loopCount)} 循环" : $"Loop {Mathf.Max(0, loopCount)}";

	public static string TimeLabel(float seconds)
	{
		var total = Mathf.Max(0, Mathf.FloorToInt(seconds));
		return $"{total / 60:00}:{total % 60:00}";
	}

	public static string MetaLine(JournalEntry entry)
	{
		var loop = LoopLabel(entry.LoopCount);
		var time = TimeLabel(entry.LoopTime);
		var location = LocationDisplay(entry.Location);
		var line = L($"{loop}  {time}  {location}", $"{loop}  {time}  {location}");
		if (!string.IsNullOrEmpty(entry.SpectateTargetName) || entry.SpectateTargetId != 0)
		{
			var target = string.IsNullOrEmpty(entry.SpectateTargetName)
				? (Chinese ? "玩家 " + entry.SpectateTargetId : "Player " + entry.SpectateTargetId)
				: entry.SpectateTargetName;
			line += L($"   spectating: {target}", $"   观战：{target}");
		}
		return line;
	}

	public static string AuthorLabel(JournalEntry entry)
	{
		if (!string.IsNullOrEmpty(entry.AuthorName))
		{
			return entry.AuthorName;
		}
		if (entry.LocalOwner)
		{
			return Chinese ? "我" : "Me";
		}
		return Chinese ? $"玩家 {entry.AuthorId}" : $"Player {entry.AuthorId}";
	}

	public static string FormatSavedTime(long ticks)
	{
		if (ticks <= 0)
		{
			return "";
		}
		try
		{
			return new System.DateTime(ticks, System.DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm");
		}
		catch (System.Exception)
		{
			return "";
		}
	}
}
