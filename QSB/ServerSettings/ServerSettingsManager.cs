using QSB.Utility;
using UnityEngine;

namespace QSB.ServerSettings;

public class ServerSettingsManager : MonoBehaviour, IAddComponentOnStart
{
	public static bool ServerShowPlayerNames;
	public static bool ServerAlwaysShowPlanetIcons;

	/// <summary>
	/// host controlled setting for extra Stranger artifacts
	/// </summary>
	public static bool ServerExtraArtifacts;


	public static bool ShowPlayerNames => (ServerShowPlayerNames || QSBCore.IsHost) && QSBCore.ShowPlayerNames;
	public static bool ShowExtraHUD => ShowPlayerNames && QSBCore.ShowExtraHUDElements;
	public static bool AlwaysShowPlanetIcons => (ServerAlwaysShowPlanetIcons || QSBCore.IsHost) && QSBCore.AlwaysShowPlanetIcons;
}
