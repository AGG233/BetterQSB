using QSB.Animation.Player;
using QSB.Player;
using QSB.Utility;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace QSB.TriggerSync.WorldObjects;

/// <summary>
/// Local-only crew display for the Eye finale. The vanilla controller sends every
/// player to the same post-collapse socket, so the real remote bodies are hidden
/// (renderers only) and replaced by copies of their traveller model in a frame
/// captured from the local player's position and body up axis. Nothing here reads
/// camera rotation or changes shared lighting/materials.
/// </summary>
public sealed class FinaleCompanionRenderer : MonoBehaviour
{
	// Layout tunables (metres): closest slot on each side, spacing towards the sides,
	// distance in front, extra distance for later rows and the row-to-row stagger.
	private const int SlotsPerSidePerRow = 3;
	private const float NearestLateral = 1.7f;
	private const float LateralSpacing = 1.3f;
	private const float FrontOffset = 1.6f;
	private const float RowForwardSpacing = 2.2f;
	private const float RowLateralStagger = 0.65f;
	private const float HoverAmplitude = 0.13f;
	private const float HoverPeriodMin = 5.5f;
	private const float HoverPeriodMax = 7.5f;
	private const float SwayDegrees = 2.6f;
	private const float NodDegrees = 1.2f;

	// Private lighting tunables. Every light only illuminates the companion layer.
	private const float KeyLightMaxIntensity = 1.15f;
	private const float FillLightBaseIntensity = 0.36f;
	private const float FillLightMaxIntensity = 0.46f;
	private const float RimLightBaseIntensity = 0.52f;
	private const float RimLightMaxIntensity = 0.70f;
	private static readonly Color KeyLightColor = new Color(1f, 0.94f, 0.84f);
	private static readonly Color FillLightColor = new Color(0.72f, 0.82f, 1f);
	private static readonly Color RimLightColor = new Color(1f, 0.90f, 0.76f);

	private const float InflationRampSeconds = 3f;
	private const float BigBangRampSeconds = 1.5f;
	private const float BigBangSwellSeconds = 12f;
	private const float MaxIgniteDelay = 20f;
	private const float MinVectorLengthSq = 0.0001f;

	private const string TravellerPath = "REMOTE_Traveller_HEA_Player_v2";
	private const string ItemCarryToolPath =
		"Traveller_Rig_v01:Traveller_Trajectory_Jnt/" +
		"Traveller_Rig_v01:Traveller_ROOT_Jnt/" +
		"Traveller_Rig_v01:Traveller_Spine_01_Jnt/" +
		"Traveller_Rig_v01:Traveller_Spine_02_Jnt/" +
		"Traveller_Rig_v01:Traveller_Spine_Top_Jnt/" +
		"Traveller_Rig_v01:Traveller_RT_Arm_Clavicle_Jnt/" +
		"Traveller_Rig_v01:Traveller_RT_Arm_Shoulder_Jnt/" +
		"Traveller_Rig_v01:Traveller_RT_Arm_Elbow_Jnt/" +
		"Traveller_Rig_v01:Traveller_RT_Arm_Wrist_Jnt/" +
		"REMOTE_ItemCarryTool";

	private static readonly int DitherFadeId = Shader.PropertyToID("_OWDitherFade");
	private static readonly System.Comparison<PlayerInfo> CompareByPlayerId =
		(a, b) => a.PlayerId.CompareTo(b.PlayerId);

	private QSBInflationTrigger _trigger;
	private Transform _localBody;
	private Camera _playerCamera;
	private GameObject _stageRoot;
	private Light _keyLight;
	private Light _fillLight;
	private Light _rimLight;

	private Vector3 _capturedPlayerPos;
	private Vector3 _capturedCameraPos;
	private Vector3 _refUp;
	private Vector3 _forward;
	private Vector3 _right;
	private Vector3 _center;
	private float _heightOffset;

	private int _layer = -1;
	private int _layerBit;
	private bool _cameraMaskAdded;
	private bool _begun;
	private bool _initialized;

	private readonly Dictionary<uint, DisplayedCompanion> _companions = new();
	private readonly List<PlayerInfo> _activePlayers = new();
	private readonly List<uint> _staleIds = new();

	private sealed class DisplayedCompanion
	{
		public PlayerInfo Player;
		public GameObject Root;
		public float HoverPeriod;
		public float Phase;
		public float TiltPhase;
		public readonly List<HiddenRenderer> HiddenRenderers = new();
	}

	private readonly struct HiddenRenderer
	{
		public HiddenRenderer(Renderer renderer, bool originallyForcedOff)
		{
			Renderer = renderer;
			OriginallyForcedOff = originallyForcedOff;
		}

		public Renderer Renderer { get; }
		public bool OriginallyForcedOff { get; }
	}

	/// <summary>
	/// Called once after the vanilla collapse teleport. The reference frame is captured
	/// here, so only player translation (inflation path, HotBigBang movement) moves the
	/// display afterwards. Calling it again cleanly restarts from a fresh capture.
	/// </summary>
	internal void Begin(QSBInflationTrigger trigger)
	{
		if (_begun)
		{
			End();
		}

		if (trigger == null)
		{
			return;
		}

		_trigger = trigger;
		_begun = true;

		// Lazy capture keeps the renderer harmless if the player body or camera happens
		// not to be available on the exact call frame.
		if (TryInitialize() && trigger.TriggerOwner != null)
		{
			UpdateLighting(trigger.TriggerOwner);
		}
	}

	/// <summary>
	/// Idempotent teardown. Safe after scene objects have already been destroyed and
	/// safe to call more than once (including from OnDestroy or the trigger owner).
	/// </summary>
	internal void End()
	{
		_begun = false;
		_initialized = false;
		_trigger = null;

		foreach (var companion in _companions.Values)
		{
			RestoreSourceRenderers(companion);
			if (companion.Root != null)
			{
				Destroy(companion.Root);
			}
		}
		_companions.Clear();
		_activePlayers.Clear();
		_staleIds.Clear();

		if (_keyLight != null)
		{
			Destroy(_keyLight.gameObject);
		}
		if (_fillLight != null)
		{
			Destroy(_fillLight.gameObject);
		}
		if (_rimLight != null)
		{
			Destroy(_rimLight.gameObject);
		}
		_keyLight = null;
		_fillLight = null;
		_rimLight = null;

		if (_stageRoot != null)
		{
			Destroy(_stageRoot);
		}
		_stageRoot = null;

		if (_cameraMaskAdded)
		{
			if (_playerCamera != null)
			{
				_playerCamera.cullingMask &= ~_layerBit;
			}
			_cameraMaskAdded = false;
		}

		_playerCamera = null;
		_localBody = null;
		_layer = -1;
		_layerBit = 0;
	}

	private void LateUpdate()
	{
		if (!_begun)
		{
			return;
		}

		if (_trigger == null || _trigger.TriggerOwner == null)
		{
			End();
			return;
		}

		var owner = _trigger.TriggerOwner;
		if (!_initialized && !TryInitialize())
		{
			return;
		}

		// A missing local body during the death fade or scene handoff is not a reason to
		// tear anything down; Unity destroys this object with the Eye scene instead.
		if (_localBody == null)
		{
			return;
		}

		UpdateLighting(owner);
		UpdateCompanions();
	}

	private void OnDestroy() => End();

	private bool TryInitialize()
	{
		if (!_begun)
		{
			return false;
		}
		if (_initialized)
		{
			return true;
		}

		if (_localBody == null)
		{
			var body = Locator.GetPlayerBody();
			if (body != null)
			{
				_localBody = body.transform;
			}
		}
		if (_localBody == null)
		{
			return false;
		}

		if (_playerCamera == null)
		{
			var owCamera = Locator.GetPlayerCamera();
			if (owCamera != null)
			{
				_playerCamera = owCamera.mainCamera;
			}
		}
		if (_playerCamera == null || _trigger == null)
		{
			return false;
		}

		var owner = _trigger.TriggerOwner;
		if (owner == null)
		{
			return false;
		}

		CaptureBasis(owner);

		var layer = FindUnusedLayer();
		if (layer < 0)
		{
			return false;
		}
		_layer = layer;
		_layerBit = 1 << layer;

		var mask = _playerCamera.cullingMask;
		if ((mask & _layerBit) == 0)
		{
			_playerCamera.cullingMask = mask | _layerBit;
			_cameraMaskAdded = true;
		}

		_stageRoot = new GameObject("Finale Companion Root");
		_stageRoot.layer = _layer;
		CreateLights();

		_initialized = true;
		return true;
	}

	private void CaptureBasis(CosmicInflationController owner)
	{
		_capturedPlayerPos = _localBody.position;
		_capturedCameraPos = _playerCamera.transform.position;

		var up = _localBody.up;
		if (up.sqrMagnitude < MinVectorLengthSq)
		{
			up = Vector3.up;
		}
		_refUp = up.normalized;

		_center = owner._inflationSphereRoot != null
			? owner._inflationSphereRoot.position
			: owner.transform.position;

		var forward = Vector3.ProjectOnPlane(_center - _capturedPlayerPos, _refUp);
		if (forward.sqrMagnitude < MinVectorLengthSq)
		{
			forward = Vector3.ProjectOnPlane(_localBody.forward, _refUp);
		}
		if (forward.sqrMagnitude < MinVectorLengthSq)
		{
			forward = Vector3.ProjectOnPlane(Vector3.forward, _refUp);
		}
		if (forward.sqrMagnitude < MinVectorLengthSq)
		{
			forward = Vector3.ProjectOnPlane(Vector3.right, _refUp);
		}
		if (forward.sqrMagnitude < MinVectorLengthSq)
		{
			forward = Vector3.Cross(_refUp, Vector3.forward);
		}
		_forward = forward.normalized;

		var right = Vector3.Cross(_refUp, _forward);
		if (right.sqrMagnitude < MinVectorLengthSq)
		{
			right = Vector3.Cross(_refUp, Vector3.right);
		}
		_right = right.normalized;

		// Rebuild the forward axis from the orthonormal right/up pair so the frame stays
		// exactly orthogonal even if the first projection was nearly degenerate.
		_forward = Vector3.Cross(_right, _refUp).normalized;

		// The display root is placed from the camera position, but the traveller model's
		// own origin belongs at the local player's body origin. Capture that body-to-eye
		// offset once so the copies stand at the player's level regardless of scene/camera
		// height, without depending on camera rotation or per-frame camera state.
		var heightOffset = Vector3.Dot(_capturedPlayerPos - _capturedCameraPos, _refUp);
		_heightOffset = float.IsNaN(heightOffset) || float.IsInfinity(heightOffset) ? 0f : heightOffset;
	}

	private static int FindUnusedLayer()
	{
		for (var layer = 31; layer >= 8; layer--)
		{
			if (string.IsNullOrEmpty(LayerMask.LayerToName(layer)))
			{
				return layer;
			}
		}
		return -1;
	}

	private void CreateLights()
	{
		var keyDirection = -_forward;
		var fillDirection = (_forward * 0.45f - _refUp * 0.85f + _right * 0.15f).normalized;
		var rimDirection = (-_forward * 0.8f + _right * 0.5f - _refUp * 0.25f).normalized;

		_keyLight = CreateLight("Key", KeyLightColor, keyDirection, _refUp);
		_fillLight = CreateLight("Fill", FillLightColor, fillDirection, _refUp);
		_rimLight = CreateLight("Rim", RimLightColor, rimDirection, _refUp);
	}

	private Light CreateLight(string label, Color color, Vector3 travelDirection, Vector3 up)
	{
		var go = new GameObject($"Finale Companion {label} Light");
		go.layer = _layer;
		go.transform.SetParent(_stageRoot.transform, false);
		if (travelDirection.sqrMagnitude < MinVectorLengthSq)
		{
			travelDirection = _forward;
		}
		go.transform.rotation = Quaternion.LookRotation(travelDirection.normalized, up);

		var light = go.AddComponent<Light>();
		light.type = LightType.Directional;
		light.color = color;
		light.intensity = 0f;
		light.shadows = LightShadows.None;
		light.shadowStrength = 0f;
		light.cullingMask = _layerBit;
		light.renderMode = LightRenderMode.ForcePixel;
		light.bounceIntensity = 0f;
		light.enabled = false;
		return light;
	}

	private void UpdateLighting(CosmicInflationController owner)
	{
		var key = 0f;
		var fill = 0f;
		var rim = 0f;

		// Collapsing (and any earlier state) deliberately leaves the original ambient
		// lighting alone. Inflating fades the contour fill in, and HotBigBang brings up
		// the warm key with the new universe's ignition.
		if (owner._state == CosmicInflationController.State.Inflating)
		{
			var stateTime = SanitizeTime(owner._stateChangeTime);
			var progress = Mathf.InverseLerp(stateTime, stateTime + InflationRampSeconds, Time.time);
			progress = Mathf.SmoothStep(0f, 1f, progress);
			fill = FillLightBaseIntensity * progress;
			rim = RimLightBaseIntensity * progress;
		}
		else if (owner._state == CosmicInflationController.State.HotBigBang)
		{
			var stateTime = SanitizeTime(owner._stateChangeTime);
			var igniteDelay = SanitizeDelay(owner._bigBangIgniteDelay);
			var igniteStart = stateTime + igniteDelay;
			var ignition = Mathf.InverseLerp(igniteStart, igniteStart + BigBangRampSeconds, Time.time);
			ignition = Mathf.SmoothStep(0f, 1f, ignition);
			var swell = Mathf.Clamp01((Time.time - (igniteStart + BigBangRampSeconds)) / BigBangSwellSeconds);
			key = KeyLightMaxIntensity * ignition * Mathf.Lerp(0.85f, 1f, swell);
			fill = Mathf.Lerp(FillLightBaseIntensity, FillLightMaxIntensity, ignition);
			rim = Mathf.Lerp(RimLightBaseIntensity, RimLightMaxIntensity, ignition);
		}

		SetLight(_keyLight, key);
		SetLight(_fillLight, fill);
		SetLight(_rimLight, rim);
	}

	private static float SanitizeTime(float value) =>
		float.IsNaN(value) || float.IsInfinity(value) ? Time.time : value;

	private static float SanitizeDelay(float value)
	{
		if (float.IsNaN(value) || float.IsInfinity(value) || value < 0f)
		{
			return 0f;
		}
		return Mathf.Min(value, MaxIgniteDelay);
	}

	private static void SetLight(Light light, float intensity)
	{
		if (light == null)
		{
			return;
		}
		light.intensity = intensity;
		var on = intensity > 0.0001f;
		if (light.enabled != on)
		{
			light.enabled = on;
		}
	}

	private void UpdateCompanions()
	{
		_activePlayers.Clear();
		var players = QSBPlayerManager.PlayerList;
		for (var i = 0; i < players.Count; i++)
		{
			var player = players[i];
			if (player == null || player.IsLocalPlayer)
			{
				continue;
			}
			var body = player.Body;
			if (body == null || !body.activeInHierarchy)
			{
				continue;
			}
			_activePlayers.Add(player);
		}
		_activePlayers.Sort(CompareByPlayerId);

		_staleIds.Clear();
		foreach (var pair in _companions)
		{
			var companion = pair.Value;
			if (companion == null || companion.Player == null || companion.Root == null || !IsActivePlayer(pair.Key))
			{
				_staleIds.Add(pair.Key);
			}
		}
		for (var i = 0; i < _staleIds.Count; i++)
		{
			RemoveCompanion(_staleIds[i]);
		}

		var time = Time.time;
		var anchor = _capturedCameraPos + (_localBody.position - _capturedPlayerPos);
		for (var index = 0; index < _activePlayers.Count; index++)
		{
			var player = _activePlayers[index];
			if (!_companions.TryGetValue(player.PlayerId, out var companion))
			{
				companion = CreateCompanion(player);
				if (companion == null)
				{
					continue;
				}
				_companions[player.PlayerId] = companion;
			}
			else if (!ReferenceEquals(companion.Player, player))
			{
				RemoveCompanion(player.PlayerId);
				companion = CreateCompanion(player);
				if (companion == null)
				{
					continue;
				}
				_companions[player.PlayerId] = companion;
			}

			EnforceSourceHidden(companion);
			PlaceCompanion(companion, index, anchor, time);
		}
	}

	private bool IsActivePlayer(uint playerId)
	{
		for (var i = 0; i < _activePlayers.Count; i++)
		{
			if (_activePlayers[i].PlayerId == playerId)
			{
				return true;
			}
		}
		return false;
	}

	private void RemoveCompanion(uint playerId)
	{
		if (!_companions.TryGetValue(playerId, out var companion))
		{
			return;
		}
		_companions.Remove(playerId);
		RestoreSourceRenderers(companion);
		if (companion.Root != null)
		{
			Destroy(companion.Root);
		}
	}

	private DisplayedCompanion CreateCompanion(PlayerInfo player)
	{
		if (player == null || _stageRoot == null)
		{
			return null;
		}
		var body = player.Body;
		if (body == null)
		{
			return null;
		}
		var source = body.transform.Find(TravellerPath);
		if (source == null)
		{
			return null;
		}

		var root = new GameObject($"Finale Companion {player.PlayerId}");
		root.layer = _layer;
		root.transform.SetParent(_stageRoot.transform, false);

		var model = BuildDisplayModel(source, root.transform);
		if (model == null)
		{
			Destroy(root);
			return null;
		}

		var companion = new DisplayedCompanion
		{
			Player = player,
			Root = root,
			HoverPeriod = Mathf.Lerp(HoverPeriodMin, HoverPeriodMax, Hash01(player.PlayerId, 1u)),
			Phase = Hash01(player.PlayerId, 2u) * Mathf.PI * 2f,
			TiltPhase = Hash01(player.PlayerId, 3u) * Mathf.PI * 2f
		};

		// Hide every original renderer owned by the remote body while the display is
		// active. Only rendering is suppressed; physics, network and voice stay intact.
		var renderers = body.GetComponentsInChildren<Renderer>(true);
		for (var i = 0; i < renderers.Length; i++)
		{
			var renderer = renderers[i];
			if (renderer == null)
			{
				continue;
			}
			companion.HiddenRenderers.Add(new HiddenRenderer(renderer, renderer.forceRenderingOff));
			renderer.forceRenderingOff = true;
		}

		return companion;
	}

	private static void EnforceSourceHidden(DisplayedCompanion companion)
	{
		var hidden = companion.HiddenRenderers;
		for (var i = 0; i < hidden.Count; i++)
		{
			var renderer = hidden[i].Renderer;
			if (renderer != null && !renderer.forceRenderingOff)
			{
				// QSB's own dithering/fade code also writes forceRenderingOff for invisible
				// players, so keep the originals suppressed for as long as the display exists.
				renderer.forceRenderingOff = true;
			}
		}
	}

	private static void RestoreSourceRenderers(DisplayedCompanion companion)
	{
		var hidden = companion.HiddenRenderers;
		if (hidden.Count == 0)
		{
			return;
		}

		var player = companion.Player;
		var stillInGame = player != null && QSBPlayerManager.PlayerList.Contains(player);
		for (var i = 0; i < hidden.Count; i++)
		{
			var renderer = hidden[i].Renderer;
			if (renderer == null)
			{
				continue;
			}

			// QSB's body dithering is the only writer of forceRenderingOff on remote crew and
			// mirrors IsInvisible, so while the player is still here use that logical state;
			// for a player who left, put back exactly what was there before we hid it.
			renderer.forceRenderingOff = stillInGame
				? player.IsInvisible
				: hidden[i].OriginallyForcedOff;
		}
		hidden.Clear();
	}

	private void PlaceCompanion(DisplayedCompanion companion, int index, Vector3 anchor, float time)
	{
		var root = companion.Root;
		if (root == null)
		{
			return;
		}

		// Alternating sides, three slots per side per row, later rows further forward and
		// shifted outwards by half a slot so rows interleave. No slot sits on the centre line.
		var leftSide = (index & 1) == 0;
		var rank = index >> 1;
		var row = rank / SlotsPerSidePerRow;
		var slot = rank % SlotsPerSidePerRow;
		var lateral = NearestLateral + slot * LateralSpacing + row * RowLateralStagger;
		if (leftSide)
		{
			lateral = -lateral;
		}
		var forwardOffset = FrontOffset + row * RowForwardSpacing;

		var hoverPhase = companion.Phase
			+ time * (Mathf.PI * 2f / Mathf.Max(0.01f, companion.HoverPeriod));
		var hover = Mathf.Sin(hoverPhase) * HoverAmplitude;
		var position = anchor
			+ _right * lateral
			+ _forward * forwardOffset
			+ _refUp * (_heightOffset + hover);

		var direction = _center - position;
		if (direction.sqrMagnitude < MinVectorLengthSq
			|| Vector3.Cross(direction, _refUp).sqrMagnitude < MinVectorLengthSq)
		{
			direction = _forward;
		}
		var rotation = Quaternion.LookRotation(direction.normalized, _refUp);

		var sway = Mathf.Sin(companion.TiltPhase
			+ time * (Mathf.PI * 2f / Mathf.Max(0.01f, companion.HoverPeriod * 0.8f))) * SwayDegrees;
		var nod = Mathf.Sin(companion.Phase * 0.6f
			+ time * (Mathf.PI * 2f / Mathf.Max(0.01f, companion.HoverPeriod * 1.3f))) * NodDegrees;
		rotation *= Quaternion.AngleAxis(sway, Vector3.forward);
		rotation *= Quaternion.AngleAxis(nod, Vector3.right);

		root.transform.SetPositionAndRotation(position, rotation);
	}

	private GameObject BuildDisplayModel(Transform source, Transform parent)
	{
		if (source == null || parent == null)
		{
			return null;
		}

		// Keep the traveller's local placement inside its body so the display root can
		// simply stand in for the remote body origin.
		var localPosition = source.localPosition;
		var localRotation = source.localRotation;
		var localScale = source.localScale;

		var model = source.gameObject.InstantiateInactive();
		if (model == null)
		{
			return null;
		}

		model.transform.SetParent(parent, false);
		model.transform.localPosition = localPosition;
		model.transform.localRotation = localRotation;
		model.transform.localScale = localScale;

		// Read the cloned HelmetAnimator references while the component still exists.
		// The copy is inactive, so changing child active states has no callback side effects.
		var helmetAnimator = model.GetComponent<HelmetAnimator>();
		Transform fakeHelmet = null;
		Transform fakeHead = null;
		Transform suitGroup = null;
		if (helmetAnimator != null)
		{
			if (IsProperChild(helmetAnimator.FakeHelmet, model.transform))
			{
				fakeHelmet = helmetAnimator.FakeHelmet;
			}
			if (IsProperChild(helmetAnimator.FakeHead, model.transform))
			{
				fakeHead = helmetAnimator.FakeHead;
			}
			if (helmetAnimator.SuitGroup != null)
			{
				var group = helmetAnimator.SuitGroup.transform;
				if (IsProperChild(group, model.transform))
				{
					suitGroup = group;
				}
			}
		}

		var unsuitedGroup = FindUnsuitedGroup(model.transform, suitGroup, fakeHelmet, fakeHead);
		if (suitGroup == null)
		{
			suitGroup = FindSuitedGroup(model.transform, unsuitedGroup, fakeHelmet, fakeHead);
		}

		// Always show the suited body with its helmet; never the unsuited or bare-head mesh.
		if (suitGroup != null)
		{
			suitGroup.gameObject.SetActive(true);
		}
		if (unsuitedGroup != null && unsuitedGroup != suitGroup)
		{
			unsuitedGroup.gameObject.SetActive(false);
		}
		if (fakeHelmet != null)
		{
			fakeHelmet.gameObject.SetActive(true);
		}
		if (fakeHead != null)
		{
			fakeHead.gameObject.SetActive(false);
		}

		// Do not bring instruments or other held props along.
		var carryTool = model.transform.Find(ItemCarryToolPath);
		if (carryTool != null)
		{
			carryTool.gameObject.SetActive(false);
			Destroy(carryTool.gameObject);
		}

		// The copy is local-only and must render even when its source player is invisible.
		// Reset the dither fade on the copy itself; shared materials/textures stay untouched.
		var block = new MaterialPropertyBlock();
		var renderers = model.GetComponentsInChildren<Renderer>(true);
		for (var i = 0; i < renderers.Length; i++)
		{
			var renderer = renderers[i];
			if (renderer == null)
			{
				continue;
			}
			renderer.forceRenderingOff = false;
			renderer.enabled = true;
			renderer.shadowCastingMode = ShadowCastingMode.Off;
			renderer.receiveShadows = false;
			block.Clear();
			renderer.GetPropertyBlock(block);
			block.SetFloat(DitherFadeId, 0f);
			renderer.SetPropertyBlock(block);
		}

		var transforms = model.GetComponentsInChildren<Transform>(true);
		for (var i = 0; i < transforms.Length; i++)
		{
			var child = transforms[i];
			if (child != null)
			{
				child.gameObject.layer = _layer;
			}
		}

		// Keep only Transform, Animator, Renderer and MeshFilter. Everything else is
		// disabled and destroyed while the copy is still inactive. That removes every
		// non-Animator MonoBehaviour (network, interaction, helmet, dithering, physics
		// detectors, ...) plus native Rigidbody/Collider/Camera/Light/Audio components.
		var components = model.GetComponentsInChildren<Component>(true);
		for (var i = 0; i < components.Length; i++)
		{
			var component = components[i];
			if (component == null)
			{
				continue;
			}
			if (component is Transform
				|| component is Animator
				|| component is Renderer
				|| component is MeshFilter)
			{
				continue;
			}

			if (component is Behaviour behaviour)
			{
				behaviour.enabled = false;
			}
			else if (component is Collider collider)
			{
				collider.enabled = false;
			}
			else if (component is Collider2D collider2D)
			{
				collider2D.enabled = false;
			}
			else if (component is Rigidbody rigidbody)
			{
				rigidbody.isKinematic = true;
				rigidbody.useGravity = false;
				rigidbody.detectCollisions = false;
			}
			else if (component is Rigidbody2D rigidbody2D)
			{
				rigidbody2D.isKinematic = true;
				rigidbody2D.simulated = false;
			}
			Destroy(component);
		}

		// Activate only after every dangerous/gameplay component is gone, then set the
		// visible Animator to a neutral grounded idle.
		model.SetActive(true);
		ConfigureIdleAnimator(model);
		return model;
	}

	private static void ConfigureIdleAnimator(GameObject model)
	{
		var animators = model.GetComponentsInChildren<Animator>(true);
		for (var i = 0; i < animators.Length; i++)
		{
			var animator = animators[i];
			if (animator == null)
			{
				continue;
			}
			animator.enabled = true;
			animator.speed = 1f;
			animator.applyRootMotion = false;
			if (animator.runtimeAnimatorController == null)
			{
				continue;
			}
			animator.SetBool("Grounded", true);
			animator.SetBool("InZeroG", false);
			animator.SetBool("UsingJetpack", false);
			animator.SetFloat("RunSpeedX", 0f);
			animator.SetFloat("RunSpeedY", 0f);
			animator.SetFloat("TurnSpeed", 0f);
			animator.SetFloat("FreefallSpeed", 0f);
		}
	}

	private static Transform FindUnsuitedGroup(
		Transform model,
		Transform suited,
		Transform fakeHelmet,
		Transform fakeHead)
	{
		for (var i = 0; i < model.childCount; i++)
		{
			var child = model.GetChild(i);
			if (child == suited || child == fakeHelmet || child == fakeHead)
			{
				continue;
			}
			if (child.name.IndexOf("noSuit", System.StringComparison.OrdinalIgnoreCase) >= 0)
			{
				return child;
			}
		}

		// AnimationSync/PlayerAnimController layout: child 0 is the unsuited body and
		// child 1 is the suited body.
		if (model.childCount > 0)
		{
			var first = model.GetChild(0);
			if (first != suited && first != fakeHelmet && first != fakeHead)
			{
				return first;
			}
		}
		return null;
	}

	private static Transform FindSuitedGroup(
		Transform model,
		Transform unsuited,
		Transform fakeHelmet,
		Transform fakeHead)
	{
		for (var i = 0; i < model.childCount; i++)
		{
			var child = model.GetChild(i);
			if (child == unsuited || child == fakeHelmet || child == fakeHead)
			{
				continue;
			}
			if (child.name.IndexOf("noSuit", System.StringComparison.OrdinalIgnoreCase) < 0)
			{
				return child;
			}
		}
		if (model.childCount > 1)
		{
			var second = model.GetChild(1);
			if (second != unsuited && second != fakeHelmet && second != fakeHead)
			{
				return second;
			}
		}
		return null;
	}

	private static bool IsProperChild(Transform candidate, Transform root) =>
		candidate != null && candidate != root && candidate.IsChildOf(root);

	private static float Hash01(uint id, uint salt)
	{
		unchecked
		{
			var value = id * 747796405u + salt * 2891336453u + 1u;
			value ^= value >> 16;
			value *= 0x7feb352du;
			value ^= value >> 15;
			value *= 0x846ca68bu;
			value ^= value >> 16;
			return (value & 0xFFFFFFu) / 16777216f;
		}
	}
}
