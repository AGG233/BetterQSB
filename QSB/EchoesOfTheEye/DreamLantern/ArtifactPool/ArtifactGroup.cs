using QSB.EchoesOfTheEye.DreamLantern.WorldObjects;
using QSB.ItemSync;
using QSB.WorldSync;
using UnityEngine;

namespace QSB.EchoesOfTheEye.DreamLantern.ArtifactPool;

/// <summary>
/// one artifact spot: the original artifact plus a few hidden copies that get revealed one by one,
/// so the spot always keeps exactly one artifact available for players to take.
/// </summary>
public class ArtifactGroup
{
	/// how far from its original spot an artifact may be and still count as "still there"
	private const float HomeTolerance = 0.5f;

	public DreamLanternItem[] Members;
	public Transform Container;
	public Transform HomeParent;
	public Vector3 HomeLocalPosition;

	private QSBDreamLanternItem[] _items;
	private bool[] _shown;
	private bool[] _taken;

	public static ArtifactGroup Create(DreamLanternItem source, int copies)
	{
		var parent = source.transform.parent;

		// the container sits where the source is, so a copy at local zero overlaps the original exactly
		var container = new GameObject($"QSBArtifactCopies_{source.name}");
		// Delay Awake until each controller can sample the unanimated pose.
		container.SetActive(false);
		container.transform.SetParent(parent, false);
		container.transform.localPosition = source.transform.localPosition;
		container.transform.localRotation = source.transform.localRotation;
		container.transform.localScale = Vector3.one;

		var members = new DreamLanternItem[copies + 1];
		members[0] = source;
		var sourceController = source.GetLanternController();

		for (var i = 0; i < copies; i++)
		{
			var copy = Object.Instantiate(source.gameObject, container.transform);
			copy.name = $"QSBArtifactCopy_{i}";
			copy.AddComponent<QSBArtifactPoolCopy>();
			copy.transform.localPosition = Vector3.zero;
			copy.transform.localRotation = Quaternion.identity;
			copy.transform.localScale = source.transform.localScale;

			// An inactive source that hasn't run Awake yet already has its original pose.
			if (sourceController != null && sourceController._focuserPetalsBaseEulerAngles != null)
			{
				RestorePose(sourceController, copy.GetComponent<DreamLanternController>());
			}

			members[i + 1] = copy.GetComponent<DreamLanternItem>();
		}

		container.SetActive(true);
		for (var i = 1; i < members.Length; i++)
		{
			var copyItem = members[i];
			copyItem.SetVisible(false);
			copyItem.SetColliderActivation(false);
			copyItem.EnableInteraction(false);
		}

		var group = new ArtifactGroup
		{
			Members = members,
			Container = container.transform,
			HomeParent = parent,
			HomeLocalPosition = source.transform.localPosition,
			_items = new QSBDreamLanternItem[members.Length],
			_shown = new bool[members.Length],
			_taken = new bool[members.Length]
		};

		// index 0 (the original) starts out visible, every copy starts out hidden
		group._shown[0] = true;

		return group;
	}

	// Instantiate copies the current transforms. Awake would otherwise apply the
	// unfocused petal rotation and open hood scale a second time.
	private static void RestorePose(DreamLanternController source, DreamLanternController copy)
	{
		for (var i = 0; i < copy._focuserPetals.Length; i++)
		{
			copy._focuserPetals[i].localEulerAngles = source._focuserPetalsBaseEulerAngles[i];
		}

		for (var i = 0; i < copy._concealerRoots.Length; i++)
		{
			copy._concealerRoots[i].localScale = source._concealerRootsBaseScale[i];
		}

		for (var i = 0; i < copy._concealerCovers.Length; i++)
		{
			copy._concealerCovers[i].localPosition = source._concealerCoversStartPos[i];
		}
	}

	/// <summary>
	/// still at the spot it started at? (measured in the home parent's space, so the rotating
	/// Stranger underneath us does not count as "moved")
	/// </summary>
	private bool IsAtHome(DreamLanternItem item)
		=> Vector3.Distance(HomeParent.InverseTransformPoint(item.transform.position), HomeLocalPosition) < HomeTolerance;

	/// <summary>
	/// index of the member that is currently on offer here: the lowest indexed one that is lying on
	/// the ground at its original spot.
	/// </summary>
	private int GetAvailableIndex()
	{
		for (var i = 0; i < Members.Length; i++)
		{
			if (_items[i].ItemState.State != ItemStateType.OnGround)
			{
				continue;
			}

			if (!IsAtHome(Members[i]))
			{
				continue;
			}

			return i;
		}

		return -1;
	}

	public void UpdateVisibility(bool enabled)
	{
		if (!EnsureItems())
		{
			return;
		}

		var available = enabled ? GetAvailableIndex() : -1;

		for (var i = 0; i < Members.Length; i++)
		{
			var state = _items[i].ItemState.State;

			// a member a player has handled is a real artifact from then on - remembering that stops the spot
			// from hiding an artifact someone put back down where they took it
			if (_items[i].ItemState.HasBeenInteractedWith || state != ItemStateType.OnGround)
			{
				_taken[i] = true;
			}

			// untouched copies are only shown while they are the one on offer; handled ones are always shown
			var show = i == 0 || _taken[i] || (enabled && (i == available || !IsAtHome(Members[i])));
			SetShown(i, show, _taken[i]);
		}
	}

	private void SetShown(int index, bool show, bool taken)
	{
		var changed = _shown[index] != show;
		_shown[index] = show;

		// only our own hidden stock copies are managed here - a copy a player has handled keeps whatever
		// colliders and interaction state the item sync gave it
		if (taken)
		{
			if (changed)
			{
				Members[index].SetVisible(show);
			}

			return;
		}

		if (!show)
		{
			// The game's item LOD calls SetVisible again when sectors or the map change,
			// which can re-show a hidden stock copy. Re-apply the hidden state every tick
			// instead of trusting our cached flag to match the renderer state.
			Members[index].SetVisible(false);
			Members[index].SetColliderActivation(false);
			Members[index].EnableInteraction(false);
			return;
		}

		if (changed)
		{
			Members[index].SetVisible(true);
			Members[index].SetColliderActivation(true);
			Members[index].EnableInteraction(true);
		}
	}

	public void DestroyCopies()
	{
		// Copies can be picked up and reparented to the player or dropped elsewhere, so
		// the container hierarchy is not authoritative. Track every member explicitly.
		for (var i = 1; i < Members.Length; i++)
		{
			var copy = Members[i];
			if (copy == null)
			{
				continue;
			}

			copy.gameObject.SetActive(false);
			Object.Destroy(copy.gameObject);
		}

		if (Container != null)
		{
			Container.gameObject.SetActive(false);
			Object.Destroy(Container.gameObject);
		}
	}

	/// <summary>
	/// the world objects are created by DreamLanternManager after us, so grab them lazily
	/// </summary>
	private bool EnsureItems()
	{
		if (!QSBWorldSync.AllObjectsReady)
		{
			return false;
		}

		for (var i = 0; i < Members.Length; i++)
		{
			if (_items[i] != null)
			{
				continue;
			}

			if (!Members[i].TryGetWorldObject<QSBDreamLanternItem>(out _items[i]))
			{
				return false;
			}
		}

		return true;
	}
}

/// <summary>
/// marks an artifact copied by the pool so a later rebuild never mistakes it for a new source.
/// </summary>
public class QSBArtifactPoolCopy : MonoBehaviour
{
}
