using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine;
using MegaCrit.Sts2.Core.ValueProps;

namespace TerraSpire;

// Regular encounters use explicit damage pairs. Their block and special effects never inherit elite scaling.
public abstract class FieldEnemy : TerraMonster
{
    internal Func<Task>? BeforePulse;
    protected abstract (int min,int max) Range {get;}
    protected sealed override int Health=>Range.min;
    private int Scale(int hp)=>AscensionTuning.Tough?hp:(int)Math.Round(hp*.94m,MidpointRounding.AwayFromZero);
    public override int MinInitialHp=>Scale(BaseInitialHp);
    public override int MaxInitialHp=>Scale(HpOverride>0?HpOverride:Range.max);
    protected override int AdjustDamage(string id,int value)=>value;
    protected static int D(int low,int high)=>AscensionTuning.Deadly?high:low;
    protected static ThrowingPlayerChoiceContext Context=>new();
    protected Task Guard(int amount)=>CreatureCmd.GainBlock(Creature,amount,ValueProp.Move,null);
    protected Task Buff<T>(int amount) where T:PowerModel=>PowerCmd.Apply<T>(Context,Creature,amount,Creature,null);
    protected void Switch(string id)
    {
        if(Creature.IsAlive&&!IsPerformingMove&&NextMove?.Id!=stunnedMoveId&&MoveStateMachine?.States[id] is MoveState next)
            SetMoveImmediate(next,true);
    }
    internal virtual string AnimationKey(string id)=>id.ToLowerInvariant();
    protected void Cue(string key)=>HdArt.Once(Creature.GetCreatureNode()?.Visuals,key);
    protected virtual Task Injured(ValueProp props,int amount)=>Task.CompletedTask;
    public override async Task AfterDamageReceived(PlayerChoiceContext ctx,Creature target,DamageResult result,ValueProp props,Creature? dealer,CardModel? card)
    {
        await base.AfterDamageReceived(ctx,target,result,props,dealer,card);
        if(target==Creature&&Creature.IsAlive&&result.UnblockedDamage>0)await Injured(props,result.UnblockedDamage);
    }
}

public sealed class Zombie:FieldEnemy
{
    private bool Horde=>Start==1;
    protected override (int,int) Range=>Horde?(50,54):(52,52);
    protected override string Sprite=>"zombie";
    protected override string NameZh=>"僵尸";
    public override string TraitName=>"";
    public override string TraitText=>"";
    protected override int MoveIndex=>Step%2;
    protected override Move[] Moves()=>[
        Hit("GRAB","挥臂",D(10,11)),
        Hit("BITE","扑咬",D(7,8),1,t=>Debuff<FrailPower>(t,1),new DebuffIntent())];
}
public sealed class ArmedZombie:FieldEnemy
{
    private bool _lost;
    protected override string NameZh=>"持械僵尸";
    protected override string Sprite=>"armed_zombie";
    protected override float SpriteHeight=>360;
    protected override (int,int) Range=>(58,58);
    public override string TraitName=>"";
    public override string TraitText=>"";
    public override string VisualLoopState=>_lost?"disarmed_idle":Step%2==1?"charge_hold":"idle";
    protected override int MoveIndex=>Step%2+(_lost?2:0);
    protected override Move[] Moves()=>[
        new("RAISE","举臂蓄势",()=>0,()=>0,async _=>{await Guard(8);if(!_lost)await Strength(2);},new DefendIntent(),new BuffIntent()),
        new("SWEEP","长臂横扫",()=>_lost?D(7,8):D(14,16),()=>1),
        Special("GUARD","格挡",_=>Guard(8),new DefendIntent()),Hit("JAB","短击",D(7,8))];
    protected override Task Injured(ValueProp p,int amount)=>DropArm();
    public override Task AfterDeath(PlayerChoiceContext c,Creature dead,CardModel? card,bool prevented,float time)=>
        !prevented&&dead==Creature?DropArm():Task.CompletedTask;
    private async Task DropArm()
    {
        if(_lost||Creature.CurrentHp*2>Creature.MaxHp)return;
        _lost=true;
        async Task Deliver(FieldTimeline.Event e)
        {
            if(!Enemies.Any(x=>x.IsAlive))return;
            if(Creature.GetCreatureNode() is {} node&&FieldFx.Alive(node)&&HdArt.IsHd(node.Visuals)&&
                (CombatState.Players.Count==1||MegaCrit.Sts2.Core.Context.LocalContext.GetMe(CombatState)?.Creature.IsAlive!=false))
            {
                var origin=e.originPx is {Length:>=2}?e.originPx:[132f,278f];
                var from=HdArt.Pixel(node.Visuals,origin);var size=node.GetViewportRect().Size;
                FieldFx.Travel(node,from,new(size.X*.50f,size.Y*.86f),"arm_drop_horde");
            }
            foreach(var player in CombatState.Players.Where(p=>p.Creature.IsAlive))await ArmDelivery.Queue(player,true);
        }
        if(Creature.IsAlive)
        {
            Switch(Step%2==0?"GUARD":"JAB");
            await FieldTimeline.Transition(this,"disarm",Deliver);
        }
        else await Deliver(FieldTimeline.Get("armed_zombie","disarm")?.events?[0]??new(4,"weapon_disarmed",[132f,278f]));
    }
}
public sealed class SlimedZombie:FieldEnemy
{
    protected override string NameZh=>"史莱姆僵尸";
    protected override string Sprite=>"slimed_zombie";
    protected override (int,int) Range=>Start==1?(40,44):(38,42);
    protected override int MoveIndex=>Step%2;
    public override async Task AfterAddedToRoom(){await base.AfterAddedToRoom();await Buff<SlipperyPower>(1);}
    protected override Move[] Moves()=>[
        Hit("STICK","黏液拍击",D(10,11),1,t=>CardPileCmd.AddToCombatAndPreview<Slimed>(t,PileType.Discard,2,null),new StatusIntent(2)),
        Special("GEL","凝胶护体",_=>{
            int n=Math.Max(1,CombatState.Players.Count);
            int cur=Creature.GetPowerAmount<SlipperyPower>();
            int cap=2*n;
            if(cur==0) return Buff<SlipperyPower>(1);
            int add=Math.Min(n,cap-cur);
            // Existing stacks are incremented by the command's exact amount.
            // Only the first application is natively multiplied by player count.
            return add>0?Buff<SlipperyPower>(add):Task.CompletedTask;
        })];
}
public sealed class RaincoatZombie:FieldEnemy
{
    private bool _openingGuard;
    protected override string NameZh=>"雨衣僵尸";
    protected override string Sprite=>"raincoat_zombie";
    protected override (int,int) Range=>(34,38);
    public override async Task AfterAddedToRoom(){await base.AfterAddedToRoom();await Buff<RainArmor>(8);}
    public override Task BeforeSideTurnStart(PlayerChoiceContext c,CombatSide side,IReadOnlyList<Creature> participants,ICombatState state)
    {
        if(side==CombatSide.Player&&!_openingGuard){_openingGuard=true;return Guard(8);}
        return Task.CompletedTask;
    }
    protected override Move[] Moves()=>[Hit("POUNCE","湿滑扑击",D(9,10)),Hit("RAM","裹衣冲撞",D(13,14),1,_=>Strength(2),new BuffIntent())];
}
public sealed class BloodZombie:FieldEnemy
{
    internal Creature? Victim {get;private set;}
    internal void Redirect(Creature victim)
    {
        Victim=victim;
        // Keep the actual attack and its follow-up, but remove its player-facing AttackIntent.
        var move=NextMove;
        if(!IsPerformingMove&&move.Intents.Any(i=>i is AttackIntent))
            SetMoveImmediate(new MoveState(move.Id,move.PerformMove,new HiddenIntent()){
                FollowUpState=move.FollowUpState,FollowUpStateId=move.FollowUpStateId},true);
    }
    protected override string NameZh=>"血腥僵尸";
    protected override string Sprite=>"blood_zombie";
    protected override (int,int) Range=>(54,58);
    public override string TraitName=>"嗜血";
    public override string TraitText=>Victim?.IsAlive==true?"本次攻击转向诱饵。":"回复对你造成实际伤害的生命。每回合结束获得1点力量。";
    protected override Move[] Moves()=>[Hit("HUNT","撕裂猛扑",D(10,11)),Hit("RAKE","嗜血连抓",D(4,5),2)];
    protected override async Task<IReadOnlyList<DamageResult>> Strike(int damage,int hits)
    {
        if(Victim is not {} victim)return await base.Strike(damage,hits);
        var results=new List<DamageResult>();
        for(int i=0;i<hits&&victim.IsAlive&&Creature.IsAlive;i++)
        {
            if(BeforePulse!=null)await BeforePulse();
            if(!victim.IsAlive||!Creature.IsAlive)break;
            results.AddRange(await CreatureCmd.Damage(Context,victim,damage,ValueProp.Move,Creature));
        }
        return results;
    }
    protected override async Task AfterAction(string id,IReadOnlyList<Creature> targets)
    {
        var damaged=LastResults.Where(r=>r.Receiver.Player!=null&&r.UnblockedDamage>0).ToArray();
        int heal=damaged.Sum(r=>r.UnblockedDamage);
        if(heal>0&&Creature.IsAlive)
        {
            if(Creature.GetCreatureNode() is {} to)
            {
                foreach(var recv in damaged.Select(r=>r.Receiver).Distinct())
                    if(recv.GetCreatureNode() is {} from)
                        FieldFx.Travel(to,FieldFx.Center(from),FieldFx.Center(to),"lifesteal");
            }
            await CreatureCmd.Heal(Creature,heal,false);
        }
    }
    public override async Task AfterSideTurnEnd(PlayerChoiceContext c,CombatSide side,IEnumerable<Creature> participants)
    {
        if(side!=CombatSide.Enemy||!Creature.IsAlive)return;
        Victim=null;await Strength(1);
    }
}
public sealed class Drippler:FieldEnemy
{
    private bool _pending,_split;
    private int _actedRound=-1;
    internal Godot.Vector2? SplitOrigin;
    internal bool SplitRight=true;
    public override string VisualLoopState=>_split?"split_idle":_pending?"split_ready_idle":"idle";
    internal override string AnimationKey(string id)=>(_split&&id!="SPLIT"?"split_":"")+base.AnimationKey(id);
    protected override string NameZh=>"滴滴怪";
    protected override string Sprite=>"drippler";
    protected override bool Flying=>true;
    protected override float SpriteHeight=>220;
    protected override (int,int) Range=>(64,64);
    public override string TraitName=>"";
    public override string TraitText=>"";
    protected override int MoveIndex=>_pending?3:Step==0?0:1+(Step-1)%2;
    private Task Bait(IReadOnlyList<Creature> targets)=>
        CardPileCmd.AddToCombatAndPreview<BloodBait>(targets,PileType.Draw,1,null,CardPilePosition.Random);
    protected override Move[] Moves()=>[
        Special("BAIT","鲜血诱饵",Bait,new StatusIntent(1)),
        Hit("SLAM","血肉重砸",D(13,14)),
        Hit("DRIP","腥红滴落",D(9,10),1,Bait,new StatusIntent(1)),
        Special("SPLIT","分裂",async _=>{
            _pending=false;_split=true;
            var eye=(DemonEye)ModelDb.Monster<DemonEye>().ToMutable();eye.Start=1;eye.PositionIndex=2;
            try{await CreatureCmd.Add(eye,CombatState);}
            finally{SplitOrigin=null;}
        },new UnknownIntent())];
    // Start on node insertion, before CreatureCmd.Add waits for the eye's Airborne buff.
    internal void LaunchEye(MegaCrit.Sts2.Core.Nodes.Combat.NCreature eye)
    {
        if(SplitOrigin is not {} origin)return;
        var end=eye.Position;
        if(Creature.GetCreatureNode() is {} owner)
            end.X=owner.Position.X+(SplitRight?1:-1)*Math.Abs(end.X-owner.Position.X);
        eye.GlobalPosition+=origin-FieldFx.Center(eye);
        eye.CreateTween().TweenProperty(eye,"position",end,.36).SetTrans(Godot.Tween.TransitionType.Cubic).SetEase(Godot.Tween.EaseType.Out);
    }
    protected override Task BeforeAction(string id,IReadOnlyList<Creature> targets)
    {_actedRound=CombatState.RoundNumber;return Task.CompletedTask;}
    public override Task AfterSideTurnStart(CombatSide side,IReadOnlyList<Creature> participants,ICombatState state)
    {
        // Native stun may restore the last state by id, bypassing the usual conditional branch.
        if(side==CombatSide.Player&&_pending&&NextMove.Id!="SPLIT")Switch("SPLIT");
        return Task.CompletedTask;
    }
    public override Task AfterDeath(PlayerChoiceContext c,Creature dead,CardModel? source,bool prevented,float time)
    {
        if(!prevented&&dead==Creature)_pending=false;
        return Task.CompletedTask;
    }
    protected override Task Injured(ValueProp p,int amount)
    {
        if(!_pending&&!_split&&Creature.CurrentHp*2<=Creature.MaxHp)
        {
            _pending=true;
            if(_actedRound!=CombatState.RoundNumber)Switch("SPLIT");
            HdMoves.Sync(this);
        }
        return Task.CompletedTask;
    }
}
