using System;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using QSB.Player;
using QSB.SaveSync.Messages;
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
 Check(!New<GameStateMessage>().AllowRelay(false) && New<GameStateMessage>().AllowRelay(true), "only host may send game state");
 Check(!(bool)q.GetType("QSB.TriggerSync.WorldObjects.QSBInflationTrigger")
  .GetField("EnablePlayerPerformance", BindingFlags.Static|BindingFlags.NonPublic).GetRawConstantValue(),
  "player performance disabled in the shipping trigger");
 q.GetType("Mirror.GeneratedNetworkCode").GetMethod("InitReadWriters",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic).Invoke(null,null);
 var method=typeof(KnowledgeProgressPolicy).GetMethod("AllowForCompanion",BindingFlags.Static|BindingFlags.NonPublic,null,new[]{typeof(QSBMessage),typeof(bool)},null);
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
 Check(CanSend(new PersistentConditionMessage("BrokeMapSatellite",true)),"allow world condition BrokeMapSatellite");
 Check(CanSend(new DialogueConditionMessage("LOOP_COUNT_3",true)),"allow loop count condition");
 foreach(var message in new QSBMessage[]{
  new DialogueConditionMessage("MET_HORNFELS",true),
  new DialogueConditionMessage("MET_PRISONER",true),
  new DialogueConditionMessage("Chert_FirstMeeting",true),
  new EnterRemoteDialogueMessage(0)}){
  Check(!CanSend(message) && !CanSend(message,true),"suppress companion npc/remote dialogue "+message.GetType().Name);
 }
 // Mirror must have generated both delegates for the new, independently routed messages.
 foreach (var name in new[] {"QSB.Companion.RoleRequest", "QSB.Companion.RoleSnapshot",
  "QSB.TriggerSync.WorldObjects.PlayedNote", "QSB.TriggerSync.WorldObjects.RecitalRequest", "QSB.TriggerSync.WorldObjects.RecitalState",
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
   if(f.FieldType.IsEnum) f.SetValue(sample,Enum.GetValues(f.FieldType).Cast<object>().Last());
   if(f.FieldType==typeof(byte)) f.SetValue(sample,(byte)3);
   if(f.FieldType==typeof(bool)) f.SetValue(sample,true);
   if(f.FieldType==typeof(uint)) f.SetValue(sample,17u);
   if(f.FieldType==typeof(uint[])) f.SetValue(sample,f.Name=="Ready" ? new uint[]{11,42} : new uint[]{8,11,42});
   if(f.FieldType==typeof(int)) f.SetValue(sample,12);
   if(f.FieldType==typeof(byte[])) f.SetValue(sample,new byte[]{12,73,58});
   if(f.FieldType==typeof(ushort)) f.SetValue(sample,(ushort)65534);
   if(f.FieldType==typeof(string)) f.SetValue(sample,"测试");
   if(f.FieldType==typeof(float)) f.SetValue(sample,.5f);
   if(f.FieldType==typeof(double)) f.SetValue(sample,123.5d);
   if(f.FieldType==typeof(int[])) f.SetValue(sample,new int[]{3,7});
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
  if(name=="QSB.TriggerSync.WorldObjects.RecitalState"){
   // Read the same confirmation snapshot that drives the Eye roster, without a Unity scene.
   var trigger=New<QSB.TriggerSync.WorldObjects.QSBInflationTrigger>();
   const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
   var state=trigger.GetType().GetField("_state",flags);
   var query=trigger.GetType().GetMethod("IsReadyToDepart",flags);
   bool Ready(uint id)=>(bool)query.Invoke(trigger,new object[]{id});
   Check(!Ready(11),"Eye roster starts with no confirmations");
   state.SetValue(trigger,restored);
   Check(!Ready(8) && Ready(11) && Ready(42),"Eye roster highlights only confirmed players");
   type.GetField("Ready").SetValue(restored,new uint[]{42});
   state.SetValue(trigger,restored);
   Check(!Ready(11) && Ready(42),"Eye roster clears a cancelled confirmation");
  }
 }
 FieldInfo GameField(string name)=>typeof(GameStateMessage).GetField(name,BindingFlags.NonPublic|BindingFlags.Instance);
 foreach(bool camp in new[]{true,false}){
  var snapshot=New<GameStateMessage>();
  GameField("WarpedToTheEye").SetValue(snapshot,!camp);
  GameField("JoinCampfire").SetValue(snapshot,camp);
  GameField("LoopCount").SetValue(snapshot,35);
  GameField("KnownFrequencies").SetValue(snapshot,new[]{true,false});
  GameField("KnownSignals").SetValue(snapshot,new System.Collections.Generic.Dictionary<int,bool>{{6,true}});
  var w=new NetworkWriter();
  snapshot.Serialize(w);
  var r=new NetworkReader(w.ToArraySegment());
  var restored=New<GameStateMessage>();
  restored.Deserialize(r);
  Check((bool)GameField("JoinCampfire").GetValue(restored)==camp &&
   (bool)GameField("WarpedToTheEye").GetValue(restored)!=camp &&
   (int)GameField("LoopCount").GetValue(restored)==35 && r.Remaining==0,"independent campfire arrival flag "+camp);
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
 foreach(var name in new[]{"IsInMoon","IsInShrine","IsAttached"}) Field(name).SetValue(msg,true);
 msg.From=77;
 var writer=new NetworkWriter();
 msg.Serialize(writer);
 int extra=(n&2)!=0?32:0;
 foreach(int cut in extra==0 ? new int[]{0,3,7,8,9}:new int[]{0,3,35,39,40,41}){
 int omit=Math.Max(0,cut-3);
 var seg=writer.ToArraySegment();
 var reader=new NetworkReader(new ArraySegment<byte>(seg.Array,seg.Offset,seg.Count-cut));
 var copy=New<PlayerInformationMessage>();
 copy.Deserialize(reader);
 foreach(var name in new[]{"IsInMoon","IsInShrine","IsAttached"})
  Check((bool)Field(name).GetValue(copy)==(cut==0), "presence flag "+name+" missing="+cut);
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
