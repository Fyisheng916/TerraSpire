using BaseLib.Abstracts;
using BaseLib.Utils;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Enchantments;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Models.RelicPools;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Relics;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves.Runs;
using MegaCrit.Sts2.Core.ValueProps;

namespace TerraSpire;

[Pool(typeof(SharedRelicPool))]
public abstract class TerraRelic : CustomRelicModel
{
    protected TerraRelic() : base(autoAdd: true)
    {
        TLoc.Put("relics", Id.Entry + ".title", NameZh);
        if (ClassicDescZh is { } classic)
            EliteRelicRules.Register(Id.Entry + ".description", DescZh, classic);
        else
            TLoc.Put("relics", Id.Entry + ".description", DescZh);
        TLoc.Put("relics", Id.Entry + ".flavor", FlavorZh);
    }

    protected abstract string NameZh { get; }
    protected abstract string DescZh { get; }
    protected virtual string? ClassicDescZh => null;
    protected abstract string FlavorZh { get; }
    internal abstract string ArtKey { get; }
}

// ======================== COMMON RELICS (3) ========================

public sealed class HermesBoots : TerraRelic
{
    private int _cardsThisTurn;
    protected override string NameZh => "赫尔墨斯靴";
    protected override string DescZh => "每回合打出第4张牌时，获得5点格挡。";
    protected override string FlavorZh => "“穿着它能跑得像风一样快——前提是先迈开步子。”";
    internal override string ArtKey => "hermes_boots";
    public override RelicRarity Rarity => RelicRarity.Common;
    public override bool ShowCounter => CombatManager.Instance.IsInProgress;
    public override int DisplayAmount => Math.Min(4, _cardsThisTurn);
    protected override IEnumerable<IHoverTip> ExtraHoverTips => [HoverTipFactory.Static(StaticHoverTip.Block)];

    public override Task BeforeCombatStart()
    {
        _cardsThisTurn = 0;
        Status = RelicStatus.Normal;
        InvokeDisplayAmountChanged();
        return Task.CompletedTask;
    }

    public override Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> participants, ICombatState combatState)
    {
        if (side == CombatSide.Player && participants.Contains(Owner.Creature))
        {
            _cardsThisTurn = 0;
            Status = RelicStatus.Normal;
            InvokeDisplayAmountChanged();
        }
        return Task.CompletedTask;
    }

    public override async Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        if (cardPlay.Card.Owner != Owner || !CombatManager.Instance.IsInProgress) return;
        _cardsThisTurn++;
        Status = _cardsThisTurn == 3 ? RelicStatus.Active : RelicStatus.Normal;
        InvokeDisplayAmountChanged();
        if (_cardsThisTurn == 4)
        {
            Flash();
            await CreatureCmd.GainBlock(Owner.Creature, 5m, ValueProp.Unpowered, null);
        }
    }

    public override Task AfterCombatEnd(CombatRoom room)
    {
        _cardsThisTurn = 0;
        Status = RelicStatus.Normal;
        InvokeDisplayAmountChanged();
        return Task.CompletedTask;
    }
}

public sealed class BandOfRegeneration : TerraRelic
{
    private bool _healedThisCombat;
    protected override string NameZh => "再生手环";
    protected override string DescZh => "在第4回合开始时，回复4点生命。";
    protected override string FlavorZh => "“只要撑得住，伤口终会慢慢愈合。”";
    internal override string ArtKey => "band_of_regeneration";
    public override RelicRarity Rarity => RelicRarity.Common;
    public override bool ShowCounter => CombatManager.Instance.IsInProgress && !_healedThisCombat;
    public override int DisplayAmount => Math.Min(4, Owner?.Creature?.CombatState?.RoundNumber ?? 0);

    public override Task BeforeCombatStart()
    {
        _healedThisCombat = false;
        Status = RelicStatus.Normal;
        InvokeDisplayAmountChanged();
        return Task.CompletedTask;
    }

    public override async Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> participants, ICombatState combatState)
    {
        if (side != CombatSide.Player || _healedThisCombat || !participants.Contains(Owner.Creature)) return;
        Status = combatState.RoundNumber == 3 ? RelicStatus.Active : RelicStatus.Normal;
        InvokeDisplayAmountChanged();
        if (combatState.RoundNumber >= 4 && Owner.Creature.IsAlive)
        {
            _healedThisCombat = true;
            Status = RelicStatus.Normal;
            InvokeDisplayAmountChanged();
            Flash();
            await CreatureCmd.Heal(Owner.Creature, 4m, true);
        }
    }

    public override Task AfterCombatEnd(CombatRoom room)
    {
        _healedThisCombat = false;
        Status = RelicStatus.Normal;
        InvokeDisplayAmountChanged();
        return Task.CompletedTask;
    }
}

public sealed class FeralClaws : TerraRelic
{
    private bool _usedThisTurn;
    protected override string NameZh => "狂爪手套";
    protected override string DescZh => "每回合你打出的第1张攻击牌，伤害增加3点。";
    protected override string FlavorZh => "“丛林神龛深处取出的野性利爪，出招格外凶狠。”";
    internal override string ArtKey => "feral_claws";
    public override RelicRarity Rarity => RelicRarity.Common;

    public override Task BeforeCombatStart()
    {
        _usedThisTurn = false;
        Status = RelicStatus.Active;
        return Task.CompletedTask;
    }

    public override Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> participants, ICombatState combatState)
    {
        if (side == CombatSide.Player && participants.Contains(Owner.Creature))
        {
            _usedThisTurn = false;
            Status = RelicStatus.Active;
        }
        return Task.CompletedTask;
    }

    public override decimal ModifyDamageAdditive(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay) =>
        !_usedThisTurn && (dealer == Owner.Creature || (Owner.Osty != null && dealer == Owner.Osty)) &&
        (target == null || target.Side == CombatSide.Enemy) &&
        cardSource?.Type == CardType.Attack && props.IsPoweredAttack() ? 3m : 0m;

    public override Task AfterCardPlayed(PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        if (!_usedThisTurn && cardPlay.Card.Owner == Owner && cardPlay.Card.Type == CardType.Attack)
        {
            _usedThisTurn = true;
            Status = RelicStatus.Normal;
            Flash();
        }
        return Task.CompletedTask;
    }

    public override Task AfterCombatEnd(CombatRoom room)
    {
        _usedThisTurn = false;
        Status = RelicStatus.Normal;
        return Task.CompletedTask;
    }
}

// ======================== UNCOMMON RELICS (3) ========================

public sealed class ObsidianShield : TerraRelic
{
    protected override string NameZh => "黑曜石盾";
    protected override string DescZh => "每当你被施加负面状态时，下回合开始时获得5点格挡。";
    protected override string FlavorZh => "“钴蓝坚盾与黑曜石熔铸而成，纹丝不动。”";
    internal override string ArtKey => "obsidian_shield";
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    protected override IEnumerable<IHoverTip> ExtraHoverTips => [HoverTipFactory.Static(StaticHoverTip.Block)];

    public override async Task AfterPowerAmountChanged(PlayerChoiceContext choiceContext, PowerModel power,
        decimal amount, Creature? applier, CardModel? cardSource)
    {
        if (!CombatManager.Instance.IsInProgress || power.Owner != Owner.Creature || !power.IsVisible) return;
        // Ignore player's own temporary stat buff expiry (e.g. Flex / Flex Potion / Speed Potion subtracting Str/Dex at turn end).
        bool isSelfTempExpiry = power is StrengthPower or DexterityPower && amount < 0m &&
            applier == Owner.Creature && cardSource == null;
        bool isDebuffApplied =
            (power.Type == MegaCrit.Sts2.Core.Entities.Powers.PowerType.Debuff && amount > 0m) ||
            (power.Type == MegaCrit.Sts2.Core.Entities.Powers.PowerType.Buff && power.AllowNegative && amount < 0m && !isSelfTempExpiry);
        if (!isDebuffApplied) return;
        Flash();
        await PowerCmd.Apply<BlockNextTurnPower>(choiceContext, Owner.Creature, 5m, Owner.Creature, null);
    }
}

public sealed class SharkToothNecklace : TerraRelic
{
    protected override string NameZh => "鲨牙项链";
    protected override string DescZh => "你的攻击牌伤害+1；若目标当前有格挡，改为本次攻击伤害+3。";
    protected override string FlavorZh => "“血月之夜斩获的尖利鲨牙，专破厚重护甲。”";
    internal override string ArtKey => "shark_tooth_necklace";
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    protected override IEnumerable<IHoverTip> ExtraHoverTips => [HoverTipFactory.Static(StaticHoverTip.Block)];

    public override decimal ModifyDamageAdditive(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
    {
        if ((dealer != Owner.Creature && (Owner.Osty == null || dealer != Owner.Osty)) ||
            cardSource?.Type != CardType.Attack || !props.IsPoweredAttack())
            return 0m;
        if (target != null && target.Side != CombatSide.Enemy)
            return 0m;
        return target != null && target.Block > 0 ? 3m : 1m;
    }
}

public sealed class MagicCuffs : TerraRelic
{
    private bool _triggeredThisRound;
    private bool _pendingEnergy;
    protected override string NameZh => "魔法手铐";
    protected override string DescZh => "每轮首次受到未被格挡的敌方攻击伤害后，下回合开始时获得1点能量。";
    protected override string FlavorZh => "“疼痛化作魔力，在金属镣铐间奔涌。”";
    internal override string ArtKey => "magic_cuffs";
    public override RelicRarity Rarity => RelicRarity.Uncommon;
    protected override IEnumerable<IHoverTip> ExtraHoverTips => [HoverTipFactory.ForEnergy(this)];

    public override Task BeforeCombatStart()
    {
        _triggeredThisRound = false;
        _pendingEnergy = false;
        Status = RelicStatus.Normal;
        return Task.CompletedTask;
    }

    public override Task AfterDamageReceived(PlayerChoiceContext choiceContext, Creature target, DamageResult result,
        ValueProp props, Creature? dealer, CardModel? cardSource)
    {
        if (target == Owner.Creature && Owner.Creature.IsAlive && dealer != null && dealer.Side == CombatSide.Enemy &&
            props.IsPoweredAttack() && result.UnblockedDamage > 0 && !_triggeredThisRound)
        {
            _triggeredThisRound = true;
            _pendingEnergy = true;
            Status = RelicStatus.Active;
            Flash();
        }
        return Task.CompletedTask;
    }

    public override async Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> participants, ICombatState combatState)
    {
        if (side != CombatSide.Player || !participants.Contains(Owner.Creature)) return;
        _triggeredThisRound = false;
        if (_pendingEnergy)
        {
            _pendingEnergy = false;
            Status = RelicStatus.Normal;
            if (!Owner.Creature.IsAlive) return;
            Flash();
            await PlayerCmd.GainEnergy(1m, Owner);
        }
    }

    public override Task AfterCombatEnd(CombatRoom room)
    {
        _triggeredThisRound = false;
        _pendingEnergy = false;
        Status = RelicStatus.Normal;
        return Task.CompletedTask;
    }
}

// ======================== RARE RELICS (4 — INCLUDING 3 ELITE TREASURE BAGS) ========================

// A single choice belongs to the run. Menu changes cannot switch rules mid-fight,
// reinterpret a saved counter, or change an existing run when it is continued.
[HarmonyPatch]
internal static class EliteRelicRules
{
    private static bool? _runChoice;
    private static readonly Dictionary<string, (string Modern, string Classic)> Descriptions = new();
    internal static bool Classic => _runChoice ?? TerraConfig.ClassicEliteRelics;

    internal static void Register(string key, string modern, string classic)
    {
        Descriptions[key] = (modern, classic);
        TLoc.Put("relics", key, Classic ? classic : modern);
    }

    internal static void Refresh()
    {
        foreach (var (key, text) in Descriptions)
            TLoc.Put("relics", key, Classic ? text.Classic : text.Modern);
    }

    [HarmonyPrefix, HarmonyPatch(typeof(RunManager), nameof(RunManager.SetUpNewSingleplayer))]
    private static void ChooseForNewRun(RunState state)
    {
        if (state.Players.Count != 1 || !TerraConfig.ClassicEliteRelics) return;
        var player = state.Players[0];
        var journey = Journey.Read(player);
        journey.ClassicEliteRelics = true;
        journey.Save(player);
    }

    // All run types, including saves and replays, enter here with the players restored.
    [HarmonyPostfix, HarmonyPatch(typeof(RunManager), "InitializeShared")]
    private static void EnterRun(RunManager __instance)
    {
        var state = __instance.DebugOnlyGetState();
        _runChoice = HostRules.For(state)?.ClassicEliteRelics
            ?? (state?.Players.Count == 1 && Journey.Read(state.Players[0]).ClassicEliteRelics);
        Refresh();
        if (state == null) return;
        foreach (var player in state.Players)
            player.GetRelic<BrainOfConfusion>()?.RefreshIndicator();
    }

    [HarmonyPostfix, HarmonyPatch(typeof(RunManager), nameof(RunManager.CleanUp))]
    private static void LeaveRun()
    {
        _runChoice = null;
        Refresh();
    }
}

public sealed class WormScarf : TerraRelic
{
    protected override string NameZh => "蠕虫围巾";
    protected override string ClassicDescZh => "不超过5点的未格挡攻击伤害降至1点。";
    protected override string DescZh => "战斗开始时，获得3层【围巾】。";
    protected override string FlavorZh => "“它似乎还在蠕动……”";
    internal override string ArtKey => "worm_scarf";
    public override RelicRarity Rarity => RelicRarity.Rare;
    protected override IEnumerable<IHoverTip> ExtraHoverTips =>
        EliteRelicRules.Classic ? [] : [HoverTipFactory.FromPower<ScarfPower>()];

    public override decimal ModifyHpLostAfterOsty(Creature target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, DamagePreviewTiming timing)
    {
        if (!EliteRelicRules.Classic || target != Owner.Creature || !props.IsPoweredAttack()) return amount;
        if (amount > 1m && amount <= 5m) return 1m;
        return amount;
    }

    public override Task AfterModifyingHpLostAfterOsty()
    {
        Flash();
        return Task.CompletedTask;
    }

    public override Task BeforeCombatStart() =>
        EliteRelicRules.Classic ? Task.CompletedTask : Restore(new ThrowingPlayerChoiceContext(), ScarfPower.MaxLayers);

    // The relic restores even a fully depleted scarf whose power has been removed.
    public override Task AfterPlayerTurnStart(PlayerChoiceContext context, Player player) =>
        !EliteRelicRules.Classic && player == Owner ? Restore(context, 1) : Task.CompletedTask;

    private async Task Restore(PlayerChoiceContext context, int amount)
    {
        var owner = Owner.Creature;
        int gain = Math.Min(amount, ScarfPower.MaxLayers - owner.GetPowerAmount<ScarfPower>());
        if (!owner.IsAlive || gain <= 0) return;
        Flash();
        await PowerCmd.Apply<ScarfPower>(context, owner, gain, owner, null);
    }
}

// Guarantee classic STS1 Torii -> Tungsten Rod ordering regardless of pickup order:
// When a player owns both TungstenRod and WormScarf with TungstenRod acquired earlier,
// hold TungstenRod inside Hook.ModifyHpLost's AfterOsty pass until immediately after WormScarf
// (still strictly before AfterOstyLate / BufferPower!).
// Result: 2-5 unblocked attack damage always becomes 1 (WormScarf) -> 0 (TungstenRod) without consuming Buffer;
// 6 unblocked attack damage stays 6 -> 5 (TungstenRod only).
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyHpLost))]
internal static class WormScarfTungstenOrderPatch
{
    private static bool Prefix(
        IRunState runState,
        ICombatState? combatState,
        Creature target,
        decimal amount,
        ValueProp props,
        Creature? dealer,
        CardModel? cardSource,
        DamagePreviewTiming timing,
        HpLossHookPhase phases,
        out IEnumerable<AbstractModel> modifiers,
        ref decimal __result)
    {
        modifiers = null!;
        var player = target.Player;
        if (!EliteRelicRules.Classic || !props.IsPoweredAttack() ||
            !phases.HasFlag(HpLossHookPhase.AfterOsty) || player == null)
            return true;

        var relics = player.Relics;
        int rodIdx = -1, scarfIdx = -1;
        for (int i = 0; i < relics.Count; i++)
        {
            if (relics[i] is MegaCrit.Sts2.Core.Models.Relics.TungstenRod && rodIdx < 0) rodIdx = i;
            else if (relics[i] is WormScarf && scarfIdx < 0) scarfIdx = i;
        }
        if (rodIdx < 0 || scarfIdx < 0 || scarfIdx < rodIdx)
            return true;

        var list = new List<AbstractModel>();
        decimal cur = amount;

        if (phases.HasFlag(HpLossHookPhase.BeforeOsty))
        {
            foreach (var m in runState.IterateHookListeners(combatState))
            {
                decimal prev = cur;
                cur = m.ModifyHpLostBeforeOsty(target, cur, props, dealer, cardSource, timing);
                if (decimal.Truncate(prev) != decimal.Truncate(cur)) list.Add(m);
            }
            foreach (var m in runState.IterateHookListeners(combatState))
            {
                decimal prev = cur;
                cur = m.ModifyHpLostBeforeOstyLate(target, cur, props, dealer, cardSource, timing);
                if (decimal.Truncate(prev) != decimal.Truncate(cur)) list.Add(m);
            }
        }

        var deferredRods = new List<MegaCrit.Sts2.Core.Models.Relics.TungstenRod>();
        foreach (var m in runState.IterateHookListeners(combatState))
        {
            if (m is MegaCrit.Sts2.Core.Models.Relics.TungstenRod rod && rod.Owner == player)
            {
                deferredRods.Add(rod);
                continue;
            }
            decimal prev = cur;
            cur = m.ModifyHpLostAfterOsty(target, cur, props, dealer, cardSource, timing);
            if (decimal.Truncate(prev) != decimal.Truncate(cur)) list.Add(m);
            if (m is WormScarf scarf && scarf.Owner == player && deferredRods.Count > 0)
            {
                foreach (var rodToRun in deferredRods)
                {
                    decimal rPrev = cur;
                    cur = rodToRun.ModifyHpLostAfterOsty(target, cur, props, dealer, cardSource, timing);
                    if (decimal.Truncate(rPrev) != decimal.Truncate(cur)) list.Add(rodToRun);
                }
                deferredRods.Clear();
            }
        }
        foreach (var rodToRun in deferredRods)
        {
            decimal rPrev = cur;
            cur = rodToRun.ModifyHpLostAfterOsty(target, cur, props, dealer, cardSource, timing);
            if (decimal.Truncate(rPrev) != decimal.Truncate(cur)) list.Add(rodToRun);
        }

        foreach (var m in runState.IterateHookListeners(combatState))
        {
            decimal prev = cur;
            cur = m.ModifyHpLostAfterOstyLate(target, cur, props, dealer, cardSource, timing);
            if (decimal.Truncate(prev) != decimal.Truncate(cur)) list.Add(m);
        }

        modifiers = list;
        __result = cur;
        return false;
    }
}

public sealed class BrainOfConfusion : TerraRelic
{
    private const int Threshold = 5;
    private int _hits;
    private int _turnCounter;
    private BufferPower? _grantedBuffer;
    private int _olderLayers;
    private int _beforeDamage;

    protected override string NameZh => "混乱之脑";
    protected override string ClassicDescZh => "每6回合获得1层无实体。";
    protected override string DescZh => "每累计受到5次未格挡的敌方攻击伤害，获得1层缓冲。该层缓冲抵消伤害时，获得1层【幻象暴击】。";
    protected override string FlavorZh => "“你所击中的，真的是我吗？”";
    internal override string ArtKey => "brain_of_confusion";
    public override RelicRarity Rarity => RelicRarity.Rare;
    public override bool ShowCounter => true;
    public override int DisplayAmount => EliteRelicRules.Classic ? TurnCounter : HitCounter;
    protected override IEnumerable<IHoverTip> ExtraHoverTips =>
        EliteRelicRules.Classic ? [HoverTipFactory.FromPower<IntangiblePower>()] :
        [HoverTipFactory.FromPower<BufferPower>(), HoverTipFactory.FromPower<PhantomCriticalPower>()];

    internal void RefreshIndicator()
    {
        bool ready = EliteRelicRules.Classic ? TurnCounter == 5 : HitCounter == Threshold - 1;
        Status = ready ? RelicStatus.Active : RelicStatus.Normal;
        InvokeDisplayAmountChanged();
    }

    // Both save keys stay independent, including in saves created before the rework.
    [SavedProperty]
    public int TurnCounter
    {
        get => _turnCounter;
        set
        {
            AssertMutable();
            _turnCounter = value;
            RefreshIndicator();
        }
    }

    public override async Task AfterPlayerTurnStart(PlayerChoiceContext context, Player player)
    {
        if (!EliteRelicRules.Classic || player != Owner || !Owner.Creature.IsAlive) return;
        TurnCounter = (TurnCounter + 1) % 6;
        if (TurnCounter != 0) return;
        Flash();
        await PowerCmd.Apply<IntangiblePower>(context, Owner.Creature, 1m, Owner.Creature, null);
    }

    [SavedProperty]
    public int HitCounter
    {
        get => _hits;
        set
        {
            AssertMutable();
            _hits = value;
            RefreshIndicator();
        }
    }

    public override Task BeforeDamageReceived(PlayerChoiceContext context, Creature target, decimal amount,
        ValueProp props, Creature? dealer, CardModel? source)
    {
        if (EliteRelicRules.Classic || target != Owner.Creature) return Task.CompletedTask;
        // Native Buffer merges sources. Consume in acquisition order and follow only
        // this instance so a dispelled or expired stack cannot tag a later Buffer.
        if (_grantedBuffer != target.GetPower<BufferPower>()) _grantedBuffer = null;
        _beforeDamage = _grantedBuffer?.Amount ?? 0;
        return Task.CompletedTask;
    }

    public override async Task AfterDamageReceived(PlayerChoiceContext context, Creature target, DamageResult result,
        ValueProp props, Creature? dealer, CardModel? source)
    {
        if (EliteRelicRules.Classic || target != Owner.Creature || !target.IsAlive || CombatManager.Instance.IsOverOrEnding) return;
        if (_grantedBuffer != null && _beforeDamage > _grantedBuffer.Amount)
        {
            _beforeDamage = 0;
            if (_olderLayers > 0)
            {
                _olderLayers--;
                return;
            }
            _grantedBuffer = null;
            Flash();
            await PowerCmd.Apply<PhantomCriticalPower>(context, target, 1, target, null);
            return;
        }

        if (dealer?.Side != CombatSide.Enemy || !props.IsPoweredAttack() || result.UnblockedDamage <= 0) return;
        HitCounter = (HitCounter + 1) % Threshold;
        if (HitCounter != 0) return;

        Flash();
        _olderLayers = target.GetPowerAmount<BufferPower>();
        await PowerCmd.Apply<BufferPower>(context, target, 1, target, null);
        var buffer = target.GetPower<BufferPower>();
        _grantedBuffer = buffer?.Amount > _olderLayers ? buffer : null;
    }

    public override Task AfterCombatEnd(CombatRoom room)
    {
        _grantedBuffer = null;
        _beforeDamage = _olderLayers = 0;
        return Task.CompletedTask;
    }
}

public sealed class HivePack : TerraRelic
{
    protected override string NameZh => "蜂巢背包";
    protected override string ClassicDescZh => "战斗开始时，获得1层缓冲。";
    protected override string DescZh => "每打出1张技能牌，获得1层【蜂群】。";
    protected override string FlavorZh => "“背包里传来阵阵嗡鸣。它们在等你的信号。”";
    internal override string ArtKey => "hive_pack";
    public override RelicRarity Rarity => RelicRarity.Rare;
    protected override IEnumerable<IHoverTip> ExtraHoverTips =>
        EliteRelicRules.Classic ? [HoverTipFactory.FromPower<BufferPower>()] :
        [HoverTipFactory.FromPower<BeeSwarmPower>(), HoverTipFactory.FromPower<BeeVenomPower>()];

    public override async Task BeforeCombatStart()
    {
        if (!EliteRelicRules.Classic || !Owner.Creature.IsAlive) return;
        Flash();
        await PowerCmd.Apply<BufferPower>(new ThrowingPlayerChoiceContext(), Owner.Creature, 1m, Owner.Creature, null);
    }

    public override async Task AfterCardPlayed(PlayerChoiceContext context, CardPlay play)
    {
        if (EliteRelicRules.Classic) return;
        var owner = Owner.Creature;
        if (play.Card.Owner != Owner || play.Card.Type != CardType.Skill || !owner.IsAlive ||
            CombatManager.Instance.IsOverOrEnding || owner.GetPowerAmount<BeeSwarmPower>() >= BeeSwarmPower.MaxLayers) return;
        Flash();
        await PowerCmd.Apply<BeeSwarmPower>(context, owner, 1, owner, null);
    }
}

public sealed class StarCloak : TerraRelic
{
    private bool _firing;
    protected override string NameZh => "星星斗篷";
    protected override string DescZh => "每当你失去生命时，对所有敌人造成6点伤害。";
    protected override string FlavorZh => "“每次受伤，夜空都会为你降下坠星。”";
    internal override string ArtKey => "star_cloak";
    public override RelicRarity Rarity => RelicRarity.Rare;

    public override async Task AfterDamageReceived(PlayerChoiceContext choiceContext, Creature target, DamageResult result,
        ValueProp props, Creature? dealer, CardModel? cardSource)
    {
        if (_firing || target != Owner.Creature || !Owner.Creature.IsAlive || result.UnblockedDamage <= 0 || !CombatManager.Instance.IsInProgress)
            return;
        var enemies = Owner.Creature.CombatState?.Enemies.Where(e => e.IsAlive && e.IsHittable).ToArray();
        if (enemies == null || enemies.Length == 0) return;
        _firing = true;
        try
        {
            Flash();
            foreach (var e in enemies)
            {
                if (!CombatManager.Instance.IsInProgress) break;
                if (!e.IsAlive || !e.IsHittable) continue;
                FieldFx.On(e, "fire_tick", .72f);
                await CreatureCmd.Damage(choiceContext, e, 6m, ValueProp.Unpowered, Owner.Creature, null, null);
            }
        }
        finally
        {
            _firing = false;
        }
    }
}

// ======================== SHOP RELICS (2) ========================

public sealed class GreedyRing : TerraRelic
{
    private int _goldThisCombat;
    protected override string NameZh => "贪婪戒指";
    protected override string DescZh => "你的攻击牌每造成1次未被格挡的伤害，获得2金币（每场战斗上限40金币）。商店商品价格降低20%。";
    protected override string FlavorZh => "“幸运币、优惠卡与金戒指的三重贪欲结晶。”";
    internal override string ArtKey => "greedy_ring";
    public override RelicRarity Rarity => RelicRarity.Shop;
    public override bool ShowCounter => CombatManager.Instance.IsInProgress;
    public override int DisplayAmount => _goldThisCombat;

    public override Task BeforeCombatStart()
    {
        _goldThisCombat = 0;
        InvokeDisplayAmountChanged();
        return Task.CompletedTask;
    }

    public override async Task AfterDamageGiven(PlayerChoiceContext choiceContext, Creature? dealer, DamageResult result,
        ValueProp props, Creature target, CardModel? cardSource)
    {
        if ((dealer != Owner.Creature && (Owner.Osty == null || dealer != Owner.Osty)) ||
            cardSource?.Type != CardType.Attack || result.UnblockedDamage <= 0 ||
            target.Side != CombatSide.Enemy || _goldThisCombat >= 40)
            return;
        int gain = Math.Min(2, 40 - _goldThisCombat);
        _goldThisCombat += gain;
        InvokeDisplayAmountChanged();
        Flash();
        await PlayerCmd.GainGold(gain, Owner);
    }

    public override decimal ModifyMerchantPrice(Player player, MerchantEntry entry, decimal originalPrice) =>
        player == Owner ? originalPrice * 0.80m : originalPrice;

    public override Task AfterCombatEnd(CombatRoom room)
    {
        _goldThisCombat = 0;
        InvokeDisplayAmountChanged();
        return Task.CompletedTask;
    }
}

public sealed class GuideVoodooDoll : TerraRelic
{
    protected override string NameZh => "向导巫毒娃娃";
    protected override string DescZh => "每场战斗开始时，你失去3点生命，所有敌人失去12%当前生命（首领战中为6%）。";
    protected override string FlavorZh => "“你真是个可怕的人。”";
    internal override string ArtKey => "guide_voodoo_doll";
    public override RelicRarity Rarity => RelicRarity.Shop;

    public override async Task AfterPlayerTurnStart(PlayerChoiceContext choiceContext, Player player)
    {
        if (player != Owner || player.PlayerCombatState?.TurnNumber != 1 || !Owner.Creature.IsAlive) return;
        var cs = Owner.Creature.CombatState;
        if (cs == null) return;
        Flash();
        await CreatureCmd.Damage(choiceContext, Owner.Creature, 3m, ValueProp.Unblockable | ValueProp.Unpowered, null, null, null);
        if (!CombatManager.Instance.IsInProgress || !Owner.Creature.IsAlive) return;
        bool isBoss = cs.Encounter?.RoomType == RoomType.Boss;
        int pct = isBoss ? 6 : 12;
        foreach (var e in cs.Enemies.Where(x => x.IsAlive && x.IsHittable).ToArray())
        {
            if (!CombatManager.Instance.IsInProgress) break;
            if (!e.IsAlive || !e.IsHittable) continue;
            int loss = Math.Max(1, (int)Math.Floor(e.CurrentHp * pct / 100m));
            await CreatureCmd.Damage(choiceContext, e, loss, ValueProp.Unblockable | ValueProp.Unpowered, Owner.Creature, null, null);
        }
    }
}

// ======================== EVENT RELIC (1 — REPLACES VANILLA MANGO/WAFFLE) ========================

public sealed class LifeCrystalRelic : TerraRelic
{
    protected override string NameZh => "生命水晶";
    protected override string DescZh => "拾取时，最大生命值增加18。";
    protected override string FlavorZh => "“地底脉动的红宝石之心，握在手中便能听见回响。”";
    internal override string ArtKey => "life_crystal";
    public override RelicRarity Rarity => RelicRarity.Event;
    public override bool IsAllowedInShops => false;
    public override bool HasUponPickupEffect => true;

    public override async Task AfterObtained()
    {
        Flash();
        await CreatureCmd.GainMaxHp(Owner.Creature, 18m);
    }
}

// ======================== POST-WALL OF FLESH BOSS RELICS (2 — 2-PICK-1 EXCLUSIVE) ========================

public sealed class SelfGrowth : CustomEnchantmentModel
{
    public SelfGrowth()
    {
        TLoc.Put("enchantments", Id.Entry + ".title", "自生长");
        TLoc.Put("enchantments", Id.Entry + ".description", "此牌的伤害或格挡永久+{Amount}。每升级一张牌组中的牌，加成再永久+1。");
    }

    public override bool ShowAmount => true;
    public override bool IsStackable => false;
    protected override string CustomIconPath => ModelDb.Enchantment<Sharp>().IconPath;
    public override bool CanEnchantCardType(CardType cardType) => cardType is CardType.Attack or CardType.Skill;
    public override bool CanEnchant(CardModel card) => base.CanEnchant(card) && card.IsBasicStrikeOrDefend;
    public override decimal EnchantDamageAdditive(decimal originalDamage, ValueProp props) =>
        Card?.IsBasicStrikeOrDefend == true && props.IsPoweredAttack() ? Amount : 0m;
    public override decimal EnchantBlockAdditive(decimal originalBlock) =>
        Card?.IsBasicStrikeOrDefend == true ? Amount : 0m;
}

public sealed class Pwnhammer : TerraRelic
{
    protected override string NameZh => "神锤";
    protected override string DescZh => "拾取时，升级牌组中至多2张牌。在休息处锻造时，可额外升级1张牌。";
    protected override string FlavorZh => "“击碎祭坛的圣锤，每一次落锤都能淬炼双倍锋芒。”";
    internal override string ArtKey => "pwnhammer";
    public override RelicRarity Rarity => RelicRarity.Rare;
    public override bool IsAllowedInShops => false;
    public override bool HasUponPickupEffect => true;

    public override async Task AfterObtained()
    {
        int upgradable = Owner.Deck.Cards.Count(c => c.IsUpgradable);
        if (upgradable <= 0) return;
        Flash();
        int maxPick = Math.Min(2, upgradable);
        var prefs = new CardSelectorPrefs(CardSelectorPrefs.UpgradeSelectionPrompt, 0, maxPick)
        {
            Cancelable = true,
            RequireManualConfirmation = true,
        };
        var selected = (await CardSelectCmd.FromDeckForUpgrade(Owner, prefs)).ToList();
        if (selected.Count > 0)
            CardCmd.Upgrade(selected, MegaCrit.Sts2.Core.Nodes.CommonUi.CardPreviewStyle.HorizontalLayout);
    }
}

public sealed class DemonHeart : TerraRelic
{
    protected override string NameZh => "恶魔之心";
    protected override string DescZh => "拾取时，为你牌组中所有未附魔的打击与防御附魔「自生长 3」。";
    protected override string FlavorZh => "“自血肉墙灰烬中搏动不止的暗紫核心，滋养着最朴素的招式。”";
    internal override string ArtKey => "demon_heart";
    public override RelicRarity Rarity => RelicRarity.Rare;
    public override bool IsAllowedInShops => false;
    public override bool HasUponPickupEffect => true;
    public override bool ShowCounter => Owner != null && Owner.Deck.Cards.Any(c => c.IsBasicStrikeOrDefend && c.Enchantment is SelfGrowth);
    public override int DisplayAmount => Owner?.Deck.Cards
        .Where(c => c.IsBasicStrikeOrDefend)
        .Select(c => c.Enchantment)
        .OfType<SelfGrowth>()
        .Select(sg => sg.Amount)
        .DefaultIfEmpty(3)
        .Max() ?? 3;
    internal void RefreshCounter() => InvokeDisplayAmountChanged();
    protected override IEnumerable<IHoverTip> ExtraHoverTips => [.. HoverTipFactory.FromEnchantment<SelfGrowth>(3)];

    public override Task AfterObtained()
    {
        var targets = Owner.Deck.Cards
            .Where(c => c.IsBasicStrikeOrDefend && c.Enchantment == null)
            .ToList();
        if (targets.Count == 0) return Task.CompletedTask;
        Flash();
        foreach (var card in targets)
            CardCmd.Enchant<SelfGrowth>(card, 3m);
        InvokeDisplayAmountChanged();
        SelfGrowthVfxHelper.Play(Owner, targets);
        return Task.CompletedTask;
    }

    public override Task AfterCardChangedPilesLate(CardModel card, PileType oldPileType, AbstractModel? clonedBy)
    {
        if (card.Owner == Owner && (oldPileType == PileType.Deck || card.Pile?.Type == PileType.Deck))
            InvokeDisplayAmountChanged();
        return Task.CompletedTask;
    }
}

// ======================== GUIDE ACT-2 ENTRY SOUVENIR RELICS (4 — COSMETIC EASTER EGGS) ========================

public abstract class TerraSouvenirRelic : TerraRelic
{
    protected override string FlavorZh => "“向导塞给你的纪念品，似乎并没有什么实际用处。”";
    public override RelicRarity Rarity => RelicRarity.Event;
    public override bool IsAllowedInShops => false;
}

public sealed class CopperShortswordRelic : TerraSouvenirRelic
{
    protected override string NameZh => "铜短剑";
    protected override string DescZh => "这是天顶剑99%的力量来源？";
    internal override string ArtKey => "copper_shortsword";
}

public sealed class ZenithRelic : TerraSouvenirRelic
{
    protected override string NameZh => "天顶剑";
    protected override string DescZh => "向导曾拿着一把很帅气的大剑，他告诉我用木锤敲祭坛就能获得";
    internal override string ArtKey => "zenith";
}

public sealed class StarCannonRelic : TerraSouvenirRelic
{
    protected override string NameZh => "星星炮";
    protected override string DescZh => "我曾用这把武器挑战过骷髅王，只可惜我打的是传奇模式。不愧为囊的过分的波斯";
    internal override string ArtKey => "star_cannon";
}

public sealed class MoonLordWhipRelic : TerraSouvenirRelic
{
    protected override string NameZh => "月总鞭";
    protected override string DescZh => "这是来自最终敌人的一件战利品……可是为什么老是有人说它很招笑呢";
    internal override string ArtKey => "moon_lord_whip";
}

// ======================== RELIC TEXTURES, FRAIL IMMUNITY, POOL GATING & TREASURE BAGS ========================

[HarmonyPatch(typeof(RelicModel))]
internal static class TerraRelicImagePatch
{
    private static readonly Dictionary<string, Texture2D> Cache = new();

    private static Texture2D LoadMipmapped(string rel)
    {
        if (Cache.TryGetValue(rel, out var hit) && GodotObject.IsInstanceValid(hit)) return hit;
        string full = Path.Combine(Entry.Directory, "assets", rel);
        if (!File.Exists(full)) return Art.Texture("guide_icon.png");
        using var img = Image.LoadFromFile(full);
        if (img == null || img.IsEmpty()) return Art.Texture("guide_icon.png");
        img.GenerateMipmaps();
        return Cache[rel] = ImageTexture.CreateFromImage(img);
    }

    internal static Texture2D LoadIcon(TerraRelic relic) => LoadMipmapped(Path.Combine("relics", relic.ArtKey + ".png"));
    internal static Texture2D LoadBigIcon(TerraRelic relic)
    {
        string bigRel = Path.Combine("relics", "big", relic.ArtKey + ".png");
        return File.Exists(Path.Combine(Entry.Directory, "assets", bigRel)) ? LoadMipmapped(bigRel) : LoadIcon(relic);
    }
    internal static Texture2D LoadOutline(TerraRelic relic) => LoadMipmapped(Path.Combine("relics", relic.ArtKey + "_outline.png"));
    internal static Texture2D LoadEnchantIcon(string file) => LoadMipmapped(Path.Combine("icons", file));

    [HarmonyPrefix]
    [HarmonyPatch(nameof(RelicModel.Icon), MethodType.Getter)]
    private static bool GetIcon(RelicModel __instance, ref Texture2D __result)
    {
        if (__instance is not TerraRelic tr) return true;
        __result = LoadIcon(tr);
        return false;
    }

    [HarmonyPrefix]
    [HarmonyPatch(nameof(RelicModel.IconOutline), MethodType.Getter)]
    private static bool GetOutline(RelicModel __instance, ref Texture2D __result)
    {
        if (__instance is not TerraRelic tr) return true;
        __result = LoadOutline(tr);
        return false;
    }

    [HarmonyPrefix]
    [HarmonyPatch(nameof(RelicModel.BigIcon), MethodType.Getter)]
    private static bool GetBigIcon(RelicModel __instance, ref Texture2D __result)
    {
        if (__instance is not TerraRelic tr) return true;
        __result = LoadBigIcon(tr);
        return false;
    }
}

[HarmonyPatch(typeof(NRelic), "Reload")]
internal static class TerraNRelicReloadPatch
{
    private static readonly System.Reflection.FieldInfo? ModelField = AccessTools.Field(typeof(NRelic), "_model");
    private static readonly System.Reflection.FieldInfo? SizeField = AccessTools.Field(typeof(NRelic), "_iconSize");

    private static void Postfix(NRelic __instance)
    {
        if (!__instance.IsNodeReady()) return;
        if (ModelField?.GetValue(__instance) is not TerraRelic tr) return;
        bool isLarge = SizeField?.GetValue(__instance) is NRelic.IconSize sz && sz == NRelic.IconSize.Large;
        var iconTex = isLarge ? TerraRelicImagePatch.LoadBigIcon(tr) : TerraRelicImagePatch.LoadIcon(tr);
        if (__instance.Icon != null)
        {
            __instance.Icon.Texture = iconTex;
            __instance.Icon.TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps;
        }
        if (__instance.Outline != null)
        {
            __instance.Outline.Visible = !isLarge;
            if (!isLarge)
            {
                __instance.Outline.Texture = TerraRelicImagePatch.LoadOutline(tr);
                __instance.Outline.TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps;
            }
        }
    }
}

[HarmonyPatch(typeof(RelicFactory))]
internal static class TerraRelicPoolFilterPatch
{
    internal static Func<RelicModel, bool> Wrap(IRunState runState, Func<RelicModel, bool>? orig)
    {
        bool allowTerra = TerraConfig.EffectiveGlobalRelicPool(runState) || runState.Act is TerraAct;
        return r =>
        {
            // LifeCrystalRelic is event-only; WormScarf, BrainOfConfusion, HivePack are Act 2 Elite Treasure Bag exclusives;
            // Pwnhammer and DemonHeart are Wall of Flesh Boss 2-pick-1 exclusives; TerraSouvenirRelic are Guide entry gifts!
            if (r is LifeCrystalRelic or WormScarf or BrainOfConfusion or HivePack or Pwnhammer or DemonHeart or TerraSouvenirRelic) return false;
            if (!allowTerra && r is TerraRelic) return false;
            return orig == null || orig(r);
        };
    }

    [HarmonyPrefix]
    [HarmonyPatch(nameof(RelicFactory.PullNextRelicFromFront),
        new[] { typeof(Player), typeof(RelicRarity), typeof(Func<RelicModel, bool>) })]
    private static void FilterFront(Player player, ref Func<RelicModel, bool> filter) =>
        filter = Wrap(player.RunState, filter);

    [HarmonyPrefix]
    [HarmonyPatch(nameof(RelicFactory.PullNextRelicFromBack),
        new[] { typeof(Player), typeof(RelicRarity), typeof(Func<RelicModel, bool>) })]
    private static void FilterBack(Player player, ref Func<RelicModel, bool> filter) =>
        filter = Wrap(player.RunState, filter);
}

// Also filter RelicGrabBag directly so Treasure Chests (TreasureRoomRelicSynchronizer) never leak
// Act 2 Elite-exclusive relics (WormScarf/BrainOfConfusion/HivePack) or normal TerraRelics into Act 1/3!
[HarmonyPatch(typeof(RelicGrabBag))]
internal static class TerraRelicGrabBagFilterPatch
{
    [HarmonyPrefix]
    [HarmonyPatch(nameof(RelicGrabBag.PullFromFront),
        new[] { typeof(RelicRarity), typeof(Func<RelicModel, bool>), typeof(IRunState) })]
    private static void FilterGrabFront(ref Func<RelicModel, bool> filter, IRunState runState) =>
        filter = TerraRelicPoolFilterPatch.Wrap(runState, filter);

    [HarmonyPrefix]
    [HarmonyPatch(nameof(RelicGrabBag.PullFromBack),
        new[] { typeof(RelicRarity), typeof(Func<RelicModel, bool>), typeof(IRunState) })]
    private static void FilterGrabBack(ref Func<RelicModel, bool> filter, IRunState runState) =>
        filter = TerraRelicPoolFilterPatch.Wrap(runState, filter);
}

// 3-Elite Treasure Bag (2-pick-1 LinkedRewardSet):
// Eater -> WormScarf, Brain -> BrainOfConfusion, Queen Bee -> HivePack
[HarmonyPatch(typeof(RewardsSet), nameof(RewardsSet.WithRewardsFromRoom))]
internal static class TerraEliteTreasureBagPatch
{
    private static void Postfix(RewardsSet __instance, AbstractRoom room)
    {
        if (room is not CombatRoom cr) return;
        // Skeletron (DungeonOldManEvent) drops a dedicated Elite-style loot screen:
        // 50 Gold + Random Relic + 3-pick-1 Upgraded Rare Card (+ native Elite potion roll).
        // Uses native CardReward(CardCreationOptions, ...) with IsCardReward so PrismaticGem,
        // QuestionCard, SingingBowl, etc. all apply natively!
        if (cr.Encounter is SkeletronEncounter)
        {
            var skPlayer = __instance.Player;
            int goldIdx = __instance.Rewards.FindIndex(r => r is GoldReward);
            var goldReward = new GoldReward(50, skPlayer);
            if (goldIdx >= 0) __instance.Rewards[goldIdx] = goldReward;
            else __instance.Rewards.Insert(0, goldReward);

            if (!__instance.Rewards.Any(r => r is RelicReward))
                __instance.Rewards.Add(new RelicReward(skPlayer));

            var rareOptions = CardCreationOptions.ForRoom(skPlayer, RoomType.Boss)
                .WithFlags(CardCreationFlags.IsCardReward | CardCreationFlags.IsFromCombat);
            var rareReward = new CardReward(rareOptions, 3, skPlayer);
            rareReward.AfterGenerated += () =>
            {
                foreach (var card in rareReward.Cards)
                    if (card.IsUpgradable && card.CurrentUpgradeLevel == 0)
                        CardCmd.Upgrade(card);
            };
            int cardIdx = __instance.Rewards.FindIndex(r => r is CardReward);
            if (cardIdx >= 0) __instance.Rewards[cardIdx] = rareReward;
            else __instance.Rewards.Add(rareReward);
            return;
        }
        // Wall of Flesh drops an exclusive 2-pick-1 Boss Relic LinkedRewardSet (Pwnhammer vs DemonHeart)
        if (cr.Encounter is WallEncounter)
        {
            var owner = __instance.Player;
            if (WallRelicChoice.Claimed(owner) || __instance.Rewards.Any(WallRelicChoice.ContainsChoice)) return;
            var choice = TerraLinkedRewardSetSyncPatch.Create([
                new RelicReward(ModelDb.Relic<Pwnhammer>().ToMutable(), owner),
                new RelicReward(ModelDb.Relic<DemonHeart>().ToMutable(), owner)
            ], owner);
            int insertAt = __instance.Rewards.FindIndex(r => r is GoldReward) + 1;
            __instance.Rewards.Insert(insertAt, choice);
            return;
        }
        RelicModel? signature = cr.Encounter switch
        {
            EaterEncounter => ModelDb.Relic<WormScarf>(),
            BrainEncounter => ModelDb.Relic<BrainOfConfusion>(),
            QueenEncounter => ModelDb.Relic<HivePack>(),
            _ => null
        };
        if (signature == null) return;
        var player = __instance.Player;
        if (player.Relics.Any(r => r.Id == signature.Id)) return;

        int relicIdx = __instance.Rewards.FindIndex(r => r is RelicReward);
        if (relicIdx < 0) return;

        // Prevent the paired random RelicReward from rolling the same signature relic
        player.RelicGrabBag.Remove(signature);
        player.RunState.SharedRelicGrabBag.Remove(signature);

        var normalRelic = __instance.Rewards[relicIdx];
        var bagRelic = new RelicReward(signature.ToMutable(), player);
        __instance.Rewards[relicIdx] = TerraLinkedRewardSetSyncPatch.Create([bagRelic, normalRelic], player);
    }
}

// A reward screen can be rebuilt or a second click can arrive while the
// hammer's card picker is open. The choice belongs to the player, not the UI.
// In v0.115 even a failed OnSelect removes a child. Reject stale input before that.
[HarmonyPatch(typeof(Reward), nameof(Reward.SelectUnsynchronized))]
internal static class WallRelicChoice
{
    private sealed class Pending { internal int Active; }
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Player, Pending> InFlight = new();

    private static bool OwnsEither(Player player) => player.Relics.Any(r => r is Pwnhammer or DemonHeart);
    internal static bool Claimed(Player player) => OwnsEither(player) || Journey.Read(player).WallRelicClaimed;

    internal static bool IsOption(Reward reward) => reward is RelicReward { Relic: Pwnhammer or DemonHeart };
    internal static bool ContainsChoice(Reward reward) => IsOption(reward) ||
        reward is LinkedRewardSet pair && pair.Rewards.Any(IsOption);

    private static bool Prefix(Reward __instance, ref Task<bool> __result, out Pending? __state)
    {
        __state = null;
        if (!IsOption(__instance)) return true;
        var player = __instance.Player;
        var pending = InFlight.GetValue(player, static _ => new Pending());
        if (Claimed(player) || Interlocked.CompareExchange(ref pending.Active, 1, 0) != 0)
        {
            __result = Task.FromResult(false);
            return false;
        }
        __state = pending;
        return true;
    }

    private static void Postfix(Reward __instance, ref Task<bool> __result, Pending? __state)
    {
        if (__state != null) __result = Finish(__result, __instance.Player, __state);
    }

    private static async Task<bool> Finish(Task<bool> selection, Player player, Pending pending)
    {
        try
        {
            bool taken = await selection;
            if (taken)
            {
                var journey = Journey.Read(player);
                journey.WallRelicClaimed = true;
                journey.Save(player);
            }
            return taken;
        }
        finally
        {
            Volatile.Write(ref pending.Active, 0);
        }
    }
}

// Align 2-pick-1 LinkedRewardSet relic buttons to full NRewardButton width (402x86)
// instead of shrinking them 20px narrower inside MarginContainer, while expanding
// the dark grouping backdrop 10px outward on left/right for a uniform 10px border.
// Also fixes the vanilla STS2 v0.115 signal-arity bug where NLinkedRewardSet.Reload
// connected 0-arg Callable.From(GetReward) to 1-arg NRewardButton.RewardClaimed(button),
// causing the linked reward box to linger on screen after claiming one option.
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.Rewards.NLinkedRewardSet), "Reload")]
internal static class TerraLinkedRewardSetLayoutPatch
{
    private static void Postfix(MegaCrit.Sts2.Core.Nodes.Rewards.NLinkedRewardSet __instance)
    {
        if (!TerraLinkedRewardSetSyncPatch.Owns(__instance.LinkedRewardSet)) return;
        Callable.From(() => ApplyFullWidthLayout(__instance)).CallDeferred();
    }

    private static void ApplyFullWidthLayout(MegaCrit.Sts2.Core.Nodes.Rewards.NLinkedRewardSet node)
    {
        if (!GodotObject.IsInstanceValid(node) || node.IsQueuedForDeletion()) return;
        var pair = node.LinkedRewardSet;
        if (pair.SuccessfullySelected || (WallRelicChoice.ContainsChoice(pair) && WallRelicChoice.Claimed(pair.Player)))
        {
            node.EmitSignal(MegaCrit.Sts2.Core.Nodes.Rewards.NLinkedRewardSet.SignalName.RewardClaimed, node);
            node.QueueFree();
            return;
        }

        node.ClipContents = false;
        if (node.GetParent() is Control parentCtrl)
            parentCtrl.ClipContents = false;

        bool claimed = false;
        var margin = node.GetNodeOrNull<MarginContainer>("MarginContainer");
        if (margin != null)
        {
            margin.AddThemeConstantOverride("margin_left", 0);
            margin.AddThemeConstantOverride("margin_right", 0);
            margin.AddThemeConstantOverride("margin_top", 10);
            margin.AddThemeConstantOverride("margin_bottom", 10);

            var rewardBox = margin.GetNodeOrNull<VBoxContainer>("RewardContainer");
            if (rewardBox != null)
            {
                rewardBox.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                foreach (var child in rewardBox.GetChildren())
                {
                    if (child is Control btn)
                    {
                        float h = Math.Max(86f, btn.CustomMinimumSize.Y);
                        btn.CustomMinimumSize = new Vector2(402f, h);
                        btn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                    }
                    if (child is MegaCrit.Sts2.Core.Nodes.Rewards.NRewardButton rbtn)
                    {
                        // Remove only v0.115's zero-argument GetReward handler.
                        // The C# signal bridge and any other mods' listeners must stay connected.
                        var signal = MegaCrit.Sts2.Core.Nodes.Rewards.NRewardButton.SignalName.RewardClaimed;
                        foreach (var conn in rbtn.GetSignalConnectionList(signal))
                        {
                            if (!conn.TryGetValue("callable", out var value) || value.VariantType != Variant.Type.Callable)
                                continue;
                            var callback = value.AsCallable();
                            if (callback.Delegate is Action handler && ReferenceEquals(handler.Target, node) &&
                                handler.Method.Name == "GetReward" && rbtn.IsConnected(signal, callback))
                                rbtn.Disconnect(signal, callback);
                        }
                        rbtn.RewardClaimed += _ =>
                        {
                            if (claimed || !GodotObject.IsInstanceValid(node)) return;
                            claimed = true;
                            node.EmitSignal(MegaCrit.Sts2.Core.Nodes.Rewards.NLinkedRewardSet.SignalName.RewardClaimed, node);
                            if (GodotObject.IsInstanceValid(node) && !node.IsQueuedForDeletion())
                                node.QueueFree();
                        };
                    }
                }
            }
        }

        var bg = node.GetNodeOrNull<ColorRect>("ColorRect");
        if (bg != null && bg.GetNodeOrNull("TerraExpandedBackdrop") == null)
        {
            Color origColor = bg.Color;
            bg.Color = Colors.Transparent;
            bg.ClipContents = false;

            var expanded = new ColorRect
            {
                Name = "TerraExpandedBackdrop",
                Color = origColor,
                MouseFilter = Control.MouseFilterEnum.Ignore,
                AnchorLeft = 0f,
                AnchorTop = 0f,
                AnchorRight = 1f,
                AnchorBottom = 1f,
                OffsetLeft = -10f,
                OffsetRight = 10f,
                OffsetTop = 0f,
                OffsetBottom = 0f,
            };
            bg.AddChild(expanded);
        }

        // margin_top reduced from 15 -> 10, so shift ChainContainer up 5px to stay dead-center on the seam
        var chain = node.GetNodeOrNull<Control>("Control/ChainContainer");
        if (chain != null)
            chain.OffsetTop -= 5f;
    }
}

// Enable full Co-op Multiplayer synchronization for LinkedRewardSet (Elite Treasure Bags & Wall of Flesh 2-pick-1).
// Vanilla RewardsSetSynchronizer.SelectLocalReward only searches top-level RewardsSet.Rewards (returning -1 for nested
// LinkedRewardSet children, throwing InvalidOperationException on remote peers). We encode nested (outerIndex, innerIndex)
// into 8-bit RewardSelectedMessage.rewardIndex = 64 + outerIndex * 4 + innerIndex (strictly in [64, 127]), decode on remote
// peers, and finalize SuccessfullySelected + OnSkipped() identically on all peers!
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Multiplayer.Game.RewardsSetSynchronizer))]
internal static class TerraLinkedRewardSetSyncPatch
{
    private const int EncodedBase = 64;
    private const int InnerStride = 4;

    // One gate per player's linked pair. Keep it across UI reloads, never across rewards.
    private sealed class Claim { public int Started; }
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<LinkedRewardSet, Claim> Claims = new();
    internal static LinkedRewardSet Create(List<Reward> rewards, Player owner)
    {
        var linked = new LinkedRewardSet(rewards, owner);
        Claims.Add(linked, new Claim());
        return linked;
    }
    internal static bool Owns(LinkedRewardSet? linked) => linked != null && Claims.TryGetValue(linked, out _);

    private static readonly Type SyncType = typeof(MegaCrit.Sts2.Core.Multiplayer.Game.RewardsSetSynchronizer);
    private static readonly System.Reflection.FieldInfo? NetServiceField = AccessTools.Field(SyncType, "_netService");
    private static readonly System.Reflection.FieldInfo? MsgBufferField = AccessTools.Field(SyncType, "_messageBuffer");
    private static readonly System.Reflection.MethodInfo? GetRewardStateMethod = AccessTools.Method(SyncType, "GetRewardStateForPlayer");
    private static readonly System.Reflection.MethodInfo? CompleteIfNeededMethod = AccessTools.Method(SyncType, "CompleteRewardsSetIfNecessary");
    private static readonly System.Reflection.PropertyInfo? LocalPlayerProp = AccessTools.Property(SyncType, "LocalPlayer");
    private static readonly System.Reflection.FieldInfo? RewardSelectedField = AccessTools.Field(typeof(Reward), "<SuccessfullySelected>k__BackingField");
    private static readonly System.Reflection.MethodInfo? SelectStateRewardMethod =
        SyncType.GetMethods(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            .FirstOrDefault(m => m.Name == "SelectRewardForPlayer" &&
                m.GetParameters() is { Length: 2 } ps && ps[1].ParameterType == typeof(Reward));

    private static (object? setState, RewardsSet? set) GetTopSetState(object sync, Player player)
    {
        var playerState = GetRewardStateMethod?.Invoke(sync, [player]);
        if (playerState == null) return (null, null);
        var stackObj = AccessTools.Field(playerState.GetType(), "rewardsStack")?.GetValue(playerState) as System.Collections.IList;
        if (stackObj == null || stackObj.Count == 0) return (null, null);
        var topState = stackObj[stackObj.Count - 1];
        var set = topState != null ? AccessTools.Field(topState.GetType(), "set")?.GetValue(topState) as RewardsSet : null;
        return (topState, set);
    }

    [HarmonyPrefix]
    [HarmonyPatch("SelectLocalReward", new[] { typeof(Reward) })]
    private static bool PrefixSelectLocal(
        MegaCrit.Sts2.Core.Multiplayer.Game.RewardsSetSynchronizer __instance,
        Reward reward,
        ref Task<bool> __result)
    {
        if (reward?.ParentRewardSet is not LinkedRewardSet linked || !Claims.TryGetValue(linked, out var claim)) return true;
        __result = Task.FromResult(false);
        if (linked.SuccessfullySelected || Volatile.Read(ref claim.Started) != 0 ||
            (WallRelicChoice.IsOption(reward) && WallRelicChoice.Claimed(reward.Player)) ||
            LocalPlayerProp?.GetValue(__instance) is not Player localPlayer) return false;
        var (setState, set) = GetTopSetState(__instance, localPlayer);
        if (setState == null || set == null) return false;

        int outerIdx = set.Rewards.IndexOf(linked);
        int innerIdx = -1;
        for (int i = 0; i < linked.Rewards.Count; i++)
            if (ReferenceEquals(linked.Rewards[i], reward)) { innerIdx = i; break; }
        if (outerIdx < 0 || innerIdx < 0 || outerIdx >= 16 || innerIdx >= InnerStride) return false;

        int encodedIndex = EncodedBase + outerIdx * InnerStride + innerIdx;
        if (NetServiceField?.GetValue(__instance) is not MegaCrit.Sts2.Core.Multiplayer.Game.INetGameService net ||
            MsgBufferField?.GetValue(__instance) is not MegaCrit.Sts2.Core.Multiplayer.Game.RunLocationTargetedMessageBuffer buf)
            return false;
        __result = SelectLinkedAsync(__instance, setState, linked, reward, claim,
            () => net.SendMessage(new MegaCrit.Sts2.Core.Multiplayer.Messages.Game.Sync.RewardSelectedMessage
            {
                location = buf.CurrentLocation,
                setId = set.Id,
                rewardIndex = encodedIndex
            }));
        return false;
    }

    // The native handler buffers future sets but drops the set id before dispatch.
    // A late duplicate must never select a reward from the next room's stack.
    [HarmonyPrefix]
    [HarmonyPatch("HandleRewardSelectedMessage")]
    private static bool IgnoreCompletedSet(
        MegaCrit.Sts2.Core.Multiplayer.Game.RewardsSetSynchronizer __instance,
        MegaCrit.Sts2.Core.Multiplayer.Messages.Game.Sync.RewardSelectedMessage __0,
        ulong __1, IPlayerCollection ____playerCollection)
    {
        if (__0.rewardIndex < EncodedBase || __0.rewardIndex >= EncodedBase + 16 * InnerStride) return true;
        var player = ____playerCollection.GetPlayer(__1);
        return player == null || !__instance.IsRewardsSetCompleted(player, __0.setId);
    }

    [HarmonyPrefix]
    [HarmonyPatch("SelectRewardForPlayer", new[] { typeof(Player), typeof(int) })]
    private static bool PrefixSelectRemote(
        MegaCrit.Sts2.Core.Multiplayer.Game.RewardsSetSynchronizer __instance,
        Player player,
        int rewardIndex,
        ref Task __result)
    {
        if (rewardIndex < EncodedBase || rewardIndex >= EncodedBase + 16 * InnerStride) return true;
        int offset = rewardIndex - EncodedBase;
        int outerIdx = offset / InnerStride;
        int innerIdx = offset % InnerStride;
        var (setState, set) = GetTopSetState(__instance, player);
        if (setState == null || set == null || outerIdx < 0 || outerIdx >= set.Rewards.Count) return true;
        if (set.Rewards[outerIdx] is not LinkedRewardSet linked || !Claims.TryGetValue(linked, out var claim)) return true;
        // The native selector removes the chosen child, shifting the sibling into its slot.
        __result = Task.CompletedTask;
        if (linked.SuccessfullySelected || Volatile.Read(ref claim.Started) != 0 ||
            innerIdx >= linked.Rewards.Count) return false;

        var innerReward = linked.Rewards[innerIdx];
        __result = SelectLinkedAsync(__instance, setState, linked, innerReward, claim);
        return false;
    }

    private static async Task<bool> SelectLinkedAsync(
        MegaCrit.Sts2.Core.Multiplayer.Game.RewardsSetSynchronizer sync,
        object setState,
        LinkedRewardSet linked,
        Reward innerReward, Claim claim, Action? send = null)
    {
        if (SelectStateRewardMethod == null || RewardSelectedField == null || CompleteIfNeededMethod == null ||
            linked.SuccessfullySelected || innerReward.SuccessfullySelected ||
            Interlocked.CompareExchange(ref claim.Started, 1, 0) != 0) return false;
        try
        {
            send?.Invoke();
            if (!await (Task<bool>)SelectStateRewardMethod.Invoke(sync, [setState, innerReward])!) return false;
            RewardSelectedField.SetValue(linked, true);
            linked.OnSkipped();
            CompleteIfNeededMethod.Invoke(sync, [setState]);
            return true;
        }
        finally
        {
            if (!linked.SuccessfullySelected && !innerReward.SuccessfullySelected)
                Volatile.Write(ref claim.Started, 0);
        }
    }
}

// Prevent random-target attacks (e.g. Defect's FlakCannon, SwordBoomerang, RipAndTear) from wasting hits
// on closed / permanently broken WallEyes (which are alive in CombatState.Enemies but IsHittable == false).
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Commands.Builders.AttackCommand), "GetPossibleTargets")]
internal static class TerraRandomTargetFilterPatch
{
    private static void Postfix(
        MegaCrit.Sts2.Core.Commands.Builders.AttackCommand __instance,
        ref IReadOnlyList<Creature> __result)
    {
        if (!__instance.IsRandomlyTargeted || __result == null || __result.Count == 0) return;
        if (!__result.Any(c => c.Monster is WallEye && !c.IsHittable)) return;
        var filtered = __result.Where(c => c.IsHittable).ToList();
        if (filtered.Count > 0)
            __result = filtered;
    }
}

// Custom icon rendering for SelfGrowth enchantment (tooltip + card ribbon + NCardEnchantVfx animation)
[HarmonyPatch]
internal static class SelfGrowthIconPatch
{
    private static readonly System.Reflection.FieldInfo? EnchantIconField = AccessTools.Field(typeof(NCard), "_enchantmentIcon");
    private static readonly System.Reflection.FieldInfo? VfxCardField = AccessTools.Field(typeof(MegaCrit.Sts2.Core.Nodes.Vfx.NCardEnchantVfx), "_cardModel");
    private static readonly System.Reflection.FieldInfo? VfxIconField = AccessTools.Field(typeof(MegaCrit.Sts2.Core.Nodes.Vfx.NCardEnchantVfx), "_enchantmentIcon");
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TextureRect, CanvasItem.TextureFilterEnum[]> OrigIconFilter = new();

    [HarmonyPrefix]
    [HarmonyPatch(typeof(EnchantmentModel), nameof(EnchantmentModel.HoverTip), MethodType.Getter)]
    private static bool GetHoverTip(EnchantmentModel __instance, ref HoverTip __result)
    {
        if (__instance is not SelfGrowth sg) return true;
        __result = new HoverTip(sg.Title, sg.DynamicDescription, TerraRelicImagePatch.LoadEnchantIcon("enchant_self_growth.png"));
        return false;
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(NCard), "UpdateEnchantmentVisuals")]
    private static void UpdateCardIcon(NCard __instance)
    {
        if (EnchantIconField?.GetValue(__instance) is not TextureRect icon) return;
        if (__instance.Model?.Enchantment is SelfGrowth)
        {
            if (!OrigIconFilter.TryGetValue(icon, out _))
                OrigIconFilter.Add(icon, [icon.TextureFilter]);
            icon.Texture = TerraRelicImagePatch.LoadEnchantIcon("enchant_self_growth.png");
            icon.TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps;
        }
        else if (OrigIconFilter.TryGetValue(icon, out var saved))
        {
            icon.TextureFilter = saved[0];
        }
    }

    [HarmonyPostfix]
    [HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.Vfx.NCardEnchantVfx), "_Ready")]
    private static void UpdateEnchantVfxIcon(MegaCrit.Sts2.Core.Nodes.Vfx.NCardEnchantVfx __instance)
    {
        if (VfxCardField?.GetValue(__instance) is not CardModel card || card.Enchantment is not SelfGrowth) return;
        if (VfxIconField?.GetValue(__instance) is TextureRect icon)
        {
            icon.Texture = TerraRelicImagePatch.LoadEnchantIcon("enchant_self_growth.png");
            icon.TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps;
        }
    }
}

internal static class SelfGrowthVfxHelper
{
    internal static void Play(Player owner, IReadOnlyList<CardModel> cards)
    {
        if (cards.Count == 0 || !MegaCrit.Sts2.Core.Context.LocalContext.IsMe(owner)) return;
        var globalUi = MegaCrit.Sts2.Core.Nodes.NRun.Instance?.GlobalUi;
        if (globalUi == null) return;

        Control container;
        if (cards.Count <= 5)
        {
            container = globalUi.CardPreviewContainer;
        }
        else if (cards.Count <= 10)
        {
            var grid = globalUi.GridCardPreviewContainer;
            grid.ForceMaxColumnsUntilEmpty(Math.Min(5, (cards.Count + 1) / 2));
            container = grid;
        }
        else
        {
            // 11+ Strikes/Defends (e.g. Giant Gashapon): use vanilla Poisson-disc MessyCardPreviewContainer
            // so cards never overflow off the top/bottom of the viewport.
            container = globalUi.MessyCardPreviewContainer;
        }

        foreach (var card in cards)
        {
            var vfx = MegaCrit.Sts2.Core.Nodes.Vfx.NCardEnchantVfx.Create(card);
            if (vfx != null)
                container.AddChild(vfx);
        }
    }
}

// Permanent Deck upgrade tracker for SelfGrowth:
// Patch CardModel.UpgradeInternal(bool silent) directly so EVERY permanent Deck upgrade
// (Campfire Smith, Pwnhammer, Events, Relics, AND third-party mod cards like Watcher's Lesson Learned
// that may call UpgradeInternal directly or during combat ending) triggers SelfGrowth reliably!
[HarmonyPatch(typeof(CardModel), nameof(CardModel.UpgradeInternal))]
internal static class SelfGrowthUpgradePatch
{
    private static void Prefix(CardModel __instance, out int __state)
    {
        __state = (__instance.Pile?.Type == PileType.Deck &&
                   __instance.Owner != null &&
                   !__instance.IsClone &&
                   __instance.UpgradePreviewType == CardUpgradePreviewType.None)
            ? __instance.CurrentUpgradeLevel
            : -1;
    }

    private static void Postfix(CardModel __instance, int __state)
    {
        if (__state < 0) return;
        var player = __instance.Owner;
        if (player == null || __instance.Pile?.Type != PileType.Deck) return;
        int delta = __instance.CurrentUpgradeLevel - __state;
        if (delta <= 0) return;

        int gain = delta;
        bool grewAny = false;
        foreach (var deckCard in player.Deck.Cards)
        {
            if (deckCard.IsBasicStrikeOrDefend && deckCard.Enchantment is SelfGrowth sg)
            {
                sg.Amount += gain;
                sg.RecalculateValues();
                deckCard.DynamicVars.RecalculateForUpgradeOrEnchant();
                deckCard.UpdateDynamicVarPreview(CardPreviewMode.None, null, deckCard.DynamicVars);
                grewAny = true;
            }
        }
        if (CombatManager.Instance.IsInProgress && player.PlayerCombatState != null)
        {
            foreach (var combatCard in player.PlayerCombatState.AllCards)
            {
                if (combatCard.IsBasicStrikeOrDefend && combatCard.Enchantment is SelfGrowth csg)
                {
                    csg.Amount += gain;
                    csg.RecalculateValues();
                    combatCard.DynamicVars.RecalculateForUpgradeOrEnchant();
                    combatCard.UpdateDynamicVarPreview(CardPreviewMode.Normal, null, combatCard.DynamicVars);
                    if (NCard.FindOnTable(combatCard) is { } cardNode && GodotObject.IsInstanceValid(cardNode))
                        cardNode.UpdateVisuals(combatCard.Pile?.Type ?? PileType.Hand, CardPreviewMode.Normal);
                    grewAny = true;
                }
            }
        }
        if (grewAny && player.Relics.OfType<DemonHeart>().FirstOrDefault() is { } demonHeart)
        {
            demonHeart.RefreshCounter();
            demonHeart.Flash();
        }
    }
}

// Pwnhammer: allows selecting up to 2 cards to upgrade in one Rest Site Smith screen.
[HarmonyPatch(typeof(SmithRestSiteOption), nameof(SmithRestSiteOption.OnSelect))]
internal static class PwnhammerSmithPatch
{
    private static readonly System.Reflection.FieldInfo? SelectionField = AccessTools.Field(typeof(SmithRestSiteOption), "_selection");
    private static readonly System.Reflection.PropertyInfo? OwnerProp = AccessTools.Property(typeof(RestSiteOption), "Owner");

    private static bool Prefix(SmithRestSiteOption __instance, ref Task<bool> __result)
    {
        if (OwnerProp?.GetValue(__instance) is not Player owner) return true;
        var hammer = owner.Relics.OfType<Pwnhammer>().FirstOrDefault();
        if (hammer == null) return true;
        __result = SmithWithPwnhammer(__instance, owner, hammer);
        return false;
    }

    private static async Task<bool> SmithWithPwnhammer(SmithRestSiteOption option, Player owner, Pwnhammer hammer)
    {
        int upgradable = owner.Deck.Cards.Count(c => c.IsUpgradable);
        int maxPick = Math.Min(2, Math.Max(1, upgradable));
        var prefs = new CardSelectorPrefs(CardSelectorPrefs.UpgradeSelectionPrompt, 1, maxPick)
        {
            Cancelable = true,
            RequireManualConfirmation = true,
        };
        var selected = (await CardSelectCmd.FromDeckForUpgrade(owner, prefs)).ToList();
        SelectionField?.SetValue(option, (IEnumerable<CardModel>)selected);
        if (selected.Count == 0) return false;
        hammer.Flash();
        foreach (var card in selected)
            CardCmd.Upgrade(card, CardPreviewStyle.None);
        await Hook.AfterRestSiteSmith(owner.RunState, owner);
        return true;
    }
}
