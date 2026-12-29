using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Gold;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.ValueProps;

namespace TerraSpire;

internal static class TerraEventHelpers
{
    internal static PotionModel RollTerraPotion(Player player, Rng rng)
    {
        var pool = PotionFactory.GetPotionOptions(player).OfType<TerraPotion>().ToList();
        if (pool.Count == 0)
        {
            pool =
            [
                ModelDb.Potion<BottledHoney>(), ModelDb.Potion<ManaPotion>(), ModelDb.Potion<EndurancePotion>(),
                ModelDb.Potion<InfernoPotion>(), ModelDb.Potion<WrathPotion>(), ModelDb.Potion<RagePotion>(),
                ModelDb.Potion<FlaskOfIchor>(), ModelDb.Potion<FlaskOfCursedFlames>(),
                ModelDb.Potion<TeleportationPotion>(), ModelDb.Potion<LuckPotion>()
            ];
        }
        return rng.NextItem(pool)!.ToMutable();
    }

    internal static async Task GiveTerraPotions(Player player, Rng rng, int count)
    {
        int openSlots = Math.Max(0, player.MaxPotionCount - player.Potions.Count());
        if (openSlots >= count)
        {
            for (int i = 0; i < count; i++)
                await PotionCmd.TryToProcure(RollTerraPotion(player, rng), player);
            return;
        }
        // When potion slots are full or fewer than count, offer via RewardsCmd so player can discard/swap instead of losing potions!
        var rewards = new List<Reward>(count);
        for (int i = 0; i < count; i++)
            rewards.Add(new PotionReward(RollTerraPotion(player, rng), player));
        await RewardsCmd.OfferCustom(player, rewards);
    }

    internal static RelicModel PullCommonOrUncommonRelic(Player player, Rng rng, bool preferTerra = false)
    {
        var rarity = rng.NextFloat() < 0.55f ? RelicRarity.Common : RelicRarity.Uncommon;
        if (preferTerra)
        {
            var terra = RelicFactory.PullNextRelicFromFront(player, rarity, r => r is TerraRelic);
            if (terra is TerraRelic) return terra;
        }
        return RelicFactory.PullNextRelicFromFront(player, rarity);
    }

    internal static RelicModel PullRareRelic(Player player) =>
        RelicFactory.PullNextRelicFromFront(player, RelicRarity.Rare);

    internal static RelicModel PullAnyRelic(Player player, Rng rng)
    {
        float roll = rng.NextFloat();
        var rarity = roll < 0.50f ? RelicRarity.Common : roll < 0.83f ? RelicRarity.Uncommon : RelicRarity.Rare;
        return RelicFactory.PullNextRelicFromFront(player, rarity);
    }

    internal static List<CardModel> BuildUpgradedRareCards(Player player, Rng rng, int count = 3)
    {
        var pool = player.Character.CardPool.GetUnlockedCards(player.UnlockState, player.RunState.CardMultiplayerConstraint)
            .Where(c => c.Rarity == CardRarity.Rare && c.Type is CardType.Attack or CardType.Skill or CardType.Power)
            .ToList();
        var picks = new List<CardModel>(count);
        while (pool.Count > 0 && picks.Count < count)
        {
            var c = rng.NextItem(pool)!;
            pool.Remove(c);
            var m = player.RunState.CreateCard(c, player);
            if (m.IsUpgradable) CardCmd.Upgrade(m);
            picks.Add(m);
        }
        return picks;
    }

    internal static async Task OfferUpgradedRareCardChoice(Player player, Rng rng, string prompt)
    {
        var picks = BuildUpgradedRareCards(player, rng, 3);
        if (picks.Count == 0) return;
        // Use the native 3-card reward fan screen (FromChooseACardScreen) rather than the grid-checkbox screen!
        var chosen = await CardSelectCmd.FromChooseACardScreen(
            new BlockingPlayerChoiceContext(), picks, player, canSkip: true);
        if (chosen != null)
            await CardPileCmd.Add(chosen, PileType.Deck);
    }

    internal static bool IsCrimsonWorld(ulong seed) => (seed & 1UL) == 1UL;
}

// ======================== 1. SHIMMER POOL (微光池) ========================

public sealed class ShimmerPool : TerraEvent
{
    private bool _resolved;
    protected override string EventTitle => "微光池";
    protected override string Intro => "洞窟深处藏着一潭流淌着星河紫光的微光池。池面如镜，倒映出万物蜕变后的模样。";
    public override string PortraitFile => "shimmer_pool_portrait.png";

    protected override IReadOnlyList<EventOption> GenerateInitialOptions()
    {
        var player = Owner!;
        bool canTransform = player.Deck.Cards.Any(c => c.Type != CardType.Quest && c.IsTransformable);
        bool canDrink = player.Creature.CurrentHp > 8;
        var tradeableRelics = player.Relics
            .Where(r => r.Rarity is RelicRarity.Common or RelicRarity.Uncommon or RelicRarity.Rare or RelicRarity.Shop)
            .ToList();

        return
        [
            Choice("TRANSFORM", "投入卡牌", "选择牌组中最多2张牌，将其变化。", canTransform ? async () =>
            {
                if (_resolved) return;
                var prefs = new CardSelectorPrefs(TLoc.Text("shimmer.transform", "选择最多2张牌投入微光池"), 1, 2)
                {
                    Cancelable = true,
                    RequireManualConfirmation = true
                };
                var cards = (await CardSelectCmd.FromDeckForTransformation(player, prefs)).ToList();
                if (cards.Count == 0) { Show(Intro); return; }
                _resolved = true;
                foreach (var c in cards)
                    await CardCmd.TransformToRandom(c, Rng);
                Finish("卡牌沉入微光，在漫天星屑中蜕变为崭新的形态。");
            } : null),
            Choice("DRINK", "饮下微光", "失去8点生命，药水上限+1，并获得1瓶随机泰拉药水。", canDrink ? async () =>
            {
                if (_resolved) return;
                _resolved = true;
                await CreatureCmd.Damage(new ThrowingPlayerChoiceContext(), player.Creature, 8m,
                    ValueProp.Unblockable | ValueProp.Unpowered, null, null, null);
                await PlayerCmd.GainMaxPotionCount(1, player);
                await TerraEventHelpers.GiveTerraPotions(player, Rng, 1);
                Finish("微光顺喉而下，一阵奇异的晕眩后，你的行囊多出了容纳药水的空间。");
            } : null),
            Choice("TRANSMUTE_RELIC", "投入旧物", "随机失去1件非初始/非事件遗物，换取1件随机遗物。", tradeableRelics.Count > 0 ? async () =>
            {
                if (_resolved) return;
                _resolved = true;
                var lost = Rng.NextItem(tradeableRelics)!;
                string lostName = lost.Title.GetFormattedText();
                await RelicCmd.Remove(lost);
                var gained = TerraEventHelpers.PullRareRelic(player);
                await RelicCmd.Obtain(gained.ToMutable(), player);
                Finish(TLoc.Format($"「{lostName}」没入星辉，池底缓缓浮出一件罕见的珍宝。"));
            } : null),
            Choice("LEAVE", "离开", "不惊动微光，转身离开。", () =>
            {
                if (_resolved) return Task.CompletedTask;
                _resolved = true;
                Finish("你留恋地看了一眼泛光的池水，继续踏上旅途。");
                return Task.CompletedTask;
            })
        ];
    }
}

// ======================== 2. SHADOW ORB / CRIMSON HEART (暗影珠 / 猩红之心) ========================

public sealed class EvilOrb : TerraEvent
{
    private int _smashed;
    private bool IsCrimson => TerraEventHelpers.IsCrimsonWorld(Owner?.RunState.Rng.Seed ?? Game.Run?.Rng.Seed ?? 0UL);
    protected override string EventTitle => IsCrimson ? "猩红之心" : "暗影珠";
    protected override string Intro => IsCrimson
        ? "血肉洞窟的裂缝深处，三颗脉动着的猩红之心悬在半空。每砸碎一颗，地底的低鸣便逼近一分。"
        : "腐化裂隙的岩缝深处，三颗散发诡异紫光的暗影珠静静悬浮。每砸碎一颗，地底的低鸣便逼近一分。";
    public override string PortraitFile => IsCrimson ? "crimson_heart_portrait.png" : "shadow_orb_portrait.png";

    public override MegaCrit.Sts2.Core.Localization.LocString InitialDescription
    {
        get
        {
            TLoc.Put("events", Id.Entry + ".title", EventTitle);
            return TLoc.Text(IsCrimson ? "EvilOrb.crimson.intro" : "EvilOrb.shadow.intro", Intro);
        }
    }

    protected override IReadOnlyList<EventOption> GenerateInitialOptions()
    {
        TLoc.Put("events", Id.Entry + ".title", EventTitle);
        return BuildOptions();
    }

    private IReadOnlyList<EventOption> BuildOptions()
    {
        var player = Owner!;
        var list = new List<EventOption>();
        if (_smashed == 0)
        {
            list.Add(Choice("SMASH1", IsCrimson ? "砸碎第1颗猩红之心" : "砸碎第1颗暗影珠",
                "失去5点生命。获得60金币与1瓶随机泰拉药水。", player.Creature.CurrentHp > 5 ? Smash1 : null));
        }
        else if (_smashed == 1)
        {
            int upgCount = Math.Min(2, player.Deck.Cards.Count(c => c.IsUpgradable));
            bool canRemove = player.Deck.Cards.Any(c => c.IsRemovable);
            string reward2 = IsCrimson
                ? (upgCount > 0 ? TLoc.Format($"随机升级牌组中{upgCount}张牌。") : "当前牌组无可升级的牌。")
                : (canRemove ? "从牌组中移除1张牌。" : "当前牌组无可移除的牌。");
            list.Add(Choice("SMASH2", IsCrimson ? "砸碎第2颗猩红之心" : "砸碎第2颗暗影珠",
                TLoc.Localize("失去8点生命。") + TLoc.Localize(reward2), player.Creature.CurrentHp > 8 && (IsCrimson || canRemove) ? Smash2 : null));
        }
        else if (_smashed == 2)
        {
            list.Add(Choice("SMASH3", IsCrimson ? "砸碎第3颗猩红之心" : "砸碎第3颗暗影珠",
                "失去12点生命。获得1件随机遗物。", player.Creature.CurrentHp > 12 ? Smash3 : null));
        }
        list.Add(Choice("LEAVE", _smashed == 0 ? "离开" : "见好就收",
            _smashed == 0 ? "转身离开裂缝。" : "带着已获取的战利品迅速撤离。", () =>
            {
                if (_busy) return Task.CompletedTask;
                _busy = true;
                Finish(_smashed == 0 ? "你没有去碰那些诡异的核心，悄然离开。" : "远处传来沉闷的震动，你带着战利品迅速撤出了裂隙。");
                return Task.CompletedTask;
            }));
        return list;
    }

    private bool _busy;

    private async Task Smash1()
    {
        if (_busy || _smashed != 0) return;
        _busy = true;
        try
        {
            var player = Owner!;
            _smashed = 1;
            await CreatureCmd.Damage(new ThrowingPlayerChoiceContext(), player.Creature, 5m,
                ValueProp.Unblockable | ValueProp.Unpowered, null, null, null);
            await PlayerCmd.GainGold(60m, player);
            await TerraEventHelpers.GiveTerraPotions(player, Rng, 1);
            SetEventState(TLoc.Dynamic("EvilOrb.after1", "一阵刺骨的寒意顺着脚底爬升……但裂开的壳里滚出了金币与药剂。还要继续砸吗？"), BuildOptions());
        }
        finally { _busy = false; }
    }

    private async Task Smash2()
    {
        if (_busy || _smashed != 1) return;
        var player = Owner!;
        if (player.Creature.CurrentHp <= 8 || (!IsCrimson && !player.Deck.Cards.Any(c => c.IsRemovable)))
        {
            Show(Intro);
            return;
        }
        _busy = true;
        try
        {
            CardModel? removed = null;
            if (!IsCrimson)
            {
                var prefs = new CardSelectorPrefs(TLoc.Text("evil_orb.remove", "选择1张牌移除"), 1, 1)
                {
                    Cancelable = false,
                    RequireManualConfirmation = true
                };
                removed = (await CardSelectCmd.FromDeckForRemoval(player, prefs)).FirstOrDefault();
                if (removed == null || !removed.IsRemovable || !player.Deck.Cards.Contains(removed) ||
                    player.Creature.CurrentHp <= 8)
                {
                    Show(Intro);
                    return;
                }
            }
            _smashed = 2;
            await CreatureCmd.Damage(new ThrowingPlayerChoiceContext(), player.Creature, 8m,
                ValueProp.Unblockable | ValueProp.Unpowered, null, null, null);
            if (removed != null)
            {
                await CardPileCmd.RemoveFromDeck(removed);
            }
            else
            {
                var upgradable = player.Deck.Cards.Where(c => c.IsUpgradable).ToList();
                for (int i = 0; i < 2 && upgradable.Count > 0; i++)
                {
                    var pick = Rng.NextItem(upgradable)!;
                    upgradable.Remove(pick);
                    CardCmd.Upgrade(pick);
                }
            }
            SetEventState(TLoc.Dynamic("EvilOrb.after2", "回声在洞壁间炸开，四周的岩壁都在颤抖……还剩最后一颗核心。"), BuildOptions());
        }
        finally { _busy = false; }
    }

    private async Task Smash3()
    {
        if (_busy || _smashed != 2) return;
        _busy = true;
        try
        {
            var player = Owner!;
            _smashed = 3;
            await CreatureCmd.Damage(new ThrowingPlayerChoiceContext(), player.Creature, 12m,
                ValueProp.Unblockable | ValueProp.Unpowered, null, null, null);
            var relic = TerraEventHelpers.PullRareRelic(player);
            await RelicCmd.Obtain(relic.ToMutable(), player);
            Finish("最后一颗核心轰然碎裂！你在震耳欲聋的咆哮响起前抓起珍宝，飞身跃出裂隙。");
        }
        finally { _busy = false; }
    }
}

// ======================== 3. TRAVELING MERCHANT (旅商 — REPEATABLE WHEN GOLD >= 80, SINGLE-CHOICE) ========================

public sealed class TravelingMerchant : TerraEvent
{
    private bool _resolved;
    internal const int MinGoldThreshold = 80;
    protected override string EventTitle => "旅商";
    protected override string Intro => "戴着羽毛礼帽的旅商卸下沉重的行囊，冲你眨了眨眼：\n“我只在此停留片刻，挑一样带走吧——过了这村可没这店！”";
    public override string PortraitFile => "traveling_merchant_portrait.png";

    public override bool IsAllowed(IRunState runState) =>
        runState.Players.All(p => p.Gold >= MinGoldThreshold);

    protected override IReadOnlyList<EventOption> GenerateInitialOptions()
    {
        var player = Owner!;
        bool canRemove = player.Gold >= 100 && player.Deck.Cards.Any(c => c.IsRemovable);
        return
        [
            Choice("RELIC", "神秘饰品", "花费140金币，获得1件随机泰拉遗物。", player.Gold >= 140 ? async () =>
            {
                if (_resolved) return;
                _resolved = true;
                await PlayerCmd.LoseGold(140m, player, GoldLossType.Spent);
                var relic = TerraEventHelpers.PullCommonOrUncommonRelic(player, Rng, preferTerra: true);
                await RelicCmd.Obtain(relic.ToMutable(), player);
                Finish("旅商满意地掂了掂钱袋，压低帽檐很快消失在岔路尽头。");
            } : null),
            Choice("POTIONS", "炼金礼盒", "花费80金币，获得2瓶随机泰拉药水。", player.Gold >= 80 ? async () =>
            {
                if (_resolved) return;
                _resolved = true;
                await PlayerCmd.LoseGold(80m, player, GoldLossType.Spent);
                await TerraEventHelpers.GiveTerraPotions(player, Rng, 2);
                Finish("旅商递给你两瓶叮当作响的药剂，转身收起行囊扬长而去。");
            } : null),
            Choice("REMOVE", "行囊整理", "花费100金币，从牌组中移除1张牌。", canRemove ? async () =>
            {
                if (_resolved) return;
                var prefs = new CardSelectorPrefs(TLoc.Text("merchant.remove", "选择1张牌交给旅商处理"), 1, 1)
                {
                    Cancelable = true,
                    RequireManualConfirmation = true
                };
                var card = (await CardSelectCmd.FromDeckForRemoval(player, prefs)).FirstOrDefault();
                if (card == null) { Show(Intro); return; }
                _resolved = true;
                await PlayerCmd.LoseGold(100m, player, GoldLossType.Spent);
                await CardPileCmd.RemoveFromDeck(card);
                Finish("旅商接过那张不需要的卡牌塞进皮箱，挥挥手继续赶路去了。");
            } : null),
            Choice("LEAVE", "告别离开", "什么也不买，直接离开。", () =>
            {
                if (_resolved) return Task.CompletedTask;
                _resolved = true;
                Finish("“下次有缘再见咯！”旅商吹着口哨背起行囊离开了。");
                return Task.CompletedTask;
            })
        ];
    }
}

// ======================== 4. DEMON ALTAR / CRIMSON ALTAR (恶魔祭坛 / 猩红祭坛) ========================

public sealed class DemonAltar : TerraEvent
{
    private bool _resolved;
    private bool IsCrimson => TerraEventHelpers.IsCrimsonWorld(Owner?.RunState.Rng.Seed ?? Game.Run?.Rng.Seed ?? 0UL);
    protected override string EventTitle => IsCrimson ? "猩红祭坛" : "恶魔祭坛";
    protected override string Intro => IsCrimson
        ? "血肉洞窟深处，一座长满森白骨刺与转动眼球的猩红祭坛正随着心跳般的律动渗出红光。"
        : "幽暗的岩洞中央，一座长满尖刺与眼瞳的暗紫祭坛正散发着不祥的微光。";
    public override string PortraitFile => IsCrimson ? "crimson_altar_portrait.png" : "demon_altar_portrait.png";

    public override MegaCrit.Sts2.Core.Localization.LocString InitialDescription
    {
        get
        {
            TLoc.Put("events", Id.Entry + ".title", EventTitle);
            return TLoc.Text(IsCrimson ? "DemonAltar.crimson.intro" : "DemonAltar.demon.intro", Intro);
        }
    }

    protected override IReadOnlyList<EventOption> GenerateInitialOptions()
    {
        TLoc.Put("events", Id.Entry + ".title", EventTitle);
        var player = Owner!;
        return
        [
            Choice("OFFER", "献祭精血", "失去16点生命，从3张已升级的稀有牌中选择1张加入牌组。", player.Creature.CurrentHp > 16 ? async () =>
            {
                if (_resolved) return;
                _resolved = true;
                await CreatureCmd.Damage(new ThrowingPlayerChoiceContext(), player.Creature, 16m,
                    ValueProp.Unblockable | ValueProp.Unpowered, null, null, null);
                await TerraEventHelpers.OfferUpgradedRareCardChoice(player, Rng, "选择1张已升级的稀有牌");
                Finish(IsCrimson
                    ? "温热的血雾被祭坛尽数吞噬，一份猩红禁忌之力凝结在掌心。"
                    : "暗紫火焰吞没了你的鲜血，一份禁忌的力量凝结在掌心。");
            } : null),
            Choice("SMASH", "砸碎祭坛", "最大生命值减少8。获得1件随机遗物与80金币。", player.Creature.MaxHp > 10 ? async () =>
            {
                if (_resolved) return;
                _resolved = true;
                await CreatureCmd.LoseMaxHp(new ThrowingPlayerChoiceContext(), player.Creature, 8m, null);
                var relic = TerraEventHelpers.PullRareRelic(player);
                await RelicCmd.Obtain(relic.ToMutable(), player);
                await PlayerCmd.GainGold(80m, player);
                Finish(IsCrimson
                    ? "骨刺与血肉在重击下崩裂，一阵眩晕袭来，但废墟中闪烁着稀有的光泽。"
                    : "祭坛在重击下崩裂，刺骨的反噬掠过全身，但废墟中闪烁着稀有的光泽。");
            } : null),
            Choice("LEAVE", "转身离去", "远离祭坛，安全离开。", () =>
            {
                if (_resolved) return Task.CompletedTask;
                _resolved = true;
                Finish("你克制住了伸手的冲动，快步离开了洞穴。");
                return Task.CompletedTask;
            })
        ];
    }
}

// ======================== 5. DUNGEON ENTRANCE (地牢门口 — OLD MAN & SKELETRON!) ========================

public sealed class DungeonOldManEvent : TerraEvent
{
    private bool _resolved;
    protected override string EventTitle => "地牢门口";
    protected override string Intro => "夜幕下残破的地牢石门前，一位披着褪色红袍的老人拦住了你：\n“若想踏入地牢，先帮我打破这具躯壳上的诅咒吧……”";
    public override string PortraitFile => "dungeon_old_man_portrait.png";
    public override bool IsShared => true;
    public override EncounterModel? CanonicalEncounter => ModelDb.Encounter<SkeletronEncounter>();

    protected override IReadOnlyList<EventOption> GenerateInitialOptions()
    {
        var player = Owner!;
        return
        [
            Choice("CURSE", "解除诅咒", "迎战隐藏强敌「骷髅王」，获胜后获得丰厚奖励。", () =>
            {
                if (_resolved) return Task.CompletedTask;
                _resolved = true;
                var journey = Journey.Read(player);
                journey.SkeletronRewardPending = false;
                journey.Save(player);
                // Exit directly into native Elite-style NRewardsScreen (50 Gold + Relic + 3 upgraded Rare cards + Potion roll)
                EnterCombatWithoutExitingEvent(CanonicalEncounter!, Array.Empty<Reward>(), false);
                return Task.CompletedTask;
            }),
            // Shared event invariant: lock SNEAK uniformly for the whole party if any teammate has <= 10 HP!
            Choice("SNEAK", "趁夜潜入前厅", "失去10点生命，摸走1件随机遗物。",
                player.RunState.Players.All(p => p.Creature.CurrentHp > 10) ? async () =>
            {
                if (_resolved) return;
                _resolved = true;
                await CreatureCmd.Damage(new ThrowingPlayerChoiceContext(), player.Creature, 10m,
                    ValueProp.Unblockable | ValueProp.Unpowered, null, null, null);
                var relic = RelicFactory.PullNextRelicFromFront(player, RelicRarity.Common, r => r is TerraRelic);
                if (relic is not TerraRelic)
                    relic = RelicFactory.PullNextRelicFromFront(player, RelicRarity.Common);
                await RelicCmd.Obtain(relic.ToMutable(), player);
                Finish("地牢守卫的阴风擦伤了你的肩头，但你还是在撤退前抓起了一件遗物。");
            } : null),
            Choice("LEAVE", "听从劝告离开", "回复8点生命，安全离开。", async () =>
            {
                if (_resolved) return;
                _resolved = true;
                await CreatureCmd.Heal(player.Creature, 8m, true);
                Finish("老人默默递来一块干粮并低头叹了口气，你转身离开了阴冷的石门。");
            })
        ];
    }

    public override Task Resume(AbstractRoom exitedRoom)
    {
        if (!IsFinished)
            Finish("诅咒随骷髅王的崩解一同消散。老人在晨光中向你鞠躬致谢，并为你打开了地牢黄金宝箱。");
        return Task.CompletedTask;
    }
}
