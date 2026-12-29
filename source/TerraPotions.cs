using System.Runtime.CompilerServices;
using BaseLib.Abstracts;
using BaseLib.Utils;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.PotionPools;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.ValueProps;

namespace TerraSpire;

[Pool(typeof(SharedPotionPool))]
public abstract class TerraPotion : CustomPotionModel
{
    protected TerraPotion() : base(autoAdd: true)
    {
        TLoc.Put("potions", Id.Entry + ".title", NameZh);
        TLoc.Put("potions", Id.Entry + ".description", DescZh);
    }

    protected abstract string NameZh { get; }
    protected abstract string DescZh { get; }
    internal abstract string ArtKey { get; }
    protected virtual Color SplashColor => new("e6c86e");
    public override PotionUsage Usage => PotionUsage.CombatOnly;
    public override TargetType TargetType => TargetType.AnyPlayer;

    protected void PlaySplash(Creature target) =>
        NCombatRoom.Instance?.PlaySplashVfx(target, SplashColor);
}

// ======================== 10 TERRARIA POTIONS ========================

public sealed class BottledHoney : TerraPotion
{
    protected override string NameZh => "蜂蜜瓶";
    protected override string DescZh => "回复5点生命。若在战斗中使用，额外获得6点格挡。";
    internal override string ArtKey => "bottled_honey";
    protected override Color SplashColor => new("f4b828");
    public override PotionRarity Rarity => PotionRarity.Common;
    public override PotionUsage Usage => PotionUsage.AnyTime;
    public override bool CanBeGeneratedInCombat => false;

    protected override async Task OnUse(PlayerChoiceContext choiceContext, Creature? target)
    {
        AssertValidForTargetedPotion(target);
        PlaySplash(target!);
        await CreatureCmd.Heal(target!, 5m, true);
        if (target!.CombatState != null && CombatManager.Instance.IsInProgress)
            await CreatureCmd.GainBlock(target, 6m, ValueProp.Unpowered, null);
    }
}

public sealed class ManaPotion : TerraPotion
{
    protected override string NameZh => "魔力药水";
    protected override string DescZh => "获得3点能量。本回合你造成的攻击伤害降低25%。";
    internal override string ArtKey => "mana_potion";
    protected override Color SplashColor => new("3c82f6");
    public override PotionRarity Rarity => PotionRarity.Common;
    public override IEnumerable<IHoverTip> ExtraHoverTips => [HoverTipFactory.ForEnergy(this)];

    protected override async Task OnUse(PlayerChoiceContext choiceContext, Creature? target)
    {
        AssertValidForTargetedPotion(target);
        PlaySplash(target!);
        await PlayerCmd.GainEnergy(3m, target!.Player!);
        await PowerCmd.Apply<ManaSicknessPower>(choiceContext, target, 1m, target, null);
    }
}

public sealed class EndurancePotion : TerraPotion
{
    protected override string NameZh => "耐力药水";
    protected override string DescZh => "接下来3回合内，敌人对你造成的每次攻击伤害减少2点。";
    internal override string ArtKey => "endurance_potion";
    protected override Color SplashColor => new("b8c9d9");
    public override PotionRarity Rarity => PotionRarity.Common;

    protected override async Task OnUse(PlayerChoiceContext choiceContext, Creature? target)
    {
        AssertValidForTargetedPotion(target);
        PlaySplash(target!);
        await PowerCmd.Apply<EnduranceBuffPower>(choiceContext, target!, 3m, target, null);
    }
}

public sealed class InfernoPotion : TerraPotion
{
    protected override string NameZh => "狱火药水";
    protected override string DescZh => "你的回合结束时，对所有敌人造成5点伤害。";
    internal override string ArtKey => "inferno_potion";
    protected override Color SplashColor => new("f97316");
    public override PotionRarity Rarity => PotionRarity.Uncommon;

    protected override async Task OnUse(PlayerChoiceContext choiceContext, Creature? target)
    {
        AssertValidForTargetedPotion(target);
        PlaySplash(target!);
        FieldFx.On(target!, "fire_burst", .88f);
        await PowerCmd.Apply<InfernoAuraPower>(choiceContext, target!, 5m, target, null);
    }
}

public sealed class WrathPotion : TerraPotion
{
    protected override string NameZh => "怒气药水";
    protected override string DescZh => "你造成的攻击伤害提高20%。";
    internal override string ArtKey => "wrath_potion";
    protected override Color SplashColor => new("a855f7");
    public override PotionRarity Rarity => PotionRarity.Uncommon;

    protected override async Task OnUse(PlayerChoiceContext choiceContext, Creature? target)
    {
        AssertValidForTargetedPotion(target);
        PlaySplash(target!);
        await PowerCmd.Apply<WrathBuffPower>(choiceContext, target!, 1m, target, null);
    }
}

public sealed class RagePotion : TerraPotion
{
    protected override string NameZh => "暴怒药水";
    protected override string DescZh => "每回合你打出的第1张攻击牌伤害提高50%。";
    internal override string ArtKey => "rage_potion";
    protected override Color SplashColor => new("ef4444");
    public override PotionRarity Rarity => PotionRarity.Uncommon;

    protected override async Task OnUse(PlayerChoiceContext choiceContext, Creature? target)
    {
        AssertValidForTargetedPotion(target);
        PlaySplash(target!);
        await PowerCmd.Apply<RageBuffPower>(choiceContext, target!, 1m, target, null);
    }
}

public sealed class FlaskOfIchor : TerraPotion
{
    protected override string NameZh => "灵液瓶";
    protected override string DescZh => "你的攻击牌每造成1次未被格挡的伤害，对其施加1层易伤。";
    internal override string ArtKey => "flask_of_ichor";
    protected override Color SplashColor => new("facc15");
    public override PotionRarity Rarity => PotionRarity.Uncommon;

    protected override async Task OnUse(PlayerChoiceContext choiceContext, Creature? target)
    {
        AssertValidForTargetedPotion(target);
        PlaySplash(target!);
        await PowerCmd.Apply<IchorImbuePower>(choiceContext, target!, 1m, target, null);
    }
}

public sealed class FlaskOfCursedFlames : TerraPotion
{
    protected override string NameZh => "诅咒焰瓶";
    protected override string DescZh => "你的攻击牌每造成1次未被格挡的伤害，对其施加2层中毒。";
    internal override string ArtKey => "flask_of_cursed_flames";
    protected override Color SplashColor => new("4ade80");
    public override PotionRarity Rarity => PotionRarity.Uncommon;

    protected override async Task OnUse(PlayerChoiceContext choiceContext, Creature? target)
    {
        AssertValidForTargetedPotion(target);
        PlaySplash(target!);
        await PowerCmd.Apply<CursedFlameImbuePower>(choiceContext, target!, 2m, target, null);
    }
}

public sealed class TeleportationPotion : TerraPotion
{
    protected override string NameZh => "传送药水";
    protected override string DescZh => "将手牌洗回抽牌堆，抽5张牌。其中费用最高的2张牌本回合费用-1。";
    internal override string ArtKey => "teleportation_potion";
    protected override Color SplashColor => new("a78bfa");
    public override PotionRarity Rarity => PotionRarity.Rare;

    protected override async Task OnUse(PlayerChoiceContext choiceContext, Creature? target)
    {
        AssertValidForTargetedPotion(target);
        PlaySplash(target!);
        var player = target!.Player!;
        var pcs = player.PlayerCombatState;
        if (pcs == null) return;

        var handCards = pcs.Hand.Cards.ToList();
        if (handCards.Count > 0)
            await CardPileCmd.Add(handCards, PileType.Draw, CardPilePosition.Random, null, skipVisuals: false);

        var drawn = (await CardPileCmd.Draw(choiceContext, 5m, player)).ToList();
        var discountTargets = drawn
            .Where(c => c.Pile?.Type == PileType.Hand && !c.Keywords.Contains(CardKeyword.Unplayable) &&
                        !c.EnergyCost.CostsX && c.EnergyCost.GetResolved() > 0)
            .OrderByDescending(c => c.EnergyCost.GetResolved())
            .Take(2);
        foreach (var card in discountTargets)
            card.EnergyCost.AddThisTurn(-1);
    }
}

public sealed class LuckPotion : TerraPotion
{
    protected override string NameZh => "幸运药水";
    protected override string DescZh => "本场战斗获胜后，额外获得50金币，且本次战利品卡牌奖励全部升级。";
    internal override string ArtKey => "luck_potion";
    protected override Color SplashColor => new("fde047");
    public override PotionRarity Rarity => PotionRarity.Rare;
    public override bool CanBeGeneratedInCombat => false;

    protected override async Task OnUse(PlayerChoiceContext choiceContext, Creature? target)
    {
        AssertValidForTargetedPotion(target);
        PlaySplash(target!);
        await PowerCmd.Apply<LuckBuffPower>(choiceContext, target!, 1m, target, null);
    }
}

// ======================== POTION COMBAT POWERS ========================

internal static class PotionPowerHelpers
{
    internal static bool IsOwnerOrOsty(Creature? dealer, Creature owner) =>
        dealer == owner || (owner.Player?.Osty != null && dealer == owner.Player.Osty);
}

public sealed class ManaSicknessPower : TerraPower
{
    protected override string NameZh => "魔力病";
    protected override string Detail => "本回合你造成的攻击伤害降低25%。";
    public override PowerType Type => PowerType.Debuff;
    public override PowerStackType StackType => PowerStackType.Single;

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? source, CardPlay? play) =>
        PotionPowerHelpers.IsOwnerOrOsty(dealer, Owner) && (target == null || target.Side == CombatSide.Enemy) && props.IsPoweredAttack() ? 0.75m : 1m;

    public override async Task AfterSideTurnEnd(PlayerChoiceContext context, CombatSide side,
        IEnumerable<Creature> participants)
    {
        if (side == CombatSide.Player && participants.Contains(Owner)) await PowerCmd.Remove(this);
    }
}

public sealed class EnduranceBuffPower : TerraPower
{
    protected override string NameZh => "耐力";
    protected override string Detail => TLoc.Format($"敌人对你造成的每次攻击伤害减少2点。剩余{Amount}回合。");
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;

    public override decimal ModifyDamageAdditive(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay) =>
        target == Owner && dealer?.Side == CombatSide.Enemy && props.IsPoweredAttack() ? -2m : 0m;

    public override async Task AfterSideTurnEnd(PlayerChoiceContext context, CombatSide side,
        IEnumerable<Creature> participants)
    {
        if (side != CombatSide.Enemy || Amount <= 0) return;
        if (Amount <= 1) await PowerCmd.Remove(this);
        else await PowerCmd.Decrement(this);
    }
}

public sealed class InfernoAuraPower : TerraPower
{
    protected override string NameZh => "狱火光环";
    protected override string Detail => TLoc.Format($"你的回合结束时，对所有敌人造成{Amount}点伤害。");
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;

    public override async Task BeforeSideTurnEnd(PlayerChoiceContext choiceContext, CombatSide side,
        IEnumerable<Creature> participants)
    {
        if (side != CombatSide.Player || !Owner.IsAlive || Amount <= 0 || !participants.Contains(Owner)) return;
        if (!CombatManager.Instance.IsInProgress) return;
        var enemies = CombatState.Enemies.Where(e => e.IsAlive && e.IsHittable).ToArray();
        if (enemies.Length == 0) return;
        Flash();
        FieldFx.On(Owner, "fire_burst", .88f);
        foreach (var e in enemies)
        {
            if (!CombatManager.Instance.IsInProgress) break;
            if (!e.IsAlive || !e.IsHittable) continue;
            FieldFx.On(e, "fire_tick", .70f);
            await CreatureCmd.Damage(choiceContext, e, Amount, ValueProp.Unpowered, null, null, null);
        }
    }
}

public sealed class WrathBuffPower : TerraPower
{
    protected override string NameZh => "怒气";
    protected override string Detail => TLoc.Format($"你造成的攻击伤害提高{Math.Max(1, Amount) * 20}%。");
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? source, CardPlay? play) =>
        PotionPowerHelpers.IsOwnerOrOsty(dealer, Owner) && (target == null || target.Side == CombatSide.Enemy) && props.IsPoweredAttack()
            ? 1m + 0.20m * Math.Max(1, Amount)
            : 1m;
}

public sealed class RageBuffPower : TerraPower
{
    private int _usedThisTurn;
    protected override string NameZh => "暴怒";
    protected override string Detail => _usedThisTurn >= Math.Max(1, Amount)
        ? "本回合暴怒次数已用尽。下回合重置。"
        : Amount <= 1
            ? "本回合你打出的第1张攻击牌伤害提高50%。"
            : TLoc.Format($"本回合剩余{Math.Max(0, Amount - _usedThisTurn)}张攻击牌伤害提高50%。");
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;

    protected override void DeepCloneFields()
    {
        base.DeepCloneFields();
        _usedThisTurn = 0;
    }

    public override Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> participants, ICombatState state)
    {
        if (side == CombatSide.Player && participants.Contains(Owner)) _usedThisTurn = 0;
        return Task.CompletedTask;
    }

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? source, CardPlay? play) =>
        _usedThisTurn < Math.Max(1, Amount) && PotionPowerHelpers.IsOwnerOrOsty(dealer, Owner) &&
        (target == null || target.Side == CombatSide.Enemy) &&
        source?.Type == CardType.Attack && props.IsPoweredAttack() ? 1.50m : 1m;

    public override Task AfterCardPlayed(PlayerChoiceContext context, CardPlay play)
    {
        if (_usedThisTurn < Math.Max(1, Amount) && play.Card.Owner?.Creature == Owner && play.Card.Type == CardType.Attack)
        {
            _usedThisTurn++;
            Flash();
        }
        return Task.CompletedTask;
    }
}

public sealed class IchorImbuePower : TerraPower
{
    protected override string NameZh => "灵液灌注";
    protected override string Detail => TLoc.Format($"你的攻击牌每造成1次未被格挡的伤害，对其施加{Amount}层易伤。");
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;

    public override async Task AfterDamageGiven(PlayerChoiceContext choiceContext, Creature? dealer,
        DamageResult result, ValueProp props, Creature target, CardModel? cardSource)
    {
        if (!PotionPowerHelpers.IsOwnerOrOsty(dealer, Owner) || cardSource?.Type != CardType.Attack || result.UnblockedDamage <= 0 ||
            !target.IsAlive || target.Side != CombatSide.Enemy)
            return;
        Flash();
        await PowerCmd.Apply<VulnerablePower>(choiceContext, target, Amount, Owner, null);
    }
}

public sealed class CursedFlameImbuePower : TerraPower
{
    protected override string NameZh => "诅咒焰灌注";
    protected override string Detail => TLoc.Format($"你的攻击牌每造成1次未被格挡的伤害，对其施加{Amount}层中毒。");
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;

    public override async Task AfterDamageGiven(PlayerChoiceContext choiceContext, Creature? dealer,
        DamageResult result, ValueProp props, Creature target, CardModel? cardSource)
    {
        if (!PotionPowerHelpers.IsOwnerOrOsty(dealer, Owner) || cardSource?.Type != CardType.Attack || result.UnblockedDamage <= 0 ||
            !target.IsAlive || target.Side != CombatSide.Enemy)
            return;
        Flash();
        await PowerCmd.Apply<PoisonPower>(choiceContext, target, Amount, Owner, null);
    }
}

public sealed class LuckBuffPower : TerraPower
{
    internal sealed class LuckState
    {
        internal int ActiveStacks;
        internal CombatRoom? PendingRewardRoom;
    }
    internal static readonly ConditionalWeakTable<Player, LuckState> States = new();

    protected override string NameZh => "幸运";
    protected override string Detail => TLoc.Format($"本场战斗获胜后，额外获得{Amount * 50}金币，且本次战利品卡牌奖励全部升级。");
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public override bool ShouldPowerBeRemovedAfterOwnerDeath() => false;

    private void SyncStacks(bool allowDecrease = false)
    {
        if (Owner?.Player is not { } player) return;
        var st = States.GetOrCreateValue(player);
        st.ActiveStacks = allowDecrease ? Math.Max(0, Amount) : Math.Max(Amount, st.ActiveStacks);
    }

    public override Task AfterApplied(Creature? applier, CardModel? cardSource)
    {
        SyncStacks(allowDecrease: false);
        return Task.CompletedTask;
    }

    public override Task AfterPowerAmountChanged(PlayerChoiceContext choiceContext, PowerModel power, decimal amount, Creature? applier, CardModel? cardSource)
    {
        if (power == this) SyncStacks(allowDecrease: true);
        return Task.CompletedTask;
    }

    public override Task AfterRemoved(Creature oldOwner)
    {
        // Only zero out if removed mid-combat (e.g. PowerCmd.Remove); during combat-end cleanup IsOverOrEnding is true!
        if (CombatManager.Instance.IsInProgress && !CombatManager.Instance.IsOverOrEnding &&
            oldOwner.Player is { } player && States.TryGetValue(player, out var st))
            st.ActiveStacks = 0;
        return Task.CompletedTask;
    }

    internal static async Task OnCombatVictory(MegaCrit.Sts2.Core.Runs.IRunState run, CombatRoom room)
    {
        foreach (var player in run.Players)
        {
            if (!States.TryGetValue(player, out var st) || st.ActiveStacks <= 0) continue;
            int stacks = st.ActiveStacks;
            st.ActiveStacks = 0;
            st.PendingRewardRoom = room;
            var j = Journey.Read(player);
            j.PendingLuckFloor = Math.Max(1, run.TotalFloor);
            j.Save(player);
            await PlayerCmd.GainGold(stacks * 50m, player);
        }
    }

    internal static void ClearActiveForCombatEnd(MegaCrit.Sts2.Core.Runs.IRunState run)
    {
        foreach (var player in run.Players)
        {
            if (States.TryGetValue(player, out var st))
            {
                st.ActiveStacks = 0;
                st.PendingRewardRoom = null;
            }
            var j = Journey.Read(player);
            if (j.PendingLuckFloor != 0)
            {
                j.PendingLuckFloor = 0;
                j.Save(player);
            }
        }
    }
}

// ======================== POTION TEXTURES, POOL GATING & LUCK REWARD PATCHES ========================

[HarmonyPatch(typeof(PotionModel))]
internal static class TerraPotionImagePatch
{
    internal static Texture2D LoadBottle(TerraPotion potion)
    {
        string rel = Path.Combine("potions", potion.ArtKey + ".png");
        return Art.Texture(File.Exists(Path.Combine(Entry.Directory, "assets", rel)) ? rel : "guide_icon.png");
    }

    internal static Texture2D LoadOutline(TerraPotion potion)
    {
        string rel = Path.Combine("potions", potion.ArtKey + "_outline.png");
        return Art.Texture(File.Exists(Path.Combine(Entry.Directory, "assets", rel)) ? rel : "guide_icon.png");
    }

    [HarmonyPrefix]
    [HarmonyPatch(nameof(PotionModel.Image), MethodType.Getter)]
    private static bool GetImage(PotionModel __instance, ref Texture2D __result)
    {
        if (__instance is not TerraPotion tp) return true;
        __result = LoadBottle(tp);
        return false;
    }

    [HarmonyPrefix]
    [HarmonyPatch(nameof(PotionModel.Outline), MethodType.Getter)]
    private static bool GetOutline(PotionModel __instance, ref Texture2D? __result)
    {
        if (__instance is not TerraPotion tp) return true;
        __result = LoadOutline(tp);
        return false;
    }

    [HarmonyPrefix]
    [HarmonyPatch(nameof(PotionModel.LargeImage), MethodType.Getter)]
    private static bool GetLargeImage(PotionModel __instance, ref Texture2D __result)
    {
        if (__instance is not TerraPotion tp) return true;
        __result = LoadBottle(tp);
        return false;
    }
}

[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.Potions.NPotion), "Reload")]
internal static class TerraNPotionReloadPatch
{
    private static readonly System.Reflection.FieldInfo? ModelField =
        AccessTools.Field(typeof(MegaCrit.Sts2.Core.Nodes.Potions.NPotion), "_model");

    private static void Postfix(MegaCrit.Sts2.Core.Nodes.Potions.NPotion __instance)
    {
        if (!__instance.IsNodeReady()) return;
        if (ModelField?.GetValue(__instance) is not TerraPotion tp) return;
        if (__instance.Image != null) __instance.Image.Texture = TerraPotionImagePatch.LoadBottle(tp);
        if (__instance.Outline != null) __instance.Outline.Texture = TerraPotionImagePatch.LoadOutline(tp);
    }
}

[HarmonyPatch(typeof(PotionFactory), nameof(PotionFactory.GetPotionOptions))]
internal static class TerraPotionPoolFilterPatch
{
    private static void Postfix(Player player, ref IEnumerable<PotionModel> __result)
    {
        // When GlobalPotionPool is false (default) or in co-op, TerraSpire potions ONLY drop/appear inside TerraSpire Act 2!
        if (TerraConfig.EffectiveGlobalPotionPool(player.RunState)) return;
        if (player.RunState.Act is TerraAct) return;
        __result = __result.Where(p => p is not TerraPotion).ToList();
    }
}

[HarmonyPatch(typeof(CardReward), nameof(CardReward.Populate))]
internal static class LuckPotionCardRewardPatch
{
    private static readonly System.Reflection.FieldInfo? CardsField =
        AccessTools.Field(typeof(CardReward), "_cards");

    private static void Postfix(CardReward __instance)
    {
        var player = __instance.Player;
        if (player == null) return;
        if ((__instance.Options.Flags & MegaCrit.Sts2.Core.Runs.CardCreationFlags.IsFromCombat) == 0) return;
        bool hasMemoryLuck = LuckBuffPower.States.TryGetValue(player, out var st) &&
            st.PendingRewardRoom != null && ReferenceEquals(player.RunState.CurrentRoom, st.PendingRewardRoom);
        bool hasSavedLuck = player.RunState.CurrentRoom is CombatRoom &&
            Journey.Read(player).PendingLuckFloor == Math.Max(1, player.RunState.TotalFloor) &&
            Journey.Read(player).PendingLuckFloor > 0;
        if (!hasMemoryLuck && !hasSavedLuck)
            return;
        if (CardsField?.GetValue(__instance) is not List<CardCreationResult> results) return;
        foreach (var res in results)
        {
            if (res.Card != null && res.Card.IsUpgradable && res.Card.CurrentUpgradeLevel == 0)
                CardCmd.Upgrade(res.Card);
        }
    }
}

[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Hooks.Hook), nameof(MegaCrit.Sts2.Core.Hooks.Hook.AfterCombatVictory))]
internal static class LuckPotionVictoryPatch
{
    private static void Postfix(MegaCrit.Sts2.Core.Runs.IRunState runState, ICombatState? combatState,
        CombatRoom room, ref Task __result)
    {
        __result = Chain(__result, runState, room);
    }

    private static async Task Chain(Task original, MegaCrit.Sts2.Core.Runs.IRunState runState, CombatRoom room)
    {
        await original;
        await LuckBuffPower.OnCombatVictory(runState, room);
    }
}

[HarmonyPatch(typeof(CombatManager), nameof(CombatManager.SetUpCombat))]
internal static class LuckPotionCombatSetupPatch
{
    private static void Prefix(CombatState state)
    {
        LuckBuffPower.ClearActiveForCombatEnd(state.RunState);
    }
}
