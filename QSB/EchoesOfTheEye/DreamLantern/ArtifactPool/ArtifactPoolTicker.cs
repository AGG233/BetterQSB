using QSB.WorldSync;
using UnityEngine;

namespace QSB.EchoesOfTheEye.DreamLantern.ArtifactPool;

/// <summary>
/// keeps every artifact spot showing exactly one artifact.
/// the state it reacts to is already synced, so every machine computes the same result.
/// </summary>
public class ArtifactPoolTicker : MonoBehaviour
{
	private void LateUpdate()
	{
		if (!QSBWorldSync.AllObjectsReady)
		{
			return;
		}

		var enabled = ArtifactPoolManager.Enabled;
		foreach (var group in ArtifactPoolManager.Groups)
		{
			group.UpdateVisibility(enabled);
		}
	}
}
