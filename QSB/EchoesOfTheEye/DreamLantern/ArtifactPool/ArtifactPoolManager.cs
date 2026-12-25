using OWML.Common;
using QSB.ServerSettings;
using QSB.Utility;
using QSB.Utility.Deterministic;
using QSB.WorldSync;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace QSB.EchoesOfTheEye.DreamLantern.ArtifactPool;

/// <summary>
/// creates and cleans up the hidden artifact copies used by the "repeatable artifacts" host setting.
/// the world object list is fixed at scene load and hash checked, so the copies have to be spawned
/// unconditionally and identically on every machine - the setting only decides whether they are shown
/// (see <see cref="ArtifactPoolTicker"/>).
/// </summary>
public static class ArtifactPoolManager
{
	/// <summary>
	/// extra copies per artifact spot (original + 4 = up to 5 in stock). deliberately not a user setting.
	/// </summary>
	public const int CopiesPerSpot = 4;

	/// <summary>
	/// host setting: the host decides and every client follows. the copies themselves are always
	/// spawned (their ids are part of the world object hash), this only decides whether they are used.
	/// </summary>
	public static bool Enabled => QSBCore.IsHost ? QSBCore.ExtraArtifacts : ServerSettingsManager.ServerExtraArtifacts;

	public static readonly List<ArtifactGroup> Groups = new();

	private static GameObject _tickerObject;

	public static void SpawnCopies()
	{
		// in case a previous build was not unbuilt (reconnect while already in the scene)
		UnspawnCopies();

		var sources = QSBWorldSync.GetUnityObjects<DreamLanternItem>()
			.Where(x => x._lanternType == DreamLanternType.Functioning)
			.Where(x => x.GetComponent<QSBArtifactPoolCopy>() == null)
			.SortDeterministic()
			.ToList();

		if (sources.Count == 0)
		{
			return;
		}

		_tickerObject = new GameObject("QSBArtifactPoolTicker");
		_tickerObject.AddComponent<ArtifactPoolTicker>();

		foreach (var source in sources)
		{
			Groups.Add(ArtifactGroup.Create(source, CopiesPerSpot));
		}

		DebugLog.DebugWrite($"Artifact pool: {Groups.Count} spots, {Groups.Count * CopiesPerSpot} hidden copies.", MessageType.Info);
	}

	public static void UnspawnCopies()
	{
		foreach (var group in Groups)
		{
			group.DestroyCopies();
		}

		Groups.Clear();

		if (_tickerObject)
		{
			Object.Destroy(_tickerObject);
			_tickerObject = null;
		}
	}
}
