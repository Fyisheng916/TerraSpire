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
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.Models.Afflictions;

public sealed class RainArmor:TerraPower
{
    public override PowerType Type=>PowerType.Buff;
    public override bool ShouldScaleInMultiplayer=>true;
    public override decimal GetScaledAmountForMultiplayer(ICombatState combatState,Creature? applier,decimal amount,Creature target,CardModel? cardSource)=>
        amount*Math.Max(1,combatState.Players.Count);
    protected override string NameZh=>"雨衣覆甲";
    protected override string Detail=>TLoc.Format($"回合结束获得{Amount}点格挡。每次失去生命减少1层。");
    public override Task BeforeSideTurnEndEarly(PlayerChoiceContext c,CombatSide side,IEnumerable<Creature> participants)=>
        side==CombatSide.Enemy&&participants.Contains(Owner)?CreatureCmd.GainBlock(Owner,Amount,ValueProp.Unpowered,null):Task.CompletedTask;
    public override Task AfterDamageReceived(PlayerChoiceContext c,Creature target,DamageResult r,ValueProp p,Creature? dealer,CardModel? card)=>
        target==Owner&&r.UnblockedDamage>0?PowerCmd.Decrement(this):Task.CompletedTask;
}
public sealed class BaitTarget:TerraPower
{
    public override PowerType Type=>PowerType.Buff;
    public override PowerStackType StackType=>PowerStackType.Single;
    public override Task AfterApplied(Creature? source,CardModel? card)
    {FieldFx.On(Owner,"bait_target",.8f,()=>Owner.HasPower<BaitTarget>());return Task.CompletedTask;}
    protected override string NameZh=>"诱饵目标";
    protected override string Detail=>"血腥僵尸本轮改为攻击该目标。";
    public override Task AfterSideTurnEnd(PlayerChoiceContext c,CombatSide side,IEnumerable<Creature> participants)=>
        side==CombatSide.Enemy?PowerCmd.Remove(this):Task.CompletedTask;
    public override Task AfterDeath(PlayerChoiceContext c,Creature dead,CardModel? card,bool prevented,float time)=>
        !prevented&&dead==Applier?PowerCmd.Remove(this):Task.CompletedTask;
}
public sealed class SandMomentum:TerraPower
{
    public override PowerType Type=>PowerType.Buff;
    public override Task AfterApplied(Creature? source,CardModel? card)
    {FieldFx.On(Owner,"momentum",.85f,()=>Owner.HasPower<SandMomentum>());return Task.CompletedTask;}
    protected override string NameZh=>"惯性";
    protected override string Detail=>TLoc.Format($"冲撞伤害+{4*Amount}。击破格挡时清空。");
}
public sealed class AirborneEye:TerraPower
{
    public override PowerType Type=>PowerType.Buff;
    public override PowerStackType StackType=>PowerStackType.Counter;
    protected override string NameZh=>"浮空";
    protected override string Detail=>Amount<=1?"下一段受到的攻击伤害减半。":TLoc.Format($"接下来{Amount}段受到的攻击伤害减半。");
    public override decimal ModifyDamageMultiplicative(Creature? target,decimal amount,ValueProp p,Creature? dealer,CardModel? card,CardPlay? play)=>
        target==Owner&&p.IsPoweredAttack()?.5m:1m;
    public override async Task AfterDamageReceived(PlayerChoiceContext c,Creature target,DamageResult result,ValueProp p,Creature? dealer,CardModel? card)
    {
        if(target!=Owner||!p.IsPoweredAttack())return;
        if(Amount<=1)await PowerCmd.Remove(this);
        else await PowerCmd.Decrement(this);
        if(!target.HasPower<AirborneEye>()&&target.IsAlive&&target.Monster is DemonEye eye)
            await FieldTimeline.Transition(eye,"float_break");
    }
}
public sealed class MeadowWind:TerraPower
{
    internal bool Tailwind=>!IsMutable||Math.Max(1,SafeOwner?.CombatState?.RoundNumber??1)%2==1;
    public override PowerType Type=>PowerType.Buff;
    public override PowerStackType StackType=>PowerStackType.Single;
    protected override string NameZh=>Tailwind?"顺风":"逆风";
    protected override string Detail=>Tailwind?"本轮攻击伤害增加25%，受到的攻击伤害减少25%。下回合逆风。":"本轮攻击伤害减少25%，受到的攻击伤害增加25%。下回合顺风。";
    public override decimal ModifyDamageMultiplicative(Creature? target,decimal amount,ValueProp p,Creature? dealer,CardModel? card,CardPlay? play)
    {
        if(!p.IsPoweredAttack()||dealer==null||dealer.Side==target?.Side)return 1m;
        bool isOwnerDealer=dealer==Owner||(Owner.Player?.Osty!=null&&dealer==Owner.Player.Osty);
        if(isOwnerDealer)return Tailwind?1.25m:.75m;
        if(target==Owner)return Tailwind?.75m:1.25m;
        // Enemy intent preview (target == null): apply once via the first living player so co-op never compounds!
        if(target==null&&dealer.Side==CombatSide.Enemy&&Owner==Owner.CombatState?.Players.FirstOrDefault(x=>x.Creature.IsAlive)?.Creature)
            return Tailwind?.75m:1.25m;
        return 1m;
    }
    public override Task AfterSideTurnStart(CombatSide side,IReadOnlyList<Creature> participants,ICombatState state)
    {
        if(side==CombatSide.Player)
        {
            InvokeDisplayAmountChanged();
            if(Owner==state.Players.FirstOrDefault(p=>p.Creature.HasPower<MeadowWind>())?.Creature)
            {
                FieldFx.Wind(this);
                foreach(var m in state.Enemies.Where(c=>c.IsAlive).Select(c=>c.Monster).OfType<TerraMonster>())m.RefreshIntent();
            }
        }
        return Task.CompletedTask;
    }
}
public sealed class FireMark:TerraPower
{
    public override Task AfterApplied(Creature? source,CardModel? card)
    {FieldFx.On(Owner,"fire_mark",.63f,()=>!_spent&&Owner.HasPower<FireMark>());return Task.CompletedTask;}
    private int _cards;
    private bool _spent;
    public override PowerType Type=>PowerType.Debuff;
    public override PowerStackType StackType=>PowerStackType.Single;
    public override int DisplayAmount=>Math.Max(1,3-_cards);
    protected override string NameZh=>"火印";
    protected override string Detail=>TLoc.Format($"再打出{3-_cards}张牌或回合结束时，受到8点伤害。");
    private async Task Burst(PlayerChoiceContext c)
    {
        if(_spent||CombatManager.Instance.IsOverOrEnding||Owner.CombatState?.Enemies.Any(e=>e.IsAlive)!=true)return;
        _spent=true;var target=Owner;FieldFx.On(target,"fire_burst",1);
        await PowerCmd.Remove(this);
        if(target.IsAlive&&!CombatManager.Instance.IsOverOrEnding)await CreatureCmd.Damage(c,target,8,ValueProp.Unpowered,null,null,null);
    }
    public override Task AfterCardPlayedLate(PlayerChoiceContext c,CardPlay play)
    {
        if(play.Player.Creature!=Owner||Owner.CombatState?.CurrentSide!=CombatSide.Player)return Task.CompletedTask;
        if(CombatManager.Instance.IsOverOrEnding||Owner.CombatState?.Enemies.Any(e=>e.IsAlive)!=true)return Task.CompletedTask;
        FieldFx.On(Owner,"fire_tick",.63f);
        _cards++;
        if(_cards>=3)return Burst(c);
        InvokeDisplayAmountChanged();
        return Task.CompletedTask;
    }
    public override Task BeforeSideTurnEnd(PlayerChoiceContext c,CombatSide side,IEnumerable<Creature> participants)=>
        side==CombatSide.Player&&participants.Contains(Owner)?Burst(c):Task.CompletedTask;
}

// Scope temporary effects to the selected card instances. Native HexPower would affect the entire deck.
public sealed class LocalHex:TerraPower
{
    private List<(CardModel card,Hexed mark)> _marked=[];
    protected override void DeepCloneFields(){base.DeepCloneFields();_marked=[];}
    public override PowerType Type=>PowerType.Debuff;
    protected override string NameZh=>"邪咒";
    protected override string Detail=>_marked.Count==0?TLoc.Format($"下回合随机{Math.Min(2,Amount)}张手牌暂时获得虚无。"):"被标记的牌本回合获得虚无。";
    public override async Task AfterPlayerTurnStart(PlayerChoiceContext ctx,Player player)
    {
        if(Owner!=player.Creature||_marked.Count!=0)return;
        var cards=player.PlayerCombatState!.Hand.Cards.Where(x=>x.Affliction==null&&!x.Keywords.Contains(CardKeyword.Ethereal)).ToList();
        while(cards.Count>0&&_marked.Count<Math.Min(2,Amount))
        {
            var card=player.RunState.Rng.CombatCardGeneration.NextItem(cards)!;cards.Remove(card);
            if(await CardCmd.Afflict<Hexed>(card,1) is {} mark)
            {
                _marked.Add((card,mark));card.InvokeKeywordsChanged();
                if(MegaCrit.Sts2.Core.Context.LocalContext.IsMe(player)||player.RunState.Players.Count==1)
                    CardOverlaySystem.RegisterHex(card,mark);
            }
        }
        if(_marked.Count==0)await PowerCmd.Remove(this);
    }
    public override bool TryModifyKeywordsInCombat(CardModel card,ISet<CardKeyword> keywords)=>
        _marked!=null&&_marked.Any(x=>x.card==card&&x.mark==card.Affliction)&&keywords.Add(CardKeyword.Ethereal);
    public override Task AfterSideTurnEnd(PlayerChoiceContext c,CombatSide side,IEnumerable<Creature> participants)=>
        side==CombatSide.Player&&participants.Contains(Owner)?PowerCmd.Remove(this):Task.CompletedTask;
    public override Task AfterRemoved(Creature oldOwner)
    {
        foreach(var (card,mark) in _marked){if(card.Affliction==mark){CardCmd.ClearAffliction(card);card.InvokeKeywordsChanged();}CardOverlaySystem.UnregisterHex(card);}
        _marked.Clear();
        // Clean up any combat-cloned cards (e.g. Dual Wield / Nightmare) that inherited Hexed when no native HexPower is active!
        if(oldOwner.Player?.PlayerCombatState is {} pcs&&!oldOwner.HasPower<HexPower>())
        {
            foreach(var c in pcs.AllCards)
                if(c.Affliction is Hexed){CardCmd.ClearAffliction(c);c.InvokeKeywordsChanged();CardOverlaySystem.UnregisterHex(c);}
        }
        return Task.CompletedTask;
    }
}
public sealed class LinkedCards:TerraPower
{
    internal CardModel? First,Second,Costly;
    private BorderPair? _borders;
    protected override void DeepCloneFields(){base.DeepCloneFields();First=Second=Costly=null;_borders=null;}
    public override PowerType Type=>PowerType.Debuff;
    public override PowerStackType StackType=>PowerStackType.Single;
    protected override string NameZh=>"双魂牵连";
    protected override string Detail=>First==null?"下回合随机连接两张手牌。打出一张，另一张本回合耗能增加1。":
        Costly==null?TLoc.Format($"{First.Title}与{Second?.Title}相连。打出一张，另一张本回合耗能增加1。"):TLoc.Format($"{Costly.Title}本回合耗能增加1。");
    public override async Task AfterPlayerTurnStart(PlayerChoiceContext ctx,Player player)
    {
        if(Owner!=player.Creature||First!=null)return;
        var choices=player.PlayerCombatState!.Hand.Cards.Where(x=>x.Affliction==null&&!x.EnergyCost.CostsX&&
            x.EnergyCost.Canonical>=0&&!x.Keywords.Contains(CardKeyword.Unplayable)).ToList();
        if(choices.Count<2){await PowerCmd.Remove(this);return;}
        var rng=player.RunState.Rng.CombatCardGeneration;
        First=rng.NextItem(choices)!;choices.Remove(First);Second=rng.NextItem(choices)!;
        if(MegaCrit.Sts2.Core.Context.LocalContext.IsMe(player)||player.RunState.Players.Count==1)
        {
            _borders=new(First,Second);_borders.Show();
        }
    }
    public override Task BeforeCardPlayed(CardPlay play)
    {
        if(Costly!=null||First==null||Second==null)return Task.CompletedTask;
        Costly=play.Card==First?Second:play.Card==Second?First:null;
        if(Costly!=null)_borders?.Tighten(Costly);
        Costly?.InvokeEnergyCostChanged();return Task.CompletedTask;
    }
    public override Task AfterCardChangedPilesLate(CardModel card,PileType oldPileType,AbstractModel? clonedBy)
    {
        if(Costly==null&&(card==First||card==Second)&&(card.Pile==null||card.Pile.Type==PileType.Exhaust))
            return PowerCmd.Remove(this);
        return Task.CompletedTask;
    }
    public override bool TryModifyEnergyCostInCombatLate(CardModel card,decimal cost,out decimal modifiedCost)
    {
        bool apply=card==Costly&&cost>=0&&!card.EnergyCost.CostsX;
        modifiedCost=apply?cost+1:cost;return apply;
    }
    public override Task AfterSideTurnEnd(PlayerChoiceContext c,CombatSide side,IEnumerable<Creature> participants)=>
        side==CombatSide.Player&&participants.Contains(Owner)?PowerCmd.Remove(this):Task.CompletedTask;
    public override Task AfterRemoved(Creature oldOwner)
    {
        _borders?.End();_borders=null;
        var affected=Costly;First=Second=Costly=null;affected?.InvokeEnergyCostChanged();return Task.CompletedTask;
    }
}
