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

public sealed class ZombieMerman:FieldEnemy
{
    protected override string NameZh=>"僵尸人鱼";
    protected override string Sprite=>"zombie_merman";
    protected override float SpriteHeight=>280;
    protected override (int,int) Range=>(79,79);
    protected override Move[] Moves()=>[
        Special("DIVE","潜水防御",_=>Guard(10),new DefendIntent()),
        Hit("SPIT","酸水喷吐",D(12,13),1,t=>Debuff<FrailPower>(t),new DebuffIntent()),Hit("POUNCE","深渊扑杀",D(18,20))];
}
public sealed class WanderingEyeFish:FieldEnemy
{
    protected override string NameZh=>"游荡眼球怪鱼";
    protected override string Sprite=>"eye_fish";
    protected override float SpriteHeight=>205;
    protected override bool Flying=>true;
    protected override (int,int) Range=>(60,65);
    protected override Move[] Moves()=>[
        Hit("BITE","连咬",D(6,7),2,t=>Debuff<WeakPower>(t),new DebuffIntent()),
        Hit("RAM","凶狠冲撞",D(13,14)),Special("SWIM_BUFF","血潮游弋",_=>Strength(1))];
}
public sealed class Antlion:FieldEnemy
{
    protected override string NameZh=>"蚁狮";
    protected override string Sprite=>"antlion";
    protected override float SpriteHeight=>210;
    protected override (int,int) Range=>(55,61);
    protected override Move[] Moves()=>[Hit("SAND","沙球",D(14,16)),
        Special("COVER","流沙掩护",_=>PowerCmd.Apply<StrengthPower>(Context,Enemies.Where(e=>e.IsAlive).ToArray(),1,Creature,null)),
        Hit("VOLLEY","沙球连射",2,3)];
}
public sealed class AntlionCharger:FieldEnemy
{
    private bool _counted;
    private int _countedRound=-1;
    protected override string NameZh=>"蚁狮马";
    protected override string Sprite=>"charger";
    protected override float SpriteHeight=>265;
    protected override (int,int) Range=>(72,72);
    public override string VisualLoopState=>Step%3==2?"charge_hold":"idle";
    private int MomentumBonus=>4*(Creature.GetPowerAmount<SandMomentum>()+(!_counted&&Creature.Block>0?1:0));
    protected override Move[] Moves()=>[Hit("DASH","突进",D(7,8)),Special("DIG","刨沙蓄势",_=>Guard(12),new DefendIntent()),
        new("RAM","冲撞",()=>D(18,20)+MomentumBonus,()=>1)];
    public override Task BeforeSideTurnStart(PlayerChoiceContext c,CombatSide side,IReadOnlyList<Creature> participants,ICombatState state)
    {
        if(side==CombatSide.Player&&_countedRound!=state.RoundNumber){_counted=false;RefreshIntent();}
        return Task.CompletedTask;
    }
    public override async Task AfterSideTurnEndLate(PlayerChoiceContext c,CombatSide side,IEnumerable<Creature> participants)
    {
        if(side!=CombatSide.Player||_counted||_countedRound==CombatState.RoundNumber||!Creature.IsAlive)return;
        _counted=true;_countedRound=CombatState.RoundNumber;
        if(Creature.Block>0)await Buff<SandMomentum>(1);
    }
    public override async Task AfterBlockBroken(PlayerChoiceContext c,Creature target,Creature? breaker)
    {
        if(target!=Creature)return;
        if(Creature.GetPower<SandMomentum>() is {} power)await PowerCmd.Remove(power);
        if(!Creature.IsAlive)return;
        RefreshIntent();await FieldTimeline.Transition(this,"shield_break");
    }
}
public sealed class Hornet:FieldEnemy
{
    protected override string NameZh=>"黄蜂";
    protected override string Sprite=>"hornet";
    protected override bool Flying=>true;
    protected override float SpriteHeight=>210;
    protected override (int,int) Range=>(48,54);
    public override string TraitName=>"毒针";
    public override string TraitText=>"每造成一次未被格挡的伤害，施加2层中毒。";
    protected override int MoveIndex=>Step%4;
    protected override Move[] Moves()=>[
        Hit("VOLLEY","毒针连射",D(4,5),2),
        Special("WING_GUARD","振翅",_=>Guard(D(10,12)),new DefendIntent()),
        Hit("STING","振翅急袭",D(14,16)),
        Special("TOXIC_MIST","毒雾",async t=>{await Debuff<WeakPower>(t);await Debuff<FrailPower>(t);},new DebuffIntent())];
    public override async Task AfterDamageGiven(PlayerChoiceContext c,Creature? dealer,DamageResult r,ValueProp p,Creature target,CardModel? source)
    {
        if(dealer==Creature&&p.IsPoweredAttack()&&r.Receiver.Player!=null&&r.Receiver.IsAlive&&r.UnblockedDamage>0)
        {
            await PowerCmd.Apply<PoisonPower>(c,r.Receiver,2,Creature,null);
            FieldFx.On(r.Receiver,"venom_splatter",.8f);
        }
    }
}
public sealed class ManEater:FieldEnemy
{
    private int _charge,_guardedRound;
    private bool _injured,_listening;
    protected override string NameZh=>"食人怪";
    protected override string Sprite=>"man_eater";
    public override MegaCrit.Sts2.Core.Nodes.Combat.NCreatureVisuals? CreateCustomVisuals()=>Art.ManEaterVisuals();
    protected override float SpriteHeight=>230;
    protected override (int,int) Range=>(84,84);
    private int ShellBlock=>D(10,12);
    private int DisplayedShellBlock=>SafeCreature?.CombatState is {} cs&&cs.Players.Count>1
        ?(cs.Players.Count==2?ShellBlock*2:(int)Math.Floor(ShellBlock*cs.Players.Count*1.2m))
        :ShellBlock;
    public override string TraitName=>"伺机捕食";
    public override string TraitText=>_charge>=12
        ?TLoc.Format($"你的回合开始时获得{DisplayedShellBlock}点格挡。吞噬已锁定，将施加3层紧缠，回合结束后失去12点力量。")
        :TLoc.Format($"你的回合开始时获得{DisplayedShellBlock}点格挡。本轮未失去生命则在行动后获得6点力量，失去生命则清空蓄力。攒满12点力量后锁定吞噬。");
    public override string VisualLoopState=>_charge>=12?"devour_idle":_charge>0?"charge_idle":"idle";
    protected override int MoveIndex=>_charge/6;
    protected override Move[] Moves()=>[Hit("BITE","藤蔓猛咬",D(11,12)),Hit("CHARGE","蓄力撕咬",D(11,12)),
        Hit("DEVOUR","巨颚吞噬",D(11,12),1,async t=>{
            foreach(var player in t.Where(x=>x.IsAlive&&!x.HasPower<ConstrictPower>()))
            {
                await PowerCmd.Apply<ConstrictPower>(Context,player,3,Creature,null);
                FieldFx.On(player,"constrict");
            }
        },new DebuffIntent())];
    public override async Task BeforeSideTurnStart(PlayerChoiceContext c,CombatSide side,IReadOnlyList<Creature> participants,ICombatState state)
    {
        if(side==CombatSide.Player&&Creature.IsAlive)
        {
            if(!_listening){_listening=true;_injured=false;}
            if(_guardedRound!=state.RoundNumber)
            {
                _guardedRound=state.RoundNumber;
                await Guard(ShellBlock);
            }
        }
    }
    // Poison runs in AfterSideTurnStart on the enemy side. Close only at our own action.
    protected override Task BeforeAction(string id,IReadOnlyList<Creature> targets)
    {_listening=false;return Task.CompletedTask;}
    public override Task AfterSideTurnEnd(PlayerChoiceContext c,CombatSide side,IEnumerable<Creature> participants)
    {
        if(side==CombatSide.Enemy)_listening=false; // Also close if stunned.
        return Task.CompletedTask;
    }
    public override Task AfterSideTurnStart(CombatSide side,IReadOnlyList<Creature> participants,ICombatState state)
    {
        string expected=_charge switch {0=>"BITE",6=>"CHARGE",_=>"DEVOUR"};
        if(side==CombatSide.Player&&NextMove.Id!=expected)Switch(expected);
        return Task.CompletedTask;
    }
    private async Task ResetCharge()
    {
        var amount=_charge;_charge=0;
        if(amount>0)await Strength(-amount);
    }
    protected override async Task Injured(ValueProp p,int amount)
    {
        if(!_listening||IsPerformingMove||_charge>=12||_injured)return;
        _injured=true;
        if(_charge==0)return;
        await ResetCharge();Switch("BITE");await FieldTimeline.Transition(this,"reset");
    }
    protected override async Task AfterAction(string id,IReadOnlyList<Creature> targets)
    {
        if(!Creature.IsAlive)return;
        if(id=="DEVOUR")await ResetCharge();
        else if(!_injured){_charge+=6;await Strength(6);}
    }
}
public sealed class DarkCaster:FieldEnemy
{
    protected override string NameZh=>"暗黑法师";
    protected override string Sprite=>"caster";
    protected override (int,int) Range=>(58,63);
    protected override Move[] Moves()=>[
        Hit("WATER","水矢",D(10,11),1,t=>Debuff<VulnerablePower>(t),new DebuffIntent()),
        Special("WARD","群体护盾",async _=>{
            foreach(var ally in Enemies.Where(e=>e.IsAlive).ToArray())await CreatureCmd.GainBlock(ally,10,ValueProp.Move,null);
        },new DefendIntent()),Hit("SHADOW","暗影弹",D(14,16),1,t=>Debuff<LinkedCards>(t),new DebuffIntent())];
}
public sealed class GoblinSorcerer:FieldEnemy
{
    protected override string NameZh=>"哥布林巫师";
    protected override string Sprite=>"goblin_sorcerer";
    protected override float SpriteHeight=>245;
    protected override (int,int) Range=>(55,61);
    public override string VisualLoopState=>Step%3==1?"orb_hold":"idle";
    protected override Move[] Moves()=>[Special("GATHER","蓄球",_=>Guard(10),new DefendIntent()),
        Hit("BOLT","混沌齐射",D(5,6),3),Hit("ORB","扰魔球",D(11,12),1,_=>Strength(1),new BuffIntent())];
}
