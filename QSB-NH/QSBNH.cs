using System.Reflection;
using Mirror;
using NewHorizons;
using NewHorizons.Builder.ShipLog;
using NewHorizons.Components.Orbital;
using OWML.Common;
using QSB;
using QSB.HUD;
using QSB.HUD.Messages;
using QSB.Messaging;
using QSB.Utility;
using UnityEngine;
using UnityEngine.UI;

namespace QSBNH
{
    public class QSBNH : MonoBehaviour
    {
	    public static QSBNH Instance;

	    public INewHorizons NewHorizonsAPI;

		private void Start()
	    {
			Instance = this;
			DebugLog.DebugWrite($"Start of QSB-NH compatibility code.", MessageType.Success);
			NewHorizonsAPI = QSBCore.Helper.Interaction.TryGetModApi<INewHorizons>("xen.NewHorizons");

			GlobalMessenger.AddListener(OWEvents.WakeUp, OnWakeUp);
		}

		private void OnDestroy()
		{
			GlobalMessenger.RemoveListener(OWEvents.WakeUp, OnWakeUp);
		}

		private void OnWakeUp()
		{
			if (!QSBCore.IsInMultiplayer)
			{
				return;
			}

			// Allow time for MultiplayerHUDManager.OnWakeUp to run
			Delay.RunNextFrame(() =>
			{
				if (!QSBCore.IsInMultiplayer)
				{
					return;
				}

				if (NewHorizons.Main.Instance == null || MultiplayerHUDManager.Instance == null)
				{
					return;
				}

				if (!NewHorizons.Main.BodyDict.TryGetValue(NewHorizons.Main.Instance.CurrentStarSystem, out var currentPlanets) || currentPlanets == null)
				{
					return;
				}

				var astroObjectToShipLog = typeof(MapModeBuilder)
					.GetField("_astroObjectToShipLog", BindingFlags.Static | BindingFlags.NonPublic)
					?.GetValue(null) as Dictionary<GameObject, ShipLogAstroObject>;

				var triggers = new List<PlanetTrigger>();

				foreach (var planet in currentPlanets)
				{
					if (planet.Object == null)
					{
						continue;
					}

					var nhAstro = planet.Object.GetComponent<NHAstroObject>();
					if (nhAstro == null)
					{
						continue;
					}

					if (planet.Config?.ShipLog == null)
					{
						continue;
					}

					if (astroObjectToShipLog == null || !astroObjectToShipLog.TryGetValue(planet.Object, out var shipLogAstroObject) || shipLogAstroObject == null)
					{
						continue;
					}

					var astroObjName = nhAstro.isVanilla
						? Enum.GetName(typeof(AstroObject.Name), nhAstro.GetAstroObjectName())
						: planet.Config.name;

					var sprite = shipLogAstroObject._imageObj != null ? shipLogAstroObject._imageObj.GetComponent<Image>()?.sprite : null;
					if (sprite != null && MultiplayerHUDManager.Instance.PlanetToSprite != null && !string.IsNullOrEmpty(astroObjName))
					{
						MultiplayerHUDManager.Instance.PlanetToSprite[astroObjName] = sprite;
					}

					if (!nhAstro.isVanilla)
					{
						var rootSector = nhAstro.GetRootSector();
						if (rootSector != null)
						{
							triggers.Add(MultiplayerHUDManager.CreateTrigger(rootSector.gameObject, astroObjName));
						}
					}
				}

				foreach (var trigger in triggers)
				{
					if (trigger?._sector == null || !trigger._sector.ContainsOccupant(DynamicOccupant.Player))
					{
						continue;
					}

					MultiplayerHUDManager.HUDIconStack.Push(trigger.PlanetID);
					new PlanetMessage(trigger.PlanetID).Send();
					break;
				}
			});
		}

		public static string HashToMod(int hash)
		{
			foreach (var mod in NewHorizons.Main.MountedAddons)
			{
				var name = mod.ModHelper.Manifest.UniqueName;
				if (name.GetStableHashCode() == hash)
				{
					return name;
				}
			}

			return null;
		}

		public static int[] HashAddonsForSystem(string system)
		{
			if (system != null && NewHorizons.Main.BodyDict.TryGetValue(system, out var bodies))
			{
				var addonHashes = bodies
					.Where(x => x.Mod.ModHelper.Manifest.UniqueName != "xen.NewHorizons")
					.Select(x => x.Mod.ModHelper.Manifest.UniqueName.GetStableHashCode())
					.Distinct();

				var nhPlanetHashes = bodies
					.Where(x => x.Mod.ModHelper.Manifest.UniqueName == "xen.NewHorizons")
					.Select(x => x.Config.name.GetStableHashCode());

				return addonHashes.Concat(nhPlanetHashes).ToArray();
			}
			else
			{
				return Array.Empty<int>();
			}
		}
	}
}
