using BaseLib.Abstracts;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.ValueProps;

namespace TerraSpire;

internal sealed class DynamicAttackIntent : MultiAttackIntent
{
    internal DynamicAttackIntent(Func<decimal> damage, Func<int> hits) : base(0, hits) => DamageCalc = damage;
    public override LocString GetIntentLabel(IEnumerable<Creature> targets, Creature owner) =>
        Repeats <= 1 ? new SingleAttackIntent(() => Repeats == 0 ? 0 : DamageCalc!()).GetIntentLabel(targets, owner)
        : base.GetIntentLabel(targets, owner);
}

public abstract class TerraMonster : CustomMonsterModel
{
    protected TerraMonster() => TLoc.Put("monsters", Id.Entry + ".name", NameZh);
    public int Start { get; set; }
    public int PositionIndex { get; set; }
    public int HpOverride { get; set; }
    protected int Step;
    protected string _activeMoveId = "";
    protected IReadOnlyList<DamageResult> LastResults { get; private set; } = Array.Empty<DamageResult>();
    protected int LastHurtHits { get; private set; }
    protected abstract string NameZh { get; }
    protected abstract string Sprite { get; }
    protected virtual float SpriteHeight => 270;
    protected virtual bool Flying => false;
    protected abstract int Health { get; }
    internal int BaseInitialHp => HpOverride > 0 ? HpOverride : Health;
    public override int MinInitialHp => AscensionTuning.Hp(this, BaseInitialHp);
    public override int MaxInitialHp => MinInitialHp;
    public string SpriteKey => Sprite;
    public virtual string VisualLoopState => "idle";
    public override float DeathAnimLengthOverride => HdArt.Has(Sprite == "man_eater" ? "man_eater_whole" : Sprite) ? 1.40f : 0;
    public override bool ShouldFadeAfterDeath => DeathAnimLengthOverride <= 0;
    public virtual string TraitText => "";
    public virtual string TraitName => "特性";
    public override LocString Title => TLoc.Text(GetType().Name + ".name", NameZh);
    public override IEnumerable<string> AssetPaths => Array.Empty<string>();
    public override NCreatureVisuals? CreateCustomVisuals() => Art.Visuals(Sprite, SpriteHeight, Flying);
    private static readonly System.Reflection.FieldInfo CreatureBackingField =
        HarmonyLib.AccessTools.Field(typeof(MonsterModel), "_creature")!;
    protected internal Creature? SafeCreature => (Creature?)CreatureBackingField.GetValue(this);
    public override float HpBarSizeReduction => 0;
    protected IReadOnlyList<Creature> Enemies => SafeCreature is { CombatState: { } cs } ? cs.Enemies : Array.Empty<Creature>();
    protected IEnumerable<T> Peers<T>() where T : TerraMonster => Enemies.Where(c => c.IsAlive).Select(c => c.Monster).OfType<T>();
    protected virtual int MoveIndex => Start + Step;

    protected sealed record Move(string Id, string Title, Func<int> Damage, Func<int> Hits,
        Func<IReadOnlyList<Creature>, Task>? Extra = null, AbstractIntent? ExtraIntent = null,
        AbstractIntent? SecondExtraIntent = null, AbstractIntent? ThirdExtraIntent = null);
    protected Move Hit(string id, string title, int damage, int hits = 1, Func<IReadOnlyList<Creature>, Task>? extra = null,
        AbstractIntent? intent = null, AbstractIntent? secondIntent = null) =>
        new(id, title, () => damage, () => hits, extra, intent, secondIntent);
    protected Move Special(string id, string title, Func<IReadOnlyList<Creature>, Task> action, AbstractIntent? intent = null) =>
        new(id, title, () => 0, () => 0, action, intent ?? new BuffIntent());
    protected abstract Move[] Moves();
    protected override MonsterMoveStateMachine GenerateMoveStateMachine()
    {
        var defs = Moves();
        var states = new List<MonsterState>();
        var branch = new ConditionalBranchState("TERRA_NEXT");
        for (int i = 0; i < defs.Length; i++)
        {
            int index = i;
            var def = defs[i];
            TLoc.Move(this, def.Id, def.Title);
            var intents = new List<AbstractIntent>();
            if (def.Hits() > 0) intents.Add(new DynamicAttackIntent(() => AdjustDamage(def.Id, def.Damage()), def.Hits));
            if (def.ExtraIntent != null) intents.Add(def.ExtraIntent);
            if (def.SecondExtraIntent != null) intents.Add(def.SecondExtraIntent);
            if (def.ThirdExtraIntent != null) intents.Add(def.ThirdExtraIntent);
            var move = new MoveState(def.Id, async targets =>
            {
                _activeMoveId = def.Id;
                await BeforeAction(def.Id, targets);
                LastResults = Array.Empty<DamageResult>();
                LastHurtHits = 0;
                int hits = def.Hits(), damage = AdjustDamage(def.Id, def.Damage());
                if (HdArt.IsHd(Creature.GetCreatureNode()?.Visuals))
                {
                    int resolved = 0;
                    await HdMoves.Perform(this, def.Id, hits, targets, async count =>
                    {
                        if (count > 0 && damage > 0)
                        {
                            LastResults = LastResults.Concat(await Strike(damage, count)).ToArray();
                        }
                        resolved += count;
                        if (resolved == hits && def.Extra != null && Creature.IsAlive &&
                            (targets.Count == 0 || targets.Any(t => t.IsAlive) || CombatState.Players.Any(p => p.Creature.IsAlive)))
                            await def.Extra(targets.Where(t => t.IsAlive).ToArray());
                    });
                }
                else
                {
                    if (hits > 0 && damage > 0)
                    {
                        await AnimateAttack(def.Id, targets);
                        LastResults = await Strike(damage, hits);
                    }
                    if (def.Extra != null && Creature.IsAlive &&
                        (targets.Count == 0 || targets.Any(t => t.IsAlive) || CombatState.Players.Any(p => p.Creature.IsAlive)))
                        await def.Extra(targets.Where(t => t.IsAlive).ToArray());
                }
                if (AdvancesMoveSequence(def.Id)) Step++;
                await AfterAction(def.Id, targets);
                HdMoves.Sync(this);
            }, intents.ToArray());
            move.FollowUpState = branch;
            branch.AddState(move, () => ((MoveIndex % defs.Length) + defs.Length) % defs.Length == index);
            states.Add(move);
        }
        states.Add(branch);
        return new MonsterMoveStateMachine(states, branch);
    }
    protected virtual async Task<IReadOnlyList<DamageResult>> Strike(int damage, int hits)
    {
        string moveId = _activeMoveId;
        CrossScreenCharge.PulsePosture(this, moveId);
        var command = DamageCmd.Attack(damage).WithHitCount(hits).FromMonster(this)
            .WithHitFx(CrossScreenCharge.NativeHitFx(this, moveId));
        if (HdArt.IsHd(Creature.GetCreatureNode()?.Visuals)) command.WithNoAttackerAnim();
        if (this is FieldEnemy { BeforePulse: { } before }) command.WithNoAttackerAnim().BeforeDamage(before);
        var attack = await command.Execute(null);
        var flat = attack.Results.SelectMany(x => x).ToArray();
        var perPlayer = flat.Where(r => r.Receiver.Player != null).GroupBy(r => r.Receiver).Select(g => g.ToArray()).ToArray();
        int maxHits = perPlayer.Length == 0 ? 0 : Math.Min(Math.Max(1, hits), perPlayer.Max(a => a.Length));
        for (int h = 0; h < maxHits; h++)
        {
            if (perPlayer.Any(a => h < a.Length && a[h].UnblockedDamage > 0))
                LastHurtHits++;
        }
        return flat;
    }
    protected virtual Task BeforeAction(string id, IReadOnlyList<Creature> targets) => Task.CompletedTask;
    protected virtual bool AdvancesMoveSequence(string id) => true;
    protected virtual int AdjustDamage(string id, int value) => AscensionTuning.Damage(this, id, value);
    protected virtual Task AnimateAttack(string id, IReadOnlyList<Creature> targets) => Art.Attack(Creature.GetCreatureNode()?.Visuals);
    protected virtual Task AfterAction(string id, IReadOnlyList<Creature> targets) => Task.CompletedTask;
    protected Task Block(int amount) => CreatureCmd.GainBlock(Creature, AscensionTuning.Block(this, amount), ValueProp.Move, null);
    protected async Task Status(IReadOnlyList<Creature> targets)
    {
        var alive = targets.Where(t => t.IsAlive).ToArray();
        if (alive.Length > 0) await CardPileCmd.AddToCombatAndPreview<Dazed>(alive, PileType.Discard, 1, null);
    }
    protected async Task AddWound(IReadOnlyList<Creature> targets)
    {
        var alive = targets.Where(t => t.IsAlive).ToArray();
        if (alive.Length > 0) await CardPileCmd.AddToCombatAndPreview<Wound>(alive, PileType.Discard, 1, null);
    }
    protected bool HurtPlayer => LastResults.Any(r => r.Receiver.Player != null && r.UnblockedDamage > 0);
    protected async Task Debuff<T>(IReadOnlyList<Creature> targets, int amount = 1) where T : PowerModel
    {
        var alive = targets.Where(t => t.IsAlive).ToArray();
        if (alive.Length > 0) await PowerCmd.Apply<T>(new ThrowingPlayerChoiceContext(), alive, amount, Creature, null);
    }
    protected async Task Strength(int amount) =>
        await PowerCmd.Apply<StrengthPower>(new ThrowingPlayerChoiceContext(), Creature, amount, Creature, null);
    public override async Task AfterAddedToRoom()
    {
        await base.AfterAddedToRoom();
        if (TraitText.Length > 0) await PowerCmd.Apply<EnemyTrait>(new ThrowingPlayerChoiceContext(), Creature, 1, Creature, null);
        HdMoves.Sync(this);
    }
    public void RefreshIntent()
    {
        if (SafeCreature is not { IsAlive: true, CombatState: not null } c) return;
        if (c.GetCreatureNode() is { } node && GodotObject.IsInstanceValid(node) && node.IsInsideTree())
            MegaCrit.Sts2.Core.Helpers.TaskHelper.RunSafely(node.RefreshIntents());
    }
    public override Task AfterDamageReceived(PlayerChoiceContext context, Creature target, DamageResult result,
        ValueProp props, Creature? dealer, CardModel? source)
    {
        if (target == Creature && (result.UnblockedDamage > 0 || result.BlockedDamage > 0) && Creature.IsAlive)
        {
            HdArt.Hurt(Creature.GetCreatureNode()?.Visuals);
            if (this is WallOfFlesh)
                HdArt.WallHealth(Creature.GetCreatureNode()?.Visuals, Creature.CurrentHp * 2 <= Creature.MaxHp);
        }
        return Task.CompletedTask;
    }
    // Kept for the older local regression harness; the game invokes the new hook.
    public Task AfterDeath(PlayerChoiceContext context, Creature creature, bool prevented, float animationLength) =>
        AfterDeath(context, creature, null, prevented, animationLength);
    public override async Task AfterDeath(PlayerChoiceContext context, Creature creature, CardModel? source, bool prevented, float animationLength)
    {
        if (prevented || creature != Creature) return;
        if (this is Brain or Skeletron or WallOfFlesh)
        {
            foreach (var other in Enemies.Where(c => c.IsAlive && c != creature).ToArray())
                await CreatureCmd.Kill(other, true);
            if (this is WallOfFlesh && SafeCreature?.CombatState is { } cs)
            {
                foreach (var p in cs.PlayerCreatures.Where(p => p.IsAlive).ToArray())
                {
                    if (p.GetPower<CorruptionCurse>() is { } cc) await PowerCmd.Remove(cc);
                    if (p.GetPower<CrimsonIchor>() is { } ci) await PowerCmd.Remove(ci);
                }
            }
        }
    }
}

public sealed class UndeadMiner : TerraMonster
{
    protected override string NameZh => "不死矿工";
    protected override string Sprite => "miner";
    protected override int Health => 128;
    private int _wounds;
    protected override int MoveIndex => Step % 3 == 2 && _wounds >= 2 ? 3 : Step % 3;
    protected override Move[] Moves() =>
    [
        Hit("RAISE", "头灯压近", 14),
        Hit("CHIP", "破甲凿击", 16, 1, async _ =>
        {
            var hurt = LastResults.Where(r => r.Receiver.Player != null && r.UnblockedDamage > 0 && r.Receiver.IsAlive)
                .Select(r => r.Receiver).Distinct().ToArray();
            if (hurt.Length > 0) await Debuff<VulnerablePower>(hurt);
        }, new DebuffIntent()),
        Hit("SWING", "碎石重镐", 24, 1, async _ =>
        {
            var hurt = LastResults.Where(r => r.Receiver.Player != null && r.UnblockedDamage > 0 && r.Receiver.IsAlive)
                .Select(r => r.Receiver).Distinct().ToArray();
            if (hurt.Length > 0 && _wounds < 2) { _wounds++; await AddWound(hurt); }
        }, new StatusIntent(1)),
        Hit("SWING_PLAIN", "碎石重镐", 24)
    ];
}

public sealed class HellBat : TerraMonster
{
    protected override string NameZh => "地狱蝙蝠";
    protected override string Sprite => "bat";
    protected override int Health => 28;
    protected override bool Flying => true;
    protected override float SpriteHeight => 190;
    protected override Move[] Moves() =>
    [Hit("BITE","迎面扑咬",7),Special("RETURN","折返",_=>Block(6),new DefendIntent())];
}

public sealed class EaterSegment : TerraMonster
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ICombatState, RoundTracker> Trackers = new();
    private sealed class RoundTracker
    {
        internal int EqualizedRound = 1;
        internal int WeakRound = -1;
        internal int VulnRound = -1;
        internal bool PendingVuln;
    }

    internal bool JustSpawned { get; set; }
    private int _promotedHeadRound = -1;
    public int SeveredBodies { get; private set; }
    protected override string NameZh => "世界吞噬者";
    private List<EaterSegment> Alive => Peers<EaterSegment>().OrderBy(x => x.PositionIndex).ToList();

    private List<List<EaterSegment>> GetChains(bool excludeJustSpawned = false)
    {
        var list = Alive.Where(x => !excludeJustSpawned || !x.JustSpawned).ToList();
        var chains = new List<List<EaterSegment>>();
        foreach (var seg in list)
        {
            if (chains.Count == 0 || seg.PositionIndex != chains[^1][^1].PositionIndex + 1)
                chains.Add([seg]);
            else
                chains[^1].Add(seg);
        }
        return chains;
    }

    private List<EaterSegment> MyChain(bool excludeJustSpawned = false)
    {
        foreach (var ch in GetChains(excludeJustSpawned))
            if (ch.Contains(this)) return ch;
        return [this];
    }

    public bool Head => !Alive.Any(x => x.PositionIndex == PositionIndex - 1);
    public bool Tail => !Head && !Alive.Any(x => !x.JustSpawned && x.PositionIndex == PositionIndex + 1);
    public bool Single => !Alive.Any(x => !x.JustSpawned && Math.Abs(x.PositionIndex - PositionIndex) == 1);
    public override string VisualLoopState => Single ? "single_idle" : "idle";
    public int Chains => GetChains().Count;
    protected override string Sprite => Head ? "worm_head" : Tail ? "worm_tail" : "worm_body";
    protected override int Health => 40;
    protected override float SpriteHeight => 198;

    private int ActiveBodies => Math.Max(0, MyChain(true).Count - 2);
    private int HeadBiteDamage => 7;
    private int HeadHeavyDamage => SafeCreature is not { } c
        ? 14
        : Math.Max(1, 6 + (int)Math.Floor(AscensionTuning.Hp(this, 40) * 0.20m * c.CurrentHp / Math.Max(1, c.MaxHp)));
    private int TailDamage => Math.Max(0, ActiveBodies * 2);

    private const int MaxTotalSegments = 8;
    private int _actedRound = -1;
    internal int SyncedActionRound = -1;

    private static bool ChainMeetsHp(List<EaterSegment> chain) =>
        chain.Count > 0 &&
        chain.Sum(x => Math.Max(0, x.Creature.CurrentHp)) * 8 >= chain.Sum(x => Math.Max(1, x.Creature.MaxHp));

    private bool CanRegrow
    {
        get
        {
            int slots = MaxTotalSegments - Alive.Count;
            if (slots <= 0) return false;
            var myChain = MyChain(true);
            if (!ChainMeetsHp(myChain)) return false;
            // Deterministic front-to-back slot allocation across remaining un-acted chains so intents NEVER lie or double-count!
            int round = CombatState.RoundNumber;
            int usedBeforeMe = 0;
            foreach (var ch in GetChains(true))
            {
                if (ch.Contains(this)) break;
                if (ch[0]._actedRound == round || ch[0]._promotedHeadRound == round || ch[0].NextMove?.Id == stunnedMoveId) continue;
                if (ChainMeetsHp(ch)) usedBeforeMe++;
            }
            return usedBeforeMe < slots;
        }
    }

    internal List<EaterSegment> ChainBodiesForSync(string moveId) =>
        MyChain(true).Where(x => !x.Head && !x.Tail && x.Creature.IsAlive && x.NextMove?.Id == moveId).ToList();

    internal bool IsFirstSyncBody(string moveId)
    {
        var bodies = ChainBodiesForSync(moveId);
        return bodies.Count == 0 || bodies[0] == this;
    }

    internal async Task ExecuteSyncedChargeAsync()
    {
        SyncedActionRound = CombatState.RoundNumber;
        if (!Creature.IsAlive) return;
        if (!Creature.HasPower<SalivaCharged>())
            await PowerCmd.Apply<SalivaCharged>(new ThrowingPlayerChoiceContext(), Creature, 1, Creature, null);
        await CreatureCmd.GainBlock(Creature, 4, ValueProp.Move, null);
    }

    internal async Task ExecuteSyncedSpitAsync(IReadOnlyList<Creature> targets)
    {
        if (!Creature.IsAlive || Head || Tail || NextMove?.Id == "REST" ||
            SyncedActionRound == CombatState.RoundNumber ||
            !CombatState.Players.Any(p => p.Creature.IsAlive)) return;
        SyncedActionRound = CombatState.RoundNumber;
        _activeMoveId = "SPIT";
        var results = await Strike(AdjustDamage("SPIT", 4), 1);
        if (Creature.GetPower<SalivaCharged>() is { } charged)
            await PowerCmd.Remove(charged);
        int heal = results.Where(r => r.Receiver.Player != null).Sum(r => r.UnblockedDamage);
        if (heal > 0 && Creature.IsAlive)
        {
            if (Creature.GetCreatureNode() is { } to)
            {
                var flights = results.Where(r => r.Receiver.Player != null && r.UnblockedDamage > 0)
                    .Select(r => r.Receiver.GetCreatureNode()).Where(n => n != null).Distinct()
                    .Select(from => FieldFx.TravelAndWait(to, FieldFx.Center(from!), FieldFx.Center(to), "lifesteal", .28))
                    .ToArray();
                if (flights.Length > 0) await Task.WhenAll(flights);
            }
            FieldFx.On(Creature, "eater_blood_flow", .82f);
            await CreatureCmd.Heal(Creature, heal, true);
        }
    }

    internal async Task ExecuteSyncedAcidSpitAsync(IReadOnlyList<Creature> targets)
    {
        if (!Creature.IsAlive || Head || Tail || NextMove?.Id == "REST" ||
            SyncedActionRound == CombatState.RoundNumber ||
            !CombatState.Players.Any(p => p.Creature.IsAlive)) return;
        SyncedActionRound = CombatState.RoundNumber;
        _activeMoveId = "ACID_SPIT";
        await Strike(AdjustDamage("ACID_SPIT", 3), 1);
    }

    protected override Task BeforeAction(string id, IReadOnlyList<Creature> targets)
    {
        _actedRound = CombatState.RoundNumber;
        return Task.CompletedTask;
    }

    protected override int MoveIndex
    {
        get
        {
            if (JustSpawned) return 2; // REST / dormant on spawn turn
            int beat = (Math.Max(1, CombatState.RoundNumber) - 1) % 3;
            if (Head) return beat switch { 0 => 0, 1 => 1, _ => CanRegrow ? 8 : 9 };
            if (Tail) return beat switch
            {
                0 => ActiveBodies > 0 ? 4 : 2,
                1 => 5,
                _ => ActiveBodies > 0 ? 6 : 7
            };
            // Body: Beat 0 = SALIVA_CHARGE (Buff + 4 Block), Beat 1 = SPIT (Lifesteal), Beat 2 = ACID_SPIT (Volley)
            return beat switch { 0 => 10, 1 => 3, _ => 11 };
        }
    }

    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? source, CardPlay? play) =>
        target == Creature && Head && props.IsPoweredAttack() ? 1.2m : 1m;

    protected override Move[] Moves() =>
    [
        // 0: Head T1 — (2 + trailing) x 2, min 4 per hit
        new("BITE", "连环撕咬", () => HeadBiteDamage, () => 2),
        // 1: Head T2 — 6 + 20% current HP
        new("HEAVY_BITE", "巨颚重咬", () => HeadHeavyDamage, () => 1),
        // 2: Body T3 & Spawn dormant — Zzz sleep intent (zero-delay skip straight to Tail!)
        new("REST", "休眠", () => 0, () => 0, null, new SleepIntent()),
        // 3: Body T2 — Magic Saliva 4, equal lifesteal
        new("SPIT", "喷吐魔唾液", () => 4, () => 1),
        // 4: Tail T1 — bodies x 2, guaranteed +1 Weak (max 1/turn globally)
        new("TAIL_ATTACK", "甩尾", () => Math.Max(1, TailDamage), () => 1, async t =>
        {
            if (ActiveBodies <= 0) return;
            var tracker = Trackers.GetOrCreateValue(CombatState);
            if (tracker.WeakRound == CombatState.RoundNumber) return;
            tracker.WeakRound = CombatState.RoundNumber;
            await Debuff<WeakPower>(t, 1);
        }, new DebuffIntent()),
        // 5: Tail T2 — Heal this chain's Head for fixed 12 HP + 2 Vulnerable (max 1/turn globally)
        new("TAIL_GUARD", "血肉滋养", () => 0, () => 0, async _ =>
        {
            var chain = MyChain(true);
            if (chain.Count == 0) return;
            var head = chain[0];
            if (head.Creature.IsAlive)
            {
                int tailHeal = (int)Creature.ScaleHpForMultiplayer(12m, CombatState.Encounter, CombatState.Players.Count, CombatState.RunState.CurrentActIndex);
                await CreatureCmd.Heal(head.Creature, tailHeal, true);
                FieldFx.On(head.Creature, "eater_blood_flow", .72f);
            }
            var tracker = Trackers.GetOrCreateValue(CombatState);
            if (tracker.VulnRound != CombatState.RoundNumber)
            {
                tracker.VulnRound = CombatState.RoundNumber;
                tracker.PendingVuln = true;
            }
        }, new HealIntent(), new DebuffIntent()),
        // 6: Tail T3 (with bodies) — bodies x 2 + whole chain +2 Strength
        new("TAIL_FURY", "尾啸增幅", () => Math.Max(1, TailDamage), () => 1, async _ =>
        {
            foreach (var segment in MyChain(false).Where(x => x.Creature.IsAlive))
                await PowerCmd.Apply<StrengthPower>(new ThrowingPlayerChoiceContext(), segment.Creature, 2, Creature, null);
        }, new BuffIntent()),
        // 7: Tail T3 (no bodies, 2-seg chain) — whole chain +2 Strength only
        Special("TAIL_FURY_BUFF", "尾啸增幅", async _ =>
        {
            foreach (var segment in MyChain(false).Where(x => x.Creature.IsAlive))
                await PowerCmd.Apply<StrengthPower>(new ThrowingPlayerChoiceContext(), segment.Creature, 2, Creature, null);
        }, new BuffIntent()),
        // 8: Head T3 — Regrow 1 segment (15/40 HP) behind chain tail
        Special("REGROW", "腐化增生", async _ => await TryRegrow(), new SummonIntent()),
        // 9: Head T3 fallback (low HP / cap) — +3 Strength
        Special("HEAD_POWER", "饥渴狂怒", async _ => await Strength(3), new BuffIntent()),
        // 10: Body T1 — Charge Magic Saliva + 4 Block
        new("SALIVA_CHARGE", "蓄积魔唾液", () => 0, () => 0, async _ =>
        {
            if (!Creature.HasPower<SalivaCharged>())
                await PowerCmd.Apply<SalivaCharged>(new ThrowingPlayerChoiceContext(), Creature, 1, Creature, null);
            await CreatureCmd.GainBlock(Creature, 4, ValueProp.Move, null);
        }, new BuffIntent(), new DefendIntent()),
        // 11: Body T3 — Corrosive volley 3 (A10 4)
        new("ACID_SPIT", "腐液喷射", () => 3, () => 1)
    ];

    protected override Task AnimateAttack(string id, IReadOnlyList<Creature> targets) =>
        Head ? Art.JawSnap(Creature.GetCreatureNode()?.Visuals) :
        Art.Projectile(Creature.GetCreatureNode(), targets.FirstOrDefault()?.GetCreatureNode());

    protected override async Task AfterAction(string id, IReadOnlyList<Creature> targets)
    {
        if (!Creature.IsAlive) return;
        if (id == "SPIT")
        {
            if (SyncedActionRound == CombatState.RoundNumber) return;
            if (Creature.GetPower<SalivaCharged>() is { } charged)
                await PowerCmd.Remove(charged);
            int heal = LastResults.Where(r => r.Receiver.Player != null).Sum(r => r.UnblockedDamage);
            if (heal > 0)
            {
                if (Creature.GetCreatureNode() is { } to)
                {
                    var flights = LastResults.Where(r => r.Receiver.Player != null && r.UnblockedDamage > 0)
                        .Select(r => r.Receiver.GetCreatureNode()).Where(n => n != null).Distinct()
                        .Select(from => FieldFx.TravelAndWait(to, FieldFx.Center(from!), FieldFx.Center(to), "lifesteal", .28))
                        .ToArray();
                    if (flights.Length > 0) await Task.WhenAll(flights);
                }
                FieldFx.On(Creature, "eater_blood_flow", .82f);
                await CreatureCmd.Heal(Creature, heal, true);
            }
        }
    }

    private async Task TryRegrow()
    {
        var chain = MyChain(true);
        if (chain.Count == 0) return;
        if (Alive.Count >= MaxTotalSegments || !ChainMeetsHp(chain))
        {
            await Strength(3);
            return;
        }
        var oldTail = chain[^1];
        int insertIndex = oldTail.PositionIndex + 1;
        // Shift any segments in later chains rightward by +1 so PositionIndex stays strictly unique & ordered.
        foreach (var later in Alive.Where(x => x.PositionIndex >= insertIndex).OrderByDescending(x => x.PositionIndex))
            later.PositionIndex++;

        var segment = (EaterSegment)ModelDb.Monster<EaterSegment>().ToMutable();
        segment.PositionIndex = insertIndex;
        segment.HpOverride = 40;
        segment.JustSpawned = true;
        await CreatureCmd.Add(segment, CombatState);
        int regrowHp = Math.Min(segment.Creature.MaxHp,
            (int)Creature.ScaleHpForMultiplayer(15m, CombatState.Encounter, CombatState.Players.Count, CombatState.RunState.CurrentActIndex));
        await CreatureCmd.SetCurrentHp(segment.Creature, regrowHp);

        // Defer morphing oldTail (tail->body) until AfterSideTurnEnd so oldTail finishes its queued Tail move with its Tail sprite!
        if (segment.Creature.GetCreatureNode() is { } newNode)
        {
            WormMotion.Add(newNode);
            _ = MegaCrit.Sts2.Core.Helpers.TaskHelper.RunSafely(AnimateRegrowth(segment));
        }
        // Sync all remaining heads in case Alive.Count just reached MaxTotalSegments.
        foreach (var other in Alive)
            if (other != this && other.Head && !other.IsPerformingMove)
                other.SyncDynamicMove();
    }

    private static async Task AnimateRegrowth(EaterSegment segment)
    {
        var visuals = segment.Creature.GetCreatureNode()?.Visuals;
        if (visuals == null) return;
        foreach (var state in new[] { "regrowth_start", "regrowth_segment", "regrowth_end" })
        {
            if (!segment.Creature.IsAlive) return;
            if (HdArt.HasState(visuals, state))
                await HdArt.Action(visuals, state, () => Task.CompletedTask);
        }
        if (segment.Creature.IsAlive)
            HdArt.Loop(visuals, segment.VisualLoopState);
    }

    private string ExpectedMoveId => MoveIndex switch
    {
        0 => "BITE",
        1 => "HEAVY_BITE",
        2 => "REST",
        3 => "SPIT",
        4 => "TAIL_ATTACK",
        5 => "TAIL_GUARD",
        6 => "TAIL_FURY",
        7 => "TAIL_FURY_BUFF",
        8 => "REGROW",
        9 => "HEAD_POWER",
        10 => "SALIVA_CHARGE",
        _ => "ACID_SPIT"
    };

    private void SyncRoleMoveImmediate()
    {
        if (!Creature.IsAlive || IsPerformingMove || MoveStateMachine == null || NextMove == null || NextMove.Id == stunnedMoveId)
            return;
        int round = CombatState.RoundNumber;
        bool alreadyActed = SyncedActionRound == round || _actedRound == round;
        string wanted = (alreadyActed || (Head && _promotedHeadRound == round)) ? "REST" : ExpectedMoveId;
        if (NextMove.Id != wanted && MoveStateMachine.States[wanted] is MoveState targetState)
            SetMoveImmediate(targetState, true);
        RefreshIntent();
    }

    private void SyncDynamicMove()
    {
        if (!Creature.IsAlive || IsPerformingMove || MoveStateMachine == null || NextMove == null || NextMove.Id == stunnedMoveId)
            return;
        if (Head && NextMove.Id == "REGROW" && !CanRegrow && MoveStateMachine.States["HEAD_POWER"] is MoveState power)
            SetMoveImmediate(power, true);
        else if (Head && NextMove.Id == "HEAD_POWER" && CanRegrow && MoveStateMachine.States["REGROW"] is MoveState regrow)
            SetMoveImmediate(regrow, true);
        RefreshIntent();
    }

    public override async Task AfterAddedToRoom()
    {
        await base.AfterAddedToRoom();
        await PowerCmd.Apply<SegmentedPower>(new ThrowingPlayerChoiceContext(), Creature, 1, Creature, null);
    }

    public override async Task BeforeSideTurnStart(PlayerChoiceContext context, CombatSide side,
        IReadOnlyList<Creature> participants, ICombatState state)
    {
        if (side != CombatSide.Player || Alive.FirstOrDefault() != this) return;
        var tracker = Trackers.GetOrCreateValue(CombatState);
        if (state.RoundNumber <= 1 || tracker.EqualizedRound == state.RoundNumber) return;
        tracker.EqualizedRound = state.RoundNumber;

        // Equalize HP independently within each contiguous worm chain.
        foreach (var chain in GetChains(false))
        {
            if (chain.Count < 2) continue;
            int total = chain.Sum(x => Math.Max(0, x.Creature.CurrentHp));
            int average = total / chain.Count;
            int remainder = total % chain.Count;
            bool changed = false;
            for (int i = 0; i < chain.Count; i++)
            {
                int prevHp = chain[i].Creature.CurrentHp;
                int targetHp = Math.Clamp(average + (i < remainder ? 1 : 0), 1, chain[i].Creature.MaxHp);
                if (prevHp != targetHp)
                {
                    if (targetHp > prevHp)
                        await CreatureCmd.Heal(chain[i].Creature, targetHp - prevHp, true);
                    else
                        await CreatureCmd.SetCurrentHp(chain[i].Creature, targetHp);
                    changed = true;
                }
            }
            if (changed)
            {
                foreach (var seg in chain)
                {
                    var visuals = seg.Creature.GetCreatureNode()?.Visuals;
                    if (visuals != null)
                    {
                        HdArt.Once(visuals, "blood_equalize", seg.VisualLoopState);
                        FieldFx.On(seg.Creature, "eater_blood_flow", .72f);
                    }
                }
            }
        }
        foreach (var seg in Alive)
        {
            seg.SyncRoleMoveImmediate();
        }
    }

    public override async Task BeforeSideTurnEndEarly(PlayerChoiceContext context, CombatSide side,
        IEnumerable<Creature> participants)
    {
        if (side != CombatSide.Enemy || Alive.FirstOrDefault() != this) return;
        var tracker = Trackers.GetOrCreateValue(CombatState);
        if (!tracker.PendingVuln) return;
        tracker.PendingVuln = false;
        var targets = CombatState.PlayerCreatures.Where(p => p.IsAlive).ToArray();
        if (targets.Length > 0) await PowerCmd.Apply<VulnerablePower>(context, targets, 2, Creature, null);
    }

    public override Task AfterSideTurnEnd(PlayerChoiceContext context, CombatSide side, IEnumerable<Creature> participants)
    {
        if (side == CombatSide.Enemy && JustSpawned)
        {
            JustSpawned = false;
            foreach (var seg in Alive)
            {
                if (seg.Creature.GetCreatureNode()?.Visuals is { } vis && GodotObject.IsInstanceValid(vis))
                {
                    if (HdArt.IsHd(vis)) HdArt.ChangeWorm(vis, seg.Sprite, seg.Single);
                    else Art.ChangeWorm(vis, seg.Sprite);
                }
            }
        }
        return Task.CompletedTask;
    }

    public override async Task AfterDamageReceived(PlayerChoiceContext context, Creature target, DamageResult result,
        ValueProp props, Creature? dealer, CardModel? source)
    {
        await base.AfterDamageReceived(context, target, result, props, dealer, source);
        if (target == Creature && Creature.IsAlive)
        {
            // Head T2 damage depends on Head CurrentHp; Head T3 Regrow depends on chain HP & shared 7-segment cap across all chains.
            foreach (var seg in Alive)
                if (seg.Head) seg.SyncDynamicMove();
        }
    }

    public override async Task AfterDeath(PlayerChoiceContext ctx, Creature dead, CardModel? source, bool prevented, float time)
    {
        if (dead.Monster is EaterSegment deadSeg && !prevented && Alive.FirstOrDefault() == this)
        {
            foreach (var segment in Alive)
            {
                // If a Body morphed into Head or Tail, strip obsolete Body-only SalivaCharged buff immediately!
                if ((segment.Head || segment.Tail) && segment.Creature.GetPower<SalivaCharged>() is { } staleCharge)
                    await PowerCmd.Remove(staleCharge);

                // Track exact round a Body/Tail was promoted to Head (segment directly ahead died).
                // Keeps newly promoted Heads in REST across ALL 3 beats and any subsequent kills in the same round,
                // while preserving native Stun priority inside SyncRoleMoveImmediate().
                if (segment.Head && segment.PositionIndex == deadSeg.PositionIndex + 1)
                    segment._promotedHeadRound = CombatState.RoundNumber;
                segment.SyncRoleMoveImmediate();
                var visuals = segment.Creature.GetCreatureNode()?.Visuals;
                if (HdArt.IsHd(visuals))
                {
                    HdArt.ChangeWorm(visuals!, segment.Sprite, segment.Single);
                    if (Math.Abs(segment.PositionIndex - deadSeg.PositionIndex) == 1 && HdArt.HasState(visuals, "sever"))
                        HdArt.Once(visuals, "sever", segment.VisualLoopState);
                }
                else Art.ChangeWorm(visuals, segment.Sprite);
            }
        }
    }
}

public sealed class Creeper : TerraMonster
{
    protected override string NameZh => "飞眼怪";
    protected override string Sprite => "creeper";
    protected override int Health => 33;
    protected override float SpriteHeight => 140;
    protected override bool Flying => true;
    protected override int MoveIndex => Start switch
    {
        0 => Step % 2,
        1 => 2 + Step % 2,
        _ => 4 + Step % 2
    };
    protected override Move[] Moves() =>
    [
        Hit("CHARGE", "冲撞", 12),
        Special("WEAKEN", "脆弱凝视", t => Debuff<FrailPower>(t), new DebuffIntent()),
        Hit("BITE_WEAK", "撕咬", 7, 1, t => Debuff<WeakPower>(t), new DebuffIntent()),
        Hit("BITE", "撕咬", 5),
        Special("WOUND", "飞眼扰乱", t => AddWound(t), new StatusIntent(1)),
        Hit("DOUBLE", "连撞", 7, 2)
    ];
    public override async Task AfterDeath(PlayerChoiceContext c, Creature dead, CardModel? source, bool prevented, float t)
    {
        if (dead == Creature && !prevented)
            foreach (var brain in Peers<Brain>().ToArray())
                await brain.OnCreeperDeathAsync();
    }
}

public sealed class Brain : TerraMonster
{
    private bool _phase2;
    protected override string NameZh => "克苏鲁之脑";
    protected override string Sprite => "brain";
    protected override int Health => 110;
    protected override float SpriteHeight => 338;
    protected override bool Flying => true;
    // Phase 1: T1 DISTURB once -> every subsequent turn EYE_POWER (+1 Str & +4 Block to all Creepers).
    // Phase 2: loops CHARGE -> TEAR -> DISTURB_PHASE.
    protected override int MoveIndex => _phase2 ? 3 + (Step % 3) : (Step == 0 ? 0 : 1);
    protected override Move[] Moves() =>
    [
        Special("DISTURB", "精神错乱", async t =>
        {
            await Debuff<MentalConfusion>(t);
        }, new DebuffIntent()),
        new("EYE_POWER", "飞眼强化", () => 0, () => 0, async _ =>
        {
            foreach (var eye in Peers<Creeper>())
            {
                await PowerCmd.Apply<StrengthPower>(new ThrowingPlayerChoiceContext(), eye.Creature, 1, Creature, null);
                await CreatureCmd.GainBlock(eye.Creature, 4, ValueProp.Move, null);
            }
        }, new BuffIntent(), new DefendIntent()),
        Special("EYE_GUARD", "飞眼护幕", async _ =>
        {
            foreach (var eye in Peers<Creeper>())
                await CreatureCmd.GainBlock(eye.Creature, 6, ValueProp.Move, null);
        }, new DefendIntent()),
        Hit("CHARGE", "幻象奇袭", 23),
        Hit("TEAR", "神经撕裂", 5, 3, async t =>
        {
            await Debuff<FrailPower>(t, 2);
            await Debuff<WeakPower>(t, 2);
            await Debuff<VulnerablePower>(t, 2);
        }, new DebuffIntent()),
        new(
            "DISTURB_PHASE",
            "精神扰动",
            () => 0,
            () => 0,
            async _ =>
            {
                await Block(15);
                await Strength(2);
            },
            new DefendIntent(),
            new BuffIntent()),
        Special("AWAKEN", "苏醒", _ => Task.CompletedTask, new UnknownIntent())
    ];
    protected override bool AdvancesMoveSequence(string id) => id != "AWAKEN";
    public bool Protected => Peers<Creeper>().Any();
    public async Task OnCreeperDeathAsync()
    {
        if (Protected)
        {
            var vis = Creature.GetCreatureNode()?.Visuals;
            if (HdArt.IsHd(vis) && HdArt.HasState(vis, "eye_death"))
                HdArt.Once(vis, "eye_death", "idle");
            return;
        }
        if (_phase2) return;
        _phase2 = true; Step = 0;
        var visuals = Creature.GetCreatureNode()?.Visuals;
        if (HdArt.IsHd(visuals)) HdArt.Once(visuals, "awaken_transition", "phase2_idle");
        else Art.UseFrames(visuals, "brain", 4, 4);
        if (Creature.GetPower<BrainShell>() is { } shell)
            await PowerCmd.Remove(shell);
        if (Creature.GetPower<BrainBuffer>() == null)
            await PowerCmd.Apply<BrainBuffer>(new ThrowingPlayerChoiceContext(), Creature, 1, Creature, null);
        var opener = (MoveState)MoveStateMachine!.States["AWAKEN"];
        if (NextMove.Id == stunnedMoveId) NextMove.FollowUpState = opener;
        else SetMoveImmediate(opener, true);
        RefreshIntent();
    }
    private int _savedPreDeathHp = 1;
    public override decimal ModifyDamageCap(Creature? target, ValueProp props, Creature? dealer, CardModel? cardSource, CardPlay? cardPlay) =>
        target == SafeCreature && (Protected || !_phase2) ? 0 : decimal.MaxValue;
    public override decimal ModifyHpLostAfterOstyLate(Creature target, decimal amount, ValueProp props,
        Creature? dealer, CardModel? cardSource, DamagePreviewTiming timing) =>
        target == SafeCreature && (Protected || !_phase2) ? 0m : amount;
    public override Task AfterCurrentHpChanged(Creature creature, decimal delta)
    {
        if (creature == SafeCreature && creature.CurrentHp > 0)
            _savedPreDeathHp = creature.CurrentHp;
        return Task.CompletedTask;
    }
    public override bool ShouldDie(Creature creature) =>
        !(creature == SafeCreature && (Protected || !_phase2));
    public override async Task AfterPreventingDeath(Creature creature)
    {
        if (creature == SafeCreature && (Protected || !_phase2))
            await CreatureCmd.SetCurrentHp(creature, Math.Max(1, _savedPreDeathHp > 1 ? _savedPreDeathHp : creature.MaxHp));
    }
    public override async Task AfterAddedToRoom()
    {
        await base.AfterAddedToRoom();
        _savedPreDeathHp = Creature.MaxHp;
        await PowerCmd.Apply<BrainShell>(new ThrowingPlayerChoiceContext(), Creature, 1, Creature, null);
    }
    public bool Phase2 => _phase2;
    public override string VisualLoopState => _phase2 ? "phase2_idle" : "idle";
}

public sealed class SkeletronHand : TerraMonster
{
    private bool _guarding;
    public override string VisualLoopState => (PositionIndex == 2 ? "right_" : "") + (_guarding ? "shield_head" : "idle");
    protected override string NameZh => "骷髅王之手";
    protected override string Sprite => "hand";
    protected override int Health => 42;
    protected override float SpriteHeight => 190;
    protected override bool Flying => true;
    public override NCreatureVisuals? CreateCustomVisuals()
    {
        var visuals = base.CreateCustomVisuals()!;
        if (HdArt.IsHd(visuals)) HdArt.Loop(visuals, VisualLoopState);
        else visuals.GetNode<AnimatedSprite2D>("Visuals/AnimatedSprite2D").Rotation = PositionIndex == 1 ? Mathf.Pi / 2 : -Mathf.Pi / 2;
        return visuals;
    }
    protected override int MoveIndex => (Step + (PositionIndex == 2 ? 1 : 0)) % 3;
    protected override Move[] Moves() =>
    [
        Hit("SWEEP", "横扫", 8, 1, AddWound, new StatusIntent(1)),
        Special("COVER", "遮护头部", async _ =>
        {
            foreach (var head in Peers<Skeletron>())
                await CreatureCmd.GainBlock(head.Creature, AscensionTuning.Block(this, 10), ValueProp.Move, null);
        }, new DefendIntent()),
        Hit("SLAP", "拍击", 6, 1,
            t => PowerCmd.Apply<WeakPower>(new ThrowingPlayerChoiceContext(), t, 1, Creature, null),
            new DebuffIntent())
    ];
    protected override Task AfterAction(string id, IReadOnlyList<Creature> targets)
    { _guarding = id == "COVER"; return Task.CompletedTask; }
    public override async Task AfterAddedToRoom()
    {
        await base.AfterAddedToRoom();
        await PowerCmd.Apply<MinionPower>(new ThrowingPlayerChoiceContext(), Creature, 1, Creature, null);
    }
    public override async Task AfterDeath(PlayerChoiceContext c, Creature dead, CardModel? source, bool prevented, float t)
    {
        if (dead == Creature && !prevented)
            foreach (var head in Peers<Skeletron>()) await head.HandDestroyed(dead);
    }
}

public sealed class Skeletron : TerraMonster
{
    private int _handStuns;
    protected override string NameZh => "骷髅王";
    protected override string Sprite => "skeletron";
    protected override int Health => 175;
    protected override float SpriteHeight => 290;
    protected override bool Flying => true;
    public override string VisualLoopState => _handStuns > 0 || SafeCreature?.GetPower<ExposedSkull>() != null ? "dizzy_recover" : "idle";
    protected override int MoveIndex => _handStuns > 0 ? 3 : (Start + Step) % 3;
    protected override bool AdvancesMoveSequence(string id) => id != "HAND_STUN";
    protected override Move[] Moves() =>
    [
        Hit("SKULL","头骨连撞",5,3,AddWound,new StatusIntent(1)),
        Hit("SPIN","旋转冲撞",4,4,async t=>
        {
            await AddWound(t);
            await PowerCmd.Apply<ExposedSkull>(new ThrowingPlayerChoiceContext(),Creature,1,Creature,null);
        },new StatusIntent(1)),
        Hit("CURSE","追踪骷髅",5,2,AddWound,new StatusIntent(1)),
        Special("HAND_STUN","断手失衡",_=>Task.CompletedTask,new StunIntent())
    ];
    public async Task HandDestroyed(Creature? deadHand = null)
    {
        await Strength(2);
        bool anyHandLeft = Peers<SkeletronHand>().Any(h => h.Creature != deadHand && h.Creature.IsAlive);
        if (anyHandLeft)
        {
            RefreshIntent();
            return;
        }
        _handStuns = 1;
        if (NextMove?.Id == stunnedMoveId)
            NextMove.FollowUpState = MoveStateMachine!.States["HAND_STUN"];
        else if (!IsPerformingMove)
            SetMoveImmediate((MoveState)MoveStateMachine!.States["HAND_STUN"], true);
        HdMoves.Sync(this);
        RefreshIntent();
    }
    public override string TraitName => "双手守护";
    public override string TraitText => "每只手使头部受到的攻击伤害减少30%。手被击败时，头部获得2点力量；两只手全部被击败时，头部眩晕1回合。";
    public override decimal ModifyDamageMultiplicative(Creature? target, decimal amount, ValueProp props, Creature? dealer, CardModel? source, CardPlay? play) =>
        target == Creature && props.IsPoweredAttack() ? 1 - .30m * Peers<SkeletronHand>().Count() : 1m;
    protected override async Task BeforeAction(string id, IReadOnlyList<Creature> targets)
    {
        if (id == "SPIN" && !HdArt.IsHd(Creature.GetCreatureNode()?.Visuals)) await Art.Spin(Creature.GetCreatureNode()?.Visuals);
    }
    protected override Task AfterAction(string id, IReadOnlyList<Creature> targets)
    {
        if (id == "HAND_STUN") _handStuns = Math.Max(0, _handStuns - 1);
        return Task.CompletedTask;
    }
}

public sealed class Hungry : TerraMonster
{
    internal bool JustSpawned { get; set; }
    protected override string NameZh => "饿鬼";
    protected override string Sprite => "hungry";
    protected override int Health => 28;
    protected override float SpriteHeight => 160;
    protected override bool Flying => true;
    protected override int MoveIndex => JustSpawned ? 3 :
        Peers<WallOfFlesh>().FirstOrDefault()?.IsClosePhase == true ? 2 : (Start + Step) % 2;
    protected override bool AdvancesMoveSequence(string id) => id != "DORMANT";
    protected override Move[] Moves() =>
    [
        Hit("BITE", "啃咬", 5),
        Special("GUARD", "血肉护壁", async _ =>
        {
            foreach (var wall in Peers<WallOfFlesh>())
            {
                await CreatureCmd.GainBlock(wall.Creature, 6, ValueProp.Move, null);
                FieldFx.On(wall.Creature, "hungry_guard", .75f);
            }
        }, new DefendIntent()),
        Hit("RAGE_BITE", "狂暴撕咬", 7),
        new("DORMANT", "待命", () => 0, () => 0, null, new HiddenIntent())
    ];

    public override async Task AfterAddedToRoom()
    {
        await base.AfterAddedToRoom();
        await PowerCmd.Apply<MinionPower>(new ThrowingPlayerChoiceContext(), Creature, 1, Creature, null);
    }

    internal void SyncMoveImmediate()
    {
        if (!Creature.IsAlive || IsPerformingMove || MoveStateMachine == null || NextMove?.Id == stunnedMoveId) return;
        string wanted = MoveIndex switch { 0 => "BITE", 1 => "GUARD", 2 => "RAGE_BITE", _ => "DORMANT" };
        if (NextMove?.Id != wanted && MoveStateMachine.States[wanted] is MoveState next)
            SetMoveImmediate(next, true);
        RefreshIntent();
    }

    public override Task BeforeSideTurnStart(PlayerChoiceContext context, CombatSide side,
        IReadOnlyList<Creature> participants, ICombatState state)
    {
        if (side == CombatSide.Player && !JustSpawned && Creature.IsAlive)
            SyncMoveImmediate();
        return Task.CompletedTask;
    }

    public override Task AfterSideTurnEnd(PlayerChoiceContext context, CombatSide side, IEnumerable<Creature> participants)
    {
        if (side == CombatSide.Enemy && JustSpawned) JustSpawned = false;
        return Task.CompletedTask;
    }
}

public sealed class WallOfFlesh : TerraMonster
{
    private int _phase;
    private int _announcedPhase;
    private int _lastSyncedRound = -1;
    private bool _swapEye;
    private WallEye? _lastBrokenEye;
    private Dictionary<MegaCrit.Sts2.Core.Entities.Players.Player, int> _choiceRoundByPlayer = new();
    private int _strengthRound = -1;
    protected override void DeepCloneFields()
    {
        base.DeepCloneFields();
        _choiceRoundByPlayer = new();
        _strengthRound = _lastSyncedRound = -1;
        _lastBrokenEye = null;
        _swapEye = false;
    }
    protected override string NameZh => "血肉墙";
    protected override string Sprite => "wall";
    protected override int Health => 300;
    protected override float SpriteHeight => 285;
    public bool IsMidPhase => _phase == 1;
    public bool IsClosePhase => _phase == 2;
    public override string TraitName => "世界邪恶";
    public override string TraitText => "每2回合在诅咒焰与灵液雨中二选一；第3回合起每次选择时血肉墙获得2点力量。";
    public override NCreatureVisuals? CreateCustomVisuals() => Art.WallVisuals();

    private int PhaseForHp => SafeCreature is not { } c ? 0 :
        c.CurrentHp * 3 <= c.MaxHp ? 2 :
        c.CurrentHp * 3 <= c.MaxHp * 2 ? 1 : 0;
    private int OpenHungryCount => Peers<Hungry>().Count();

    protected override int MoveIndex
    {
        get
        {
            if (_phase == 0) // Remote (>66%): 2-beat loop (0: Deep Breath, 1/2: Breath Summon or Tongue)
                return Step % 2 == 0 ? 0 : (OpenHungryCount < 2 ? 1 : 2);
            if (_phase == 1) // Mid (33%~66%): 3-beat loop (3: Mid Bite, 4: Hell Breath, 5/6: Supply or Tongue)
                return (Step % 3) switch { 0 => 3, 1 => 4, _ => OpenHungryCount < 2 ? 5 : 6 };
            // Close (<=33%): 2-beat loop (7: Berserk Bite, 8: Flesh Roar)
            return 7 + (Step % 2);
        }
    }

    protected override Move[] Moves() =>
    [
        // 0: Remote Beat 1 — Deep Breath: 8 dmg + 1 Burn
        Hit("REMOTE_BREATH", "深渊吐息", 8, 1, async t =>
            await CardPileCmd.AddToCombatAndPreview<Burn>(t, PileType.Discard, 1, null), new StatusIntent(1)),
        // 1: Remote Beat 2 (<2 Hungry) — Summon 1 Hungry + 10 Block
        new("REMOTE_SUMMON", "血肉呼吸", () => 0, () => 0, async _ =>
        {
            await SummonOneHungry();
            await Block(10);
        }, new SummonIntent(), new DefendIntent()),
        // 2: Remote Beat 2 (2 Hungry) — Tongue 12
        Hit("REMOTE_TONGUE", "长舌牵引", 12),
        // 3: Mid Beat 1 — 20 dmg + 1 Frail
        Hit("MID_BITE", "巨口重噬", 20, 1, async t => await Debuff<FrailPower>(t), new DebuffIntent()),
        // 4: Mid Beat 2 — 6x2 dmg + 1 Burn
        new("MID_BREATH", "地狱吐息", () => 6, () => 2, async t =>
            await CardPileCmd.AddToCombatAndPreview<Burn>(t, PileType.Discard, 1, null), new StatusIntent(1)),
        // 5: Mid Beat 3 (<2 Hungry) — Summon 1 Hungry
        Special("MID_SUPPLY", "饥饿补给", async _ => await SummonOneHungry(), new SummonIntent()),
        // 6: Mid Beat 3 (2 Hungry) — Tongue 16
        Hit("MID_TONGUE", "长舌牵引", 16),
        // 7: Close Beat 1 — 22 dmg + 1 Frail
        Hit("CLOSE_BITE", "狂暴重噬", 22, 1, async t => await Debuff<FrailPower>(t), new DebuffIntent()),
        // 8: Close Beat 2 — 7x3 dmg + 1 Burn
        new("CLOSE_ROAR", "血肉连啸", () => 7, () => 3, async t =>
            await CardPileCmd.AddToCombatAndPreview<Burn>(t, PileType.Discard, 1, null), new StatusIntent(1))
    ];

    public override async Task AfterAddedToRoom()
    {
        await base.AfterAddedToRoom();
        _phase = PhaseForHp;
        _announcedPhase = _phase;
        var eyes = Peers<WallEye>().OrderBy(x => x.Start).ToArray();
        if (eyes.Length > 0) await eyes[0].OpenEye(playAnim: false);
        foreach (var player in CombatState.Players.Where(p => p.Creature.IsAlive).ToArray())
        {
            if (Journey.Read(player).Bridge == 2)
                await PowerCmd.Apply<CautiousSteps>(new ThrowingPlayerChoiceContext(), player.Creature, 1, Creature, null);
        }
    }

    private async Task SummonOneHungry()
    {
        var existing = Peers<Hungry>().ToArray();
        if (existing.Length >= 2) return;
        int slot = existing.Any(h => h.Start == 0) ? 1 : 0;
        var hungry = (Hungry)ModelDb.Monster<Hungry>().ToMutable();
        hungry.Start = slot;
        hungry.PositionIndex = 3 + slot;
        hungry.JustSpawned = true;
        await CreatureCmd.Add(hungry, CombatState);
        if (hungry.Creature.GetCreatureNode()?.Visuals is { } visuals && HdArt.HasState(visuals, "spawn"))
            HdArt.Once(visuals, "spawn", "idle");
        FieldFx.On(hungry.Creature, "hungry_spawn", .80f);
    }

    private string ExpectedMoveId => MoveIndex switch
    {
        0 => "REMOTE_BREATH",
        1 => "REMOTE_SUMMON",
        2 => "REMOTE_TONGUE",
        3 => "MID_BITE",
        4 => "MID_BREATH",
        5 => "MID_SUPPLY",
        6 => "MID_TONGUE",
        7 => "CLOSE_BITE",
        _ => "CLOSE_ROAR"
    };

    private void SyncMoveImmediate()
    {
        if (!Creature.IsAlive || IsPerformingMove || MoveStateMachine == null || NextMove?.Id == stunnedMoveId) return;
        string wanted = ExpectedMoveId;
        if (NextMove?.Id != wanted && MoveStateMachine.States[wanted] is MoveState next)
            SetMoveImmediate(next, true);
        RefreshIntent();
    }

    private void PlayPhaseTransitionCue(int next)
    {
        if (next <= _announcedPhase) return;
        _announcedPhase = next;
        var visuals = Creature.GetCreatureNode()?.Visuals;
        string state = next >= 2 ? "phase_mid_to_close" : "phase_remote_to_mid";
        if (visuals != null && HdArt.HasState(visuals, state))
        {
            HdArt.Once(visuals, state, "idle");
            FieldFx.On(Creature, "wall_phase_transition", .86f);
        }
    }

    private async Task SyncPhaseAsync()
    {
        int next = PhaseForHp;
        if (next == _phase) return;
        int old = _phase;
        _phase = next;
        Step = 0;
        if (old < next)
        {
            PlayPhaseTransitionCue(next);
            if (next >= 2)
            {
                // Close phase: all surviving non-permanently-broken eyes open at turn start,
                // and Hungries switch from GUARD to RAGE_BITE!
                foreach (var eye in Peers<WallEye>().Where(x => !x.PermanentlyBroken && !x.Open).ToArray())
                    await eye.OpenEye(playAnim: true);
                foreach (var h in Peers<Hungry>().ToArray())
                    h.SyncMoveImmediate();
            }
            // Refresh moves & intents for already-open WallEyes so displayed damage/hits match the new phase!
            foreach (var eye in Peers<WallEye>().Where(x => !x.PermanentlyBroken && x.Open).ToArray())
                eye.SyncMoveImmediate();
            SyncMoveImmediate();
        }
        RefreshIntent();
    }

    public override async Task AfterDamageReceived(PlayerChoiceContext context, Creature target, DamageResult result,
        ValueProp props, Creature? dealer, CardModel? source)
    {
        await base.AfterDamageReceived(context, target, result, props, dealer, source);
        // Lock current turn intents: only play transition cue mid-turn; actual phase/intent switch happens at next Player turn start.
        if (target == Creature && Creature.IsAlive && PhaseForHp > _announcedPhase)
            PlayPhaseTransitionCue(PhaseForHp);
    }

    public override async Task BeforeSideTurnStart(PlayerChoiceContext context, CombatSide side,
        IReadOnlyList<Creature> participants, ICombatState state)
    {
        if (side != CombatSide.Player) return;
        // Extra player turns keep RoundNumber unchanged and skip enemy PrepareForNextTurn:
        // only advance phase or swap eyes once per new combat round!
        if (_lastSyncedRound == state.RoundNumber)
        {
            RefreshIntent();
            return;
        }
        _lastSyncedRound = state.RoundNumber;

        await SyncPhaseAsync();
        // Open rotating eye at the start of the next combat round so its intent is clearly visible!
        if (_swapEye)
        {
            _swapEye = false;
            var eyes = Peers<WallEye>().Where(x => !x.PermanentlyBroken).OrderBy(x => x.Start).ToArray();
            if (IsClosePhase)
            {
                foreach (var eye in eyes.Where(x => !x.Open))
                    await eye.OpenEye(playAnim: true);
            }
            else if (!eyes.Any(x => x.Open))
            {
                var ready = eyes.FirstOrDefault(x => x != _lastBrokenEye && !x.Open && !x.CoolingDown)
                    ?? eyes.FirstOrDefault(x => !x.Open && !x.CoolingDown)
                    ?? eyes.FirstOrDefault(x => x != _lastBrokenEye && !x.Open)
                    ?? eyes.FirstOrDefault(x => !x.Open);
                if (ready != null) await ready.OpenEye(playAnim: true);
            }
        }
    }

    public override async Task AfterPlayerTurnStartLate(PlayerChoiceContext context,
        MegaCrit.Sts2.Core.Entities.Players.Player player)
    {
        int round = CombatState.RoundNumber;
        if (!Creature.IsAlive || !player.Creature.IsAlive || player.PlayerCombatState == null ||
            round % 2 != 1) return;
        if (_choiceRoundByPlayer.TryGetValue(player, out int prevRound) && prevRound == round) return;
        _choiceRoundByPlayer[player] = round;

        // Must use CombatState.CreateCard(..., player) so card.Owner is set (identical to KnowledgeDemon)!
        // Each living player independently chooses their own World Evil for the next 2 rounds!
        var choices = new List<CardModel>
        {
            CombatState.CreateCard<CorruptionChoice>(player),
            CombatState.CreateCard<CrimsonChoice>(player)
        };
        var selected = await CardSelectCmd.FromChooseACardScreen(
            context, choices, player, canSkip: false);
        if (selected is not WorldEvilChoiceCard choice || !player.Creature.IsAlive || !Creature.IsAlive)
        {
            _choiceRoundByPlayer.Remove(player);
            return;
        }
        await SelectWorldEvil(context, player.Creature, choice.IsCorruption);
        if (round >= 3 && _strengthRound != round && Creature.IsAlive)
        {
            _strengthRound = round;
            await Strength(2);
        }
    }

    internal async Task SelectWorldEvil(PlayerChoiceContext context, Creature player, bool corruption)
    {
        if (player.GetPower<CorruptionCurse>() is { } oldCorruption) await PowerCmd.Remove(oldCorruption);
        if (player.GetPower<CrimsonIchor>() is { } oldCrimson) await PowerCmd.Remove(oldCrimson);
        if (corruption) await PowerCmd.Apply<CorruptionCurse>(context, player, 2, Creature, null);
        else await PowerCmd.Apply<CrimsonIchor>(context, player, 2, Creature, null);
    }

    internal int EyeBreakRecoil => SafeCreature?.CombatState is { } cs
        ? (int)Creature.ScaleHpForMultiplayer(35m, cs.Encounter, cs.Players.Count, cs.RunState.CurrentActIndex)
        : 35;

    internal async Task OnEyeBroken(PlayerChoiceContext context, WallEye eye)
    {
        _lastBrokenEye = eye;
        int recoil = EyeBreakRecoil;
        bool permanent = IsClosePhase || (Creature.CurrentHp - recoil) * 3 <= Creature.MaxHp;
        // Close the broken eye & fire break VFX IMMEDIATELY (zero pause before recoil dmg!)
        await eye.Close(permanent ? 0 : 2, permanent);
        if (!permanent) _swapEye = true;
        FieldFx.On(Creature, "wall_eye_break", .85f);
        await CreatureCmd.Damage(context, Creature, recoil, ValueProp.Unblockable | ValueProp.Unpowered, null, null, null);
        // Do not switch current-turn intents or open the second eye mid-turn; only play cue if crossing a threshold.
        if (Creature.IsAlive && Creature.CombatState != null)
        {
            if (PhaseForHp > _announcedPhase) PlayPhaseTransitionCue(PhaseForHp);
            RefreshIntent();
        }
    }
}
