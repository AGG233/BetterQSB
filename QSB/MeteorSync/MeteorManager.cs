using Cysharp.Threading.Tasks;
using QSB.MeteorSync.WorldObjects;
using QSB.WorldSync;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace QSB.MeteorSync;

public class MeteorManager : WorldObjectManager
{
	public override WorldObjectScene WorldObjectScene => WorldObjectScene.SolarSystem;

	public static WhiteHoleVolume WhiteHoleVolume;
	public static OWRigidbody BrittleHollowBody;

	private static readonly List<QSBFragment> DetachedFragments = new();

	public override async UniTask BuildWorldObjects(OWScene scene, CancellationToken ct)
	{
		// wait for all late initializers (which includes meteor launchers) to finish
		await UniTask.WaitUntil(() => LateInitializerManager.isDoneInitializing, cancellationToken: ct);

		// NH can make multiple so ensure its the stock whitehole 
		var astroObjects = QSBWorldSync.GetUnityObjects<AstroObject>().ToList();
		var whiteHole = astroObjects.FirstOrDefault(x => x.GetAstroObjectName() == AstroObject.Name.WhiteHole);
		WhiteHoleVolume = whiteHole?.GetComponentInChildren<WhiteHoleVolume>();
		var brittleHollow = astroObjects.FirstOrDefault(x => x.GetAstroObjectName() == AstroObject.Name.BrittleHollow);
		BrittleHollowBody = brittleHollow?.GetOWRigidbody();
		DetachedFragments.Clear();

		QSBWorldSync.Init<QSBFragment, FragmentIntegrity>();
		QSBWorldSync.Init<QSBMeteorLauncher, MeteorLauncher>();
		QSBWorldSync.Init<QSBMeteor, MeteorController>();
	}

	public override void UnbuildWorldObjects()
	{
		DetachedFragments.Clear();
		BrittleHollowBody = null;
		WhiteHoleVolume = null;
	}

	private void Update()
	{
		if (!QSBCore.IsHost || !QSBWorldSync.AllObjectsReady)
		{
			return;
		}

		for (var i = DetachedFragments.Count - 1; i >= 0; i--)
		{
			DetachedFragments[i]?.TickTransformSync();
		}
	}

	public static void RegisterDetachedFragment(QSBFragment fragment)
	{
		if (fragment != null && !DetachedFragments.Contains(fragment))
		{
			DetachedFragments.Add(fragment);
		}
	}

	public static void UnregisterDetachedFragment(QSBFragment fragment) =>
		DetachedFragments.Remove(fragment);

	public static void NotifyFragmentChanged(OWRigidbody body)
	{
		if (!QSBCore.IsHost || !QSBWorldSync.AllObjectsReady || body == null || !body.CompareTag("DetachedFragment"))
		{
			return;
		}

		var integrity = body.GetComponentInChildren<DetachableFragment>()?._fragmentIntegrity;
		if (integrity != null && integrity.TryGetWorldObject<QSBFragment>(out var qsbFragment))
		{
			qsbFragment.SendTransformState();
		}
	}
}
