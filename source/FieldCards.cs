using BaseLib.Abstracts;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.ValueProps;

namespace TerraSpire;

public abstract class EncounterCard:CustomCardModel
{
    private readonly string _art,_fallback;
    protected EncounterCard(string key,string fallback,string title,string text,CardType type,TargetType target):
        base(0,type,type==CardType.Status?CardRarity.Status:CardRarity.Uncommon,target,false,false)
    {
        _art=key;_fallback=fallback;
        TLoc.Put("cards",Id.Entry+".title",title);
        TLoc.Put("cards",Id.Entry+".description",text);
    }
    public override int MaxUpgradeLevel=>0;
    public override CardPoolModel Pool=>ModelDb.CardPool<EventCardPool>();
    public override Texture2D? CustomPortrait=>HdArt.Texture(FieldArt.Resolve($"cards/{_art}_card_500x380.png",_fallback+"_icon.png"));
    internal Texture2D LargePortrait=>HdArt.Texture(FieldArt.Resolve($"cards/{_art}_card_1000x760.png",_fallback+"_icon.png"));
    protected override void OnUpgrade(){}
}
public abstract class ArmCard:EncounterCard
{
    private readonly bool _group;
    protected ArmCard(bool group):base(group?"severed_arm_horde":"severed_arm",group?"armed_zombie":"zombie","断臂",
        group?"对所有敌人造成{Damage:diff()}点伤害，施加2层虚弱。":"造成{Damage:diff()}点伤害，施加1层虚弱。",CardType.Attack,group?TargetType.AllEnemies:TargetType.AnyEnemy)=>_group=group;
    protected override IEnumerable<MegaCrit.Sts2.Core.Localization.DynamicVars.DynamicVar> CanonicalVars=>
        [new MegaCrit.Sts2.Core.Localization.DynamicVars.DamageVar(8m,ValueProp.Move)];
    public override IEnumerable<CardKeyword> CanonicalKeywords=>[CardKeyword.Ethereal,CardKeyword.Exhaust];
    protected override async Task OnPlay(PlayerChoiceContext context,CardPlay play)
    {
        var attack=DamageCmd.Attack(DynamicVars.Damage.BaseValue).FromCard(this,play);
        if(_group)attack.TargetingAllOpponents(CombatState!);
        else if(play.Target is {IsAlive:true} target)attack.Targeting(target);
        else return;
        await attack.Execute(context);
        foreach(var enemy in attack.Results.SelectMany(x=>x).Select(r=>r.Receiver).Where(e=>e.IsAlive).Distinct())
            await PowerCmd.Apply<WeakPower>(context,enemy,_group?2:1,Owner.Creature,this);
    }
}
public sealed class SeveredArm:ArmCard { public SeveredArm():base(false){} }
public sealed class HordeArm:ArmCard { public HordeArm():base(true){} }
public sealed class BloodBait:EncounterCard
{
    public BloodBait():base("blood_bait","drippler","鲜血诱饵","失去2点生命。血腥僵尸回复12点生命，本轮改为攻击所选的其他敌人。",CardType.Status,TargetType.AnyEnemy){}
    private BloodZombie? Hunter=>CombatState?.Enemies.Where(e=>e.IsAlive).Select(e=>e.Monster).OfType<BloodZombie>().FirstOrDefault();
    protected override bool IsPlayable=>Hunter!=null&&CombatState!.HittableEnemies.Any(e=>e.Monster is not BloodZombie);
    protected override async Task OnPlay(PlayerChoiceContext c,CardPlay play)
    {
        if(Hunter is not {} hunter||play.Target is not {IsAlive:true} victim||victim.Monster is BloodZombie)return;
        await CreatureCmd.Damage(c,Owner.Creature,2,ValueProp.Unblockable|ValueProp.Unpowered,null,this,play);
        if(!hunter.Creature.IsAlive||!Owner.Creature.IsAlive)return;
        await CreatureCmd.Heal(hunter.Creature,Math.Min(12,hunter.Creature.MaxHp-hunter.Creature.CurrentHp),true);
        if(hunter.Victim?.GetPower<BaitTarget>() is {} previous)await PowerCmd.Remove(previous);
        hunter.Redirect(victim);
        await PowerCmd.Apply<BaitTarget>(c,victim,1,hunter.Creature,this);
    }
}
public sealed class QueenStinger : EncounterCard
{
    public QueenStinger() : base("queen_stinger", "queen_bee", "毒刺",
        "失去2点生命。回合结束时若仍在手牌中，获得1层蜂毒。",
        CardType.Status, TargetType.Self) { }

    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Ethereal, CardKeyword.Exhaust];
    protected override IEnumerable<IHoverTip> ExtraHoverTips => [HoverTipFactory.FromPower<BeeVenomPower>()];
    public override bool HasTurnEndInHandEffect => true;

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (!Owner.Creature.IsAlive) return;
        await CreatureCmd.Damage(context, Owner.Creature, 2m,
            ValueProp.Unblockable | ValueProp.Unpowered, null, this, play);
    }

    protected override async Task OnTurnEndInHand(PlayerChoiceContext choiceContext)
    {
        if (!Owner.Creature.IsAlive) return;
        FieldFx.On(Owner.Creature, "queen_poison_mist", .68f);
        await PowerCmd.Apply<BeeVenomPower>(choiceContext, Owner.Creature, 1m, Owner.Creature, this);
    }
}
[HarmonyPatch(typeof(CardModel),nameof(CardModel.IsValidTarget))]
internal static class BloodBaitTarget
{
    private static void Postfix(CardModel __instance,Creature? target,ref bool __result)
    {if(__instance is BloodBait&&target?.Monster is BloodZombie)__result=false;}
}

// Keep pending drops alive per-player after the monster's death, bounded by the player's combat lifetime.
internal static class ArmDelivery
{
    private sealed class Drop(bool group,bool wait){internal readonly bool Group=group;internal bool Wait=wait;}
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PlayerCombatState,Queue<Drop>> Pending=new();
    internal static async Task Queue(Player player,bool group)
    {
        if(player.Creature.CombatState is not {} state||player.PlayerCombatState is not {} pcs)return;
        var queue=Pending.GetOrCreateValue(pcs);
        queue.Enqueue(new Drop(group,state.CurrentSide!=CombatSide.Player));
        await TryGive(player,false);
    }
    internal static async Task TryGive(Player player,bool drawn)
    {
        if(player.Creature.CombatState is not {} state||player.PlayerCombatState is not {} pcs||!Pending.TryGetValue(pcs,out var queue)||queue.Count==0)return;
        if(drawn)
            foreach(var d in queue)d.Wait=false;
        while(queue.Count>0)
        {
            var drop=queue.Peek();
            if(drop.Wait||state.CurrentSide!=CombatSide.Player||!player.Creature.IsAlive||!state.Enemies.Any(e=>e.IsAlive)||
                pcs.Hand.Cards.Count>=CardPile.MaxCardsInHand)return;
            queue.Dequeue();
            if(drop.Group)await CardPileCmd.AddToCombatAndPreview<HordeArm>(player.Creature,PileType.Hand,1,player);
            else await CardPileCmd.AddToCombatAndPreview<SeveredArm>(player.Creature,PileType.Hand,1,player);
        }
    }
    internal static void Defer(Player p)
    {
        if(p.PlayerCombatState is {} pcs&&Pending.TryGetValue(pcs,out var queue))
            foreach(var drop in queue)drop.Wait=true;
    }
}
