from pathlib import Path
import sys
d=Path(sys.argv[1])
def chunk(f,start,end):
 s=Path('QSB/'+f+'.cs').read_text()
 i=s.index(start)
 return s[i:s.index(end,i)]
s="""using System;
using System.Linq;
using System.Collections.Generic;
using QSB.Player;
using QSB.EchoesOfTheEye.Ghosts;
using QSB.EchoesOfTheEye.DreamLantern.WorldObjects;
using QSB.EchoesOfTheEye.DreamWorld.Messages;
using QSB.WorldSync;
using QSB.Utility;
using QSB.PlayerBodySetup.Remote;
namespace QSB.Player.Messages { public class RequestStateResyncMessage{public uint To;} }
namespace QSB.Messaging{public static class QSBMessageManager{public static int Requests; public static void Send(object o)=>Requests++;}}
public class EndLoopMessage { public static int Sent; public void Send()=>Sent++; }
namespace QSB.Utility { public static class Delay {
 static List<(Func<bool> f, Action a)> pending=new();
 public static void RunFramesLater(int n,Action a){pending.Add((()=>true,a));}
 public static void RunWhen(Func<bool> f,Action a){if(f())a();else pending.Add((f,a));}
 public static void Flush(){foreach(var i in pending.ToArray())if(i.f()){pending.Remove(i);i.a();}}
}}
namespace QSB.EchoesOfTheEye.DreamLantern.WorldObjects { public class QSBDreamLanternItem{public Lamp AttachedObject=new();public int id;}}
public class DreamLanternController{} public class Lamp {public DreamLanternController GetLanternController()=>new();}
namespace QSB.EchoesOfTheEye.DreamWorld.Messages {public struct DreamSleepPose{} public static class DreamWorldFakePlayer{public static bool active; public static bool validPose=true;public static bool Restore(PlayerInfo p,DreamSleepPose pose)=>active=validPose;public static void Destroy(PlayerInfo p)=>active=false;public static void SetInvisible(PlayerInfo p,bool v){}}}
namespace QSB.EchoesOfTheEye.Ghosts.WorldObjects{public class QSBGhostBrain{public QSBGhostData _data=new();public void OnEnterDreamWorld(PlayerInfo p){}public void OnExitDreamWorld(PlayerInfo p){}public QSBGhostBrain GetEffects()=>this;public void OnSectorOccupantsUpdated(){}}}
namespace QSB.PlayerBodySetup.Remote{public class DreamWorldSpawnAnimator{public const float DREAMWORLD_SPAWN_TIME=1;public void StartSpawnEffect(){}}}
namespace QSB.WorldSync{public static class QSBWorldSync{
 public static bool AllObjectsReady;
 public static T GetWorldObject<T>(this int id)=>id>9?default:(T)(object)new QSBDreamLanternItem{id=id};
 public static T[] GetWorldObjects<T>()=>Array.Empty<T>();
}}
public enum ClientState {AliveInSolarSystem,DeadInSolarSystem,WaitingForOthersToBeReady}
public enum ServerState {InSolarSystem,WaitingForAllPlayersToDie}
public class ServerStateManager{public static ServerStateManager Instance=new();public ServerState GetServerState()=>ServerState.WaitingForAllPlayersToDie;}
public class QSBSceneManager{public static int SceneRevision=0;}
public class PlayerTransformSync{public static object LocalInstance=new();}
public class QSBCore{public static bool IsHost=true;}
public static class QSBPlayerManager{public static List<PlayerInfo> PlayerList=new();public static PlayerInfo LocalPlayer;}
namespace QSB.Player{
 public partial class PlayerInfo{
 public bool IsLocalPlayer,IsDead,Visible=true,FlashlightActive;
 private bool _legacyInvisible;
 internal bool ManualInvisible{get;private set;}
 internal bool SignalLost{get;private set;}
 public bool IsInvisible{get=>ManualInvisible||SignalLost||_legacyInvisible;set=>_legacyInvisible=value;}
 public uint PlayerId=7;public object TransformSync=new(),Body=new();
 public DreamWorldSpawnAnimator DreamWorldSpawnAnimator;
 public ClientState State;public bool IsDeadOrAwaitingRespawn=>IsDead||State==ClientState.DeadInSolarSystem;
 public void SetVisible(bool v,float s=0)=>Visible=v;
 public void Die(){IsDead=true;}
 private void RefreshVisibility(int s){}
 private void HideMinimapMarker(){} private void HidePersonalLights(){} private void RestorePersonalLights(){} private void ApplyInvisibility(){}
"""+chunk('Player/PlayerInfo','public void SetInvisible','internal void ApplyInvisibility')+"""
"""+chunk('Player/PlayerInfo','private int _remoteStateRevision','public void Die()')+chunk('Player/PlayerInfo','public void Revive()','// internal for Request')+"""
}}
public class GhostLocationData{public int distance;}
public static class Time{public static float time=2f;}
public static class Mathf{public static float Lerp(float a,float b,float t)=>a;public static float InverseLerp(float a,float b,float t)=>0;}
public static class Ext{public static T MinBy<T>(this IEnumerable<T> source, Func<T,int> f)=>source.OrderBy(f).First();}
public class GhostData{public enum ThreatAwareness{EverythingIsNormal,IntruderConfirmed}}
public class QSBGhostData{
 public GhostData.ThreatAwareness threatAwareness;
"""+chunk('EchoesOfTheEye/Ghosts/QSBGhostData','internal IEnumerable<GhostPlayer> ActivePlayers','public void TabulaRasa')+chunk('EchoesOfTheEye/Ghosts/QSBGhostData','public void OnPlayerExitDreamWorld','public void OnEnterAction')+"""
}
public class FakeBrain {
 public QSBGhostData _data=new(); public FakeBrain AttachedObject=>this; public FakeBrain _controller=>this; public FakeBrain GetDreamLanternController()=>this;
 public bool enabled=true;
 public bool _intruderConfirmPending,_intruderConfirmedBySelf,_playResponseAudio;
 public float _intruderConfirmTime; public int events;
 public Action<FakeBrain,QSBGhostData> OnIdentifyIntruder=(brain,data)=>{if(data.interestedPlayer==null)throw new Exception("no target");brain.events++;};
 public void EscalateThreatAwareness(GhostData.ThreatAwareness a)=>_data.threatAwareness=a;
"""+chunk('EchoesOfTheEye/Ghosts/WorldObjects/QSBGhostBrain','private void ResetIntruderConfirmation','public void Die()')+chunk('EchoesOfTheEye/Ghosts/WorldObjects/QSBGhostBrain','public void FixedUpdate_ThreatAwareness','public void EvaluateActions')+"""
 public int stops=0; public void ChangeAction(object action){stops++;}
"""+chunk('EchoesOfTheEye/Ghosts/WorldObjects/QSBGhostBrain','public void OnExitDreamWorld(PlayerInfo player)','\n}')+"""
 public GhostPlayer Select(){
"""+chunk('EchoesOfTheEye/Ghosts/WorldObjects/QSBGhostSensors','var visiblePlayers =','var closest =').replace('return;', 'return null;')+"""
 return visiblePlayers.OrderBy(x=>x.playerLocation.distance).First();
 }
}
public class DebugLog{public static void DebugWrite(string s){}}
public class RespawnManager{
 public static RespawnManager Instance=new();
 public List<PlayerInfo> _playersPendingRespawn=new();
"""+chunk('RespawnSync/RespawnManager','public void SyncDeadPlayer','public void OnPlayerDeath')+chunk('RespawnSync/RespawnManager','public void OnPlayerRespawn','public void RespawnSomePlayer')+"""
}
public class WakeUpSync{public static WakeUpSync LocalInstance=new(); public bool HasReceivedServerLoopCount=true,HasSharedCurrentLoop; public int ServerLoopCount=42;}
public static class TimeLoop{public static int GetLoopCount()=>42;public static bool IsTimeLoopEnabled()=>true;}
public class Locator{public static Locator moon=new();public static Locator GetQuantumMoon()=>moon;public bool _waitForEyeStateDeath;}
public class Light{public bool CheckIlluminationAtPoint(object p,float r)=>true;}
public class ILightSource{public Light[] GetLights()=>new[]{new Light()};}
public class Test{
 public bool _loopEndRequested; public bool requested;public void RequestLoopEnd(int loop)=>requested=true;
 bool IsLoopEndHandled()=>false;
 public Test AttachedObject=>this;public Test transform=>this; public int _localIlluminationOffset;public float _illuminationRadius;public bool lit;public bool IsIlluminated()=>lit;
 public object TransformPoint(int a)=>this;
"""+chunk('DeathSync/LoopEndManager','private static bool HasLivingPlayers()','private bool IsLoopEndHandled')+chunk('QuantumSync/WorldObjects/QSBQuantumObject','private bool IsLitForSnapshot','public void OnTakeProbeSnapshot')+"""
 public static void Check(bool b,string s){if(!b)throw new Exception(s);Console.WriteLine("PASS "+s);}
 public static void Main(){
 var p=new PlayerInfo();
 var q=RespawnManager.Instance._playersPendingRespawn;
 var list=QSBPlayerManager.PlayerList;list.Add(p);
 p.SyncRemoteState(ClientState.DeadInSolarSystem);list.Clear();QSBWorldSync.AllObjectsReady=true;Delay.Flush();Check(q.Count==0&&!p.IsDead,"disconnect before readiness");
 list.Add(p);QSBWorldSync.AllObjectsReady=false;p.SyncRemoteState(ClientState.DeadInSolarSystem);RespawnManager.Instance.OnPlayerRespawn(p);QSBWorldSync.AllObjectsReady=true;Delay.Flush();Check(q.Count==0&&!p.IsDeadOrAwaitingRespawn,"revive before readiness");
 p.SyncRemoteState(ClientState.DeadInSolarSystem);p.SyncRemoteState(ClientState.DeadInSolarSystem);Check(q.Count==1&&p.IsDead,"one rescue entry after resync");
 p.SyncRemoteState(ClientState.AliveInSolarSystem);Check(q.Count==0&&!p.IsDeadOrAwaitingRespawn,"live state cleans up death");
 QSBWorldSync.AllObjectsReady=false;
 p.RestoreRemoteDream(1,default,false);
 Check(!p.InDreamWorld&&p.CameraInDreamWorld,"camera hint before lantern");
 p.ExitRemoteDream();p.RestoreRemoteDream(2,default,true);
 QSBWorldSync.AllObjectsReady=true;Delay.Flush();Check(p.InDreamWorld&&p.AssignedSimulationLantern.id==2&&DreamWorldFakePlayer.active,"exit and reenter with new lantern");
 p.RestoreRemoteDream(100,default,false);p.RestoreRemoteDream(-1,default,false);Delay.Flush();
 Check(!p.InDreamWorld&&p.AssignedSimulationLantern==null&&QSB.Messaging.QSBMessageManager.Requests==1,"bad lantern only requests one refresh");
 p.RestoreRemoteDream(-1,default,false);Delay.Flush();
 Check(QSB.Messaging.QSBMessageManager.Requests==2&&p.ActiveDreamLantern==null,"second failure retries without AI access");
 p.RestoreRemoteDream(-1,default,false);Delay.Flush();p.RestoreRemoteDream(-1,default,false);Delay.Flush();
 Check(QSB.Messaging.QSBMessageManager.Requests==3,"third retry bounded");
 p.RestoreRemoteDream(3,default,false);Check(p.InDreamWorld&&p.AssignedSimulationLantern.id==3,"fresh lantern recovery");
 DreamWorldFakePlayer.validPose=false;p.RestoreRemoteDream(3,default,false);Delay.Flush();
 Check(QSB.Messaging.QSBMessageManager.Requests==4&&p.ActiveDreamLantern!=null,"missing pose refresh without disabling valid lantern");
 p.RestoreRemoteDream(3,default,false);p.ExitRemoteDream();Delay.Flush();
 Check(QSB.Messaging.QSBMessageManager.Requests==4&&p.ActiveDreamLantern==null,"exit cancels pending refresh and clears ghost lantern");
 DreamWorldFakePlayer.validPose=true;
 p.ExitRemoteDream();Check(!p.CameraInDreamWorld&&!DreamWorldFakePlayer.active,"exit clears sleeper");
 QSBWorldSync.AllObjectsReady=false;p.RestoreRemoteDream(4,default,false);list.Clear();QSBWorldSync.AllObjectsReady=true;Delay.Flush();Check(!p.InDreamWorld,"disconnect cancels deferred lantern");
 list.Add(p);
 QSBWorldSync.AllObjectsReady=false;
 p.RestoreRemoteDream(3,default,false);p.SyncRemoteState(ClientState.DeadInSolarSystem);
 QSBSceneManager.SceneRevision++;QSBWorldSync.AllObjectsReady=true;Delay.Flush();
 Check(!p.InDreamWorld&&!p.IsDead&&q.Count==0,"new scene invalidates uninitialized player callbacks");
 var stuck=new PlayerInfo();list.Add(stuck);QSBWorldSync.AllObjectsReady=true;
 for(var n=0;n<4;n++){stuck.RestoreRemoteDream(-1,default,false);Delay.Flush();}
 Check(!stuck.CameraInDreamWorld&&!stuck.InDreamWorld,"exhausted dream restore clears camera hint");
 list.Remove(stuck);
 p.SyncRemoteState(ClientState.AliveInSolarSystem);
 var me=new PlayerInfo{IsDead=true,IsLocalPlayer=true};list.Add(me);QSBPlayerManager.LocalPlayer=me;
 var t=new Test();
 Check(t.ShouldDeferLoopDeath(),"supernova cannot bypass wait on map");
 t._loopEndRequested=true;Check(!t.ShouldDeferLoopDeath(),"agreed rewind allowed");
 t._loopEndRequested=false;me.IsDead=false;Check(!t.ShouldDeferLoopDeath(),"living player keeps supernova death");me.IsDead=true;t.CheckLoopEnded();Check(!t.requested,"host waits for living teammate on moon");
 p.State=ClientState.WaitingForOthersToBeReady;t.CheckLoopEnded();Check(t.requested,"host rewinds after teammate is waiting");
 var sync=WakeUpSync.LocalInstance;QSBCore.IsHost=false;sync.ServerLoopCount=43;t.requested=false;me.IsDead=false;t.CheckLoopEnded();Check(!t.requested,"first sync does not kill living newcomer");
 sync.HasSharedCurrentLoop=true;Locator.moon._waitForEyeStateDeath=true;t.CheckLoopEnded();Check(!t.requested,"living client retains moon delay");
 Locator.moon._waitForEyeStateDeath=false;t.CheckLoopEnded();Check(t.requested,"catch up shared loop");
 var probe=new ILightSource();p.IsInvisible=true;
 Check(t.IsLitForSnapshot(p,probe,true),"hidden launched probe lights own photo");Check(!t.IsLitForSnapshot(p,probe,false),"not launched");p.IsDead=true;Check(!t.IsLitForSnapshot(p,probe,true),"dead photographer");t.lit=true;Check(!t.IsLitForSnapshot(p,probe,true),"dead photographer in daylight");t.lit=false;p.IsDead=false;p.IsInvisible=false;Check(!t.IsLitForSnapshot(p,probe,true),"other players do not inherit private light");t.lit=true;Check(t.IsLitForSnapshot(p,probe,false),"world illumination preserved");
 var brain=new FakeBrain();var data=brain._data;
 p.InDreamWorld=true;p.AssignedSimulationLantern=new();
 me.InDreamWorld=true;me.AssignedSimulationLantern=new();
 var first=new GhostPlayer{player=p};var second=new GhostPlayer{player=me};
 data.players[p]=first;data.players[me]=second;data.interestedPlayer=first;
 first.sensor.isPlayerVisible=first.sensor.inContactWithPlayer=first.sensor.isIlluminatedByPlayer=true;
 second.sensor.isPlayerVisible=true;second.playerLocation.distance=11;
 Check(brain.Select()==first,"ghost sees closer player");
 brain.FixedUpdate_ThreatAwareness();
 Check(brain._intruderConfirmPending&&brain._intruderConfirmedBySelf,"ghost starts delayed confirmation");
 second.sensor.isPlayerVisible=false;
 p.InDreamWorld=false;brain.OnExitDreamWorld(p);
 Time.time=6f;brain.FixedUpdate_ThreatAwareness();
 Check(!brain._intruderConfirmPending&&!brain._intruderConfirmedBySelf&&brain.events==0&&data.threatAwareness==0,"departure cancels pending confirmation without notifying listeners");
 brain._intruderConfirmPending=brain._intruderConfirmedBySelf=true;brain.FixedUpdate_ThreatAwareness();
 Check(brain.events==0&&!brain._intruderConfirmPending&&data.threatAwareness==0,"invalid self confirmation dropped");
 brain._intruderConfirmPending=true;brain.FixedUpdate_ThreatAwareness();
 Check(brain.events==0&&!brain._intruderConfirmPending&&data.threatAwareness==GhostData.ThreatAwareness.IntruderConfirmed,"heard call alerts without broadcasting missing target");
 data.threatAwareness=0;second.sensor.isPlayerVisible=true;
 Check(data.interestedPlayer==null&&brain.stops==1,"ghost stops active pursuit on target exit");
 Check(!first.sensor.isPlayerVisible&&!first.sensor.inContactWithPlayer&&!first.sensor.isIlluminatedByPlayer,"exit clears stale ghost sensors");
 Check(brain.enabled&&brain.Select()==second,"second sleeper still tracked");
 first.sensor.inContactWithPlayer=true;Check(brain.Select()==second,"stale contact cannot reselect exited player");
 data.interestedPlayer=second;brain.OnExitDreamWorld(p);Check(brain.stops==1&&data.interestedPlayer==second,"unrelated exit preserves target");
 brain.FixedUpdate_ThreatAwareness();brain.OnExitDreamWorld(p);Time.time=10f;brain.FixedUpdate_ThreatAwareness();
 Check(brain.events==1&&!brain._intruderConfirmPending,"remaining player confirmation fires once after unrelated exit");
 me.InDreamWorld=false;brain.OnExitDreamWorld(me);Check(!brain.enabled&&brain.Select()==null,"last exit disables ghost");
 q.Clear();p.IsDead=true;me.IsDead=true;p.State=ClientState.DeadInSolarSystem;
 EndLoopMessage.Sent=0;RespawnManager.Instance.SyncDeadPlayer(p);
 Check(EndLoopMessage.Sent==1&&q.Contains(p),"syncing last dead player triggers loop end");
 var flash=new PlayerInfo{FlashlightActive=true};flash.SetSignalLost(true);
 Check(flash.IsInvisible&&flash.FlashlightActive,"signal loss does not clear flashlight state");
 flash.SetSignalLost(false);Check(!flash.IsInvisible&&flash.FlashlightActive,"signal restore keeps flashlight state");

 }}
"""
(d/'check.cs').write_text(s)
