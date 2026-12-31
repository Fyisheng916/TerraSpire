using BaseLib.Abstracts;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.ValueProps;

namespace TerraSpire;

public sealed class QueenBee : TerraMonster
{
    private int _lockedDashHits = 3;
    private bool _dashLocked;
    protected override string NameZh => "蜂王";
    protected override string Sprite => "queen_bee";
    protected override float SpriteHeight => 315;
    public override float DeathAnimLengthOverride => HdArt.Has(Sprite) ? 1.0f : 0f; // 39 frames at 42 fps
    protected override bool Flying => true;
    protected override int Health => 165;
    public override string TraitName => "毒刺蜂巢";
    public override string TraitText => "每打出1张攻击牌，弃牌堆加入1张「毒刺」。蜂王生命不高于2/3时，狂蜂冲刺攻击4次，不高于1/3时攻击5次。";

    private int DashHits => SafeCreature is not { } c ? 3 :
        c.CurrentHp * 3 > c.MaxHp * 2 ? 3 :
        c.CurrentHp * 3 > c.MaxHp ? 4 : 5;

    internal int EffectiveDashHits => _dashLocked ? _lockedDashHits : DashHits;

    // Legacy compatibility helpers (HoneyBee/HoneySac retired from QueenEncounter).
    internal int HoneyBlockReward => 10;
    internal int HoneyHealReward => 20;
    internal void MarkHoneySacBroken() { }
    internal void BrewHoney() { }

    protected override int MoveIndex => Step % 3;

    protected override Move[] Moves() =>
    [
        Hit("STING", "毒针", 7, 2, async targets =>
        {
            await CardPileCmd.AddToCombatAndPreview<QueenStinger>(targets, PileType.Hand, 2, null);
        }, new StatusIntent(2)),
        new("DASH", "狂蜂冲刺", () => 5, () => EffectiveDashHits),
        new("GUARD", "蜂王护巢", () => 0, () => 0, async _ =>
        {
            await Block(14);
            await Strength(1);
        }, new DefendIntent(), new BuffIntent())
    ];

    public override async Task AfterAddedToRoom()
    {
        await base.AfterAddedToRoom();
        _lockedDashHits = DashHits;
        _dashLocked = false;
    }

    public override Task BeforeSideTurnStart(PlayerChoiceContext context, CombatSide side,
        IReadOnlyList<Creature> participants, ICombatState state)
    {
        if (side == CombatSide.Player && Creature.IsAlive)
        {
            _dashLocked = false;
            _lockedDashHits = DashHits;
            RefreshIntent();
        }
        return Task.CompletedTask;
    }

    internal void LockDashHits()
    {
        if (_dashLocked || !Creature.IsAlive) return;
        _lockedDashHits = DashHits;
        _dashLocked = true;
        RefreshIntent();
    }

    public override Task BeforeSideTurnEndVeryEarly(PlayerChoiceContext context, CombatSide side,
        IEnumerable<Creature> participants)
    {
        if (side == CombatSide.Player) LockDashHits();
        return Task.CompletedTask;
    }

    public override Task AfterCurrentHpChanged(Creature creature, decimal delta)
    {
        // Healing and direct HP changes can cross a threshold too. The count
        // already shown when the player ended their turn must remain locked.
        if (creature == SafeCreature && creature.IsAlive && !_dashLocked && NextMove?.Id == "DASH")
            RefreshIntent();
        return Task.CompletedTask;
    }

    public override async Task AfterCardPlayed(PlayerChoiceContext context, CardPlay cardPlay)
    {
        if (!Creature.IsAlive || CombatManager.Instance.IsOverOrEnding || cardPlay.Card.Type != CardType.Attack ||
            cardPlay.Card.Owner?.Creature is not { IsAlive: true } player)
            return;
        FieldFx.On(Creature, "queen_bee_swarm", .65f);
        await CardPileCmd.AddToCombatAndPreview<QueenStinger>(player, PileType.Discard, 1, null);
    }
}

public sealed class HoneyBee : TerraMonster
{
    internal int Slot { get; set; }
    internal bool JustSpawned { get; set; }
    protected override string NameZh => "小蜜蜂";
    protected override string Sprite => "bee";
    protected override float SpriteHeight => 130;
    protected override bool Flying => true;
    protected override int Health => 22;
    public override string TraitName => "";
    public override string TraitText => "";

    public override async Task AfterAddedToRoom()
    {
        await base.AfterAddedToRoom();
        await PowerCmd.Apply<MinionPower>(new ThrowingPlayerChoiceContext(), Creature, 1, Creature, null);
    }

    protected override int MoveIndex => JustSpawned ? 3 : ((Math.Max(1, CombatState.RoundNumber) - 1) % 3);

    protected override Move[] Moves() =>
    [
        Special("BREW", "酿蜜", _ =>
        {
            var queen = Peers<QueenBee>().FirstOrDefault();
            queen?.BrewHoney();
            if (Peers<HoneySac>().FirstOrDefault() is { } sac)
                FieldFx.On(sac.Creature, "queen_honey_brew", .78f);
            else FieldFx.On(Creature, "queen_honey_brew", .72f);
            return Task.CompletedTask;
        }, new BuffIntent()),
        Special("GUARD", "蜂群护卫", async _ =>
        {
            var queen = Peers<QueenBee>().FirstOrDefault();
            if (queen != null)
            {
                await CreatureCmd.GainBlock(queen.Creature, AscensionTuning.Block(this, 8), ValueProp.Move, null);
                FieldFx.On(queen.Creature, "queen_honey_guard", .78f);
            }
        }, new DefendIntent()),
        Hit("STING", "蜇刺", 7),
        new("DORMANT", "待命", () => 0, () => 0, null, new HiddenIntent())
    ];

    protected override bool AdvancesMoveSequence(string id) => id != "DORMANT";

    public override Task BeforeSideTurnStart(PlayerChoiceContext context, CombatSide side,
        IReadOnlyList<Creature> participants, ICombatState state)
    {
        if (side == CombatSide.Player && !JustSpawned && Creature.IsAlive &&
            MoveStateMachine != null && NextMove?.Id == "DORMANT")
        {
            string wanted = MoveIndex switch { 0 => "BREW", 1 => "GUARD", 2 => "STING", _ => "DORMANT" };
            if (MoveStateMachine.States[wanted] is MoveState next)
                SetMoveImmediate(next, true);
            RefreshIntent();
        }
        return Task.CompletedTask;
    }

    public override Task AfterSideTurnEnd(PlayerChoiceContext context, CombatSide side,
        IEnumerable<Creature> participants)
    {
        if (side == CombatSide.Enemy && JustSpawned) JustSpawned = false;
        return Task.CompletedTask;
    }
}

public sealed class HoneySac : TerraMonster
{
    internal bool EatenByQueen { get; set; }
    protected override string NameZh => "蜂蜜囊";
    protected override string Sprite => "honey_sac";
    protected override float SpriteHeight => 155;
    protected override bool Flying => true;
    protected override int Health => 18;
    public override string TraitName => "蜂蜜囊";
    public override string TraitText
    {
        get
        {
            var queen = Peers<QueenBee>().FirstOrDefault();
            int blk = queen?.HoneyBlockReward ?? 10;
            int heal = queen?.HoneyHealReward ?? 20;
            return TLoc.Format($"击破后获得{blk}点格挡。冲刺结束时若仍存活，蜂王将吞食它并回复{heal}点生命。");
        }
    }

    internal void RefreshTrait() => SafeCreature?.GetPower<EnemyTrait>()?.RefreshDisplay();

    public override async Task AfterAddedToRoom()
    {
        await base.AfterAddedToRoom();
        await PowerCmd.Apply<MinionPower>(new ThrowingPlayerChoiceContext(), Creature, 1, Creature, null);
    }

    protected override Move[] Moves() =>
        [new("DORMANT", "蜂蜜囊", () => 0, () => 0, null, new HiddenIntent())];

    public override async Task AfterDamageReceived(PlayerChoiceContext context, Creature target,
        DamageResult result, ValueProp props, Creature? dealer, CardModel? source)
    {
        if (target == Creature && result.UnblockedDamage > 0 && Creature.IsAlive)
            HdArt.Once(Creature.GetCreatureNode()?.Visuals, "hit", "idle");
        await Task.CompletedTask;
    }

    public override async Task AfterDeath(PlayerChoiceContext context, Creature creature, CardModel? source,
        bool prevented, float animationLength)
    {
        if (prevented || creature != Creature || EatenByQueen) return;
        var queen = Peers<QueenBee>().FirstOrDefault();
        int reward = queen?.HoneyBlockReward ?? 10;
        FieldFx.On(Creature, "queen_honey_pod_break", .88f);
        foreach (var player in CombatState.Players.Where(x => x.Creature.IsAlive))
            await CreatureCmd.GainBlock(player.Creature, reward, ValueProp.Unpowered, null);
        queen?.MarkHoneySacBroken();
    }
}

public sealed class WallEye : TerraMonster
{
    private int _closedTurns;
    private bool _permanentlyBroken;
    private bool _breakPending;
    internal bool Breaking => _breakPending;
    private bool _initialized;
    internal bool IsUpper => Start == 0;
    public override bool IsInteractable => !_initialized || (Open && !_permanentlyBroken);
    public override bool ShouldAllowHitting(Creature creature) =>
        !_initialized || creature != Creature || (Open && !_permanentlyBroken);
    public override bool ShouldAllowTargeting(Creature creature) =>
        !_initialized || creature != Creature || (Open && !_permanentlyBroken);
    protected override string NameZh => IsUpper ? "血肉墙上眼" : "血肉墙下眼";
    public override MegaCrit.Sts2.Core.Localization.LocString Title =>
        TLoc.Text(IsUpper ? "WallEye.upper.name" : "WallEye.lower.name", NameZh);
    protected override string Sprite => "wall_eye";
    protected override float SpriteHeight => 175;
    protected override bool Flying => true;
    protected override int Health => 45;
    public override NCreatureVisuals? CreateCustomVisuals() => HdArt.Has("wall_eye") ? HdArt.WallEyeVisuals() : base.CreateCustomVisuals();
    public override string TraitName => _permanentlyBroken ? "眼眶崩毁" : Open ? "血肉之眼" : "闭合蓄能";
    public override string TraitText => _permanentlyBroken
        ? "已被永久破坏，无法行动。"
        : Open
            ? TLoc.Format($"打破时对血肉墙造成{Wall?.EyeBreakRecoil ?? 35}点真实伤害，并取消本回合攻击。")
            : "闭合中，等待唤醒。";

    internal bool PermanentlyBroken => _permanentlyBroken;
    internal bool Open { get; private set; }
    internal bool CoolingDown => _closedTurns > 0 || _permanentlyBroken;
    internal bool Closed => CoolingDown;
    public override string VisualLoopState => Open && !_permanentlyBroken ? "idle" : "closed_idle";
    protected override int MoveIndex => !Open || _permanentlyBroken ? 2 : Wall?.IsClosePhase == true ? 0 : Step % 2;

    protected override Move[] Moves() =>
    [
        new("LASER", "猩红激光", () => LaserDamage, () => LaserHits),
        new("DEATHRAY", "聚焦死光", () => DeathrayDamage, () => 1),
        new("DORMANT", "闭合", () => 0, () => 0, null, new HiddenIntent())
    ];

    protected override Task<IReadOnlyList<DamageResult>> Strike(int damage, int hits) =>
        !Open || _permanentlyBroken ? Task.FromResult<IReadOnlyList<DamageResult>>(Array.Empty<DamageResult>()) : base.Strike(damage, hits);

    internal void SyncMoveImmediate()
    {
        if (!Creature.IsAlive || IsPerformingMove || MoveStateMachine == null || NextMove?.Id == stunnedMoveId) return;
        string targetId = !Open || _permanentlyBroken ? "DORMANT" : Wall?.IsClosePhase == true ? "LASER" : (Step % 2 == 0 ? "LASER" : "DEATHRAY");
        if (MoveStateMachine.States[targetId] is MoveState state)
            SetMoveImmediate(state, true);
        RefreshIntent();
    }

    protected override bool AdvancesMoveSequence(string id) => id != "DORMANT";

    private WallOfFlesh? Wall => Peers<WallOfFlesh>().FirstOrDefault();
    private int LaserHits => Wall?.IsClosePhase == true ? 2 : Wall?.IsMidPhase == true ? 2 : 3;
    private int LaserDamage => !IsUpper && Wall?.IsClosePhase == true ? 4 :
        Wall?.IsMidPhase == true ? 4 : 5;
    private int DeathrayDamage => Wall?.IsMidPhase == true ? 14 : 18;

    public override decimal ModifyDamageCap(Creature? target, ValueProp props, Creature? dealer,
        CardModel? cardSource, CardPlay? cardPlay)
    {
        if (target != Creature) return decimal.MaxValue;
        if (!Open || _permanentlyBroken) return 0;
        return decimal.MaxValue;
    }

    public override decimal ModifyHpLostAfterOstyLate(Creature target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, DamagePreviewTiming timing)
    {
        if (target != Creature) return amount;
        if (!Open || _permanentlyBroken) return 0m;
        // Cap at CurrentHp - 1 ONLY during actual lethal execution (DamagePreviewTiming.None),
        // never during hover/card-preview so aiming a 65-dmg attack at a 30-HP eye still shows 65 instead of 29!
        if (amount >= Creature.CurrentHp && timing == DamagePreviewTiming.None)
        {
            _breakPending = true;
            return Math.Max(0m, Creature.CurrentHp - 1);
        }
        return amount;
    }

    public override bool ShouldDie(Creature creature) =>
        !(creature == SafeCreature && Wall?.SafeCreature?.IsAlive == true);

    public override async Task AfterPreventingDeath(Creature creature)
    {
        if (creature != SafeCreature) return;
        await CreatureCmd.SetCurrentHp(creature, 1);
        if (Open && !_permanentlyBroken && Wall is { } wall && wall.SafeCreature?.IsAlive == true)
            await wall.OnEyeBroken(new ThrowingPlayerChoiceContext(), this);
    }

    public override async Task AfterDamageReceived(PlayerChoiceContext context, Creature target,
        DamageResult result, ValueProp props, Creature? dealer, CardModel? source)
    {
        await base.AfterDamageReceived(context, target, result, props, dealer, source);
        if (!_breakPending || target != SafeCreature) return;
        _breakPending = false;
        var wall = Wall;
        if (wall != null && wall.SafeCreature?.IsAlive == true) await wall.OnEyeBroken(context, this);
    }

    public override async Task AfterAddedToRoom()
    {
        await base.AfterAddedToRoom();
        await PowerCmd.Apply<MinionPower>(new ThrowingPlayerChoiceContext(), Creature, 1, Creature, null);
        HdArt.Prewarm("wall_eye", "closed_idle", "open");
        _initialized = true;
        SyncInteractability();
    }

    internal void SyncInteractability()
    {
        bool active = Open && !_permanentlyBroken;
        SafeCreature?.GetCreatureNode()?.SetIsInteractable(active, changeVisibilityImmediately: true);
    }

    internal async Task Close(int turns, bool permanent)
    {
        Open = false;
        _closedTurns = permanent ? int.MaxValue : turns;
        _permanentlyBroken = permanent;
        var visuals = Creature.GetCreatureNode()?.Visuals;
        // Change the eye in place. Permanent closure still uses the same static closed lid.
        if (visuals != null) HdArt.ReturnToLoop(visuals, "closed_idle");
        // Dislodge any Fool arrows embedded in the eye before clearing powers, since WallEye closes instead of dying!
        var dislodgeCtx = new ThrowingPlayerChoiceContext();
        foreach (var impaled in Creature.Powers.OfType<ImpaledPower>().ToArray())
            await impaled.DislodgeAllArrows(dislodgeCtx, null);
        // Clear all non-trait/non-minion powers (e.g. Poison, Weak, Vulnerable) on BOTH temporary closure and permanent break.
        foreach (var p in Creature.Powers.Where(p => p is not EnemyTrait and not MinionPower).ToArray())
            await PowerCmd.Remove(p);
        if (!IsPerformingMove && MoveStateMachine?.States["DORMANT"] is MoveState dormant)
            SetMoveImmediate(dormant, true);
        SafeCreature?.GetPower<EnemyTrait>()?.RefreshDisplay();
        if (SafeCreature is { IsAlive: true, CombatState: not null }) RefreshIntent();
        SyncInteractability();
    }

    internal async Task OpenEye(bool playAnim = true)
    {
        if (_permanentlyBroken || Open) return;
        _closedTurns = 0;
        Open = true;
        await CreatureCmd.SetCurrentHp(Creature, Creature.MaxHp);
        var visuals = Creature.GetCreatureNode()?.Visuals;
        if (visuals != null)
        {
            if (playAnim && HdArt.HasState(visuals, "open")) HdArt.Once(visuals, "open", "idle");
            else HdArt.Loop(visuals, "idle");
        }
        if (!IsPerformingMove && MoveStateMachine != null && NextMove?.Id != stunnedMoveId)
        {
            string wanted = MoveIndex switch { 0 => "LASER", 1 => "DEATHRAY", _ => "DORMANT" };
            if (NextMove?.Id != wanted && MoveStateMachine.States[wanted] is MoveState next)
                SetMoveImmediate(next, true);
        }
        SafeCreature?.GetPower<EnemyTrait>()?.RefreshDisplay();
        RefreshIntent();
        SyncInteractability();
    }

    public override async Task BeforeSideTurnStart(PlayerChoiceContext context, CombatSide side,
        IReadOnlyList<Creature> participants, ICombatState state)
    {
        if (side == CombatSide.Player && Open && !_permanentlyBroken && SafeCreature?.IsAlive == true)
        {
            RefreshIntent();
            return;
        }
        if (side == CombatSide.Enemy && _closedTurns > 0 && !_permanentlyBroken && SafeCreature is { IsAlive: true } c)
        {
            _closedTurns--;
            if (_closedTurns == 0)
            {
                // Restored to 45 HP and standing by in closed_idle until rotation opens it.
                await CreatureCmd.SetCurrentHp(c, c.MaxHp);
                c.GetPower<EnemyTrait>()?.RefreshDisplay();
            }
        }
    }
}
