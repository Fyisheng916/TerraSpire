using BaseLib.Abstracts;
using Godot;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Acts;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.ValueProps;

namespace TerraSpire;

public abstract class TerraEvent : CustomEventModel
{
    protected TerraEvent():base(false) { TLoc.Put("events",Id.Entry+".title",EventTitle); }
    protected abstract string EventTitle { get; }
    protected abstract string Intro { get; }
    public virtual string PortraitFile=>"crystal_portrait.png";
    public override LocString InitialDescription=>TLoc.Dynamic(GetType().Name+".intro",Intro);
    public override IEnumerable<string> GetAssetPaths(IRunState run)=>["res://scenes/events/default_event_layout.tscn"];
    protected EventOption Choice(string key,string title,string description,Func<Task>? action,params IHoverTip[] tips)=>
        new(this,action,TLoc.Dynamic(GetType().Name+"."+key+".title",title),
            TLoc.Dynamic(GetType().Name+"."+key+".description",description),Id.Entry+"."+key,tips);
    protected void Show(string text)=>SetEventState(TLoc.Dynamic(GetType().Name+".current",text),GenerateInitialOptions());
    protected void Finish(string text)=>SetEventFinished(TLoc.Dynamic(GetType().Name+".done",text));
}

public sealed class TerraGuide : TerraEvent
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<RunState,object> NextActQueued=new();
    private bool _resolved;
    public override bool IsShared => true;
    protected override string EventTitle=>"向导的“新手教程”";
    protected override string Intro=>"向导看了看你的武器，又看了看身后的森林。\n“我知道一条近路。”";
    public override string PortraitFile=>"guide_portrait.png";
    protected override IReadOnlyList<EventOption> GenerateInitialOptions()=>
    [
        Choice("ENTER","带路吧","进入泰拉大陆。",async ()=>
        {
            if(_resolved)return;
            _resolved=true;
            var run=Game.Run!;var owner=Owner!;
            if(run.Acts.Count>1&&run.Acts[1] is not TerraAct)
                Game.ReplaceSecondAct(run);
            await Welcome(run,owner);
            Finish("向导拨开树枝，露出一条通往陌生森林的小路。");
            TryQueueNextActWhenAllFinished(run);
        }),
        Choice("LEAVE","继续爬塔","进入原本的第二幕。",()=>
        {
            if(_resolved)return Task.CompletedTask;
            _resolved=true;
            var run=Game.Run!;var owner=Owner!;
            var journey=Journey.Read(owner);journey.GuideSeen=true;journey.Save(owner);
            Finish("你谢过向导，回到了尖塔的阶梯。");
            TryQueueNextActWhenAllFinished(run);
            return Task.CompletedTask;
        })
    ];
    private static void TryQueueNextActWhenAllFinished(RunState run)
    {
        var events=RunManager.Instance.EventSynchronizer?.Events;
        if(events!=null&&events.Any(e=>!e.IsFinished))return;
        if(NextActQueued.TryGetValue(run,out _))return;
        NextActQueued.Add(run,new());
        QueueNextAct(run);
    }
    internal static async Task Welcome(RunState run,MegaCrit.Sts2.Core.Entities.Players.Player owner)
    {
        var journey=Journey.Read(owner);
        if(journey.GuideSeen||journey.Entered)return;
        journey.GuideSeen=true;
        journey.Entered=true;
        journey.Save(owner);
        var gift=PickGuideSouvenir(run,owner,run.GetPlayerSlotIndex(owner));
        if(gift!=null)await RelicCmd.Obtain(gift.ToMutable(),owner);
    }
    private static RelicModel? PickGuideSouvenir(RunState run,MegaCrit.Sts2.Core.Entities.Players.Player owner,int playerIdx)
    {
        RelicModel[] pool=
        [
            ModelDb.Relic<CopperShortswordRelic>(),
            ModelDb.Relic<ZenithRelic>(),
            ModelDb.Relic<StarCannonRelic>(),
            ModelDb.Relic<MoonLordWhipRelic>()
        ];
        var candidates=pool.Where(r=>!owner.Relics.Any(owned=>owned.Id==r.Id)).ToArray();
        if(candidates.Length==0)return null;
        var rng=new MegaCrit.Sts2.Core.Random.Rng(run.Rng.Seed,playerIdx==0?"TerraSpire.GuideGift":$"TerraSpire.GuideGift.{playerIdx}");
        return candidates[rng.NextInt(candidates.Length)];
    }
    private static void QueueNextAct(RunState run)
    {
        // EventRoom.Exit waits for the synchronizer's pending option tasks.
        // Complete this option before starting travel, or it waits on itself.
        Callable.From(()=>
        {
            if(ReferenceEquals(Game.Run,run))
                MegaCrit.Sts2.Core.Helpers.TaskHelper.RunSafely(RunManager.Instance.EnterAct(1));
        }).CallDeferred();
    }
}

public sealed class GoblinWorkshop : TerraEvent
{
    protected override string EventTitle=>"哥布林工匠";
    protected override string Intro=>"哥布林工匠正叮当作响地敲打着铁砧，抬头冲你露出一丝精明的笑：\n“只要金币管够，我就能帮你把牌重铸出好词条——大概吧。”";
    public CardModel? SelectedCard {get;private set;}
    public bool AtAnvil=>SelectedCard!=null;
    public string LastResult {get;private set;}="";
    public override string PortraitFile=>"goblin_portrait.png";
    protected override IReadOnlyList<EventOption> GenerateInitialOptions()=>
    [
        Choice("ENCHANT","附魔","选择一张卡牌，进行附魔或重铸。",
            Owner!.Deck.Cards.Any(c=>EnchantmentService.Supported(c)&&EnchantmentService.Eligible(c).Count>0)?()=>Open(false):null),
        Choice("DISPEL","祛魔","祛魔并获得少量金币。",
            Owner!.Deck.Cards.Any(c=>EnchantmentService.Supported(c)&&c.Enchantment!=null)?()=>Open(true):null),
        Choice("LEAVE","离开","转身离开。",()=>{Finish("你头也不回地走了，像下定了某种决心。");return Task.CompletedTask;})
    ];
    private async Task<CardModel?> Select(bool enchantedOnly)
    {
        var prefs=new CardSelectorPrefs(TLoc.Text("goblin.select","选择一张卡牌"),0,1){Cancelable=true,RequireManualConfirmation=true};
        var cards=await CardSelectCmd.FromDeckGeneric(Owner!,prefs,c=>
            EnchantmentService.Supported(c) && (enchantedOnly?c.Enchantment!=null:EnchantmentService.Eligible(c).Count>0));
        return cards.FirstOrDefault();
    }
    private async Task Open(bool enchantedOnly)
    {
        var card=await Select(enchantedOnly);
        if(card==null){Show(Intro);return;}
        SelectedCard=card;LastResult="";RefreshAnvil();
    }
    internal void RefreshAnvil()
    {
        var card=SelectedCard!;
        var offers=EnchantmentService.Eligible(card);
        int maximum=EnchantmentService.MaximumNetFee(card);
        int minimum=offers.Select(o=>EnchantmentService.Cost(card,o)).DefaultIfEmpty(0).Min();
        int refund=EnchantmentService.Refund(card);
        string range=minimum==maximum?minimum.ToString():$"{minimum}–{maximum}";
        SetEventState(TLoc.Text("goblin.anvil",""),
        [
            Choice("REFORGE",card.Enchantment==null?"附魔":"重铸",TLoc.Format($"支付{range}金币。"),offers.Count>0&&Owner!.Gold>=maximum?Forge:null),
            Choice("SELL","祛魔",TLoc.Format($"获得{refund}金币。"),card.Enchantment!=null?Sell:null),
            Choice("BACK","完成","返回工匠。",()=>
            {
                SelectedCard=null;LastResult="";Show(Intro);return Task.CompletedTask;
            })
        ]);
    }
    private bool _busy;
    private async Task Forge()
    {
        if(_busy)return;
        _busy=true;
        try
        {
            var card=SelectedCard!;
            if(!Owner!.Deck.Cards.Contains(card)){SelectedCard=null;Show(Intro);return;}
            var offers=EnchantmentService.Eligible(card);
            if(offers.Count==0||Owner.Gold<EnchantmentService.MaximumNetFee(card)){RefreshAnvil();return;}
            var tradeState=Journey.Read(Owner);
            int slot=Owner.RunState.GetPlayerSlotIndex(Owner);
            string rngKey=slot==0?"TerraSpire.Goblin."+tradeState.Trades:$"TerraSpire.Goblin.{slot}.{tradeState.Trades}";
            var rng=new MegaCrit.Sts2.Core.Random.Rng(Owner.RunState.Rng.Seed,rngKey);
            int ticket=rng.NextInt(offers.Sum(o=>o.Weight));var selected=offers[0];
            foreach(var offer in offers){ticket-=offer.Weight;if(ticket<0){selected=offer;break;}}
            int cost=EnchantmentService.Cost(card,selected);
            SelectedCard=EnchantmentService.Replace(card,selected);
            await PlayerCmd.LoseGold(cost,Owner,MegaCrit.Sts2.Core.Entities.Gold.GoldLossType.Spent);
            tradeState.Trades++;tradeState.Save(Owner);
            LastResult=TLoc.Format($"{TLoc.Localize(selected.Name)}  −{cost}金币");RefreshAnvil();
        }
        finally { _busy=false; }
    }
    private async Task Sell()
    {
        if(_busy)return;
        _busy=true;
        try
        {
            var card=SelectedCard!;
            if(!Owner!.Deck.Cards.Contains(card)||card.Enchantment==null){RefreshAnvil();return;}
            int gold=EnchantmentService.Refund(card);
            SelectedCard=EnchantmentService.Replace(card,null);
            await PlayerCmd.GainGold(gold,Owner);
            LastResult=TLoc.Format($"+{gold}金币");RefreshAnvil();
        }
        finally { _busy=false; }
    }
}

public sealed class LifeCrystal : TerraEvent
{
    private bool _resolved;
    protected override string EventTitle=>"生命水晶";
    protected override string Intro=>"岩壁中露出一颗心形水晶。光芒随着你的心跳，忽明忽暗。\n水晶深处，似乎还封着某种敌意。";
    public override bool IsShared=>true;
    public override EncounterModel? CanonicalEncounter=>ModelDb.Encounter<CrystalGuardEncounter>();
    protected override IReadOnlyList<EventOption> GenerateInitialOptions()
    {
        var options=new List<EventOption>
        {
            Choice("ABSORB","吸收水晶","最大生命值增加8。",async()=>
            {if(_resolved)return;_resolved=true;await CreatureCmd.GainMaxHp(Owner!.Creature,8);Finish("心形水晶化作温暖的光。你的生命变得更加充盈。");}),
            Choice("HEAL","汲取生命","回复20点生命。",async()=>
            {if(_resolved)return;_resolved=true;await CreatureCmd.Heal(Owner!.Creature,20);Finish("水晶的光芒渐渐暗下，你的伤口随之愈合。");})
        };
        // Keep option count strictly identical across all players in shared multiplayer events!
        options.Add(Choice("FIGHT","唤醒水晶中的敌意","迎战水晶中封存的敌意，获胜后获得常规战斗奖励与「生命水晶」。",()=>
        {
            if(_resolved)return Task.CompletedTask;
            _resolved=true;
            var journey=Journey.Read(Owner!);journey.CrystalRewardPending=false;
            journey.CrystalReward=0;journey.Save(Owner!);
            // EventCombatSynchronizer aggregates extraRewards from every player's instance automatically: pass ONLY Owner's reward!
            IReadOnlyList<Reward> rewards=Owner!.Relics.Any(x=>x is LifeCrystalRelic)
                ? Array.Empty<Reward>()
                : [new RelicReward(ModelDb.Relic<LifeCrystalRelic>().ToMutable(),Owner)];
            EnterCombatWithoutExitingEvent(CanonicalEncounter!,rewards,false);
            return Task.CompletedTask;
        },[.. HoverTipFactory.FromRelic<LifeCrystalRelic>()]));
        return options;
    }
    public override async Task Resume(AbstractRoom exitedRoom)
    {
        var journey=Journey.Read(Owner!);
        if(journey.CrystalRewardPending && !Owner!.Relics.Any(x=>x is LifeCrystalRelic))
            await RelicCmd.Obtain(ModelDb.Relic<LifeCrystalRelic>().ToMutable(),Owner);
        journey.CrystalRewardPending=false;journey.Save(Owner!);
        if(!IsFinished)Finish("水晶中的敌意消散了。你带着生命水晶离开。");
    }
}
public sealed class HellBridge : TerraEvent
{
    private bool _resolved;
    protected override string EventTitle=>"地狱长桥";
    protected override string Intro=>"一条长桥伸进热浪。桥的另一端，传来沉重的蠕动声。\n你决定怎样面对即将到来的追逐？";
    public override string PortraitFile=>"hell_bridge_portrait.png";
    protected override IReadOnlyList<EventOption> GenerateInitialOptions()=>
    [
        Choice("REINFORCE","加固桥面","失去6点生命。与血肉墙的战斗首回合，将1张「加固桥面」加入手牌。",Owner!.Creature.CurrentHp>6?async()=>
        {
            if(_resolved)return;_resolved=true;
            await CreatureCmd.Damage(new ThrowingPlayerChoiceContext(),Owner.Creature,6,ValueProp.Unblockable|ValueProp.Unpowered,null,null);
            var journey=Journey.Read(Owner);journey.Bridge=1;journey.Save(Owner);
            Finish("你加固了脚下的桥面。危险来临时，这份准备能争取一个喘息的回合。");
        }:null,HoverTipFactory.FromCard<ReinforcedBridge>()),
        Choice("CAUTIOUS","亦步亦趋","血肉墙战中，受到的攻击伤害初始为60%，每回合增加10%，最高150%。",()=>
        {
            if(_resolved)return Task.CompletedTask;_resolved=true;
            var journey=Journey.Read(Owner!);journey.Bridge=2;journey.Save(Owner!);
            Finish("你记住了每一处可以落脚的位置。前几步会更安全，但不能一直退下去。");return Task.CompletedTask;
        }),
        Choice("LEAVE","直接离开","不获得准备，正常面对血肉墙。",()=>{if(_resolved)return Task.CompletedTask;_resolved=true;Finish("你迈上了长桥。");return Task.CompletedTask;})
    ];
}
