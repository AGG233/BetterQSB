![logo](unknown.png)

# BetterQSB

**Unofficial Fork of Quantum Space Buddies (`1.5.1-companion.7`)｜非官方 Quantum Space Buddies 分支（`1.5.1-companion.7`）**

[English](#english) · [中文说明](#中文说明) · [Releases / 下载](https://github.com/AGG233/BetterQSB/releases) · [Upstream / 上游仓库](https://github.com/qsb-dev/quantum-space-buddies)

> **Important Notice / 重要声明**: This is an **unofficial community fork** based on [qsb-dev/quantum-space-buddies](https://github.com/qsb-dev/quantum-space-buddies) `v1.5.1` and is not affiliated with the official QSB team. Please report bugs for this version here rather than in the official QSB channels. Everyone playing together **must** install the exact same version.
>
> 本仓库是**非官方社区分支**，基于上游 [qsb-dev/quantum-space-buddies](https://github.com/qsb-dev/quantum-space-buddies) `v1.5.1` 修改，与官方 QSB 团队无隶属关系。如遇问题请在本仓库提交 Issue，**不要**前往官方 QSB 频道反馈。所有一起联机的玩家**必须**安装完全相同的版本。

---

## English

### What's New in BetterQSB

BetterQSB is a community-improved version of **Quantum Space Buddies (QSB)**, the multiplayer mod for *Outer Wilds*. On top of upstream `v1.5.1`, it focuses on a smoother, more immersive co-op experience:

- **Helmet Radio (Built-in Voice Chat)**: Talk directly inside the game for a more immersive multiplayer experience. Includes built-in noise reduction and echo suppression, starts muted by default, and remembers each player's volume and mute setting.
- **Spoiler-free Companion Mode / Quantum Mode**: An optional mode with invisibility and spectating (including while waiting on the respawn map) so friends can watch and hang out without spoiling discoveries.
- **Cleaner UI & Controls**: Menus and settings match *Outer Wilds*' own visual style, with localized settings, in-game key rebinding, and smoother keyboard and controller navigation.
- **Multiplayer Fixes**: Dozens of stability and gameplay fixes across quantum puzzles, ship travel, DLC encounters, and the ending.

For basic how-to-play instructions (hosting, joining, and general mod compatibility), see the [upstream README](https://github.com/qsb-dev/quantum-space-buddies#readme).

### Installation & Rollback

Download the package from [Releases](https://github.com/AGG233/BetterQSB/releases). You can optionally check the download against `SHA256SUMS.txt`. All players in the session must use the same version.

#### Option 1: Full Package (Recommended)
1. Install OWML and its dependencies using the [Outer Wilds Mod Manager](https://outerwildsmods.com/mod-manager/).
2. Close the game and extract `Raicuparta.QuantumSpaceBuddies-1.5.1-companion.7.zip` into `OWML/Mods/`.

#### Option 2: Overlay Package (Over Official QSB 1.5.1)
1. Install **Quantum Space Buddies 1.5.1** and its dependencies with the Outer Wilds Mod Manager.
2. Close the game and back up the files that will be replaced in `OWML/Mods/Raicuparta.QuantumSpaceBuddies/`:
   - `QSB.dll`, `manifest.json`, `default-config.json`, `SteamTransport.dll`
   - `QSB-NH.dll` and `QSBPatcher.exe` (if present)
   - `Translations/*.json`
3. Extract `Raicuparta.QuantumSpaceBuddies-overlay.zip` into `OWML/Mods/` and merge into `Raicuparta.QuantumSpaceBuddies/`. This also adds `Concentus.dll`, `Concentus-LICENSE.txt`, and the `Native/` folder. Keep your existing `config.json` and other files.
4. **To revert to official QSB**: Restore all backed-up files and delete `Concentus.dll`, `Concentus-LICENSE.txt`, and `Native/` (along with `QSB-NH.dll` / `QSBPatcher.exe` if they were not there before).

<details>
<summary>Companion / Quantum Mode controls and ending changes (spoilers)</summary>

While walking in multiplayer, simultaneously hold the three buttons corresponding to the Nomai Vessel coordinates for warping to the Eye of the Universe for half a second to unlock. Use `F7` to toggle this mode after unlocking it. At least one player must leave it off for discoveries to progress. Press `V` for invisibility, `B` to spectate, `H` for hold or toggle, the arrows for targets, and `T` for the camera.

If you die in companion mode, the respawn map opens as usual. Press `B` to watch a living teammate and press it again to return to the map. In hold mode, release `B` to return. Rescue automatically restores your own view.

The microphone starts muted. Press `F8` to enable or mute it and `F9` for radio settings. Your choice is saved locally. Voice data passes through the host. Play with people you trust.

After the travelers finish playing, you can keep talking to them. Approach the sphere and press the interact button to confirm. Everyone who has reached this stage must confirm before the three-second countdown finishes. After three minutes the host can press `F5` to resync without overriding anyone's choice. Player instruments and their dialogue are currently disabled.

</details>

<details>
<summary>Bundled audio components & build details</summary>

The `Native/` folder includes the Windows x64 voice-processing components and their licenses:

- `aec3.dll` — Sonora / WebRTC AEC3 (BSD-3-Clause, `Sonora-LICENSE.txt`)
- `speexaec.dll` — SpeexDSP (BSD-3-Clause, `SpeexDSP-LICENSE.txt`)
- `gtcrn.dll` — GTCRN (MIT, `GTCRN-LICENSE.txt`)
- `localvqe.dll` + `localvqe-v1.2-1.3M-f32.gguf` — LocalVQE v1.2 (Apache-2.0, `LocalVQE-LICENSE.txt`)
- `purevox.dll` — PureVox (BSD-3-Clause, `PureVox-LICENSE.txt`)
- Optional `deepfilter.dll` (DeepFilterNet3, MIT, `DeepFilterNet-LICENSE.txt`) is **not** included to keep downloads small; if missing, the mod automatically switches to another option.

For source code and reproducible build instructions, see [native-src/README.md](native-src/README.md).

</details>

---

## 中文说明

### 简介与主要亮点

BetterQSB 是《星际拓荒》（Outer Wilds）多人联机模组 **Quantum Space Buddies（QSB）** 的社区增强版，基于上游 `v1.5.1` 改进，致力于带来更沉浸、更顺畅的联机体验：

- **头盔无线电（内置语音）**：内置游戏语音，让多人游玩更加沉浸。自带降噪与回声消除，麦克风默认静音，并会记住你对每位队友设置的音量和静音状态。
- **无剧透陪玩模式 / 量子模式**：可选的陪玩模式，支持隐身与观战（死亡等待重生时也能观战队友），方便已通关的朋友在旁陪伴而不剧透探索进度。
- **更贴合原作的界面与操作**：界面风格与《星际拓荒》原作保持一致，设置项提供中文，支持在游戏内直接修改按键，并改善了键盘和手柄的菜单操作。
- **大量联机修复**：修复了量子谜题、飞船航行、DLC 流程以及结局中的许多同步与稳定性问题。

关于基础联机方式（建房、加入与常见模组兼容性），请参考[上游仓库说明](https://github.com/qsb-dev/quantum-space-buddies#readme)。

### 安装与回滚

请从 [Releases](https://github.com/AGG233/BetterQSB/releases) 页面下载，如需核对文件完整性，可参考附带的 `SHA256SUMS.txt`。所有一起游玩的玩家必须使用相同版本。

#### 方式一：完整安装包（推荐）
1. 先通过 [Outer Wilds Mod Manager](https://outerwildsmods.com/mod-manager/) 安装 OWML 及基础依赖。
2. 关闭游戏，将 `Raicuparta.QuantumSpaceBuddies-1.5.1-companion.7.zip` 解压到 `OWML/Mods/` 即可。

#### 方式二：覆盖包（基于官方 QSB 1.5.1）
1. 先通过 Outer Wilds Mod Manager 安装官方 **Quantum Space Buddies 1.5.1** 及其依赖。
2. 关闭游戏，备份 `OWML/Mods/Raicuparta.QuantumSpaceBuddies/` 中即将被替换的文件：
   - `QSB.dll`、`manifest.json`、`default-config.json`、`SteamTransport.dll`
   - `QSB-NH.dll`、`QSBPatcher.exe`（若原本存在）
   - `Translations/*.json`
3. 将 `Raicuparta.QuantumSpaceBuddies-overlay.zip` 解压到 `OWML/Mods/` 并合并覆盖（同时会新增 `Concentus.dll`、`Concentus-LICENSE.txt` 和 `Native/` 文件夹）。保留原有的 `config.json` 和其他文件。
4. **回滚到官方原版**：恢复以上所有备份文件，并删除 `Concentus.dll`、`Concentus-LICENSE.txt` 和 `Native/` 文件夹（若覆盖前原本没有 `QSB-NH.dll` 或 `QSBPatcher.exe`，一并删除）。

<details>
<summary>无剧透陪玩模式 / 量子模式与终局操作说明（含剧透）</summary>

- 多人步行时，同时按住对应挪麦宇宙飞船跃迁至宇宙之眼坐标的三个按键半秒即可解锁；解锁后按 `F7` 切换无剧透陪玩模式 / 量子模式。至少需要一名玩家关闭该模式以正常推进发现进度。
- 常用快捷键：`V` 隐身、`B` 观战、`H` 切换按住/开关模式、方向键切换目标、`T` 切换镜头。
- 该模式下死亡后仍会打开重生地图：按 `B` 观战存活队友，再按一次（按住模式下为松开）返回地图；被救援时自动恢复自身视角。
- 麦克风默认静音：`F8` 开启/静音、`F9` 打开无线电设置（设置保存在本地）。语音数据经由主机转发，请仅与信任的玩家联机。
- 终局演奏结束后可继续与旅人对话；靠近圆球并按交互键确认。所有已到达该阶段的成员都确认后，3 秒倒计时结束推进。若等待超过 3 分钟，房主可按 `F5` 重新同步（不会强制跳过任何未准备的成员）。玩家乐器演奏与相关对话当前已禁用。

</details>

<details>
<summary>随包语音组件与构建说明（开源许可）</summary>

`Native/` 文件夹包含 Windows x64 语音处理组件及其许可证：

- `aec3.dll` — Sonora / WebRTC AEC3（BSD-3-Clause，`Sonora-LICENSE.txt`）
- `speexaec.dll` — SpeexDSP（BSD-3-Clause，`SpeexDSP-LICENSE.txt`）
- `gtcrn.dll` — GTCRN（MIT，`GTCRN-LICENSE.txt`）
- `localvqe.dll` + `localvqe-v1.2-1.3M-f32.gguf` — LocalVQE v1.2（Apache-2.0，`LocalVQE-LICENSE.txt`）
- `purevox.dll` — PureVox（BSD-3-Clause，`PureVox-LICENSE.txt`）
- 可选组件 `deepfilter.dll`（DeepFilterNet3，MIT，`DeepFilterNet-LICENSE.txt`）为减小下载体积**未**随包附带；缺失时会自动提示并切换至其他模式。

如需了解源码与自行构建方式，请参阅 [native-src/README.md](native-src/README.md)。

</details>

---

## Upstream Credits & Dependencies / 上游致谢与依赖

- **Upstream QSB Authors**: [\_nebula](https://github.com/misternebula), [JohnCorby](https://github.com/JohnCorby), [AmazingAlek](https://github.com/amazingalek), [Raicuparta](https://github.com/Raicuparta)
- **Upstream Contributors & Translators**: [xen](https://github.com/xen-42), [Moonstone](https://github.com/MoonstoneStudios), [Chris Yeninas](https://github.com/PhantomGamers), [Locochoco](https://github.com/loco-choco), [Tlya](https://github.com/Tllya), [MerlinConnected](https://github.com/MerlinConnected), [DertolleDude](https://github.com/DertolleDude), [SakuradaYuki](https://github.com/SakuradaYuki), [isrecalpear](https://github.com/isrecalpear), [poleshe](https://github.com/poleshe), [Deniz](https://github.com/dumbdeniz), [Akasha0513](https://github.com/Akasha0513), and Logan Ver Hoef.
- **Core Dependencies**: [OWML](https://github.com/amazingalek/owml), [Mirror](https://mirror-networking.com/) ([kcp2k](https://github.com/vis2k/kcp2k), [Telepathy](https://github.com/vis2k/Telepathy)), [FizzySteamworks](https://github.com/Chykary/FizzySteamworks), [HarmonyX](https://github.com/BepInEx/HarmonyX), [UniTask](https://github.com/Cysharp/UniTask), [Concentus](https://github.com/lostromb/concentus), and modified code from [Popcron's Gizmos](https://github.com/popcron/gizmos).

## License & Legal / 许可与法律声明

Copyright (C) 2020 - 2025:
- Henry Pointer (\_nebula or misternebula)
- Will Corby (JohnCorby)
- Aleksander Waage (AmazingAlek)
- Ricardo Lopes (Raicuparta)

This program is free software: you can redistribute it and/or modify it under the terms of the **GNU Affero General Public License** as published by the Free Software Foundation, either version 3 of the License, or (at your option) any later version. See [LICENSE](LICENSE) for the full text.

This program is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the GNU Affero General Public License for more details.

This work is unofficial Fan Content created under permission from the Mobius Digital Fan Content Policy. It includes materials which are the property of Mobius Digital and it is neither approved nor endorsed by Mobius Digital.
