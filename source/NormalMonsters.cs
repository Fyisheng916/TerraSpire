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

public sealed class DemonEye:FieldEnemy
{
    private bool Small=>Start==1;
    protected override string NameZh=>"恶魔眼";
    protected override string Sprite=>"eye";
    protected override bool Flying=>true;
    protected override float SpriteHeight=>Small?178:198;
    protected override (int,int) Range=>Small?(16,20):(36,40);
    protected override int MoveIndex=>Small?3:Step%3;
    public override async Task AfterAddedToRoom(){await base.AfterAddedToRoom();if(Small)await Rise();}
    public override string VisualLoopState=>Creature?.HasPower<AirborneEye>()==true?"float_idle":"idle";
    private async Task Rise()
    {
        int full=Math.Max(1,SafeCreature?.CombatState?.Players.Count??1);
        int cur=Creature.GetPowerAmount<AirborneEye>();
        if(cur<full)await Buff<AirborneEye>(full-cur);
        HdMoves.Sync(this);
    }
    protected override Move[] Moves()=>[
        Hit("GAZE","邪视",D(9,10),1,t=>Debuff<LocalHex>(t),new DebuffIntent()),
        Special("CIRCLE","升空盘旋",_=>Rise()),Hit("DIVE","俯冲",D(13,15)),Hit("RUSH","突袭",D(6,7))];
}
public sealed class Harpy:FieldEnemy
{
    private int _temporary;
    protected override string NameZh=>"鸟妖";
    protected override string Sprite=>"harpy";
    protected override bool Flying=>true;
    protected override float SpriteHeight=>340;
    protected override (int,int) Range=>(74,80);
    public override string TraitName=>"追猎";
    public override string TraitText=>"每有一段羽箭使你失去生命时，下回合获得2点临时力量。";
    protected override Move[] Moves()=>[Hit("SWOOP","俯冲扑杀",D(12,14)),Hit("FEATHERS","羽箭齐射",D(4,5),4)];
    protected override async Task AfterAction(string id,IReadOnlyList<Creature> targets)
    {
        if(id!="FEATHERS"||!Creature.IsAlive)return;
        int earned=2*Math.Min(4,LastHurtHits);
        if(earned>0){await Strength(earned);_temporary=earned;_fresh=true;}
    }
    private bool _fresh;
    public override async Task AfterSideTurnEnd(PlayerChoiceContext c,CombatSide side,IEnumerable<Creature> participants)
    {
        if(side!=CombatSide.Enemy||!Creature.IsAlive)return;
        if(_fresh){_fresh=false;return;}
        if(_temporary>0){await Strength(-_temporary);_temporary=0;}
    }
}
public sealed class FireImp:FieldEnemy
{
    protected override string NameZh=>"火焰小鬼";
    protected override string Sprite=>"imp";
    protected override float SpriteHeight=>255;
    protected override (int,int) Range=>(68,74);
    protected override Move[] Moves()=>[Hit("MARK","引燃火印",D(14,16),1,t=>Debuff<FireMark>(t),new DebuffIntent()),
        new("ABSORB_FIRE","汲取地狱之火",()=>0,()=>0,async _=>{await Guard(8);await Strength(2);},new DefendIntent(),new BuffIntent()),
        Hit("FIRE","连珠火球",D(3,4),3)];
}
public sealed class GraniteGolem:FieldEnemy
{
    internal override string AnimationKey(string id)=>(Curled?"curled_":"")+base.AnimationKey(id);
    internal bool Shielded=>Curled;
    private int _taken,_round=-1;
    internal bool Awake {get;private set;}
    internal int Threshold=>SafeCreature?.CombatState is {} cs&&cs.Players.Count>1
        ?(int)Math.Round(Creature.ScaleHpForMultiplayer(30m,cs.Encounter,cs.Players.Count,cs.RunState.CurrentActIndex),MidpointRounding.AwayFromZero)
        :30;
    internal int Remaining=>Math.Max(0,Threshold-_taken);
    private void UpdateCounter()=>Creature.GetPower<EnemyTrait>()?.RefreshDisplay();
    protected override int MoveIndex=>Step==0?0:1+(Step-1)%3;
    private bool Curled=>_taken>=Threshold;
    protected override string NameZh=>"花岗岩巨人";
    protected override string Sprite=>"granite";
    protected override (int,int) Range=>(124,124);
    public override string VisualLoopState=>!Awake?"dormant_idle":Curled?"shield_curl":"idle";
    public override string TraitName=>!Awake?"沉眠岩核":Curled?"抱头":"岩核防御";
    public override string TraitText=>!Awake?"苏醒后获得岩核防御。":Curled?"本轮受到和造成的攻击伤害减半。":
        TLoc.Format($"本轮再受到{Remaining}点未被格挡的攻击伤害时，进入抱头。");
    protected override Move[] Moves()=>[
        Special("AWAKEN","岩核苏醒",async _=>{
            Awake=true;UpdateCounter();HdMoves.Sync(this);await Guard(12);
        },new DefendIntent()),Hit("HAMMER","岩拳重锤",D(20,22)),Hit("CHIPS","碎岩连击",D(7,8),3),
        Hit("QUAKE","大地震颤",D(29,32),1,_=>Strength(2),new BuffIntent())];
    public override decimal ModifyDamageMultiplicative(Creature? target,decimal value,ValueProp props,Creature? dealer,CardModel? card,CardPlay? play)=>
        Curled&&props.IsPoweredAttack()&&(target==Creature||dealer==Creature)?.5m:1m;
    protected override Task Injured(ValueProp p,int amount)
    {
        if(!Awake||Curled||CombatState.CurrentSide!=CombatSide.Player||!p.IsPoweredAttack())return Task.CompletedTask;
        _taken=Math.Min(Threshold,_taken+amount);UpdateCounter();
        if(Curled){RefreshIntent();return FieldTimeline.Transition(this,"curl");}
        return Task.CompletedTask;
    }
    public override Task BeforeSideTurnStart(PlayerChoiceContext c,CombatSide side,IReadOnlyList<Creature> participants,ICombatState state)
    {
        if(side==CombatSide.Player&&_round!=state.RoundNumber)
        {
            _round=state.RoundNumber;
            bool exit=Curled;bool changed=_taken!=0;_taken=0;
            if(changed)UpdateCounter();
            if(exit){RefreshIntent();return FieldTimeline.Transition(this,"uncurl");}
            HdMoves.Sync(this);
        }
        return Task.CompletedTask;
    }
}
public sealed class Crawdad:FieldEnemy
{
    private sealed class HeldEntry(CardModel card)
    {
        internal readonly CardModel Card=card;
        internal int Hits;
    }
    private Dictionary<MegaCrit.Sts2.Core.Entities.Players.Player,HeldEntry> _held=new();
    private MegaCrit.Sts2.Core.Nodes.Cards.NCard? _thumbnail;
    private CardModel? _thumbnailCard;
    protected override void DeepCloneFields()
    {
        base.DeepCloneFields();
        _held = new();
        _thumbnail = null;
        _thumbnailCard = null;
    }
    internal int HeldCount=>_held.Count;
    internal CardModel? GetHeldCard(MegaCrit.Sts2.Core.Entities.Players.Player player)=>
        _held.TryGetValue(player,out var e)?e.Card:null;
    internal int GetHeldHits(MegaCrit.Sts2.Core.Entities.Players.Player player)=>
        _held.TryGetValue(player,out var e)?e.Hits:0;
    internal void AttachCard()
    {
        if(Godot.GodotObject.IsInstanceValid(_thumbnail))_thumbnail!.QueueFree();
        _thumbnail=null;_thumbnailCard=null;
        var local=_held.Values.FirstOrDefault(e=>MegaCrit.Sts2.Core.Context.LocalContext.IsMine(e.Card))
            ??(SafeCreature?.CombatState is {Players.Count:1}?_held.Values.FirstOrDefault():null);
        if(local==null||Creature.GetCreatureNode()?.Visuals.GetNodeOrNull<Godot.AnimatedSprite2D>("Visuals/AnimatedSprite2D") is not {} sprite)return;
        _thumbnail=MegaCrit.Sts2.Core.Nodes.Cards.NCard.Create(local.Card);
        if(_thumbnail==null)return;
        _thumbnailCard=local.Card;
        _thumbnail.Name="ClampedCard";_thumbnail.MouseFilter=Godot.Control.MouseFilterEnum.Ignore;
        _thumbnail.Scale=Godot.Vector2.One*Math.Min(.35f,.235f/sprite.Scale.X);_thumbnail.ZIndex=4;
        sprite.AddChild(_thumbnail);_thumbnail.UpdateVisuals(PileType.Draw,CardPreviewMode.Normal);
        HdArt.PositionCard(sprite,"lock");
    }
    protected override string NameZh=>"洞底龙虾";
    protected override string Sprite=>"crawdad";
    protected override float SpriteHeight=>215;
    protected override (int,int) Range=>(114,114);
    public override string VisualLoopState=>_held.Count>0?"charge_hold":"idle";
    public override string TraitName=>"巨钳死锁";
    public override string TraitText
    {
        get
        {
            var cs=SafeCreature?.CombatState;
            var me=cs!=null?MegaCrit.Sts2.Core.Context.LocalContext.GetMe(cs):null;
            if(me!=null&&_held.TryGetValue(me,out var mine))
                return TLoc.Format($"本回合再使其失去生命{3-mine.Hits}次后，将{mine.Card.Title}放入你的手牌，这张牌在本回合可以免费打出。");
            if(_held.Count>0)
            {
                if(cs is {Players.Count:1}&&_held.TryGetValue(cs.Players[0],out var only))
                    return TLoc.Format($"本回合再使其失去生命{3-only.Hits}次后，将{only.Card.Title}放入你的手牌，这张牌在本回合可以免费打出。");
                return "正夹住队友的攻击牌。";
            }
            return "夹走抽牌堆中的一张攻击牌。";
        }
    }
    public override async Task AfterAddedToRoom(){await base.AfterAddedToRoom();await Buff<PlatingPower>(10);}
    protected override Move[] Moves()=>[
        Hit("LOCK","巨钳死锁",D(20,22),1,targets=>{
            bool changed=false;
            foreach(var t in targets.Where(t=>t.IsAlive))
            {
                if(t.Player is not {} player||_held.ContainsKey(player))continue;
                var pile=player.PlayerCombatState?.DrawPile;
                if(pile==null)continue;
                var allAttacks=pile.Cards.Where(x=>x.Type==CardType.Attack).ToList();
                var nonX=allAttacks.Where(x=>!x.EnergyCost.CostsX).ToList();
                var options=nonX.Count>0?nonX:allAttacks;
                if(options.Count==0)continue;
                var picked=Rng.NextItem(options)!;
                // Keep ownership and membership in combat, without exhausting or playing the card.
                picked.RemoveFromCurrentPile();
                _held[player]=new HeldEntry(picked);
                changed=true;
            }
            if(changed)SafeCreature?.GetPower<EnemyTrait>()?.RefreshDisplay();
            return Task.CompletedTask;
        },new DebuffIntent()),
        new("HONE","磨砺巨钳",()=>0,()=>0,async _=>{await Guard(10);await Strength(2);},new DefendIntent(),new BuffIntent()),
        Hit("CRUSH","断头重夹",D(26,28))];
    private void FlyOutThumbnail(CardModel card,bool free)
    {
        if(_thumbnailCard!=card)return;
        var thumb=_thumbnail;_thumbnail=null;_thumbnailCard=null;
        if(FieldFx.Alive(thumb)&&MegaCrit.Sts2.Core.Nodes.Rooms.NCombatRoom.Instance?.Ui is {} ui)
        {
            var pos=thumb!.GlobalPosition;var scale=thumb.GetGlobalTransform().Scale;
            thumb.Reparent(ui);thumb.GlobalPosition=pos;thumb.Scale=scale;
            var size=thumb.GetViewportRect().Size;
            var dest=new Godot.Vector2(size.X*(free&&card.Owner.PlayerCombatState!.Hand.Cards.Count<CardPile.MaxCardsInHand?.53f:.95f),size.Y*.9f);
            var tween=thumb.CreateTween();tween.TweenProperty(thumb,"global_position",dest,.27);
            tween.TweenCallback(Godot.Callable.From(thumb.QueueFree));
        }
        else if(Godot.GodotObject.IsInstanceValid(thumb))thumb!.QueueFree();
    }
    private async Task ReturnPlayer(MegaCrit.Sts2.Core.Entities.Players.Player player,bool free)
    {
        if(!_held.TryGetValue(player,out var entry))return;
        _held.Remove(player);
        var card=entry.Card;
        SafeCreature?.GetPower<EnemyTrait>()?.RefreshDisplay();
        if(_held.Count==0)
        {
            await FieldTimeline.Transition(this,"release",async _=>{
                FlyOutThumbnail(card,free);
                if(free)card.EnergyCost.SetThisTurn(0);
                if(player.Creature.IsAlive&&card.Pile==null)
                    await CardPileCmd.Add(card,free?PileType.Hand:PileType.Discard);
            });
        }
        else
        {
            FlyOutThumbnail(card,free);
            if(free)card.EnergyCost.SetThisTurn(0);
            if(player.Creature.IsAlive&&card.Pile==null)
                await CardPileCmd.Add(card,free?PileType.Hand:PileType.Discard);
        }
    }
    public override async Task AfterDeath(PlayerChoiceContext c,Creature dead,CardModel? source,bool prevented,float time)
    {
        await base.AfterDeath(c,dead,source,prevented,time);
        if(prevented||dead!=SafeCreature)return;
        var thumb=_thumbnail;_thumbnail=null;_thumbnailCard=null;
        if(Godot.GodotObject.IsInstanceValid(thumb))thumb!.QueueFree();
        if(_held.Count>0)
        {
            var entries=_held.ToArray();
            _held.Clear();
            foreach(var (player,entry) in entries)
                if(player.Creature.IsAlive&&entry.Card.Pile==null)
                    await CardPileCmd.Add(entry.Card,PileType.Discard);
        }
    }
    public override async Task AfterDamageReceived(PlayerChoiceContext ctx,Creature target,DamageResult result,ValueProp props,Creature? dealer,CardModel? card)
    {
        await base.AfterDamageReceived(ctx,target,result,props,dealer,card);
        if(target!=Creature||!Creature.IsAlive||result.UnblockedDamage<=0||_held.Count==0||CombatState.CurrentSide!=CombatSide.Player)return;
        var attacker=dealer?.Player??dealer?.PetOwner??card?.Owner;
        if(attacker==null&&CombatState.Players.Count==1)attacker=CombatState.Players[0];
        if(attacker==null||!_held.TryGetValue(attacker,out var entry))return;
        entry.Hits++;
        Creature.GetPower<EnemyTrait>()?.RefreshDisplay();
        if(entry.Hits>=3)await ReturnPlayer(attacker,true);
    }
    public override async Task BeforeSideTurnEnd(PlayerChoiceContext c,CombatSide side,IEnumerable<Creature> participants)
    {
        if(side!=CombatSide.Player||_held.Count==0)return;
        var set=participants.ToHashSet();
        foreach(var player in _held.Keys.Where(p=>set.Contains(p.Creature)||!p.Creature.IsAlive).ToArray())
            await ReturnPlayer(player,false);
    }
}
public sealed class BoneSerpent:FieldEnemy
{
    protected override string NameZh=>"骨蛇";
    protected override string Sprite=>"bone_serpent";
    public override MegaCrit.Sts2.Core.Nodes.Combat.NCreatureVisuals? CreateCustomVisuals()=>Art.BoneSerpentVisuals();
    protected override bool Flying=>true;
    protected override float SpriteHeight=>290;
    protected override (int,int) Range=>(128,128);
    protected override Move[] Moves()=>[Hit("PIERCE","骸骨穿刺",D(16,18),1,t=>Debuff<VulnerablePower>(t),new DebuffIntent()),
        Hit("SWEEP","碎骨横扫",D(8,9),2),new("LAVA","熔岩翻涌",()=>0,()=>0,async t=>{
            await CardPileCmd.AddToCombatAndPreview<Burn>(t,PileType.Discard,2,null);await Strength(2);
        },new StatusIntent(2),new BuffIntent()),Hit("AMBUSH","破岩突袭",D(26,28))];
}
public sealed class Demon:FieldEnemy
{
    protected override string NameZh=>"恶魔";
    protected override string Sprite=>"demon";
    protected override bool Flying=>true;
    protected override float SpriteHeight=>300;
    protected override (int,int) Range=>(126,126);
    protected override Move[] Moves()=>[Special("SUMMON","召唤魔镰",async _=>{
        for(int i=0;i<3;i++)
        {
            if(Peers<DemonScythe>().Any(x=>x.PositionIndex==i))continue;
            var blade=(DemonScythe)ModelDb.Monster<DemonScythe>().ToMutable();
            blade.PositionIndex=i;blade.Start=(Math.Max(1,CombatState.RoundNumber)-1+(i==0?1:0))%2;
            await CreatureCmd.Add(blade,CombatState);
        }
    },new SummonIntent()),Hit("CLAW","爪击",D(7,8)),Hit("RAM","俯冲",D(12,14),1,_=>Strength(2),new BuffIntent())];
    public override async Task AfterDeath(PlayerChoiceContext c,Creature dead,CardModel? source,bool prevented,float time)
    {
        if(prevented||dead!=Creature)return;
        var blades=Peers<DemonScythe>().ToArray();
        await Task.WhenAll(blades.Select(b=>FieldTimeline.Transition(b,"despawn",_=>{
            b.Vanished=true;
            if(b.Creature.GetCreatureNode() is {} node&&FieldFx.Alive(node))node.Visuals.Visible=false;
            return Task.CompletedTask;
        })));
        foreach(var blade in blades)await CreatureCmd.Kill(blade.Creature,true);
    }
}
public sealed class DemonScythe:FieldEnemy
{
    protected override string NameZh=>"魔镰";
    protected override string Sprite=>"demon_scythe";
    protected override bool Flying=>true;
    protected override float SpriteHeight=>108;
    protected override (int,int) Range=>(22,22);
    internal bool Vanished;
    public override float DeathAnimLengthOverride=>Vanished?0:base.DeathAnimLengthOverride;
    public override async Task AfterAddedToRoom()
    {
        await base.AfterAddedToRoom();await Buff<MinionPower>(1);
        FieldFx.On(Creature,"rift",.75f);
        _=MegaCrit.Sts2.Core.Helpers.TaskHelper.RunSafely(FieldTimeline.Transition(this,"spawn"));
    }
    protected override Move[] Moves()=>[Hit("SLASH","飞斩",D(9,10)),Special("HEX","邪咒",t=>Debuff<LocalHex>(t),new DebuffIntent())];
}
public sealed class AngryDandelion:FieldEnemy
{
    protected override string NameZh=>"愤怒蒲公英";
    protected override string Sprite=>"dandelion";
    protected override float SpriteHeight=>255;
    protected override (int,int) Range=>(58,62);
    public override async Task AfterAddedToRoom()
    {
        await base.AfterAddedToRoom();
        foreach(var player in CombatState.Players)
            if(!player.Creature.HasPower<MeadowWind>())await PowerCmd.Apply<MeadowWind>(Context,player.Creature,1,Creature,null);
    }
    // AfterAddedToRoom may run before the native combat accepts GainBlock.
    private bool _openingGuard;
    public override Task BeforeSideTurnStart(PlayerChoiceContext c,CombatSide side,IReadOnlyList<Creature> participants,ICombatState state)
    {
        if(side!=CombatSide.Player||_openingGuard)return Task.CompletedTask;
        _openingGuard=true;
        return Guard(10);
    }
    public override async Task AfterDeath(PlayerChoiceContext c,Creature dead,CardModel? source,bool prevented,float time)
    {
        await base.AfterDeath(c,dead,source,prevented,time);
        if(prevented||dead!=SafeCreature||Peers<AngryDandelion>().Any(x=>x!=this))return;
        foreach(var player in CombatState.Players)
            if(player.Creature.GetPower<MeadowWind>() is {} wind)await PowerCmd.Remove(wind);
    }
    // Use global round parity, so a stun cannot synchronize both shooters on a headwind turn.
    protected override int MoveIndex=>(CombatState.RoundNumber+PositionIndex+1)%2;
    protected override Move[] Moves()=>[Hit("SEEDS","种子连射",D(6,7),3),Special("GROW","蓄养",_=>Strength(1)),
        Special("RAISE_WIND","扬风",_=>Task.CompletedTask)];
}


