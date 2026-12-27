using QSB.Player;
using System.Collections.Generic;
using UnityEngine;
#pragma warning disable CS0162 // The performance switch is a compile-time constant.

namespace QSB.TriggerSync.WorldObjects;

// Reference the scene's visual meshes only. The quantum pickups, their
// colliders, materials and interaction behaviours stay in their original scene.
internal sealed class BorrowedInstruments
{
	private readonly Dictionary<SignalName, MeshFilter> _sources = new();
	private readonly Dictionary<uint, Transform> _props = new();
	private readonly Dictionary<uint, float> _pulses = new();

	internal void Pulse(uint id)
	{
		if (!QSBInflationTrigger.EnablePlayerPerformance) return;
		_pulses[id] = Time.unscaledTime;
	}

	internal void Reset()
	{
		foreach (var prop in _props.Values)
			if (prop != null) Object.Destroy(prop.gameObject);
		_props.Clear();
		_pulses.Clear();
	}

	internal void Discover()
	{
		if (!QSBInflationTrigger.EnablePlayerPerformance) return;
		foreach (var filter in Resources.FindObjectsOfTypeAll<MeshFilter>())
		{
			if (!filter.gameObject.scene.isLoaded || filter.sharedMesh == null) continue;
			var signal = filter.name switch
			{
				"Props_HEA_RiebeckBanjo" => SignalName.Traveler_Riebeck,
				"Props_HEA_Flute" => SignalName.Traveler_Gabbro,
				"Props_HEA_FeldsparHarmonica" => SignalName.Traveler_Feldspar,
				"Props_HEA_Drums" => SignalName.Traveler_Chert,
				"Props_NOM_Staff_Geo_Unlocked" => SignalName.Traveler_Nomai,
				"Ghostbird_Instrument_geo" => SignalName.Traveler_Prisoner,
				_ => SignalName.Default
			};
			if (signal != SignalName.Default && filter.GetComponent<MeshRenderer>() != null)
				_sources[signal] = filter;
		}
	}

	internal void Show(PlayerInfo p, SignalName signal, bool playing)
	{
		if (!QSBInflationTrigger.EnablePlayerPerformance) return;
		var id = p.PlayerId;
		var local = p.IsLocalPlayer;
		var parent = local ? Locator.GetPlayerCamera()?.transform : p.Body != null ? p.Body.transform : null;
		if (parent == null) return;
		if (_props.TryGetValue(id, out var prop) && prop != null &&
			(prop.parent != parent || prop.name != signal.ToString() || signal == SignalName.Default))
		{
			Object.Destroy(prop.gameObject);
			_props.Remove(id);
			prop = null;
		}
		if (signal == SignalName.Default) return;
		var pulse = _pulses.TryGetValue(id, out var at) ? Mathf.Clamp01(1 - (Time.unscaledTime - at) * 5f) : 0;
		if (!local && p.AnimationSync?.VisibleAnimator != null && playing)
			Pose(p.AnimationSync.VisibleAnimator, signal, pulse);
		if (!_sources.TryGetValue(signal, out var source) || source == null) return;
		if (prop == null)
		{
			prop = new GameObject(signal.ToString()).transform;
			prop.SetParent(parent, false);
			var mesh = source.sharedMesh;
			var visual = new GameObject("Instrument", typeof(MeshFilter), typeof(MeshRenderer));
			visual.transform.SetParent(prop, false);
			visual.GetComponent<MeshFilter>().sharedMesh = mesh;
			visual.GetComponent<MeshRenderer>().sharedMaterials = source.GetComponent<MeshRenderer>().sharedMaterials;
			var size = signal == SignalName.Traveler_Feldspar ? .22f : signal == SignalName.Traveler_Nomai ? .95f : .6f;
			var scale = size / Mathf.Max(.01f, mesh.bounds.size.magnitude);
			visual.transform.localScale = Vector3.one * scale;
			visual.transform.localPosition = -mesh.bounds.center * scale;
			_props[id] = prop;
		}
		prop.gameObject.SetActive(local || p.Visible);
		prop.localPosition = local ? new Vector3(.25f, -.34f + pulse * .035f, .59f)
			: new Vector3(.14f, playing ? .24f + pulse * .04f : -.06f, .45f);
		prop.localRotation = Quaternion.Euler(16, -15, -12 + pulse * 7);
	}

	private static void Pose(Animator animator, SignalName signal, float pulse)
	{
		if (!animator.isHuman || !animator.isActiveAndEnabled) return;
		var head = animator.GetBoneTransform(HumanBodyBones.Head);
		if (head == null) return;
		var face = signal is SignalName.Traveler_Esker or SignalName.Traveler_Feldspar or SignalName.Traveler_Gabbro;
		var target = head.position + head.forward * (face ? .29f : .45f) - head.up * (face ? .14f : .38f);
		for (var side = -1; side <= 1; side += 2)
		{
			var arm = animator.GetBoneTransform(side < 0 ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
			var elbow = animator.GetBoneTransform(side < 0 ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
			var hand = animator.GetBoneTransform(side < 0 ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
			if (arm == null || elbow == null || hand == null) continue;
			var goal = target + head.right * side * (face ? .075f : .17f) + head.up * pulse * .045f;
			arm.rotation = Quaternion.FromToRotation(elbow.position - arm.position, goal - arm.position - head.up * .25f) * arm.rotation;
			elbow.rotation = Quaternion.FromToRotation(hand.position - elbow.position, goal - elbow.position) * elbow.rotation;
		}
	}
}
