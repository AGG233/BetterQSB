using System.Collections.Generic;
using System.Linq;
using QSB.Companion;
using QSB.Patches;
using QSB.Player;
using QSB.Player.TransformSync;
using QSB.Utility;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.PostProcessing;

namespace QSB.Spectate;

/// <summary>
/// Render from a remote head without moving the local body or changing its physics.
/// </summary>
public class SpectateManager : MonoBehaviour, IAddComponentOnStart, SunLightController.ISunOverrider
{
	public static SpectateManager Instance { get; private set; }

	private const string HoldModePrefKey = "QSB.Spectate.HoldMode";
	private static Key ModeToggleKey => QSB.Inputs.CompanionKeys.Get(Key.H);

	public bool IsSpectating { get; private set; }
	public PlayerInfo SpectateTarget { get; private set; }

	/// <summary>
	/// true: spectate only while the spectate key is held.
	/// false: press the spectate key to toggle spectating.
	/// persisted locally.
	/// </summary>
	public bool HoldToSpectate { get; private set; }

	/// <summary>
	/// true: the camera uses the target player's own view direction.
	/// false: the camera is a free-look camera on the target's head driven by the spectator's mouse.
	/// </summary>
	public bool FollowTargetView { get; private set; }

	private OWCamera _spectateCamera;
	private OWCamera _localCamera;
	private MapController _respawnMap;
	internal bool IsRespawnSpectating => IsSpectating && _respawnMap != null;
	private static OWCamera _switchingTo;
	private PostProcessingProfile _spectateBaseProfile;
	private Transform _followTarget;
	private bool? _renderingDream;
	private float _lookRoll;
	private Vector2 _lookAngles;
	private AudioListener _spectateAudioListener;
	private AudioListener _localAudioListener;
	private bool _localAudioListenerWasEnabled;
	private uint _lastValidTargetId;

	/// <summary>
	/// the target's own helmet/head meshes are rendered around their camera. without hiding them
	/// the spectate camera sits inside the helmet and sees its visor as a colored screen filter.
	/// </summary>
	private readonly List<(Renderer Renderer, bool WasEnabled)> _hiddenRenderers = new();

	private void Start()
	{
		Instance = this;
		HoldToSpectate = PlayerPrefs.GetInt(HoldModePrefKey, 0) == 1;
		QSBSceneManager.OnPreSceneLoad += OnPreSceneLoad;
		QSBPatchManager.OnUnpatchType += OnUnpatch;
	}

	private void OnDestroy()
	{
		QSBSceneManager.OnPreSceneLoad -= OnPreSceneLoad;
		QSBPatchManager.OnUnpatchType -= OnUnpatch;
		StopSpectating(false);
		if (Instance == this)
		{
			Instance = null;
		}
	}

	private void OnPreSceneLoad(OWScene scene, OWScene loadScene) => StopSpectating(false);

	private void OnUnpatch(QSBPatchTypes type)
	{
		// Both a rescue and an accepted end-of-loop unpatch RespawnTime.
		if (type == QSBPatchTypes.RespawnTime && IsRespawnSpectating) StopSpectating(false);
	}

	public static void ResetSession()
	{
		if (Instance == null)
		{
			return;
		}

		Instance.StopSpectating(false);
		Instance._lastValidTargetId = 0;
	}

	private static bool IsAlive(PlayerInfo player) =>
		player != null && player.TransformSync != null && player.IsReady
		&& !player.IsDeadOrAwaitingRespawn;

	private static bool CanSpectate(PlayerInfo player) =>
		IsAlive(player) && !player.IsLocalPlayer && !player.IsInvisible && player.Body != null
		&& player.Camera != null && player.Camera.mainCamera != null;

	private static PlayerInfo[] GetSpectatablePlayers() =>
		QSBPlayerManager.PlayerList.Where(CanSpectate).ToArray();

	internal static bool HasTarget => QSBPlayerManager.PlayerList.Any(CanSpectate);

	private static string Localize(string english, string chinese) =>
		CompanionSession.Chinese ? chinese : english;

	private static bool WaitingForRespawn => QSBCore.IsInMultiplayer
		&& QSBSceneManager.CurrentScene == OWScene.SolarSystem
		&& PlayerTransformSync.LocalInstance?.Player?.IsDead == true && !PlayerState.IsDead()
		&& QSBPatchManager.IsActive(QSBPatchTypes.RespawnTime);

	internal static bool OnRespawnMap
	{
		get
		{
			if (!WaitingForRespawn || OWInput.GetInputMode() != InputMode.Map) return false;
			var map = Locator.GetMapController();
			return map != null && map._isMapMode && map._isObservatoryMap && map._mapCamera != null
				&& Locator.GetActiveCamera() == map._mapCamera && map._activeCam == Locator.GetPlayerCamera();
		}
	}

	private bool CanUseSpectateShortcuts()
	{
		if (!CompanionSession.Enabled || CompanionSession.BlockShortcuts || !Application.isFocused
			|| OWTime.IsPaused() || OWInput.IsChangePending()) return false;
		// Exiting the death map pops the input stack back to None.
		if (IsRespawnSpectating)
			return WaitingForRespawn && OWInput.GetInputMode() is InputMode.None or InputMode.Character;
		return OnRespawnMap || (CompanionSession.CanType && OWInput.GetInputMode() == InputMode.Character
			&& PlayerTransformSync.LocalInstance?.Player?.IsDead != true);
	}

	private static bool IsSpectateKeyHeld()
	{
		var keyboard = Keyboard.current;
		return keyboard != null && keyboard[QSBCore.SpectateKey].isPressed;
	}

	public void StartSpectating()
	{
		if (!CompanionSession.Enabled || CompanionSession.FinaleActive || IsSpectating || PlayerTransformSync.LocalInstance == null
			|| PlayerState.IsDead())
		{
			return;
		}

		var fromMap = OnRespawnMap;
		if (fromMap ? !CanUseSpectateShortcuts() : !IsAlive(PlayerTransformSync.LocalInstance.Player)) return;

		// Leave the cockpit, projection pools and other dedicated cameras in control.
		var source = Locator.GetPlayerCamera();
		if (source == null || source.mainCamera == null || OWInput.IsChangePending()
			|| (!fromMap && (PlayerState.IsAttached() || !source.mainCamera.enabled || Locator.GetActiveCamera() != source
				|| OWInput.GetInputMode() != InputMode.Character)))
		{
			PlayerStatusHUD.Notify(Localize(
				"Return to character view to spectate",
				"请返回角色视角后再观战"));
			return;
		}

		var players = GetSpectatablePlayers();
		if (players.Length == 0)
		{
			DebugLog.ToConsole("Warning - no players available to spectate.", OWML.Common.MessageType.Warning);
			PlayerStatusHUD.Notify(Localize("No players to spectate", "没有可观的玩家"));
			return;
		}

		if (fromMap)
		{
			// ExitMapView also restores sector rendering, lights, markers and audio.
			_respawnMap = Locator.GetMapController();
			GuardCameraSwitch(source, _respawnMap.ExitMapView);
		}
		_localCamera = source;
		_localAudioListener = source.GetComponent<AudioListener>();
		_localAudioListenerWasEnabled = _localAudioListener != null && _localAudioListener.enabled;
		FollowTargetView = QSBCore.SpectateFollowView;
		CreateCamera(source);
		IsSpectating = true;
		// The vanilla dream override is registered only while the local player sleeps.
		SunLightController.RegisterSunOverrider(this, int.MaxValue);
		var firstTarget = players.FirstOrDefault(player => player.PlayerId == _lastValidTargetId) ?? players[0];
		SpectatePlayer(firstTarget);
		_spectateCamera.enabled = true;
		_localCamera.enabled = false;
		if (_localAudioListener != null)
		{
			_localAudioListener.enabled = false;
		}
		if (_spectateAudioListener != null)
		{
			_spectateAudioListener.enabled = true;
		}
		QSBSpectateInput.SetSpectateInputEnabled(true);
		SwitchCamera(_spectateCamera);
		if (fromMap) _respawnMap._activeCam = source;
	}

	// Keep the normal camera listeners, but identify our two synchronous switches
	// so quantum objects can ignore them, including the return to the player.
	internal static bool IsSpectateSwitch(OWCamera camera) =>
		_switchingTo != null && _switchingTo == camera;

	internal static bool IsSpectateCamera(OWCamera camera) =>
		Instance != null && Instance._spectateCamera != null && Instance._spectateCamera == camera;

	public SunLightController.SunOverrideSettings ApplySunOverrides(
		OWCamera camera, SunLightController.SunOverrideSettings settings)
	{
		if (IsSpectateCamera(camera) && SpectateTarget?.CameraInDreamWorld == true)
		{
			settings.sunIntensity = 0f;
			settings.ambientIntensity = 0f;
			settings.sunShadowStrength = 0f;
		}

		return settings;
	}

	private static void SwitchCamera(OWCamera camera) =>
		GuardCameraSwitch(camera, () => GlobalMessenger<OWCamera>.FireEvent("SwitchActiveCamera", camera));

	private static void GuardCameraSwitch(OWCamera camera, System.Action switchView)
	{
		var previous = _switchingTo;
		_switchingTo = camera;
		try
		{
			switchView();
		}
		finally
		{
			_switchingTo = previous;
		}
	}

	public void StopSpectating() => StopSpectating(true);

	private void StopSpectating(bool resumeMap)
	{
		if (!IsSpectating)
		{
			return;
		}

		SunLightController.UnregisterSunOverrider(this);
		IsSpectating = false;
		QSBSpectateInput.SetSpectateInputEnabled(false);
		SpectateTarget = null;
		_followTarget = null;
		_renderingDream = null;
		RestoreTargetVisuals();

		var active = Locator.GetActiveCamera();
		var respawnMap = _respawnMap;
		_respawnMap = null;
		var restoreLocalCamera = _localCamera != null && (active == _spectateCamera || active == null);
		var map = Locator.GetMapController();
		if (map != null && _spectateCamera != null && map._activeCam == _spectateCamera)
		{
			// MapController remembers the last non-map camera for ExitMapView.
			map._activeCam = _localCamera;
		}

		if (_spectateAudioListener != null)
		{
			_spectateAudioListener.enabled = false;
		}

		var hasOtherActiveListener = FindObjectsOfType<AudioListener>().Any(listener =>
			listener != null
			&& listener != _localAudioListener
			&& listener != _spectateAudioListener
			&& listener.enabled);
		if (_localAudioListener != null && (restoreLocalCamera || !hasOtherActiveListener))
		{
			_localAudioListener.enabled = _localAudioListenerWasEnabled;
		}

		if (_spectateCamera != null)
		{
			_spectateCamera.enabled = false;
			Destroy(_spectateCamera.gameObject);
		}

		// Never steal the view from a cutscene or the respawn map.
		if (restoreLocalCamera)
		{
			_localCamera.enabled = true;
			SwitchCamera(_localCamera);
			if (resumeMap && respawnMap != null && WaitingForRespawn && !respawnMap._isMapMode)
			{
				respawnMap.enabled = true;
				respawnMap._isObservatoryMap = true;
				GuardCameraSwitch(respawnMap._mapCamera, () => respawnMap.EnterMapView(null));
			}
		}

		_spectateCamera = null;
		_localCamera = null;
		_spectateAudioListener = null;
		_localAudioListener = null;
		_localAudioListenerWasEnabled = false;
		if (_spectateBaseProfile != null)
		{
			Destroy(_spectateBaseProfile);
			_spectateBaseProfile = null;
		}
		if (resumeMap) PlayerStatusHUD.Notify(Localize("Stopped spectating", "已停止观战"));
	}

	private void SpectatePlayer(PlayerInfo player)
	{
		SpectateTarget = player;
		_lastValidTargetId = player.PlayerId;
		_followTarget = player.Camera.transform;
		SyncLookAnglesToTarget();
		HideTargetVisuals();
		UpdateCameraTransform();
		PlayerStatusHUD.Notify(Localize(
			$"Spectating {GetDisplayName(player)}",
			$"正在观战 {GetDisplayName(player)}"));
	}

	/// <summary>
	/// player names come from the other client and can be empty
	/// </summary>
	public static string GetDisplayName(PlayerInfo player)
	{
		if (player == null)
		{
			return "player";
		}

		return string.IsNullOrEmpty(player.Name)
			? $"player {player.PlayerId}"
			: player.Name;
	}

	private void Update()
	{
		if (!QSBCore.IsInMultiplayer)
		{
			_lastValidTargetId = 0;
			if (IsSpectating)
			{
				StopSpectating();
			}
			return;
		}

		// Map and None normally reject gameplay shortcuts. Only the respawn
		// map and its spectator camera may use the spectate key in these modes.
		if (Keyboard.current != null && Keyboard.current[QSBCore.SpectateKey].wasPressedThisFrame
			&& (IsRespawnSpectating || OnRespawnMap) && CanUseSpectateShortcuts())
		{
			if (IsRespawnSpectating) StopSpectating();
			else StartSpectating();
			return;
		}

		if (Keyboard.current != null && CanUseSpectateShortcuts()
			&& Keyboard.current[ModeToggleKey].wasPressedThisFrame)
		{
			ToggleMode();
		}

		// Releasing the key must end hold-to-spectate even while shortcuts are blocked.
		if (IsSpectating && HoldToSpectate && !IsSpectateKeyHeld())
		{
			StopSpectating();
			return;
		}

		if (!IsSpectating)
		{
			return;
		}

		if (PlayerTransformSync.LocalInstance == null
			|| PlayerState.IsDead() || !CompanionSession.Enabled
			|| (IsRespawnSpectating ? !WaitingForRespawn : !IsAlive(PlayerTransformSync.LocalInstance.Player))
			|| _spectateCamera == null || _localCamera == null || Locator.GetActiveCamera() != _spectateCamera)
		{
			StopSpectating();
			return;
		}

		if (!CanSpectate(SpectateTarget) || !QSBPlayerManager.PlayerList.Contains(SpectateTarget)
			|| _followTarget != SpectateTarget.Camera.transform)
		{
			SwitchToNextPlayer(1);
			return;
		}

		if (!CanUseSpectateShortcuts())
		{
			return;
		}

		if (Keyboard.current != null && Keyboard.current[QSBCore.SpectateViewKey].wasPressedThisFrame)
		{
			ToggleViewMode();
		}

		UpdateLook();

		if (Keyboard.current == null)
		{
			return;
		}

		if (Keyboard.current[QSBCore.SpectatePreviousKey].wasPressedThisFrame)
		{
			SwitchToNextPlayer(-1);
		}
		else if (Keyboard.current[QSBCore.SpectateNextKey].wasPressedThisFrame)
		{
			SwitchToNextPlayer(1);
		}
	}

	private void ToggleMode()
	{
		HoldToSpectate = !HoldToSpectate;
		PlayerPrefs.SetInt(HoldModePrefKey, HoldToSpectate ? 1 : 0);
		PlayerPrefs.Save();

		PlayerStatusHUD.Notify(HoldToSpectate
			? Localize(
				$"Spectate mode: HOLD {QSBCore.SpectateKey} (release to exit, {ModeToggleKey} to switch)",
				$"观战模式：按住 {QSBCore.SpectateKey}（松开退出，{ModeToggleKey} 切换）")
			: Localize(
				$"Spectate mode: TOGGLE {QSBCore.SpectateKey} ({ModeToggleKey} to switch)",
				$"观战模式：持续（按 {QSBCore.SpectateKey} 开关，{ModeToggleKey} 切换）"));
	}

	private void LateUpdate()
	{
		if (IsSpectating && CanSpectate(SpectateTarget) && _localCamera != null)
		{
			UpdateCameraTransform();
		}
	}

	private void SwitchToNextPlayer(int offset)
	{
		var players = GetSpectatablePlayers();
		if (players.Length == 0)
		{
			StopSpectating();
			return;
		}

		var index = System.Array.IndexOf(players, SpectateTarget);
		var next = index < 0 ? 0 : (index + offset + players.Length) % players.Length;
		if (players[next] != SpectateTarget || _followTarget != players[next].Camera.transform)
		{
			SpectatePlayer(players[next]);
		}
	}

	private void CreateCamera(OWCamera source)
	{
		var cameraObject = new GameObject("QSB_SpectateCamera");
		// OWCamera builds its command buffers and far camera in Awake.
		cameraObject.SetActive(false);
		var camera = cameraObject.AddComponent<Camera>();
		camera.CopyFrom(source.mainCamera);
		camera.enabled = false;
		if (source.farCamera != null)
		{
			// The source main camera already clears depth only in split rendering.
			camera.clearFlags = source._mainCameraOriginalClearFlags;
		}

		if (source.planetaryFog != null)
		{
			var fog = cameraObject.AddComponent<PlanetaryFogImageEffect>();
			fog.fogShader = source.planetaryFog.fogShader;
			fog.enabled = source.planetaryFog.enabled;
		}

		if (source.postProcessing != null && source.postProcessing.profile != null)
		{
			// The source's assigned profile is its runtime profile. Dream/reality
			// transitions disable individual effects in that runtime profile, and those
			// disabled values are captured as "enabled" by PostProcessingGameplaySettings.
			// Build the spectator's settings from the pristine base profile instead so
			// availability toggles can restore SSR/AO correctly when changing worlds.
			var baseProfile = source.postProcessingSettings != null
				? source.postProcessingSettings._baseProfile
				: null;
			baseProfile ??= source.postProcessing.profile;
			_spectateBaseProfile = Instantiate(baseProfile);
			_spectateBaseProfile.name = baseProfile.name + "_SpectateBase";

			var effects = cameraObject.AddComponent<PostProcessingBehaviour>();
			effects.profile = _spectateBaseProfile;
			effects.enabled = source.postProcessing.enabled;
		}

		_spectateCamera = cameraObject.AddComponent<OWCamera>();
		_spectateCamera.renderSkybox = source.renderSkybox;
		_spectateCamera.useFarCamera = source.useFarCamera;
		_spectateCamera.farCameraDistance = source.farCameraDistance;
		_spectateAudioListener = cameraObject.AddComponent<AudioListener>();
		_spectateAudioListener.enabled = false;
		cameraObject.SetActive(true);
	}

	private void ApplyWorldSettings(bool dream)
	{
		var controller = Locator.GetDreamWorldController();
		var source = _localCamera;
		var mask = source.cullingMask;
		var far = source.farClipPlane;
		var background = source.backgroundColor;
		var fog = source.planetaryFog != null && source.planetaryFog.enabled;
		var settings = source.postProcessingSettings;
		var ambient = settings != null && settings.ambientOcclusionAvailable;
		var reflections = settings != null && settings.screenSpaceReflectionAvailable;

		// Mirror the camera changes in DreamWorldController without entering the
		// simulation on the spectator's own player.
		if (controller != null && dream != PlayerState.InDreamWorld())
		{
			var sun = 1 << LayerMask.NameToLayer("Sun");
			mask = dream ? mask & ~sun : mask | sun;
			far = dream ? 4000f : controller._prevPlayerCameraFarPlaneDist;
			background = dream ? controller._tempSkyboxColor : Color.black;
			fog = !dream;
			ambient = !dream;
			reflections = dream;
		}

		_spectateCamera.cullingMask = mask;
		_spectateCamera.farClipPlane = far > 0f ? far : source.farClipPlane;
		_spectateCamera.backgroundColor = background;
		if (_spectateCamera.planetaryFog != null)
		{
			_spectateCamera.planetaryFog.enabled = fog;
		}

		if (_spectateCamera.postProcessingSettings != null)
		{
			_spectateCamera.postProcessingSettings.ambientOcclusionAvailable = ambient;
			_spectateCamera.postProcessingSettings.screenSpaceReflectionAvailable = reflections;
		}

		_renderingDream = dream;
	}

	/// <summary>
	/// switch between following the target's view and the free-look camera.
	/// </summary>
	public void ToggleViewMode()
	{
		if (!IsSpectating || !CanSpectate(SpectateTarget) || _followTarget == null)
		{
			return;
		}

		FollowTargetView = !FollowTargetView;

		if (!FollowTargetView)
		{
			// keep looking in the direction we had while following, so the switch does not snap
			SyncLookAnglesToTarget();
		}

		DebugLog.DebugWrite($"Spectate view mode: {(FollowTargetView ? "follow target" : "free look")}.", OWML.Common.MessageType.Info);
		PlayerStatusHUD.Notify(FollowTargetView
			? Localize("Spectate: follow target view", "观战：跟随目标视角")
			: Localize("Spectate: free look", "观战：自由视角"));
	}

	private void SyncLookAnglesToTarget()
	{
		var relative = Quaternion.Inverse(SpectateTarget.Body.transform.rotation) * _followTarget.rotation;
		var euler = relative.eulerAngles;
		_lookAngles = new Vector2(Mathf.DeltaAngle(0f, euler.x), euler.y);
		_lookRoll = euler.z;
	}

	private void HideTargetVisuals()
	{
		RestoreTargetVisuals();

		var animator = SpectateTarget?.HelmetAnimator;
		if (animator == null)
		{
			return;
		}

		HideRenderers(animator.FakeHelmet);
		HideRenderers(animator.FakeHead);
	}

	private void HideRenderers(Transform root)
	{
		if (root == null)
		{
			return;
		}

		foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
		{
			if (renderer == null)
			{
				continue;
			}

			_hiddenRenderers.Add((renderer, renderer.enabled));
			renderer.enabled = false;
		}
	}

	private void RestoreTargetVisuals()
	{
		foreach (var (renderer, wasEnabled) in _hiddenRenderers)
		{
			if (renderer != null)
			{
				renderer.enabled = wasEnabled;
			}
		}

		_hiddenRenderers.Clear();
	}

	private void UpdateCameraTransform()
	{
		if (_spectateCamera == null || _followTarget == null)
		{
			return;
		}

		if (_renderingDream != SpectateTarget.CameraInDreamWorld)
		{
			ApplyWorldSettings(SpectateTarget.CameraInDreamWorld);
		}

		if (_spectateCamera.fieldOfView != SpectateTarget.Camera.fieldOfView)
		{
			_spectateCamera.fieldOfView = SpectateTarget.Camera.fieldOfView;
		}

		_spectateCamera.transform.position = _followTarget.position;
		_spectateCamera.transform.rotation = FollowTargetView
			? _followTarget.rotation
			: SpectateTarget.Body.transform.rotation * Quaternion.Euler(_lookAngles.x, _lookAngles.y, _lookRoll);
	}

	private void UpdateLook()
	{
		if (FollowTargetView || Mouse.current == null)
		{
			return;
		}

		var delta = Mouse.current.delta.ReadValue() * QSBSpectateInput.LookSensitivity;
		_lookAngles.y += delta.x;
		_lookAngles.x = Mathf.Clamp(_lookAngles.x - delta.y, -89f, 89f);
	}
}
