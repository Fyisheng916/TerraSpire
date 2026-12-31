using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.ValueProps;

namespace TerraSpire;

// Keep the model ID for existing runs. There is one creature per worm.
// All segments after the head are sprites, never targets or hook listeners.
public sealed class EaterSegment : TerraMonster
{
    public const int MaxWorms = 4, MaxLength = 7, MinSplitLength = 4;
    public int Length { get; private set; } = 6;
    public int Threshold { get; private set; } = 30;
    internal int SplitParentIndex { get; private set; } = -1;
    private int _loss, _lossRound = -1, _splitRound = -1, _bornRound = -1;
    private int _cardDepth;
    private bool _inSideHooks, _acting;
    public int Progress => SafeCreature?.CombatState?.RoundNumber == _lossRound ? _loss : 0;
    internal bool AtCapacity => Peers<EaterSegment>().Count() >= MaxWorms;
    internal bool Locked => SafeCreature?.CombatState?.RoundNumber == _splitRound;
    internal bool CanSplit => Length >= MinSplitLength && !Locked && !AtCapacity && SafeCreature?.CurrentHp >= 2;

    protected override string NameZh => "世界吞噬者";
    protected override string Sprite => "worm_head";
    protected override float SpriteHeight => 198;
    protected override int Health => 180;
    protected override int MoveIndex => SafeCreature?.CombatState?.RoundNumber == _bornRound ? 2 : Step % 2;
    protected override Move[] Moves() =>
    [
        new("BITE", "巨颚撕咬", () => 6 + 4 * Length, () => 1),
        new("SPIT", "喷吐魔唾液", () => 4 * Length, () => 1, _ => Grow(HurtPlayer ? 2 : 1), new BuffIntent()),
        Special("REST", "休眠", _ => Task.CompletedTask, new SleepIntent())
    ];

    public override async Task AfterAddedToRoom()
    {
        await base.AfterAddedToRoom();
        Threshold = Math.Max(1, (int)Creature.ScaleHpForMultiplayer(30m, CombatState.Encounter,
            CombatState.Players.Count, CombatState.RunState.CurrentActIndex));
        var context = new ThrowingPlayerChoiceContext();
        await PowerCmd.Apply<EaterFracture>(context, Creature, 1, Creature, null);
        await PowerCmd.Apply<EaterGrowth>(context, Creature, 1, Creature, null);
        UpdateDisplay();
    }

    private void UpdateDisplay()
    {
        Creature.GetPower<EaterFracture>()?.Refresh();
        Creature.GetPower<EaterGrowth>()?.Refresh();
    }

    private async Task Grow(int count)
    {
        int added = Math.Min(count, MaxLength - Length);
        Length += added;
        if (count > added) await Strength(2 * (count - added));
        UpdateDisplay();
        RefreshIntent();
    }

    protected override bool AdvancesMoveSequence(string id) => id != "REST";
    protected override Task BeforeAction(string id, IReadOnlyList<Creature> targets)
    {
        _acting = true;
        return Task.CompletedTask;
    }
    protected override Task AfterAction(string id, IReadOnlyList<Creature> targets)
    {
        _acting = false;
        return ResolveFracture();
    }

    // Wait for the outermost card, including nested auto-plays and on-play damage.
    public override Task BeforeCardPlayed(CardPlay cardPlay)
    {
        ++_cardDepth;
        return Task.CompletedTask;
    }

    public override Task AfterCardPlayedLate(PlayerChoiceContext context, CardPlay cardPlay)
    {
        if (_cardDepth > 0) --_cardDepth;
        // Echo effects replay one card. Only the last repetition settles it.
        if (cardPlay.PlayIndex + 1 < cardPlay.PlayCount && cardPlay.Target?.IsAlive != false)
            return Task.CompletedTask;
        return ResolveFracture();
    }

    // Poison needs to finish ticking/decrementing before either half inherits it.
    // Likewise, a new head cannot take a duplicate turn-end venom or doom tick.
    public override Task BeforeSideTurnStart(PlayerChoiceContext context, CombatSide side,
        IReadOnlyList<Creature> participants, ICombatState state)
    {
        _inSideHooks = true;
        if (side == CombatSide.Player && state.RoundNumber != _lossRound)
        {
            _lossRound = state.RoundNumber;
            _loss = 0;
            UpdateDisplay();
            // A head born during enemy actions may never have executed REST.
            if (NextMove?.Id == "REST" && _bornRound != state.RoundNumber &&
                MoveStateMachine?.States["BITE"] is MoveState bite)
                SetMoveImmediate(bite, true);
        }
        return Task.CompletedTask;
    }

    public override Task AfterSideTurnStartLate(CombatSide side, IReadOnlyList<Creature> participants, ICombatState state)
    {
        _inSideHooks = false;
        return ResolveFracture();
    }

    public override Task BeforeSideTurnEndVeryEarly(PlayerChoiceContext context, CombatSide side,
        IEnumerable<Creature> participants)
    {
        _inSideHooks = true;
        return Task.CompletedTask;
    }
    public override Task AfterSideTurnEndLate(PlayerChoiceContext context, CombatSide side, IEnumerable<Creature> participants)
    {
        _inSideHooks = false;
        return ResolveFracture();
    }

    public override Task AfterCurrentHpChanged(Creature creature, decimal delta)
    {
        // One remaining HP can never form two living heads. Update eligibility
        // even for direct HP changes, without counting redistribution as damage.
        if (creature == SafeCreature && creature.IsAlive &&
            (creature.CurrentHp < 2 || creature.CurrentHp - delta < 2))
            UpdateDisplay();
        return Task.CompletedTask;
    }

    public override async Task AfterDamageReceived(PlayerChoiceContext context, Creature target, DamageResult result,
        ValueProp props, Creature? dealer, CardModel? source)
    {
        await base.AfterDamageReceived(context, target, result, props, dealer, source);
        if (target != Creature || !target.IsAlive || result.UnblockedDamage <= 0 || !CanSplit) return;
        _loss = Math.Min(Threshold, Progress + result.UnblockedDamage);
        _lossRound = CombatState.RoundNumber;
        UpdateDisplay();
    }
    public override Task AfterDamageReceivedLate(PlayerChoiceContext context, Creature target, DamageResult result,
        ValueProp props, Creature? dealer, CardModel? source) =>
        target == Creature ? ResolveFracture() : Task.CompletedTask;

    public override Task AfterDeath(PlayerChoiceContext context, Creature dead, CardModel? source,
        bool prevented, float animationLength)
    {
        if (!prevented && dead.Monster is EaterSegment && Creature.IsAlive) UpdateDisplay();
        return Task.CompletedTask;
    }

    private async Task ResolveFracture()
    {
        if (_cardDepth > 0 || _acting || _inSideHooks || Progress < Threshold || !Creature.IsAlive ||
            CombatState == null || CombatManager.Instance.IsOverOrEnding) return;
        if (!CanSplit) { _loss = 0; UpdateDisplay(); return; }

        // Reserve both halves before the first await. No recursive split from HP
        // redistribution, spawn hooks, or subsequent hits during this round.
        int hp = Creature.CurrentHp;
        _splitRound = CombatState.RoundNumber;
        _loss = 0;
        var child = (EaterSegment)ModelDb.Monster<EaterSegment>().ToMutable();
        child.PositionIndex = Peers<EaterSegment>().Max(e => e.PositionIndex) + 1;
        child.SplitParentIndex = PositionIndex;
        child._bornRound = child._splitRound = _splitRound;
        child.Length = Length / 2;
        Length -= child.Length;
        var powers = Creature.Powers.Where(p => p is not (EaterGrowth or EaterFracture or EnemyTrait)
            && p.StackType == PowerStackType.Counter && p.Amount != 0).ToArray();
        await CreatureCmd.SetMaxAndCurrentHp(Creature, hp - hp / 2);
        // CreateCreature performs multiplayer scaling. Set the exact share before
        // Add publishes a spawn, so subsequent effects see the correct HP.
        var newborn = CombatState.CreateCreature(child, CombatSide.Enemy, null);
        newborn.SetMaxHpInternal(hp / 2);
        newborn.SetCurrentHpInternal(hp / 2);
        await CreatureCmd.Add(newborn);
        if (newborn.IsAlive) TransferCounters(powers, newborn);
        foreach (var worm in Peers<EaterSegment>())
        {
            if (worm.AtCapacity) worm._loss = 0;
            worm.UpdateDisplay();
        }
        RefreshIntent();
        if (newborn.IsAlive)
        {
            child.RefreshIntent();
            HdArt.Once(newborn.GetCreatureNode()?.Visuals, "sever", "idle");
        }
    }

    private static void TransferCounters(IEnumerable<PowerModel> powers, Creature recipient)
    {
        foreach (var power in powers)
        {
            int half = power.Amount / 2 + power.Amount % 2;
            if (half == 0) continue;
            // Transferring a counter isn't playing its source again. Keep duration
            // and attribution, without consuming Artifact or firing on-apply effects.
            power.SetAmount(half, true);
            if (recipient.Powers.FirstOrDefault(p => p.Id == power.Id) is { } existing)
                existing.SetAmount(existing.Amount + half, true);
            else
            {
                var copy = ModelDb.GetById<PowerModel>(power.Id).ToMutable();
                copy.Applier = power.Applier;
                copy.SkipNextDurationTick = power.SkipNextDurationTick;
                copy.ApplyInternal(recipient, half, true);
            }
        }
    }
}
