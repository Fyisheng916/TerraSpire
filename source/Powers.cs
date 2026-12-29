using BaseLib.Abstracts;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.ValueProps;

namespace TerraSpire;

public abstract class TerraPower : CustomPowerModel
{
    public string IconFile => FieldArt.PowerIcon(this, FallbackIcon);
    private string FallbackIcon => this switch
    {
        EnemyTrait when Owner?.Monster is TerraMonster monster => monster switch
        {
            QueenBee => "status_queen_honey_guard_icon.png",
            HoneyBee => "status_queen_honey_brew_icon.png",
            HoneySac => "status_queen_honey_sac_icon.png",
            EaterSegment segment => segment.Head ? "status_eater_head_weakpoint_icon.png" : "status_eater_magic_saliva_icon.png",
            Brain => "status_brain_eye_phase_icon.png",
            Creeper => "status_brain_eye_phase_icon.png",
            Skeletron => "status_skeletron_hands_guard_icon.png",
            WallOfFlesh => "status_wall_phase_rage_icon.png",
            WallEye eye => eye.PermanentlyBroken ? "status_wall_eye_permanent_break_icon.png" : "status_wall_eye_closed_icon.png",
            Hungry => "status_wall_hungry_guard_icon.png",
            _ => monster.SpriteKey + "_icon.png"
        },
        BaitTarget => "blood_zombie_icon.png",
        FireMark => "imp_icon.png",
        MeadowWind => "dandelion_icon.png",
        AirborneEye => "eye_icon.png",
        SandMomentum => "charger_icon.png",
        RainArmor => "raincoat_zombie_icon.png",
        LocalHex or LinkedCards => "status_skill_hex_icon.png",
        SkillHex => "status_skill_hex_icon.png",
        StickySlime => "status_sticky_slime_icon.png",
        SlowSickles or SickleWarning => "status_demon_sickle_icon.png",
        RockShell => "status_rock_shell_icon.png",
        TerraPoison => "status_poison_icon.png",
        SegmentedPower => "status_eater_blood_equalize_icon.png",
        CautiousSteps => "status_cautious_steps_icon.png",
        BrainShell or ConfusedBrain => "brain_icon.png",
        BrainBuffer => "status_brain_buffer_pulse_icon.png",
        MentalConfusion => "status_brain_confusion_icon.png",
        CorruptionCurse => "status_wall_corruption_flame_icon.png",
        CrimsonIchor => "status_wall_crimson_ichor_icon.png",
        ExposedSkull => "status_skeletron_exposed_skull_icon.png",
        BeeVenomPower => "status_queen_poison_needle_icon.png",
        ManaSicknessPower => "potions/mana_sickness_icon.png",
        EnduranceBuffPower => "potions/endurance_potion_icon.png",
        InfernoAuraPower => "potions/inferno_potion_icon.png",
        WrathBuffPower => "potions/wrath_potion_icon.png",
        RageBuffPower => "potions/rage_potion_icon.png",
        IchorImbuePower => "potions/flask_of_ichor_icon.png",
        CursedFlameImbuePower => "potions/flask_of_cursed_flames_icon.png",
        LuckBuffPower => "potions/luck_potion_icon.png",
        _ => "guide_icon.png"
    };
    protected Creature? SafeOwner => IsMutable ? Owner : null;
    protected abstract string NameZh { get; }
    protected abstract string Detail { get; }
    public override LocString Title => TLoc.Dynamic(GetType().Name + ".title", NameZh);
    public override LocString Description => TLoc.Dynamic(GetType().Name + ".description", Detail);
    public override PowerStackType StackType => PowerStackType.Counter;
    public override string? CustomPackedIconPath => ModelDb.Power<WeakPower>().PackedIconPath;
    public override string? CustomBigIconPath => ModelDb.Power<WeakPower>().ResolvedBigIconPath;
}

public sealed class TerraPoison : TerraPower
{
    protected override string NameZh => "中毒";
    protected override string Detail => "你的回合开始时失去等于层数的生命，然后层数减少1。战斗结束后清除。";
    public override PowerType Type => PowerType.Debuff;
    public override async Task AfterPlayerTurnStart(PlayerChoiceContext ctx, Player player)
    {
        if (player.Creature != Owner || Amount <= 0) return;
        await CreatureCmd.Damage(ctx, Owner, Amount, ValueProp.Unpowered | ValueProp.Unblockable, null, null, null);
        if (Owner.IsAlive) await PowerCmd.Decrement(this);
    }
}

public sealed class SickleWarning : TerraPower
{
    protected override string NameZh => "悬浮魔镰";
    protected override string Detail => "每累计受到20点来自攻击牌的生命伤害，击碎一把魔镰。剩余魔镰各造成6基础伤害。";
    public override PowerType Type => PowerType.Buff;
}

public sealed class SegmentedPower : TerraPower
{
    protected override string NameZh => "分节躯体";
    protected override string Detail => SafeOwner?.Monster is EaterSegment segment && segment.Head
        ? "受到的攻击伤害提高20%。每回合开始前各条虫链均分生命。"
        : "与相邻体节连成虫链。每回合开始前各条虫链内部均分生命；断开中间体节可将虫链一分为二。";
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;
}

public sealed class SalivaCharged : TerraPower
{
    protected override string NameZh => "魔唾液";
    protected override string Detail => "下回合喷吐魔唾液，回复等同于对你造成伤害的生命。";
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;
}

public sealed class BrainShell : TerraPower
{
    protected override string NameZh => "血肉帷幕";
    protected override string Detail => "飞眼怪存活时，本体无法失去生命。";
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;
}

// Legacy power kept only for backwards compatibility; no longer applied by Brain.
public sealed class ConfusedBrain : TerraPower
{
    protected override string NameZh => "混乱之脑";
    protected override string Detail => "已由混乱缓冲替代。";
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;
}

public sealed class ExposedSkull : TerraPower
{
    public override Task AfterRemoved(Creature oldOwner)
    {
        if (oldOwner.Monster is Skeletron skel) HdArt.Loop(oldOwner.GetCreatureNode()?.Visuals, skel.VisualLoopState);
        return Task.CompletedTask;
    }
    protected override string NameZh => "旋转破绽";
    protected override string Detail => "本回合受到的攻击伤害增加25%。";
    public override PowerType Type => PowerType.Debuff;
    public override PowerStackType StackType => PowerStackType.Single;
    private bool _playerHadTurn;
    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props, Creature? dealer, CardModel? source, CardPlay? play) =>
        target == Owner && props.IsPoweredAttack() ? 1.25m : 1m;
    public override async Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> participants, ICombatState state)
    {
        if (side == CombatSide.Player) _playerHadTurn = true;
        else if (_playerHadTurn) await PowerCmd.Remove(this);
    }
}

public sealed class BeeVenomPower : TerraPower
{
    protected override string NameZh => "蜂毒";
    protected override string Detail => TLoc.Format($"你的回合结束时，受到{Amount}点伤害。");
    public override PowerType Type => PowerType.Debuff;
    public override PowerStackType StackType => PowerStackType.Counter;

    public override async Task AfterSideTurnEnd(PlayerChoiceContext context, CombatSide side,
        IEnumerable<Creature> participants)
    {
        if (side != CombatSide.Player || Amount <= 0 || !Owner.IsAlive || !participants.Contains(Owner)) return;
        if (CombatManager.Instance.IsOverOrEnding || Owner.CombatState?.Enemies.Any(e => e.IsAlive) != true) return;
        Flash();
        FieldFx.On(Owner, "queen_poison_mist", .65f);
        await CreatureCmd.Damage(context, Owner, Amount, ValueProp.Unpowered, null, null, null);
    }
}

public sealed class EnemyTrait : TerraPower
{
    private GraniteGolem? Granite => IsMutable ? Owner?.Monster as GraniteGolem : null;
    public override PowerStackType StackType => Granite != null ? PowerStackType.Counter : PowerStackType.Single;
    public override int DisplayAmount => Granite?.Remaining ?? base.DisplayAmount;
    internal void RefreshDisplay() => InvokeDisplayAmountChanged();
    protected override IEnumerable<IHoverTip> ExtraHoverTips =>
        IsMutable && Owner?.Monster is QueenBee ? [HoverTipFactory.FromCard<QueenStinger>()] : base.ExtraHoverTips;
    protected override string NameZh => SafeOwner?.Monster is TerraMonster monster ? monster.TraitName : "特性";
    protected override string Detail => SafeOwner?.Monster is TerraMonster monster ? monster.TraitText : "怪物的特殊行动。";
    public override PowerType Type => PowerType.Buff;
}

public sealed class SkillHex : TerraPower
{
    private bool _playerHadTurn;
    protected override string NameZh => "咒缚";
    protected override string Detail => "本回合首次打出技能后，弃牌堆加入1张眩晕。";
    public override PowerType Type => PowerType.Debuff;
    public override PowerStackType StackType => PowerStackType.Single;
    public override async Task AfterCardPlayed(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Card.Owner?.Creature != Owner || play.Card.Type != CardType.Skill) return;
        await CardPileCmd.AddToCombatAndPreview<MegaCrit.Sts2.Core.Models.Cards.Dazed>([Owner],
            PileType.Discard, 1, null);
        await PowerCmd.Remove(this);
    }
    public override Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> participants, ICombatState state)
    { if (side == CombatSide.Player) _playerHadTurn = true; return Task.CompletedTask; }
    public override async Task AfterSideTurnEnd(PlayerChoiceContext context, CombatSide side, IEnumerable<Creature> participants)
    { if (side == CombatSide.Player && _playerHadTurn && participants.Contains(Owner)) await PowerCmd.Remove(this); }
}

public sealed class SlowSickles : TerraPower
{
    protected override string NameZh => "魔镰";
    protected override string Detail => TLoc.Format($"{Amount}次行动后，额外攻击{(SafeOwner?.Monster is TerraMonster m ? AscensionTuning.Damage(m, "SCYTHE", 6) : 6) + (SafeOwner?.GetPower<StrengthPower>()?.Amount ?? 0)}×2。");
    public override PowerType Type => PowerType.Buff;
}

public sealed class RockShell : TerraPower
{
    protected override string NameZh => "岩壳";
    protected override string Detail => "受到的攻击伤害减少50%。行动时解除。";
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;
}

public sealed class CautiousSteps : TerraPower
{
    protected override string NameZh => "亦步亦趋";
    protected override string Detail => TLoc.Format($"当前受到的攻击伤害为{Factor * 100:0}%。每回合增加10%，最高150%。");
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single;
    public decimal Factor => Math.Min(1.5m, .6m + .1m * (Math.Max(1, SafeOwner?.Player?.PlayerCombatState?.TurnNumber ?? 1) - 1));
    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props, Creature? dealer, CardModel? source, CardPlay? play) =>
        target == Owner && dealer?.Monster is WallOfFlesh or WallEye or Hungry && props.IsPoweredAttack() ? Factor : 1m;
}

public sealed class CorruptionCurse : TerraPower
{
    protected override string NameZh => "诅咒焰";
    protected override string Detail => TLoc.Format($"每打出一张牌受到1点伤害。你造成的攻击伤害提高25%。剩余{Amount}回合。");
    // Field-rule choice (not pure enemy debuff): must NOT be accidentally consumed/negated by Artifact!
    public override PowerType Type => PowerType.None;

    public override Task AfterApplied(Creature? applier, CardModel? cardSource)
    {
        FieldFx.On(Owner, "corruption_cursed_flame_start", .75f);
        return Task.CompletedTask;
    }

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? source, CardPlay? play) =>
        (dealer == Owner || (Owner.Player?.Osty != null && dealer == Owner.Player.Osty)) &&
        (target == null || target.Side == CombatSide.Enemy) && props.IsPoweredAttack() ? 1.25m : 1m;

    public override async Task AfterCardPlayed(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Card.Owner?.Creature != Owner || play.Card is WorldEvilChoiceCard) return;
        if (!Owner.IsAlive || CombatManager.Instance.IsOverOrEnding || Owner.CombatState?.Enemies.Any(e => e.IsAlive) != true) return;
        FieldFx.On(Owner, "corruption_cursed_flame_card_trigger", .60f);
        await CreatureCmd.Damage(context, Owner, 1, ValueProp.Unpowered, null, null, null);
    }

    public override async Task AfterSideTurnEnd(PlayerChoiceContext context, CombatSide side,
        IEnumerable<Creature> participants)
    {
        if (side != CombatSide.Enemy || Amount <= 0) return;
        if (Amount <= 1) await PowerCmd.Remove(this);
        else await PowerCmd.Decrement(this);
    }
}

public sealed class CrimsonIchor : TerraPower
{
    protected override string NameZh => "灵液雨";
    protected override string Detail => TLoc.Format($"从卡牌获得的格挡减少1点。敌人造成的攻击伤害降低25%。剩余{Amount}回合。");
    // Field-rule choice: never blocked by Artifact, and modifies card block directly without leaking Dexterity!
    public override PowerType Type => PowerType.None;

    public override Task AfterApplied(Creature? applier, CardModel? cardSource)
    {
        FieldFx.On(Owner, "crimson_ichor_rain_start", .80f);
        return Task.CompletedTask;
    }

    public override Task AfterRemoved(Creature oldOwner)
    {
        FieldFx.On(oldOwner, "crimson_ichor_rain_end", .80f);
        return Task.CompletedTask;
    }

    public override decimal ModifyBlockAdditive(Creature target, decimal block, ValueProp props,
        CardModel? cardSource, CardPlay? cardPlay) =>
        target == Owner && props.IsPoweredCardOrMonsterMoveBlock() ? -1m : 0m;

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? source, CardPlay? play) =>
        target == Owner && dealer?.Side == CombatSide.Enemy && props.IsPoweredAttack() ? .75m : 1m;

    public override async Task AfterSideTurnEnd(PlayerChoiceContext context, CombatSide side,
        IEnumerable<Creature> participants)
    {
        if (side != CombatSide.Enemy || Amount <= 0) return;
        if (Amount <= 1) await PowerCmd.Remove(this);
        else await PowerCmd.Decrement(this);
    }
}

public sealed class BrainBuffer : TerraPower
{
    private int _hits;
    private int _prevBuffer;
    protected override string NameZh => "混乱之脑";
    protected override string Detail => TLoc.Format($"每受到3次实际伤害后，获得1层缓冲。还需受到{3 - _hits}次伤害触发。");
    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;
    public override int DisplayAmount => Math.Max(1, 3 - _hits);

    protected override void DeepCloneFields()
    {
        base.DeepCloneFields();
        _hits = 0;
        _prevBuffer = 0;
    }

    public override Task BeforeDamageReceived(PlayerChoiceContext context, Creature target, decimal amount,
        ValueProp props, Creature? dealer, CardModel? source)
    {
        if (target == Owner) _prevBuffer = Owner.GetPowerAmount<BufferPower>();
        return Task.CompletedTask;
    }

    public override async Task AfterDamageReceived(PlayerChoiceContext context, Creature target,
        DamageResult result, ValueProp props, Creature? dealer, CardModel? source)
    {
        if (target != Owner || !Owner.IsAlive) return;
        int curBuffer = Owner.GetPowerAmount<BufferPower>();
        if (_prevBuffer > 0 && curBuffer < _prevBuffer)
        {
            _prevBuffer = curBuffer;
            HdArt.Once(Owner.GetCreatureNode()?.Visuals, "phase2_dodge", "phase2_idle");
            return;
        }
        if (result.UnblockedDamage <= 0) return;
        _hits++;
        if (_hits >= 3)
        {
            _hits = 0;
            InvokeDisplayAmountChanged();
            if (Owner.GetPowerAmount<BufferPower>() < 1)
                await PowerCmd.Apply<BufferPower>(context, Owner, 1, Owner, null);
            HdArt.Once(Owner.GetCreatureNode()?.Visuals, "buffer_pulse", "phase2_idle");
            Flash();
        }
        else
        {
            InvokeDisplayAmountChanged();
        }
    }
}

public sealed class MentalConfusion : TerraPower
{
    private sealed class CardMutation
    {
        internal int DamageDelta;
        internal int BlockDelta;
        internal HitCountVar? HitCountVar;
        internal decimal HitCountDelta;
        internal decimal MutatedHitCountBase;
        internal Dictionary<Type, int>? PowerDeltas;
    }

    private Dictionary<CardModel, CardMutation> _mutations = new();
    private int _rolledTurn = -1;

    protected override void DeepCloneFields()
    {
        base.DeepCloneFields();
        _mutations = new();
        _rolledTurn = -1;
    }

    protected override string NameZh => "精神错乱";
    protected override string Detail =>
        "每回合抽牌结束后，手牌中攻击牌与技能牌卡面上的数值在-1~+1之间随机变化，回合结束时恢复。";
    public override PowerType Type => PowerType.Debuff;
    public override PowerStackType StackType => PowerStackType.Single;

    public override Task AfterApplied(Creature? applier, CardModel? cardSource)
    {
        if (applier?.Monster is Brain)
            HdArt.Once(applier.GetCreatureNode()?.Visuals, "confusion_pulse");
        FieldFx.On(Owner, "brain_confusion_ring", .82f);
        return Task.CompletedTask;
    }

    private void ClearMutations()
    {
        if (_mutations.Count == 0) return;
        var touched = _mutations.Keys.ToArray();
        foreach (var kv in _mutations)
        {
            if (kv.Value.HitCountVar is { } hv && kv.Value.HitCountDelta != 0m)
            {
                hv.BaseValue = Math.Max(1m, hv.BaseValue - kv.Value.HitCountDelta);
            }
        }
        _mutations.Clear();
        RefreshVisuals(touched);
    }

    private static void RefreshVisuals(IEnumerable<CardModel> cards)
    {
        foreach (var card in cards)
        {
            if (NCard.FindOnTable(card) is { } node && Godot.GodotObject.IsInstanceValid(node))
                node.UpdateVisuals(card.Pile?.Type ?? PileType.Hand, CardPreviewMode.Normal);
        }
    }

    public override Task AfterPlayerTurnStartLate(PlayerChoiceContext context, Player player)
    {
        if (player.Creature != Owner || player.PlayerCombatState is not { } combat) return Task.CompletedTask;
        if (_rolledTurn == combat.TurnNumber) return Task.CompletedTask;
        _rolledTurn = combat.TurnNumber;
        ClearMutations();

        var rng = player.RunState.Rng.CombatCardGeneration;
        var hand = combat.Hand.Cards.ToArray();
        foreach (var card in hand)
        {
            if (card is WorldEvilChoiceCard || card.Type is CardType.Power or CardType.Status or CardType.Curse)
                continue;
            var vars = card.DynamicVars.Values.ToArray();
            var damageVar = card.Type == CardType.Attack ? vars.OfType<DamageVar>().FirstOrDefault(v => v.BaseValue > 0) : null;
            // Only mutate explicit fixed attack hit-count (HitCountVar), NEVER RepeatVar (which controls orb channeling on IceLance/Refract etc.)!
            var hitCountVar = card.Type == CardType.Attack && !card.EnergyCost.CostsX
                ? vars.OfType<HitCountVar>().FirstOrDefault(v => v.BaseValue >= 2)
                : null;
            var blockVar = vars.OfType<BlockVar>().FirstOrDefault(v => v.BaseValue > 0);

            bool mutateDamage = damageVar != null;
            bool mutateHits = hitCountVar != null;
            // Multi-hit cards mutate ONLY damage OR hit-count, never both.
            if (mutateDamage && mutateHits)
            {
                if (rng.NextBool()) mutateHits = false;
                else mutateDamage = false;
            }

            var mutation = new CardMutation();
            if (mutateDamage)
            {
                int d = rng.NextInt(3) - 1;
                if (d < 0 && damageVar!.BaseValue <= 1) d = 0;
                mutation.DamageDelta = d;
            }
            if (mutateHits && hitCountVar != null)
            {
                int d = rng.NextInt(3) - 1;
                decimal next = Math.Max(1m, hitCountVar.BaseValue + d);
                if (next != hitCountVar.BaseValue)
                {
                    mutation.HitCountVar = hitCountVar;
                    mutation.HitCountDelta = next - hitCountVar.BaseValue;
                    mutation.MutatedHitCountBase = next;
                    hitCountVar.BaseValue = next;
                }
            }
            if (blockVar != null)
            {
                int d = rng.NextInt(3) - 1;
                if (d < 0 && blockVar.BaseValue <= 1) d = 0;
                mutation.BlockDelta = d;
            }
            foreach (var v in vars)
            {
                Type? pType = v switch
                {
                    PowerVar<PoisonPower> when v.BaseValue > 0 => typeof(PoisonPower),
                    PowerVar<VulnerablePower> when v.BaseValue > 0 => typeof(VulnerablePower),
                    PowerVar<WeakPower> when v.BaseValue > 0 => typeof(WeakPower),
                    PowerVar<FrailPower> when v.BaseValue > 0 => typeof(FrailPower),
                    _ => null
                };
                if (pType == null) continue;
                int d = rng.NextInt(3) - 1;
                if (d < 0 && v.BaseValue <= 1) d = 0;
                if (d != 0)
                {
                    mutation.PowerDeltas ??= new();
                    mutation.PowerDeltas[pType] = d;
                }
            }

            if (mutation.DamageDelta != 0 || mutation.BlockDelta != 0 ||
                mutation.HitCountVar != null || mutation.PowerDeltas != null)
            {
                _mutations[card] = mutation;
            }
        }
        RefreshVisuals(hand);
        return Task.CompletedTask;
    }

    public override decimal ModifyDamageAdditive(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? source, CardPlay? play)
    {
        if ((dealer != Owner && (Owner.Player?.Osty == null || dealer != Owner.Player.Osty)) || source == null || !props.IsPoweredAttack()) return 0;
        if (!_mutations.TryGetValue(source, out var m) || m.DamageDelta == 0) return 0;
        if (m.DamageDelta < 0 && amount <= 1) return 0;
        return m.DamageDelta;
    }

    public override decimal ModifyBlockAdditive(Creature target, decimal amount, ValueProp props,
        CardModel? source, CardPlay? play)
    {
        if (source == null || source.Owner?.Creature != Owner || props.HasFlag(ValueProp.Unpowered)) return 0;
        if (!_mutations.TryGetValue(source, out var m) || m.BlockDelta == 0) return 0;
        if (m.BlockDelta < 0 && amount <= 1) return 0;
        return m.BlockDelta;
    }

    public override decimal ModifyPowerAmountGivenAdditive(PowerModel power, Creature giver, decimal amount,
        Creature? target, CardModel? cardSource)
    {
        if (giver != Owner || cardSource == null) return 0;
        if (!_mutations.TryGetValue(cardSource, out var m) || m.PowerDeltas == null) return 0;
        if (!m.PowerDeltas.TryGetValue(power.GetType(), out int d) || d == 0) return 0;
        if (d < 0 && amount <= 1) return 0;
        return d;
    }

    public override Task AfterCardPlayed(PlayerChoiceContext context, CardPlay play)
    {
        // Keep mutation active across all repetitions of a multi-play (e.g. Double Tap / Echo Form),
        // restoring only after the final play in the series finishes!
        if (play.Card is { } card && (play.PlayCount <= 1 || play.PlayIndex + 1 >= play.PlayCount))
            RestoreCard(card);
        return Task.CompletedTask;
    }

    public override Task AfterCardChangedPilesLate(CardModel card, PileType oldPileType, AbstractModel? clonedBy)
    {
        if (oldPileType == PileType.Hand && card.Pile?.Type != PileType.Play) RestoreCard(card);
        else if (clonedBy != null && card.IsClone && card.Owner?.Creature == Owner && !_mutations.ContainsKey(card))
        {
            // Strip inherited HitCountDelta from clones of currently-mutated cards so clones don't stay permanently mutated!
            var cloneHv = card.DynamicVars.Values.OfType<HitCountVar>().FirstOrDefault();
            if (cloneHv != null)
            {
                var match = _mutations.FirstOrDefault(kv =>
                    kv.Key.Id == card.Id && kv.Key.CurrentUpgradeLevel == card.CurrentUpgradeLevel &&
                    kv.Value.HitCountDelta != 0m && kv.Value.MutatedHitCountBase == cloneHv.BaseValue);
                if (match.Value != null)
                {
                    cloneHv.BaseValue = Math.Max(1m, cloneHv.BaseValue - match.Value.HitCountDelta);
                    RefreshVisuals([card]);
                }
            }
        }
        return Task.CompletedTask;
    }

    private void RestoreCard(CardModel card)
    {
        if (_mutations.TryGetValue(card, out var m))
        {
            if (m.HitCountVar is { } hv && m.HitCountDelta != 0m)
            {
                hv.BaseValue = Math.Max(1m, hv.BaseValue - m.HitCountDelta);
            }
            _mutations.Remove(card);
        }
    }

    public override Task AfterSideTurnEnd(PlayerChoiceContext context, CombatSide side,
        IEnumerable<Creature> participants)
    {
        if (side == CombatSide.Player && participants.Contains(Owner)) ClearMutations();
        return Task.CompletedTask;
    }

    public override Task AfterRemoved(Creature oldOwner)
    {
        ClearMutations();
        return Task.CompletedTask;
    }
}

public sealed class StickySlime : TerraPower
{
    private bool _playerHadTurn;
    protected override string NameZh => "黏连";
    protected override string Detail => "下一张非X攻击牌耗能增加1。打出技能或本回合结束时移除。";
    public override PowerType Type => PowerType.Debuff;
    public override PowerStackType StackType => PowerStackType.Single;
    public override bool TryModifyEnergyCostInCombatLate(CardModel card, decimal cost, out decimal modifiedCost)
    {
        modifiedCost = cost;
        if (card.Owner?.Creature != Owner || card.Type != CardType.Attack ||
            card.EnergyCost.CostsX || cost < 0) return false;
        modifiedCost = cost + 1;
        return true;
    }
    public override Task BeforeCardPlayed(CardPlay play)
    {
        if (play.Card.Owner?.Creature != Owner) return Task.CompletedTask;
        bool attack = play.Card.Type == CardType.Attack && !play.Card.EnergyCost.CostsX;
        return attack || play.Card.Type == CardType.Skill ?
            PowerCmd.Remove(this) : Task.CompletedTask;
    }
    private static void RefreshCards(Creature creature)
    {
        if (creature.Player?.PlayerCombatState is not { } state) return;
        foreach (var card in state.AllCards) card.InvokeEnergyCostChanged();
    }
    public override Task AfterApplied(Creature? applier, CardModel? cardSource)
    {
        RefreshCards(Owner);
        return Task.CompletedTask;
    }
    public override Task AfterRemoved(Creature oldOwner)
    {
        RefreshCards(oldOwner);
        return Task.CompletedTask;
    }
    public override Task AfterPowerAmountChanged(PlayerChoiceContext context, PowerModel power,
        decimal amount, Creature? applier, CardModel? cardSource)
    {
        if (power == this && Amount > 1) SetAmount(1);
        return Task.CompletedTask;
    }
    public override Task AfterSideTurnStart(CombatSide side, IReadOnlyList<Creature> participants,
        ICombatState state)
    {
        if (side == CombatSide.Player) _playerHadTurn = true;
        return Task.CompletedTask;
    }
    public override Task AfterSideTurnEnd(PlayerChoiceContext context, CombatSide side, IEnumerable<Creature> participants) =>
        side == CombatSide.Player && _playerHadTurn && participants.Contains(Owner) ? PowerCmd.Remove(this) : Task.CompletedTask;
}
