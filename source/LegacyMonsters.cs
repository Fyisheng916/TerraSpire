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

public sealed class FlyingFish:TerraMonster
{
    private bool _fallen,_skip;
    public override string VisualLoopState=>_skip?"knocked_down":"idle";
    protected override string NameZh=>"飞鱼";
    protected override string Sprite=>"flying_fish";
    protected override int Health=>28;
    protected override bool Flying=>true;
    protected override float SpriteHeight=>155;
    public override string TraitName=>"滑翔";
    public override string TraitText=>_fallen?"已被击落。":"首次受到攻击时，跳过下一次行动。";
    protected override int MoveIndex=>_skip?1:0;
    protected override Move[] Moves()=>[Hit("DIVE","雨中俯冲",6),Special("SKIP","坠地失衡",_=>Task.CompletedTask,new StunIntent())];
    public override Task AfterDamageReceived(PlayerChoiceContext c,Creature t,DamageResult r,ValueProp p,Creature? d,CardModel? s)
    {
        if(t==Creature&&!_fallen&&s?.Type==CardType.Attack&&p.IsPoweredAttack())
        {
            _fallen=true;_skip=true;
            if(!IsPerformingMove&&MoveStateMachine?.States["SKIP"] is MoveState skipState&&NextMove?.Id!=stunnedMoveId)
                SetMoveImmediate(skipState,true);
            RefreshIntent();HdMoves.Sync(this);
        }
        return base.AfterDamageReceived(c,t,r,p,d,s);
    }
    protected override Task AfterAction(string id,IReadOnlyList<Creature> targets)
    {_skip=false;return Task.CompletedTask;}
    public override Task AfterSideTurnEnd(PlayerChoiceContext c,CombatSide side,IEnumerable<Creature> participants)
    {if(side==CombatSide.Enemy)_skip=false;return Task.CompletedTask;}
}
public sealed class GiantShelly:TerraMonster
{
    private bool _preparing,_interrupted;
    protected override string NameZh=>"巨型卷壳怪";
    protected override string Sprite=>"shelly";
    protected override int Health=>116;
    protected override float SpriteHeight=>235;
    public override string TraitName=>"卷壳";
    public override string TraitText=>_interrupted?TLoc.Format($"翻滚已打断，伤害降为{AscensionTuning.Damage(this,"ROLL",12)}。"):
        TLoc.Format($"准备翻滚时失去全部格挡，翻滚伤害降为{AscensionTuning.Damage(this,"ROLL",12)}。");
    protected override Move[] Moves()=>[
        Hit("CRAWL","探行",14),
        Hit("SHELL","缩壳撞击",10,1,_=>Block(18),new DefendIntent()),
        new("ROLL","翻滚",()=>_interrupted?12:28,()=>1)];
    public override Task AfterBlockBroken(PlayerChoiceContext c,Creature t,Creature? breaker)
    {
        if(t==Creature&&_preparing&&!_interrupted)
        {_interrupted=true;RefreshIntent();}
        return Task.CompletedTask;
    }
    protected override Task BeforeAction(string id,IReadOnlyList<Creature> t)
    {
        if(id=="ROLL")_preparing=false;
        return Task.CompletedTask;
    }
    protected override Task AfterAction(string id,IReadOnlyList<Creature> t)
    {
        if(id=="ROLL"){_interrupted=false;Art.UseFrames(Creature.GetCreatureNode()?.Visuals,"shelly",0,4);}
        if(id=="SHELL"){_preparing=true;Art.UseFrames(Creature.GetCreatureNode()?.Visuals,"shelly",7,4);}
        return Task.CompletedTask;
    }
}
public sealed class CursedSkull:TerraMonster
{
    protected override string NameZh=>"诅咒骷髅头";
    protected override string Sprite=>"cursed_skull";
    protected override int Health=>44;
    protected override bool Flying=>true;
    protected override float SpriteHeight=>195;
    protected override Move[] Moves()=>[
        Special("HEX","咒缚",async t=>await PowerCmd.Apply<SkillHex>(new ThrowingPlayerChoiceContext(),t,1,Creature,null),new DebuffIntent()),
        Hit("BITE","幽骨扑击",14),Hit("SPIN","幽魂回旋",10)];
    public override async Task AfterDeath(PlayerChoiceContext c,Creature dead,CardModel? source,bool prevented,float time)
    {
        await base.AfterDeath(c,dead,source,prevented,time);
        if(dead==Creature&&!prevented&&!Peers<CursedSkull>().Any(x=>x!=this))
            foreach(var player in CombatState.Players)
                if(player.Creature.GetPower<SkillHex>() is {} hex)await PowerCmd.Remove(hex);
    }
}
