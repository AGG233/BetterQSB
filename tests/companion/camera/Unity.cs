using System;
using System.Collections.Generic;
using UnityEngine;
using QSB.Player;
using QSB.Player.TransformSync;
using QSB.Spectate;
using QSB.ClientServerStateSync;
using QSB;
using UnityEngine.InputSystem;
using UnityEngine.PostProcessing;
using Num=System.Numerics;
namespace UnityEngine {
 public static class Application { public static bool isFocused=true; }
 public class AudioListener {public bool enabled=true;} public class Object {public static T[] FindObjectsOfType<T>()=>new T[0]; public string name;public static T Instantiate<T>(T obj) where T:new()=>new T();public static void Destroy(Object o){if(o is GameObject g)g.destroyed=true;} }
 public class MonoBehaviour:Object { public GameObject gameObject; public Transform transform=>gameObject.transform; }
 public class GameObject:Object {
  public bool destroyed;
  public Transform transform=new Transform();
  public GameObject(string name=""){}
  public Camera main;
  public OWCamera wrapper;
  public T AddComponent<T>() where T:new(){var c=new T(); if(c is Camera cam)main=cam; if(c is OWCamera ow){wrapper=ow;ow.gameObject=this;ow.mainCamera=main;ow.planetaryFog=fog;ow.postProcessing=effects;} if(c is PlanetaryFogImageEffect f)fog=f;if(c is PostProcessingBehaviour pp)effects=pp;return c;}
  PlanetaryFogImageEffect fog; PostProcessingBehaviour effects;
  public void SetActive(bool on){if(on && wrapper!=null){if(!wrapper.renderSkybox||!wrapper.useFarCamera)throw new Exception("flags missing during awake");}}
 }
 public class Transform {public Quaternion rotation=Quaternion.identity;public int position; public T[] GetComponentsInChildren<T>(bool all)=>new T[0];}
 public class Renderer {public bool enabled;}
 public class Camera {public bool enabled=true; public int clearFlags;public void CopyFrom(Camera src){}}
 public struct Vector2 {public float x,y;public Vector2(float a,float b){x=a;y=b;} public static Vector2 operator*(Vector2 v,float k)=>new Vector2(v.x*k,v.y*k);}
 public static class Mathf{ public static float DeltaAngle(float a,float b)=>b-a;public static float Clamp(float v,float lo,float hi)=>Math.Max(lo, Math.Min(hi,v));}
 public struct Quaternion {
  public Num.Quaternion q; public static Quaternion identity=>new Quaternion{q=Num.Quaternion.Identity};
  public static Quaternion Inverse(Quaternion a)=>new Quaternion{q=Num.Quaternion.Inverse(a.q)};
  public static Quaternion operator*(Quaternion a,Quaternion b)=>new Quaternion{q=a.q*b.q};
  public static Quaternion Euler(float x,float y,float z)=>new Quaternion{q=Num.Quaternion.CreateFromYawPitchRoll(y*0.0174532925f,x*0.0174532925f,z*0.0174532925f)};
  public (float x,float y,float z) eulerAngles {get{var m=Num.Matrix4x4.CreateFromQuaternion(q);var v=new Num.Vector3((float)Math.Asin(-m.M32),(float)Math.Atan2(m.M31,m.M33),(float)Math.Atan2(m.M12,m.M22))*57.2957795f;return (v.X,v.Y,v.Z);}}
 }
 public enum Color{black,dream}
 public static class LayerMask{public static int NameToLayer(string n)=>4;}
}
namespace UnityEngine.InputSystem{
 public enum Key{H=3,B=4}
 public class KeyButton {public bool isPressed;public bool wasPressedThisFrame;}
 public class Keyboard{public static Keyboard current=new Keyboard();public KeyButton[] buttons={new(),new(),new(),new(),new()};public KeyButton this[Key k]=>buttons[(int)k];public KeyButton this[int i]=>buttons[i];}
 public class Mouse{public static Mouse current=new Mouse();public Mouse delta=>this;public Vector2 d; public Vector2 ReadValue()=>d;}
}
namespace UnityEngine.PostProcessing{public class PostProcessingProfile:UnityEngine.Object{} public class PostProcessingBehaviour{public PostProcessingProfile profile;public bool enabled;}}
public class PlanetaryFogImageEffect{public bool enabled;public object fogShader;}
public class PP {public PostProcessingProfile _baseProfile=new();public bool ambientOcclusionAvailable=true,screenSpaceReflectionAvailable;}
public class OWCamera:MonoBehaviour{public AudioListener audio=new(); public T GetComponent<T>()=>(T)(object)audio;
 public bool enabled{get=>mainCamera.enabled;set=>mainCamera.enabled=value;}
 public Camera mainCamera,farCamera;public int _mainCameraOriginalClearFlags;
 public float fieldOfView=85,farClipPlane=50000,farCameraDistance=50000;
 public int cullingMask=31;public Color backgroundColor;
 public bool renderSkybox,useFarCamera;
 public PlanetaryFogImageEffect planetaryFog;public PostProcessingBehaviour postProcessing;public PP postProcessingSettings=new PP();
}
public class MapController{
 public OWCamera _activeCam,_mapCamera;
 public bool enabled,_isMapMode,_isObservatoryMap;
 public void ExitMapView(){
  if(!_isMapMode)throw new Exception("map already closed");
  GlobalMessenger<OWCamera>.FireEvent("SwitchActiveCamera",_activeCam);
  _mapCamera.enabled=false;_activeCam.enabled=true;
  enabled=_isMapMode=_isObservatoryMap=false;OWInput.mode=InputMode.None;
 }
 public void EnterMapView(Transform target){
  if(_isMapMode||!enabled||!_isObservatoryMap)throw new Exception("invalid map return");
  GlobalMessenger<OWCamera>.FireEvent("SwitchActiveCamera",_mapCamera);
  _activeCam.enabled=false;_mapCamera.enabled=_isMapMode=true;OWInput.mode=InputMode.Map;
 }
}
public class DreamWorldController{public void ApplySunOverrides(){}public float _prevPlayerCameraFarPlaneDist=50000;public Color _tempSkyboxColor=Color.dream;}
public static class Locator {
 public static OWCamera active,local; public static OWCamera GetActiveCamera()=>active; public static OWCamera GetPlayerCamera()=>local;
 public static MapController map=new MapController();public static MapController GetMapController()=>map;
 public static DreamWorldController GetDreamWorldController()=>new DreamWorldController();
}
public static class GlobalMessenger<T> {public static int count; public static void FireEvent(string name,OWCamera c){if(!SpectateManager.IsSpectateSwitch(c)||SpectateManager.IsSpectateSwitch(new OWCamera())) throw new Exception("wrong switch guard");
 count++;Locator.active=c; if(c!=Locator.map._mapCamera)Locator.map._activeCam=c;}}
public enum InputMode {Character=1,Menu=2,KeyboardInput=4,ShipCockpit=8,Map=16,None=65536}
public static class OWInput{public static InputMode mode=InputMode.Character; public static InputMode GetInputMode()=>mode;public static bool pending;public static bool IsChangePending()=>pending;public static bool IsInputMode(InputMode m)=>(m&mode)!=0;}
public static class OWTime{public static bool paused;public static bool IsPaused()=>paused;}
public static class PlayerState{public static bool IsAttached()=>false;public static bool dying; public static bool IsDead()=>dying; public static bool dreaming;public static bool InDreamWorld()=>dreaming;}
public enum OWScene{SolarSystem}
namespace OWML.Common{public enum MessageType{Warning,Info}}
namespace QSB.Utility{public interface IAddComponentOnStart{}public static class DebugLog{public static void ToConsole(string a,OWML.Common.MessageType m){}public static void DebugWrite(string a,OWML.Common.MessageType m){}}}
namespace QSB{
 public static class QSBSceneManager{public static OWScene CurrentScene=OWScene.SolarSystem;public static Action<OWScene,OWScene> OnPreSceneLoad;}
 public static class QSBCore{public static bool SpectateFollowView=true,IsInMultiplayer=true;public const Key SpectateKey=Key.B;public const int SpectateViewKey=0,SpectatePreviousKey=1,SpectateNextKey=2;}
}
namespace QSB.ClientServerStateSync{public enum ClientState{Alive,DeadInSolarSystem}}
namespace QSB.Player.TransformSync{public class PlayerTransformSync{public static PlayerTransformSync LocalInstance;public PlayerInfo Player;}}
namespace QSB.Player{
 public class Helmet{public Transform FakeHead,FakeHelmet;}
 public class PlayerInfo{public uint PlayerId;public bool IsLocalPlayer,IsReady=true,IsDead,IsInvisible,CameraInDreamWorld;	internal bool IsDeadOrAwaitingRespawn => IsDead || State == ClientState.DeadInSolarSystem; public ClientState State;public string Name;public PlayerTransformSync TransformSync=new PlayerTransformSync();public GameObject Body=new GameObject(); public OWCamera Camera;public Helmet HelmetAnimator;}
 public static class QSBPlayerManager{public static List<PlayerInfo> PlayerList=new List<PlayerInfo>();}
 public static class PlayerStatusHUD{public static void Notify(string msg){}}
}
namespace QSB.Spectate{public class QSBSpectateInput{public static bool blocked;public static void SetSpectateInputEnabled(bool b)=>blocked=b;public const float LookSensitivity=0.15f;}}

namespace QSB.Patches {
 public enum QSBPatchTypes{OnClientConnect,RespawnTime}
 public abstract class QSBPatch{public abstract QSBPatchTypes Type{get;}}
 public static class QSBPatchManager {
  public static bool active;
  public static event Action<QSBPatchTypes> OnUnpatchType;
  public static bool IsActive(QSBPatchTypes type)=>active && type==QSBPatchTypes.RespawnTime;
  public static void EndWait(){OnUnpatchType?.Invoke(QSBPatchTypes.RespawnTime);active=false;}
 }
}
namespace HarmonyLib{public class HarmonyPatch:Attribute{public HarmonyPatch(Type t,string name){}} public class HarmonyPrefix:Attribute{}}
public class SunLightController{
 public struct SunOverrideSettings{public float sunIntensity,ambientIntensity,sunShadowStrength;}
 public interface ISunOverrider{SunOverrideSettings ApplySunOverrides(OWCamera camera,SunOverrideSettings settings);}
 public static ISunOverrider active;
 public static void RegisterSunOverrider(ISunOverrider o,int priority){if(active!=null)throw new Exception("duplicate");active=o;}
 public static void UnregisterSunOverrider(ISunOverrider o){if(active!=o)throw new Exception("wrong instance");active=null;}
}

namespace QSB.Companion{public class CompanionSession {public static bool Enabled=true,CanType=true,BlockShortcuts,FinaleActive,Chinese;}}
namespace UnityEngine {public class PlayerPrefs{public static int GetInt(string s,int i)=>i;public static void SetInt(string s,int i){}public static void Save(){}}}

namespace QSB.Inputs {public static class CompanionKeys{public static Key Get(Key key)=>key;}}
