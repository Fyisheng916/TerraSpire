# 杀戮泰拉 / TerraSpire

《杀戮尖塔 2》的可选第二幕「泰拉大陆」。击败第一幕首领后，与向导对话，选择「带路吧」前往泰拉大陆，或选择「继续爬塔」沿原版路线前进。

[v1.1 更新日志](CHANGELOG.md) · [下载 Windows 版](https://github.com/Fyisheng916/TerraSpire/releases/latest) · [Steam 创意工坊](https://steamcommunity.com/sharedfiles/filedetails/?id=3865230813) · [问题反馈](https://github.com/Fyisheng916/TerraSpire/issues) · [English](#english)

![泰拉大陆的遭遇、精英、事件、遗物和药水](docs/overview.jpg)

穿过迎风草甸，深入丛林、地牢与地狱。把卡牌投入微光池，找哥布林工匠重铸装备，或看看旅商带来了什么。向导会在旅程开始时送你一件纪念品。

- 14 组普通遭遇、3 组精英遭遇和章节首领血肉墙
- 8 个专属事件、15 件遗物、10 种药水和 4 种向导纪念品
- 简体中文与英文，跟随游戏语言切换

## v1.1

世界吞噬者会分裂和生长，克苏鲁之脑苏醒后改用神经撕裂起手，蜂王的狂蜂冲刺横穿全场。新增多只怪物的立绘和动画，更新遗物、药水与状态图标。

启用 Act Like It 2 时，可在第二幕岔路口选择泰拉大陆。在 BaseLib 的模组设置中找到 **泰拉尖塔 (TerraSpire)**，可调整第一幕难度、药水和遗物的掉落范围、精英专属遗物效果和泰拉事件权重。联机采用房主开局时的玩法设置，跨屏冲锋由每位玩家单独开关。

## 安装 1.1.0

本版适配 Windows 上的《杀戮尖塔 2》**v0.115.0**，需要 [BaseLib](https://steamcommunity.com/sharedfiles/filedetails/?id=3737335127) **3.4.9 或更高版本**。

1. 退出游戏。在 [Releases](https://github.com/Fyisheng916/TerraSpire/releases/latest) 下载 `TerraSpire-v1.1.0-Windows.zip`。GitHub 自动生成的 Source code 压缩包需要自行编译。
2. 将压缩包中的 `TerraSpire` 文件夹解压到游戏目录的 `mods` 下，确认 `mods/TerraSpire/TerraSpire.dll` 与 `TerraSpire.json`、`assets` 在同一目录。更新前请保留个人的 `TerraSpire.config.json`。
3. 启用 BaseLib 和 TerraSpire，重启游戏并开始新局。若已通过创意工坊订阅，请只启用一份。

联机已用本机两个游戏进程测试。请全队使用同一份安装包。反馈问题时，请附上游戏与模组版本、种子、角色、进阶、人数、房间、触发步骤和报错原文，注意遮蔽个人信息。

## English

TerraSpire adds an optional Terraria-themed Act 2 to Slay the Spire 2. Defeat the Act 1 boss and choose **Lead the Way** when you meet the Guide. Choose **Keep Climbing** to stay on the original route.

This release includes 14 regular encounters, 3 elite encounters, the Wall of Flesh, 8 events, 15 relics, 10 potions and 4 souvenirs. The mod follows the game's language setting and supports Simplified Chinese and English.

Tested on **Windows with Slay the Spire 2 v0.115.0**. Install BaseLib 3.4.9 or later. With the game closed, extract the `TerraSpire` folder from the [Windows release](https://github.com/Fyisheng916/TerraSpire/releases/latest) into the game's `mods` directory. Enable both mods and restart. Keep only one copy of TerraSpire enabled. Multiplayer was tested with two local game clients. All players should use the same build.

[What changed in v1.1](CHANGELOG.md#english) · With Act Like It 2 enabled, select Terraria at the Act 2 fork. Open TerraSpire in BaseLib’s mod settings to adjust Act 1 difficulty, potion and relic pools, classic elite relic effects and event frequency. Gameplay follows the host’s settings. Each player can toggle cross-screen animations locally.

## 从源码构建 / Build from source

需要 .NET 9 SDK、游戏本体和 BaseLib。将下例中的路径换成本机安装位置，在项目根目录运行 PowerShell。编译脚本只更新仓库中的 `mods/TerraSpire/TerraSpire.dll`。

Install the .NET 9 SDK, the game and BaseLib. Adjust the paths below and run PowerShell from the repository root. The installable folder is `mods/TerraSpire`.

```powershell
.\Build.ps1 -GamePath 'C:\SteamLibrary\steamapps\common\Slay the Spire 2' `
  -BaseLibPath 'C:\SteamLibrary\steamapps\workshop\content\2868840\3737335127\BaseLib\BaseLib.dll'
```

## 致谢 / Credits

作者 **益生菌**。本作为非官方玩家模组，部分美术使用生成式 AI 辅助制作。感谢 Re-Logic、Mega Crit 和 BaseLib 作者 Alchyr。

Unofficial fan project by 益生菌. Some artwork was made with the help of generative AI. The [MIT license](LICENSE) covers the mod source code. Terraria and its original artwork belong to Re-Logic. Slay the Spire 2 belongs to Mega Crit. Third-party assets remain subject to their respective owners' terms.
