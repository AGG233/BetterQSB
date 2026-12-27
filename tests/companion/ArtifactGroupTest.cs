using System;
using System.Collections.Generic;
using System.Linq;
using QSB.EchoesOfTheEye.DreamLantern.ArtifactPool;
using UnityEngine;

static class ArtifactGroupTest
{
	static void Main()
	{
		foreach (var initial in new[] { 0f, 0.5f, 1f })
		{
			var source = new GameObject("Artifact");
			source.lantern.Awake();
			source.lantern.Animate(initial);
			var before = source.lantern.Pose();
			var group = ArtifactGroup.Create(source.item, 4);
			if (group.Members.Length != 5 || group.Members[0] != source.item || !before.SequenceEqual(source.lantern.Pose()))
				throw new Exception("Cloning changed the original artifact");

			var reference = new DreamLanternController();
			reference.Awake();
			foreach (var item in group.Members.Skip(1))
			{
				var copy = item.GetLanternController();
				if (copy == null || item.visible)
					throw new Exception("Copy should be initialized and hidden: " + item.name);
				if (!copy.Pose().SequenceEqual(reference.Pose()))
					throw new Exception($"Incorrect initial pose on {item.name}: {string.Join(", ", copy.Pose())} expected {string.Join(", ", reference.Pose())}");

				foreach (var amount in new[] { 0.5f, 1f, 0f })
				{
					copy.Animate(amount);
					reference.Animate(amount);
					if (!copy.Pose().SequenceEqual(reference.Pose()))
						throw new Exception($"Incorrect pose on {item.name} at {amount}");
				}
			}
			Console.WriteLine($"PASS four artifact copies preserve focus and hood motion from source pose {initial}");
		}
	}
}

// Model the animated axis of each part. Awake caches the current transforms
// before applying the unfocused, uncovered pose, including on cloned items.
public class DreamLanternController
{
	public Transform[] _focuserPetals = { new() { localEulerAngles = 12 }, new() { localEulerAngles = 83 } };
	public Transform[] _concealerRoots = { new() { localScale = 2 }, new() { localScale = 3 } };
	public Transform[] _concealerCovers = { new() { localPosition = 5 }, new() { localPosition = -4 } };
	public float[] _focuserPetalsBaseEulerAngles, _concealerRootsBaseScale, _concealerCoversStartPos;

	public void Awake()
	{
		if (_focuserPetalsBaseEulerAngles != null) return;
		_focuserPetalsBaseEulerAngles = _focuserPetals.Select(p => p.localEulerAngles).ToArray();
		_concealerRootsBaseScale = _concealerRoots.Select(p => p.localScale).ToArray();
		_concealerCoversStartPos = _concealerCovers.Select(p => p.localPosition).ToArray();
		Animate(0);
	}

	public void Animate(float amount)
	{
		for (var i = 0; i < 2; i++)
		{
			_focuserPetals[i].localEulerAngles = _focuserPetalsBaseEulerAngles[i] + 90 * (1 - amount);
			_concealerRoots[i].localScale = _concealerRootsBaseScale[i] * (0.5f + 0.5f * amount);
			_concealerCovers[i].localPosition = _concealerCoversStartPos[i] * amount;
		}
	}

	public float[] Pose() => _focuserPetals.Select(p => p.localEulerAngles)
		.Concat(_concealerRoots.Select(p => p.localScale))
		.Concat(_concealerCovers.Select(p => p.localPosition)).ToArray();
}

public class DreamLanternItem : MonoBehaviour
{
	public bool visible = true;
	public DreamLanternController GetLanternController() =>
		gameObject.lantern._focuserPetalsBaseEulerAngles == null ? null : gameObject.lantern;
	public void SetVisible(bool value) => visible = value;
	public void SetColliderActivation(bool value) { }
	public void EnableInteraction(bool value) { }
	public bool TryGetWorldObject<T>(out T item) { item = default; return false; }
}

namespace UnityEngine
{
	public class Object
	{
		public static void Destroy(GameObject obj) { }
		public static GameObject Instantiate(GameObject source, Transform parent)
		{
			var copy = new GameObject(source.name);
			var original = source.lantern;
			copy.lantern._focuserPetals = original._focuserPetals.Select(t => t.Clone()).ToArray();
			copy.lantern._concealerRoots = original._concealerRoots.Select(t => t.Clone()).ToArray();
			copy.lantern._concealerCovers = original._concealerCovers.Select(t => t.Clone()).ToArray();
			if (parent.gameObject.active) copy.lantern.Awake();
			else parent.gameObject.pending.Add(copy.lantern);
			return copy;
		}
	}

	public class GameObject
	{
		public string name;
		public Transform transform;
		internal DreamLanternItem item;
		internal DreamLanternController lantern = new();
		internal List<DreamLanternController> pending = new();
		internal bool active = true;
		public GameObject(string name)
		{
			this.name = name;
			transform = new() { gameObject = this };
			item = new() { gameObject = this };
		}
		public void SetActive(bool value)
		{
			active = value;
			if (value) foreach (var child in pending) child.Awake();
		}
		public void AddComponent<T>() { }
		public T GetComponent<T>() => typeof(T) == typeof(DreamLanternItem) ? (T)(object)item : (T)(object)lantern;
	}

	public class MonoBehaviour
	{
		public GameObject gameObject;
		public Transform transform => gameObject.transform;
		public string name => gameObject.name;
	}
	public class Transform
	{
		public GameObject gameObject;
		public Transform parent;
		public float localScale, localPosition, localEulerAngles, localRotation, position;
		public Transform Clone() => (Transform)MemberwiseClone();
		public void SetParent(Transform target, bool world) => parent = target;
		public float InverseTransformPoint(float p) => p;
	}
	public struct Vector3
	{
		public const float zero = 0, one = 1;
		public static implicit operator Vector3(float value) => default;
		public static float Distance(Vector3 a, Vector3 b) => 0;
	}
	public static class Quaternion { public const float identity = 0; }
}

namespace QSB.WorldSync { static class QSBWorldSync { public static bool AllObjectsReady => false; } }
namespace QSB.ItemSync { enum ItemStateType { OnGround } }
namespace QSB.EchoesOfTheEye.DreamLantern.WorldObjects
{
	class QSBDreamLanternItem
	{
		public (ItemSync.ItemStateType State, bool HasBeenInteractedWith) ItemState => default;
	}
}
