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
        if(HdArt.Rig(Creature.GetCreatureNode()?.Visuals)==null)CrossScreenCharge.PulsePosture(this, moveId);
        var command = DamageCmd.Attack(damage).WithHitCount(hits).FromMonster(this);
        bool hd = HdArt.IsHd(Creature.GetCreatureNode()?.Visuals);
        // Authored clips trigger their own impact once per damage marker.
        if (!hd || (FieldTimeline.ImpactKey(this, moveId.ToLowerInvariant()) == null &&
            !BattleAccents.HasOwnContact(this,moveId)))
            command.WithHitFx(CrossScreenCharge.NativeHitFx(this, moveId));
        if (hd) command.WithNoAttackerAnim();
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
            if(this is not WallOfFlesh { EyeRecoil: true }) HdArt.Hurt(Creature.GetCreatureNode()?.Visuals);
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
        Hit("CHARGE", "冲撞", 15),
        Special("WEAKEN", "脆弱凝视", t => Debuff<FrailPower>(t), new DebuffIntent()),
        Hit("BITE_WEAK", "衰弱凝视", 8, 1, t => Debuff<WeakPower>(t), new DebuffIntent()),
        Hit("BITE", "晶体撞击", 9),
        Special("WOUND", "飞眼扰乱", t => AddWound(t), new StatusIntent(1)),
        Hit("DOUBLE", "连撞", 8, 2)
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
    // AWAKEN leaves Step at zero. Phase 2 loops TEAR -> CHARGE -> DISTURB_PHASE.
    protected override int MoveIndex => _phase2 ? 3 + (Step % 3) : (Step == 0 ? 0 : 1);
    protected override Move[] Moves() =>
    [
        Special("DISTURB", "精神错乱", async t =>
        {
            await Debuff<MentalConfusion>(t);
        }, new DebuffIntent()),
        new("EYE_POWER", "飞眼强化", () => 0, () => 0, async _ =>
        {
            foreach (var eye in Peers<Creeper>().ToArray())
            {
                if (!eye.Creature.IsAlive || _phase2) continue;
                await PowerCmd.Apply<StrengthPower>(new ThrowingPlayerChoiceContext(), eye.Creature, 1, Creature, null);
                if (eye.Creature.IsAlive) await CreatureCmd.GainBlock(eye.Creature, 4, ValueProp.Move, null);
            }
        }, new BuffIntent(), new DefendIntent()),
        Special("EYE_GUARD", "飞眼护幕", async _ =>
        {
            foreach (var eye in Peers<Creeper>())
                await CreatureCmd.GainBlock(eye.Creature, 6, ValueProp.Move, null);
        }, new DefendIntent()),
        Hit("TEAR", "神经撕裂", 5, 3, async t =>
        {
            await Debuff<WeakPower>(t);
            await Debuff<VulnerablePower>(t);
        }, new DebuffIntent()),
        Hit("CHARGE", "幻象奇袭", 23),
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
    // A phase-one move may still be unwinding when a reaction kills the last eye.
    protected override bool AdvancesMoveSequence(string id) =>
        _phase2 ? id is "TEAR" or "CHARGE" or "DISTURB_PHASE" : id != "AWAKEN";
    public bool Protected => Peers<Creeper>().Any();

    // Removal/banishment can bypass Creeper.AfterDeath entirely.
    public override Task BeforeSideTurnStart(PlayerChoiceContext context, CombatSide side,
        IReadOnlyList<Creature> participants, ICombatState state) =>
        !_phase2 && Creature.IsAlive && !Protected ? OnCreeperDeathAsync() : Task.CompletedTask;
    public async Task OnCreeperDeathAsync()
    {
        if (Protected) return;
        if (_phase2 || !Creature.IsAlive) return;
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
            await CreatureCmd.SetCurrentHp(creature, Math.Clamp(_savedPreDeathHp, 1, creature.MaxHp));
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
    public override string TraitText => "每只手使头部受到的攻击伤害降低30%。每失去一只手，头部获得2点力量。失去双手后，头部眩晕1回合。";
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
    public override string TraitText => "每2回合选择诅咒焰或灵液雨。第3回合起，每次选择使血肉墙获得2点力量。";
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
            HdArt.Reaction(visuals, state, "idle");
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

    internal bool EyeRecoil { get; private set; }
    internal async Task OnEyeBroken(PlayerChoiceContext context, WallEye eye)
    {
        _lastBrokenEye = eye;
        int recoil = EyeBreakRecoil;
        bool permanent = IsClosePhase || (Creature.CurrentHp - recoil) * 3 <= Creature.MaxHp;
        // Close the lid before applying recoil. The wall column stays fixed.
        await eye.Close(permanent ? 0 : 2, permanent);
        if (!permanent) _swapEye = true;
        EyeRecoil = true;
        try
        {
            await CreatureCmd.Damage(context, Creature, recoil, ValueProp.Unblockable | ValueProp.Unpowered | ValueProp.SkipHurtAnim, null, null, null);
        }
        finally { EyeRecoil = false; }
        // Do not switch current-turn intents or open the second eye mid-turn; only play cue if crossing a threshold.
        if (Creature.IsAlive && Creature.CombatState != null)
        {
            if (PhaseForHp > _announcedPhase) PlayPhaseTransitionCue(PhaseForHp);
            RefreshIntent();
        }
    }
}
