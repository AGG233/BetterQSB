using System;
using System.Reflection;
using QSB;
using QSB.Companion;
using QSB.Patches;
using QSB.Player;
using QSB.Spectate;
using QSB.Player.TransformSync;
using UnityEngine;
using UnityEngine.InputSystem;
class Run{
 static SpectateManager sm=new SpectateManager();
 static void Call(string method)=>typeof(SpectateManager).GetMethod(method,BindingFlags.NonPublic|BindingFlags.Instance).Invoke(sm,null);
 static void Check(bool ok,string title){if(!ok)throw new Exception(title);Console.WriteLine("PASS "+title);}
 static OWCamera Camera(){var g=new GameObject();g.AddComponent<Camera>();g.AddComponent<PlanetaryFogImageEffect>().enabled=true;g.AddComponent<UnityEngine.PostProcessing.PostProcessingBehaviour>().profile=new UnityEngine.PostProcessing.PostProcessingProfile();var c=g.AddComponent<OWCamera>(); c.renderSkybox=c.useFarCamera=true;return c;}
 static void Main(){
 Call("Start");
 var me=new PlayerInfo{IsLocalPlayer=true,Camera=Camera()}; me.TransformSync.Player=me;PlayerTransformSync.LocalInstance=me.TransformSync;Locator.local=Locator.active=me.Camera;
  var a=new PlayerInfo{Camera=Camera(),IsDead=true};var b=new PlayerInfo{Camera=Camera(),IsReady=false};
  QSBPlayerManager.PlayerList.AddRange(new[]{me,a,b});
  sm.StartSpectating();Check(!sm.IsSpectating,"no eligible targets");
  a.IsDead=false;OWInput.mode=InputMode.ShipCockpit; sm.StartSpectating();Check(!sm.IsSpectating&&me.Camera.enabled,"cockpit untouched");
 OWInput.mode=InputMode.Character;Locator.active=Camera(); sm.StartSpectating();Check(!sm.IsSpectating,"special camera untouched");
 Locator.active=me.Camera; sm.StartSpectating();Check(sm.SpectateTarget==a && !me.Camera.enabled && QSBSpectateInput.blocked,"start with live target");
 Check(!SpectateManager.IsSpectateSwitch(Locator.active),"quantum callback restored after entering");
 var cam=Locator.active; a.IsDead=true;Call("Update");Call("Update");Check(!sm.IsSpectating&&cam.gameObject.destroyed&&me.Camera.enabled&&!QSBSpectateInput.blocked&&GlobalMessenger<OWCamera>.count==2,"only target dies without reentry");
 Check(!SpectateManager.IsSpectateSwitch(Locator.active),"quantum callback restored after leaving");
 a.IsDead=false;b.IsReady=true;b.CameraInDreamWorld=true;sm.StartSpectating();cam=Locator.active; a.IsDead=true;Call("Update");Check(sm.SpectateTarget==b&&Locator.active==cam&&cam.cullingMask==15&&cam.farClipPlane==4000&&!cam.planetaryFog.enabled&&cam.postProcessingSettings.screenSpaceReflectionAvailable,"auto switch to dream");
 var daylight=new SunLightController.SunOverrideSettings{sunIntensity=1,ambientIntensity=2,sunShadowStrength=3};
 var dark=SunLightController.active.ApplySunOverrides(cam,daylight);
 Check(dark.sunIntensity==0&&dark.ambientIntensity==0&&dark.sunShadowStrength==0,"awake spectator viewing dream");
 Check(SunLightController.active.ApplySunOverrides(me.Camera,daylight).sunIntensity==1,"independent camera untouched");
 Check(!me.Camera.audio.enabled,"local listener off");
 b.CameraInDreamWorld=false;Call("LateUpdate");Check(SunLightController.active.ApplySunOverrides(cam,daylight).ambientIntensity==2,"awake target restores ambient");Check(cam.cullingMask==31&&cam.planetaryFog.enabled&&cam.farClipPlane==50000&&cam.postProcessingSettings.ambientOcclusionAvailable,"wake restores sky and fog");
 b.Body.transform.rotation=Quaternion.Euler(0,20,180);b.Camera.transform.rotation=b.Body.transform.rotation*Quaternion.Euler(-20,40,5); sm.ToggleViewMode(); Call("LateUpdate");
 Check(Math.Abs(System.Numerics.Quaternion.Dot(cam.transform.rotation.q,b.Camera.transform.rotation.q))>0.99999,"inverted gravity retains orientation");
 Mouse.current.d=new Vector2(120,15);Call("Update");b.Camera.transform.position=123;Call("LateUpdate");
 Check(cam.transform.position==123&&Math.Abs(System.Numerics.Quaternion.Dot(cam.transform.rotation.q,b.Camera.transform.rotation.q))<0.999,"same frame mouse and late movement");
 QSBPlayerManager.PlayerList.Remove(b);Call("Update");Check(!sm.IsSpectating&&me.Camera.enabled,"target disconnect");
 a.IsDead=false;sm.StartSpectating();Check(sm.FollowTargetView,"config reset after manual free look");
 PlayerState.dying=true;Call("Update");Check(!sm.IsSpectating&&me.Camera.enabled,"death animation releases camera");PlayerState.dying=false;sm.StartSpectating();me.IsDead=true;Call("Update");Check(!sm.IsSpectating&&me.Camera.enabled&&!QSBSpectateInput.blocked,"local death");
 me.IsDead=false;QSBCore.SpectateFollowView=false;sm.StartSpectating();Check(!sm.FollowTargetView,"new config");
 var map=Camera();Locator.active=map;Call("Update");Check(!sm.IsSpectating&&Locator.active==map&&Locator.map._activeCam==me.Camera&&!QSBSpectateInput.blocked,"map takeover retains correct return camera");
 me.Camera.enabled=true;Locator.active=me.Camera;PlayerState.dreaming=true;me.Camera.cullingMask=15;me.Camera.farClipPlane=4000;me.Camera.planetaryFog.enabled=false;
 sm.StartSpectating();Check(Locator.active.cullingMask==31&&Locator.active.farClipPlane==50000&&Locator.active.planetaryFog.enabled,"dream spectator follows awake player");
 var result=dark;
 Check(!SpectateDreamSunOverridePatch.ApplySunOverrides(Locator.active,daylight,ref result)&&result.sunIntensity==1,"ignore local dream override");
 Check(SpectateDreamSunOverridePatch.ApplySunOverrides(me.Camera,daylight,ref result),"local camera keeps dream override");
 QSBSceneManager.OnPreSceneLoad(0,0);
 Check(SunLightController.active==null&&me.Camera.audio.enabled,"listener restored and sun override removed");Check(!sm.IsSpectating&&Locator.active==me.Camera&&!QSBSpectateInput.blocked,"scene change restores input");

 var kb=UnityEngine.InputSystem.Keyboard.current;
 kb.buttons[3].wasPressedThisFrame=true;QSB.Companion.CompanionSession.Enabled=false;
 Call("Update");sm.StartSpectating();Check(!sm.HoldToSpectate&&!sm.IsSpectating,"locked H and B");
 QSB.Companion.CompanionSession.Enabled=true;Call("Update");kb.buttons[3].wasPressedThisFrame=false;
 kb.buttons[4].isPressed=true;sm.StartSpectating();Call("Update");Check(sm.HoldToSpectate&&sm.IsSpectating,"hold mode active");
 QSB.Companion.CompanionSession.BlockShortcuts=true;kb.buttons[4].isPressed=false;Call("Update");
  Check(!sm.IsSpectating&&!QSBSpectateInput.blocked,"release while modal");

  QSB.Companion.CompanionSession.BlockShortcuts=false;OWInput.mode=InputMode.Character;Locator.active=me.Camera;a.IsDead=true;
  var hidden=new PlayerInfo{Camera=Camera(),IsInvisible=true};QSBPlayerManager.PlayerList.Add(hidden);
  sm.StartSpectating();Check(!sm.IsSpectating&&hidden.Camera.enabled,"invisible player is not a spectate target");
  hidden.IsInvisible=false;sm.StartSpectating();Check(sm.IsSpectating&&sm.SpectateTarget==hidden,"visible player can be spectated");
  sm.StopSpectating();QSBPlayerManager.PlayerList.Remove(hidden);

  PlayerState.dreaming=false;CompanionSession.CanType=false;
  var deathMap=Locator.map;
  deathMap._activeCam=me.Camera;me.Camera.enabled=false;
  deathMap._mapCamera=Locator.active=map;
  deathMap.enabled=deathMap._isMapMode=deathMap._isObservatoryMap=true;
  OWInput.mode=InputMode.Map;a.IsDead=false;
  var key=kb[Key.B];
  void PressB(){key.isPressed=key.wasPressedThisFrame=true;Call("Update");key.wasPressedThisFrame=false;}
  PressB();Check(!sm.IsSpectating&&map.enabled,"ordinary map cannot spectate");
  me.IsDead=true;PressB();Check(!sm.IsSpectating&&map.enabled,"dead outside respawn wait");
  QSBPatchManager.active=true;CompanionSession.Enabled=false;PressB();
  Check(!sm.IsSpectating&&map.enabled,"non-companion keeps respawn map");
  CompanionSession.Enabled=true;PlayerState.dying=true;PressB();PlayerState.dying=false;
  Check(!sm.IsSpectating&&map.enabled,"death sequence cannot be interrupted");
  CompanionSession.BlockShortcuts=true;PressB();CompanionSession.BlockShortcuts=false;
  OWTime.paused=true;PressB();OWTime.paused=false;
  Application.isFocused=false;PressB();Application.isFocused=true;
  OWInput.pending=true;PressB();OWInput.pending=false;
  Check(!sm.IsSpectating&&map.enabled,"modal, pause, focus and pending input block death shortcuts");
  a.IsDead=true;PressB();
  Check(!sm.IsSpectating&&!SpectateManager.HasTarget&&SpectateManager.OnRespawnMap,"no living target leaves map untouched");
  a.IsDead=false;key.isPressed=false;Call("Update");
  Check(!sm.IsSpectating&&SpectateManager.OnRespawnMap,"respawn map remains default");
  PressB();Call("Update");
  Check(sm.IsRespawnSpectating&&sm.SpectateTarget==a&&!map.enabled&&deathMap._activeCam==me.Camera
    &&me.IsDead&&QSBSpectateInput.blocked&&!me.Camera.audio.enabled,"hold from respawn map watches without reviving");
  key.isPressed=false;Call("Update");
  Check(SpectateManager.OnRespawnMap&&!sm.IsSpectating&&map.enabled&&!me.Camera.enabled
    &&me.Camera.audio.enabled&&!QSBSpectateInput.blocked,"release restores map and input");
  kb[Key.H].wasPressedThisFrame=true;Call("Update");kb[Key.H].wasPressedThisFrame=false;
  PressB();key.isPressed=false;Call("Update");
  Check(sm.IsRespawnSpectating&&!sm.HoldToSpectate,"toggle persists in death input mode");
  QSBPlayerManager.PlayerList.Add(b);kb.buttons[2].wasPressedThisFrame=true;Call("Update");kb.buttons[2].wasPressedThisFrame=false;
  Check(sm.SpectateTarget==b,"dead spectator cycles targets");
  QSBPlayerManager.PlayerList.Remove(b);Call("Update");
  Check(sm.SpectateTarget==a,"dead spectator follows remaining teammate after disconnect");
  a.IsDead=true;Call("Update");
  Check(SpectateManager.OnRespawnMap&&!sm.IsSpectating,"last target death returns to map");
  a.IsDead=false;PressB();PressB();
  Check(SpectateManager.OnRespawnMap&&!sm.IsSpectating,"second press restores map");
  PressB();CompanionSession.Enabled=false;Call("Update");CompanionSession.Enabled=true;
  Check(SpectateManager.OnRespawnMap&&!sm.IsSpectating,"losing companion mode returns to map");
  PressB();QSBSceneManager.OnPreSceneLoad(0,0);
  Check(!sm.IsSpectating&&!deathMap._isMapMode&&Locator.active==me.Camera,"scene transition does not reopen death map");
  deathMap.enabled=deathMap._isMapMode=deathMap._isObservatoryMap=true;
  OWInput.mode=InputMode.Map;map.enabled=true;me.Camera.enabled=false;Locator.active=map;
  PressB();cam=Locator.active;QSBPatchManager.EndWait();
  Check(!sm.IsSpectating&&Locator.active==me.Camera&&me.Camera.enabled&&!map.enabled&&!deathMap._isMapMode
    &&me.Camera.audio.enabled&&cam.gameObject.destroyed&&!QSBSpectateInput.blocked&&SunLightController.active==null,
    "rescue or loop end restores local camera directly without reopening map");
 }
}
