using System;
using System.Reflection;
using System.Runtime.Serialization;
using QSB.Player;
using QSB.Player.Messages;
using QSB.Inputs;
using QSB.Spectate;
using QSB.QuantumSync;
using Mirror;
using QSB.Messaging;
using QSB.Companion;
using QSB.Tools.TranslatorTool.Messages;
using QSB.ConversationSync.Messages;
using QSB.LogSync.Messages;
using QSB.Tools.TranslatorTool.TranslationSync.Messages;
class Test {
 static T New<T>() {return (T)FormatterServices.GetUninitializedObject(typeof(T));}
 static void Check(bool ok,string name){if(!ok)throw new Exception(name); Console.WriteLine("PASS "+name);}
 static FieldInfo Field(string name){return typeof(PlayerInformationMessage).GetField(name, BindingFlags.NonPublic|BindingFlags.Instance);}
 static void Main(){
 var q=typeof(PlayerInfo).Assembly;
 q.GetType("Mirror.GeneratedNetworkCode").GetMethod("InitReadWriters",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic).Invoke(null,null);
 var method=typeof(KnowledgeProgressPolicy).GetMethod("AllowForCompanion",BindingFlags.Static|BindingFlags.NonPublic);
 bool CanSend(QSBMessage m, bool host=false)=>(bool)method.Invoke(null,new object[]{m,host});
 foreach(var message in new QSBMessage[]{new RevealFactMessage("TH_VILLAGE_X1",true,true),new SetAsTranslatedMessage(8), new IsTranslatingMessage(true),new TranslatorScrollMessage(.3f),
  new PersistentConditionMessage("TALKED_TO_GABBRO",true),
  new PersistentConditionMessage("LAUNCH_CODES_GIVEN",true),new DialogueConditionMessage("KNOWS_MEDITATION",true)}){
  Check(!CanSend(message) && !CanSend(message,true),"suppress discovery "+message.GetType().Name);
  message.To=6;
  Check(CanSend(message,true) && !CanSend(message),"host can replay shared "+message.GetType().Name);
 }
 Check(CanSend(new IsTranslatingMessage(false)),"allow translator cleanup");
 Check(CanSend(new DialogueConditionMessage("JamSessionIsOver",true)),"allow story conditions");
 // Mirror must have generated both delegates for the new, independently routed messages.
 foreach (var name in new[] {"QSB.Companion.RoleRequest", "QSB.Companion.RoleSnapshot",
  "QSB.TriggerSync.WorldObjects.RecitalRequest", "QSB.TriggerSync.WorldObjects.RecitalState",
  "QSB.HelmetRadio.RadioStateMessage", "QSB.HelmetRadio.RadioSnapshotMessage",
  "QSB.HelmetRadio.RadioBeaconRequestMessage", "QSB.HelmetRadio.RadioBeaconStateMessage",
  "QSB.HelmetRadio.RadioVoiceUpload", "QSB.HelmetRadio.RadioVoiceRelay",
  "QSB.TravelJournal.JournalHello","QSB.TravelJournal.JournalRetract","QSB.TravelJournal.JournalUpsert",
  "QSB.TravelJournal.JournalFinalOffer","QSB.TravelJournal.JournalFinalEntry","QSB.TravelJournal.JournalFinalDone",
  "QSB.TravelJournal.JournalSnapshotEntry","QSB.TravelJournal.JournalSnapshotDone","QSB.TravelJournal.JournalForward",
  "QSB.TravelJournal.JournalFinalRequest","QSB.TravelJournal.JournalFinalResultEntry","QSB.TravelJournal.JournalFinalResultDone"}) {
  var type=q.GetType(name,true);
  var sample=Activator.CreateInstance(type);
  foreach(var f in type.GetFields()){
   if(f.FieldType==typeof(bool)) f.SetValue(sample,true);
   if(f.FieldType==typeof(uint)) f.SetValue(sample,17u);
   if(f.FieldType==typeof(uint[])) f.SetValue(sample,new uint[]{8,11,42});
   if(f.FieldType==typeof(int)) f.SetValue(sample,12);
   if(f.FieldType==typeof(byte[])) f.SetValue(sample,new byte[]{12,73,58});
   if(f.FieldType==typeof(ushort)) f.SetValue(sample,(ushort)65534);
   if(f.FieldType==typeof(string)) f.SetValue(sample,"测试");
   if(f.FieldType==typeof(float)) f.SetValue(sample,.5f);
  }
  var w=new NetworkWriter();
  var write=(Delegate)typeof(Writer<>).MakeGenericType(type).GetField("write").GetValue(null);
  var read=(Delegate)typeof(Reader<>).MakeGenericType(type).GetField("read").GetValue(null);
  write.DynamicInvoke(w,sample);
  var r=new NetworkReader(w.ToArraySegment());
  var restored=read.DynamicInvoke(r);
  foreach(var f in type.GetFields())
   if(!System.Collections.StructuralComparisons.StructuralEqualityComparer.Equals(f.GetValue(restored),f.GetValue(sample)))
    throw new Exception(name+"."+f.Name);
  Check(r.Remaining==0,"Mirror "+name);
 }
 for(int n=0;n<4;n++){
 var msg=New<PlayerInformationMessage>();
 Field("JetpackType").SetValue(msg,"roundtrip");
 Field("IsInvisible").SetValue(msg,(n&1)!=0);
 Field("InDreamWorld").SetValue(msg,(n&2)!=0);
 Field("AssignedSimulationLanternId").SetValue(msg,2345);
 Field("ClientState").SetValue(msg,QSB.ClientServerStateSync.ClientState.DeadInSolarSystem);
 var pt=Field("SleepPose").FieldType;
 var pose=Activator.CreateInstance(pt);
 pt.GetField("Campfire").SetValue(pose,DreamArrivalPoint.Location.Zone3);
 pt.GetField("Position").SetValue(pose,new UnityEngine.Vector3(10,11,12));
 pt.GetField("Rotation").SetValue(pose,new UnityEngine.Quaternion(0,0,1,0));
 Field("SleepPose").SetValue(msg,pose);
 msg.From=77;
 var writer=new NetworkWriter();
 msg.Serialize(writer);
 int extra=(n&2)!=0?32:0;
 foreach(int omit in extra==0 ? new int[]{0,4,5,6}:new int[]{0,32,36,37,38}){
 var seg=writer.ToArraySegment();
 var reader=new NetworkReader(new ArraySegment<byte>(seg.Array,seg.Offset,seg.Count-omit));
 var copy=New<PlayerInformationMessage>();
 copy.Deserialize(reader);
 var got=Field("SleepPose").GetValue(copy);
 var location=(DreamArrivalPoint.Location)pt.GetField("Campfire").GetValue(got);
 Check(location==(extra>0 && omit==0?DreamArrivalPoint.Location.Zone3:DreamArrivalPoint.Location.Undefined) &&
 ((UnityEngine.Vector3)pt.GetField("Position").GetValue(got)).y==(extra>0 && omit==0?11f:0f) &&
 ((UnityEngine.Quaternion)pt.GetField("Rotation").GetValue(got)).z==(extra>0 && omit==0?1f:0f) &&
 (int)Field("AssignedSimulationLanternId").GetValue(copy)==(omit>extra?-1:2345) &&
 (QSB.ClientServerStateSync.ClientState)Field("ClientState").GetValue(copy)==QSB.ClientServerStateSync.ClientState.DeadInSolarSystem &&
 reader.Remaining==0 && copy.From==77 && (string)Field("JetpackType").GetValue(copy)=="roundtrip" &&
 (bool)Field("IsInvisible").GetValue(copy)==(omit<extra+6 && (n&1)!=0) &&
 (bool)Field("InDreamWorld").GetValue(copy)==(omit<extra+5 && (n&2)!=0), "player info flags="+n+" missing="+omit);
 }}
}}