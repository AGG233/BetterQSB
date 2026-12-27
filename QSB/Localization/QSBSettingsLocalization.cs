using System;
using System.Collections.Generic;
using System.Reflection;
using OWML.Common;
using OWML.Common.Interfaces;
using QSB.UI;
using QSB.Utility;
using UnityEngine.UI;

namespace QSB.Localization;

/// <summary>
/// Populates OWML's in-game Mod Options translation table for QSB so that:
/// 1) Simplified Chinese translates selector option labels (skinType / jetpackType)
///    and any cached English titles/tooltips from pre-existing config.json files.
/// 2) Non-Chinese game languages fall back cleanly to English titles and tooltips
///    even when default-config.json displays Chinese for Mod Manager users.
/// </summary>
public static class QSBSettingsLocalization
{
	private static readonly (string English, string Chinese)[] ConfigPairs =
	{
		("Skin Variation", "皮肤样式"),
		("The variation of skin texture to use for your unsuited model.", "未穿宇航服时角色模型所使用的皮肤贴图样式。"),
		("Jetpack Variation", "喷气背包样式"),
		("The variation of texture to use for the bedroll on your suited model.", "穿着宇航服时背包睡袋所使用的贴图样式。"),
		("Use KCP Transport", "使用 KCP 传输协议"),
		("Use alternative transport that requires port forwarding but seems to be more reliable. Use this if you are having trouble connecting. ALL PLAYERS MUST HAVE THIS AS THE SAME VALUE.", "改用需要端口转发但通常更稳定的替代传输协议。如联机连接困难可开启此项。所有玩家必须保持相同设置。"),
		("KCP Transport Port", "KCP 传输端口"),
		("The port to use for the KCP transport, if it is enabled. Must be port forwarded as TCP/UDP. ALL PLAYERS MUST HAVE THIS AS THE SAME VALUE.", "启用 KCP 传输时使用的端口号，需同时转发 TCP/UDP 端口。所有玩家必须保持相同设置。"),
		("Last Entered IP/ID", "上次输入的 IP / ID"),
		("Used if you leave the connect prompt blank.", "在连接输入框留空时默认使用的地址或 Steam ID。"),
		("Timeout", "连接超时（秒）"),
		("How many seconds it takes for a connection to time out. Used both when connecting and checked when playing.", "判定网络超时的等待秒数，同时用于建立连接和游玩过程中的断线检测。"),
		("Show Player Names", "显示玩家名称"),
		("Shows player names in the HUD and the map view.", "在 HUD 和星系地图视图中显示其他玩家的名称。"),
		("Ship Damage", "飞船碰撞伤害"),
		("Take impact damage when inside the ship.", "在飞船内部时是否会受到撞击伤害。"),
		("Show Extra HUD Elements", "显示额外 HUD 元素"),
		("Show extra HUD elements, like player status and minimap icons.", "显示额外的 HUD 信息，例如玩家状态和小地图图标。"),
		("Always Show Planet Icons", "始终显示星球图标"),
		("If disabled, the planet icon shown for each player will be replaced by a question mark (?) in thematically appropriate situations.", "关闭后，在涉及剧透或特殊剧情场景中，玩家所在星球的图标会以问号（?）替代显示。"),
		("Extra Artifacts", "额外文物"),
		("Extra DLC Artifacts", "DLC额外文物"),
		("THE HOST DECIDES THIS FOR EVERYONE. Makes every artifact in the DLC pickable multiple times, so larger groups can all take one. The artifact still looks like a single artifact until all of its uses are taken. Changes apply immediately. Each spot holds 5 uses.", "由房主统一决定。使 DLC 中的每件文物均可重复拾取，方便多人队伍每人拿取一件。在全部次数用完前，外观仍显示为单件文物；更改会立即生效，每个点位可使用 5 次。"),
		("Spectate", "观战设置"),
		("Spectate: Follow Target View", "观战：跟随目标视角"),
		("If enabled, spectating starts by following the target player's own view direction. Press T while spectating to switch between following their view and a free-look camera at any time.", "开启后，进入观战时默认跟随目标玩家的视角朝向。观战期间随时按 T 可在跟随视角与自由视角间切换。"),
		("Text Chat Input", "启用文字聊天输入"),
		("Disable this if using NomaiVR, or any other mod with conflicting inputs.", "如使用 NomaiVR 或其他存在按键冲突的模组，可关闭此选项。"),
		("Debug Options", "调试选项"),
		("[DEBUG] Debug Mode", "[调试] 调试模式"),
		("[DEBUG] Enables debug mode. Prints more helpful logs. If this is disabled, none of the following settings do anything.", "[调试] 开启调试模式并输出更详细的日志。若关闭此项，下方所有调试选项均不会生效。"),
		("[DEBUG] Instance ID in Logs", "[调试] 在日志中显示实例 ID"),
		("[DEBUG] Appends the game instance id to every log message sent.", "[调试] 在每条日志前附加当前游戏实例 ID。"),
		("[DEBUG] Hook Debug Logs", "[调试] 捕获 Unity 调试日志"),
		("[DEBUG] Prints every Unity warning + error to the logs.", "[调试] 将所有 Unity 警告与错误输出到模组日志中。"),
		("[DEBUG] Disable Time Sync", "[调试] 禁用时间同步"),
		("[DEBUG] If enabled, you will no longer fast forward / pause to match the server time. THIS CAN BREAK A LOT OF STUFF!", "[调试] 开启后不再通过快进或暂停来匹配服务器时间。此选项可能导致大量功能异常！"),
		("[DEBUG] Auto Start", "[调试] 启动时自动联机"),
		("[DEBUG] Automatically host or connect to localhost on game launch (depending on which instance of the game is opened first).", "[调试] 启动游戏时自动以房主身份开房或连接至 localhost（取决于首个打开的游戏实例）。"),
		("[DEBUG] Draw GUI", "[调试] 绘制调试界面"),
		("[DEBUG] Draws a lot of helpful text at the top of the screen.", "[调试] 在屏幕顶部绘制辅助调试文本信息。"),
		("[DEBUG] Draw Lines", "[调试] 绘制调试连线"),
		("[DEBUG] Draws a lot of helpful lines between stuff. LAGGY!", "[调试] 在对象之间绘制辅助调试连线。可能造成卡顿！"),
		("[DEBUG] Draw Labels", "[调试] 绘制调试标签"),
		("[DEBUG] Draws a lot of helpful labels on stuff. LAGGY!", "[调试] 在场景对象上绘制辅助调试标签。可能造成卡顿！"),
		("[DEBUG] Grey Skybox", "[调试] 灰色天空盒"),
		("[DEBUG] Makes the skybox grey.", "[调试] 将天空盒替换为纯灰色。"),
		("[DEBUG] Latency Simulation", "[调试] 模拟网络延迟"),
		("[DEBUG] How many seconds of latency to simulate.", "[调试] 模拟的网络延迟时长（单位：秒）。"),
		("[DEBUG] Log QSB Messages", "[调试] 记录 QSB 网络消息"),
		("[DEBUG] If enabled, QSB creates log files of every network message received and transmitted.", "[调试] 开启后会将收发的每一条网络消息写入日志文件。"),
		("[DEBUG] Steam Test IP Address", "[调试] Steam 测试 IP 地址"),
		("[DEBUG] If not empty, the steam transport will use this ip:port when listening/connecting. Host should probably use 0.0.0.0:port.", "[调试] 非空时，Steam 传输层将使用此 ip:port 进行监听或连接（房主通常使用 0.0.0.0:port）。"),
		("[DEBUG] Steam Fake Network Errors", "[调试] 模拟 Steam 网络异常"),
		("[DEBUG] Aggressively simulates common network errors (loss, lag, reordering, duplication) to test resiliency.", "[调试] 高强度模拟常见网络错误（丢包、延迟、乱序、重复）以测试容错能力。")
	};

	private static readonly (string English, string Chinese)[] OptionPairs =
	{
		("Default", "默认"),
		("Type 1", "样式 1"),
		("Type 2", "样式 2"),
		("Type 3", "样式 3"),
		("Type 4", "样式 4"),
		("Type 5", "样式 5"),
		("Type 6", "样式 6"),
		("Type 7", "样式 7"),
		("Type 8", "样式 8"),
		("Type 9", "样式 9"),
		("Type 10", "样式 10"),
		("Type 11", "样式 11"),
		("Type 12", "样式 12"),
		("Type 13", "样式 13"),
		("Type 14", "样式 14"),
		("Type 15", "样式 15"),
		("Type 16", "样式 16"),
		("Type 17", "样式 17"),
		("Orange", "橙色"),
		("Yellow", "黄色"),
		("Red", "红色"),
		("Pink", "粉色"),
		("Purple", "紫色"),
		("Dark Blue", "深蓝色"),
		("Light Blue", "浅蓝色"),
		("Cyan", "青色"),
		("Green", "绿色")
	};

	// Legacy aliases so pre-existing config.json entries still translate cleanly without spoiler wording.
	private static readonly (string English, string Chinese)[] LegacyEnglishAliases =
	{
		("The variation of texture to use for the bedroll on your suited model. ", "穿着宇航服时背包睡袋所使用的贴图样式。"),
		("Extra Stranger Artifacts", "DLC额外文物"),
		("THE HOST DECIDES THIS FOR EVERYONE. Makes every artifact in the Stranger pickable multiple times, so larger groups can all take one. The artifact still looks like a single artifact until all of its uses are taken. Changes apply immediately. Each spot holds 5 uses.", "由房主统一决定。使 DLC 中的每件文物均可重复拾取，方便多人队伍每人拿取一件。在全部次数用完前，外观仍显示为单件文物；更改会立即生效，每个点位可使用 5 次。")
	};

	private static readonly (string OldChinese, string NewChinese, string English)[] LegacyChineseAliases =
	{
		("陌生人额外文物", "DLC额外文物", "Extra DLC Artifacts"),
		("由房主统一决定。使陌生人中的每件文物均可重复拾取，方便多人队伍每人拿取一件。在全部次数用完前，外观仍显示为单件文物；更改会立即生效，每个点位可使用 5 次。", "由房主统一决定。使 DLC 中的每件文物均可重复拾取，方便多人队伍每人拿取一件。在全部次数用完前，外观仍显示为单件文物；更改会立即生效，每个点位可使用 5 次。", "THE HOST DECIDES THIS FOR EVERYONE. Makes every artifact in the DLC pickable multiple times, so larger groups can all take one. The artifact still looks like a single artifact until all of its uses are taken. Changes apply immediately. Each spot holds 5 uses."),
		("观战与陪玩", "观战设置", "Spectate")
	};

	public static void Apply(IModTranslations menuTranslations)
	{
		if (menuTranslations == null)
		{
			return;
		}

		try
		{
			// Trigger OWML's lazy Init() first so our injected entries are not cleared later.
			menuTranslations.GetLocalizedString(string.Empty);

			var tableField = menuTranslations.GetType().GetField(
				"_translationTable",
				BindingFlags.Instance | BindingFlags.NonPublic);
			if (tableField == null)
			{
				DebugLog.DebugWrite("QSBSettingsLocalization: _translationTable field not found on MenuTranslations.", MessageType.Warning);
				return;
			}

			var table = tableField.GetValue(menuTranslations)
				as Dictionary<TextTranslation.Language, Dictionary<string, string>>;
			if (table == null)
			{
				return;
			}

			var chineseTable = GetOrCreateLanguageTable(table, TextTranslation.Language.CHINESE_SIMPLE);
			var fallbackEnglishTable = GetOrCreateLanguageTable(table, TextTranslation.Language.ENGLISH);

			foreach (var pair in ConfigPairs)
			{
				chineseTable[pair.English] = pair.Chinese;
				fallbackEnglishTable[pair.Chinese] = pair.English;
			}

			foreach (var pair in LegacyEnglishAliases)
			{
				chineseTable[pair.English] = pair.Chinese;
				if (pair.Chinese == "DLC额外文物")
				{
					fallbackEnglishTable[pair.English] = "Extra DLC Artifacts";
				}
				else if (pair.English.Contains("in the Stranger"))
				{
					fallbackEnglishTable[pair.English] = "THE HOST DECIDES THIS FOR EVERYONE. Makes every artifact in the DLC pickable multiple times, so larger groups can all take one. The artifact still looks like a single artifact until all of its uses are taken. Changes apply immediately. Each spot holds 5 uses.";
				}
			}

			foreach (var pair in LegacyChineseAliases)
			{
				chineseTable[pair.OldChinese] = pair.NewChinese;
				fallbackEnglishTable[pair.OldChinese] = pair.English;
			}

			foreach (var pair in OptionPairs)
			{
				chineseTable[pair.English] = pair.Chinese;
				fallbackEnglishTable[pair.Chinese] = pair.English;
			}
		}
		catch (Exception ex)
		{
			DebugLog.DebugWrite($"QSBSettingsLocalization: failed to apply settings translations: {ex.Message}", MessageType.Warning);
		}
	}

	private static readonly Dictionary<string, string> EnglishToChinese = BuildMap(toChinese: true);
	private static readonly Dictionary<string, string> ChineseToEnglish = BuildMap(toChinese: false);

	private static Dictionary<string, string> BuildMap(bool toChinese)
	{
		var map = new Dictionary<string, string>(StringComparer.Ordinal);
		foreach (var pair in ConfigPairs)
		{
			var key = toChinese ? pair.English : pair.Chinese;
			var val = toChinese ? pair.Chinese : pair.English;
			map[key] = val;
		}
		foreach (var pair in LegacyEnglishAliases)
		{
			if (toChinese)
			{
				map[pair.English] = pair.Chinese;
			}
			else if (!map.ContainsKey(pair.Chinese))
			{
				map[pair.Chinese] = pair.English;
			}
		}
		foreach (var pair in LegacyChineseAliases)
		{
			map[pair.OldChinese] = toChinese ? pair.NewChinese : pair.English;
		}
		foreach (var pair in OptionPairs)
		{
			var key = toChinese ? pair.English : pair.Chinese;
			var val = toChinese ? pair.Chinese : pair.English;
			map[key] = val;
		}
		return map;
	}

	public static void RefreshActiveModMenus()
	{
		try
		{
			var menuHelper = QSBCore.Helper?.MenuHelper;
			if (menuHelper == null)
			{
				return;
			}

			var field = menuHelper.GetType().GetField(
				"ModSettingsMenus",
				BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			if (field?.GetValue(null) is not List<(IModBehaviour, Menu)> list)
			{
				return;
			}

			var toChinese = TextTranslation.Get()?.GetLanguage() == TextTranslation.Language.CHINESE_SIMPLE;
			var tooltipField = typeof(MenuOption).GetField(
				"_overrideTooltipText",
				BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

			for (var i = 0; i < list.Count; i++)
			{
				var (mod, menu) = list[i];
				if (mod == null || menu == null || mod.GetType() != typeof(QSBCore))
				{
					continue;
				}

				var texts = menu.GetComponentsInChildren<Text>(true);
				for (var t = 0; t < texts.Length; t++)
				{
					var text = texts[t];
					if (text == null || text.GetComponentInParent<QSBKeyRebindingElement>() != null)
					{
						continue;
					}
					if (TryTranslate(text.text, toChinese, out var translated))
					{
						text.text = translated;
						OWUIFactory.RefreshTextFont(text);
					}
				}

				var options = menu.GetComponentsInChildren<MenuOption>(true);
				for (var o = 0; o < options.Length; o++)
				{
					var opt = options[o];
					if (opt == null || opt is QSBKeyRebindingElement)
					{
						continue;
					}
					if (tooltipField != null
						&& tooltipField.GetValue(opt) is string tip
						&& TryTranslate(tip, toChinese, out var translatedTip))
					{
						tooltipField.SetValue(opt, translatedTip);
					}

					RefreshSelectorOptions(opt, toChinese);
				}
			}
		}
		catch (Exception ex)
		{
			DebugLog.DebugWrite($"QSBSettingsLocalization: failed to refresh active menus: {ex.Message}", MessageType.Warning);
		}
	}

	private static void RefreshSelectorOptions(MenuOption opt, bool toChinese)
	{
		var optionsListField = FindField(opt.GetType(), "_optionsList");
		if (optionsListField?.GetValue(opt) is not string[] optionsList || optionsList.Length == 0)
		{
			return;
		}

		var changed = false;
		for (var k = 0; k < optionsList.Length; k++)
		{
			if (TryTranslate(optionsList[k], toChinese, out var translatedOption))
			{
				optionsList[k] = translatedOption;
				changed = true;
			}
		}

		var displayTextField = FindField(opt.GetType(), "_displayText");
		if (displayTextField?.GetValue(opt) is not Text displayText || displayText == null)
		{
			return;
		}

		var valueField = FindField(opt.GetType(), "_value");
		if (valueField?.GetValue(opt) is int selectedIndex
			&& selectedIndex >= 0
			&& selectedIndex < optionsList.Length)
		{
			if (displayText.text != optionsList[selectedIndex])
			{
				displayText.text = optionsList[selectedIndex];
				changed = true;
			}
		}
		else if (TryTranslate(displayText.text, toChinese, out var translatedDisplay))
		{
			displayText.text = translatedDisplay;
			changed = true;
		}

		if (changed)
		{
			OWUIFactory.RefreshTextFont(displayText);
		}
	}

	private static FieldInfo FindField(Type type, string fieldName)
	{
		const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly;
		while (type != null)
		{
			var field = type.GetField(fieldName, flags);
			if (field != null)
			{
				return field;
			}
			type = type.BaseType;
		}
		return null;
	}

	private static bool TryTranslate(string text, bool toChinese, out string translated)
	{
		translated = null;
		if (string.IsNullOrEmpty(text))
		{
			return false;
		}
		var map = toChinese ? EnglishToChinese : ChineseToEnglish;
		return map.TryGetValue(text, out translated) && translated != text;
	}

	private static Dictionary<string, string> GetOrCreateLanguageTable(
		Dictionary<TextTranslation.Language, Dictionary<string, string>> table,
		TextTranslation.Language language)
	{
		if (!table.TryGetValue(language, out var dict) || dict == null)
		{
			dict = new Dictionary<string, string>();
			table[language] = dict;
		}
		return dict;
	}
}
