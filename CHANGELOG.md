# 更新日志 / Changelog

## 杀戮泰拉 v1.1

### 三场精英战

- **世界吞噬者**以一整条虫登场。在同一回合内对它造成足够伤害，就能把它打成两条。新生的虫头会先休眠一回合。喷吐后虫身会长出新的体节，场上最多同时出现四条虫。击杀其中一条，其余虫留在原位。
- **克苏鲁之脑**苏醒后先用「神经撕裂」施加虚弱与易伤，下一招是「幻象奇袭」。飞眼怪改用凝视和冲撞，克脑的精神攻击也有了新的特效。
- **蜂王**的「狂蜂冲刺」一次横穿全场，生命越低，命中次数越多。毒刺新增「虚无」。主动打出会失去 2 点生命，留到回合结束则获得 1 层蜂毒。

### 选幕与设置

- 支持 **Act Like It 2**，可在第二幕岔路口选择泰拉大陆。未安装或岔路口没有泰拉选项时，仍由向导带路。每局进入泰拉大陆时，每人获得一件随机纪念品。
- 在 **BaseLib → 泰拉尖塔 (TerraSpire)** 中，可将第一幕敌人的生命设为 1，分别开启全幕掉落泰拉药水和普通遗物，或调整泰拉事件权重。权重可填 0～5 的整数，默认 1，填 0 只抽取原版事件。
- 蠕虫围巾、混乱之脑和蜂巢背包默认使用新版效果。勾选「精英专属遗物沿用一代效果」可同时切换三件遗物。
- 联机时，以上玩法设置由房主在开局时决定，续玩沿用存档中的规则。旧联机存档首次用新版续玩时采用房主设置。跨屏冲锋由每位玩家单独开关。

### 美术与修复

- 重绘多只怪物，更新攻击、受击和退场动画。滴滴怪召唤后留在原位，花岗岩巨人蜷缩后的岩甲显示恢复正常。
- 更新 15 件遗物、10 种药水和多个状态的图标。优化战斗贴图加载、图集切换和退场时的资源清理。
- 血肉墙战后，恶魔之心和神锤每人二选一。先拿卡、连续点击或队友先领都不会改变选择次数。
- 修复反伤触发缓冲或转阶段时，神经撕裂和地狱吐息漏掉后续伤害的问题。修复配置文件损坏后设置页消失的问题，精简中英文提示。

## English

### Elite encounters

- **Eater of Worlds** starts as one worm. Deal enough damage in a single turn to split it. New heads rest for a turn. Spitting grows new segments, and up to four worms can be active at once. Killing one leaves the others in place.
- **Brain of Cthulhu** now opens with Mind Rend after waking up, applying Weak and Vulnerable before Phantom Rush. Creepers use gazes and ramming attacks.
- **Queen Bee** makes one pass across the screen with Royal Charge, dealing more hits at lower HP. Stingers are now Ethereal. Play one to lose 2 HP or keep it until the end of your turn to gain 1 Bee Venom.

### Routes and settings

- Pick Terraria at the Act 2 fork with **Act Like It 2**. The Guide still offers the route when that mod is absent or the fork does not offer Terraria. Each player receives a random souvenir upon entering Terraria each run.
- Open **TerraSpire in BaseLib’s mod settings** to set Act 1 enemies to 1 HP, allow Terraria potions or regular relics in all acts, or adjust Terraria event weight from 0 to 5. The default is 1. Set it to 0 for vanilla events only.
- One option restores the classic effects of Worm Scarf, Brain of Confusion and Hive Pack together. The new effects remain the default.
- Co-op runs save the host’s gameplay settings. Older saves adopt the host’s settings the first time they are resumed in v1.1. Each player can toggle cross-screen animations locally.

### Art and fixes

- Updated monster art, attacks, hit reactions and death animations. Dripplers stay in position after summoning. Granite Golems keep their armor intact after curling up.
- Refreshed icons for 15 relics, 10 potions and several powers. Improved texture loading and cleanup.
- Each player can claim either Demon Heart or Pwnhammer after defeating the Wall of Flesh, regardless of reward order or repeated clicks.
- Reflected damage triggering Buffer or a phase change no longer cancels the remaining hits of Mind Rend or Hellfire Breath. Damaged settings files no longer hide the settings page. Revised Chinese and English tooltips.
