using QSB;
using QSB.Companion;
using QSB.HelmetRadio;
using QSB.TravelJournal;
using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;
using UnityEngine;

// Stand-ins for Unity's clock, JSON serializer and OWML storage. The file,
// backup, wire normalization and attenuation implementations are production code.
namespace OWML.Common { public enum MessageType { Warning } }
namespace QSB.Utility
{
	public interface IAddComponentOnStart { }
	public static class DebugLog
	{
		public static void ToConsole(string s, OWML.Common.MessageType type) => Console.WriteLine(s);
	}
}
namespace QSB.Companion { static class CompanionSession { public static string JourneyId; } }
namespace QSB
{
	public class QSBCore
	{
		public static QSBCore Helper = new();
		public QSBCore Storage => this;
		public QSBCore Manifest => this;
		public string ModFolderPath => AppDomain.CurrentDomain.BaseDirectory;
		public static readonly Dictionary<string,string> Files = new();
		public static readonly HashSet<string> Corrupt = new();
		public T Load<T>(string path)
		{
			if (Corrupt.Contains(path)) throw new IOException("corrupt " + path);
			if (!Files.TryGetValue(path, out var json)) return default;
			return JsonUtility.FromJson<T>(json);
		}
		public void Save(object obj, string path)
		{
			Files[path] = JsonUtility.ToJson(obj);
			Corrupt.Remove(path);
		}
	}
}
namespace UnityEngine
{
	public class MonoBehaviour { }
	public static class Application { public static string persistentDataPath => AppDomain.CurrentDomain.BaseDirectory; }
	public static class Debug { public static void LogWarning(string s) => Console.WriteLine(s); }
	public static class Time { public static float unscaledTime; }
	public static class Mathf
	{
		public static int Min(int x, int y) => Math.Min(x,y);
		public static int Max(int x, int y) => Math.Max(x,y);
		public static float Max(float x, float y) => Math.Max(x,y);
		public static float Lerp(float x,float y,float t) => x+(y-x)*t;
		public static float Clamp(float x,float a,float b) => Math.Min(b,Math.Max(a,x));
	}
	public static class JsonUtility
	{
		public static string ToJson(object obj, bool pretty=false) => new JavaScriptSerializer().Serialize(obj);
		public static T FromJson<T>(string json) => new JavaScriptSerializer().Deserialize<T>(json);
	}
}
class StorageTest
{
	static void Check(bool ok, string message)
	{
		if (!ok) throw new Exception(message);
		Console.WriteLine("PASS " + message);
	}
	static void Main()
	{
		CompanionSession.JourneyId = "trip1";
		RadioHabituation.Register();
		const RadioEvent e = RadioEvent.Supernova;
		Check(RadioHabituation.Record(e) && RadioHabituation.Strength(e)==1f, "first exposure");
		Time.unscaledTime = 29;
		Check(!RadioHabituation.Record(e) && RadioHabituation.Record(RadioEvent.Dream), "independent 30 second guard");
		for(int i=2;i<=35;i++)
		{
			Time.unscaledTime += 31;
			RadioHabituation.Record(e);
			RadioHabituation.Record(RadioEvent.BlackHole);
			RadioHabituation.Record(RadioEvent.Dream);
		}
		Check(RadioHabituation.Strength(e)==.4f && RadioHabituation.Strength(RadioEvent.Dream)==.35f &&
			RadioHabituation.Strength(RadioEvent.BlackHole)>0, "nonzero fatigue floors");
		CompanionSession.JourneyId = "trip2";
		Check(RadioHabituation.CountOf(e)==0,"independent adventure");
		RadioHabituation.ResetSession();
		CompanionSession.JourneyId = "trip1";
		QSBCore.Corrupt.Add("RadioHabituation.json");
		RadioHabituation.Register();
		Check(RadioHabituation.CountOf(e)==35, "corrupted radio history recovers from backup");
		Check(!QSBCore.Corrupt.Contains("RadioHabituation.json"), "radio primary restored after backup recovery");
		RadioHabituation.ResetSession();
		CompanionSession.JourneyId = "trip1";
		RadioHabituation.Register();
		Check(RadioHabituation.CountOf(e)==35, "radio history reload");

		var note = new JournalEntry { Text="第一圈\n木炉星", Id="id", LocalOwner=true };
		Check(TravelJournalStore.Save("trip1","trip1", new[] {note}), "save Unicode");
		note.Text="编辑";
		Check(TravelJournalStore.Save("trip1","trip1",new[]{note}) &&
			TravelJournalStore.Load("trip1","trip1")[0].Text=="编辑","atomic edit");
		Check(TravelJournalStore.Load("trip1","trip2").Count==0,"mismatched journey rejected");
		File.WriteAllText(TravelJournalStore.JournalPath("trip1"),"{");
		Check(TravelJournalStore.Load("trip1","trip1")[0].Text=="第一圈\n木炉星","restore journal backup");
		Check(TravelJournalStore.Load("trip2","trip2").Count==0,"separate journals");
		var publication = new JournalPublication();
		Check(!publication.Includes(note), "private by default");
		publication.Select(note,true);
		var sent = publication.Export(note,42);
		Check(sent.Visibility==JournalVisibility.Public && sent.AuthorId==42 && !sent.LocalOwner &&
			note.Visibility==JournalVisibility.Private && note.LocalOwner, "publication independent of live sharing");
		publication.Select(note,false);
		Check(publication.Export(note,42)==null, "retract before credits finish");
		publication.Select(sent,true);
		Check(!publication.Includes(sent), "others cannot consent for author");
		publication.Select(note,true);
		publication.Reset();
		Check(publication.Export(note,42)==null, "publication consent expires");
		publication.Select(note,true);
		note.Deleted=true;
		Check(publication.Export(note,42)==null, "deleted note excluded");
		Check(JournalWire.TryUnpack(JournalWire.Pack(note),out var copy,true) && !copy.LocalOwner &&
			copy.Text=="" && copy.Deleted, "tombstone has no private text or ownership");

		var merged = new Dictionary<string, JournalEntry>();
		var honest = new JournalEntry { Id="shared", AuthorId=7, Version=1, Text="honest" };
		Check(JournalWire.AddFinalCandidate(merged, honest), "first final author owns an id");
		var forged = new JournalEntry { Id="shared", AuthorId=9, Version=int.MaxValue, Text="forged" };
		Check(!JournalWire.AddFinalCandidate(merged, forged) && merged["shared"].AuthorId==7 && merged["shared"].Text=="honest",
			"another author cannot replace a final id");
		var newer = new JournalEntry { Id="shared", AuthorId=7, Version=2, Text="newer" };
		Check(JournalWire.AddFinalCandidate(merged, newer) && merged["shared"].Version==2,
			"same author may replace with a newer version");

		var relay = new[]
		{
			new JournalEntry { Id="gone", AuthorId=8, Deleted=true },
			new JournalEntry { Id="live", AuthorId=8 },
			new JournalEntry { Id="other", AuthorId=9 }
		};
		Check(JournalWire.CountLiveShares(relay, 8)==1, "deleted tombstones do not consume share quota");
	}
}
