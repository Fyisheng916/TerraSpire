using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace TerraSpire;

[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.Combat.NCreature),nameof(MegaCrit.Sts2.Core.Nodes.Combat.NCreature.StartDeathAnim))]
internal static class HdDeathArtPatch
{
    private static void Prefix(MegaCrit.Sts2.Core.Nodes.Combat.NCreature __instance)
    {
        if(__instance.Entity.Monster is TerraMonster)HdArt.Die(__instance.Visuals);
    }
}

[HarmonyPatch]
internal static class PowerArtPatch
{
    private static IEnumerable<MethodBase> TargetMethods()=>new[]
    {
        AccessTools.PropertyGetter(typeof(PowerModel),nameof(PowerModel.Icon)),
        AccessTools.PropertyGetter(typeof(PowerModel),nameof(PowerModel.BigIcon))
    };
    private static bool Prefix(PowerModel __instance,ref Texture2D __result)
    {
        if(__instance is not TerraPower power)return true;
        __result=HdArt.Texture(power.IconFile);return false;
    }
}

// In co-op NPower can be ready before a model is assigned. The public getter throws then.
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.Combat.NPower),"Reload")]
internal static class PowerIconFilterPatch
{
    private static void Postfix(MegaCrit.Sts2.Core.Nodes.Combat.NPower __instance, PowerModel? ____model)
    {
        if(!__instance.IsNodeReady()||____model is not TerraPower)return;
        if(__instance.GetNodeOrNull<TextureRect>("%Icon") is {} icon)
            icon.TextureFilter=CanvasItem.TextureFilterEnum.LinearWithMipmaps;
        if(__instance.GetNodeOrNull<CpuParticles2D>("%PowerFlash") is {} flash)
            flash.TextureFilter=CanvasItem.TextureFilterEnum.LinearWithMipmaps;
    }
}

// NPower normally refreshes only the number. These two powers change their artwork as well.
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.Combat.NPower),"RefreshAmount")]
internal static class FieldPowerDisplayPatch
{
    private static void Postfix(MegaCrit.Sts2.Core.Nodes.Combat.NPower __instance, PowerModel? ____model)
    {
        if(!__instance.IsNodeReady()||____model is not TerraPower power)return;
        if(power is EaterFracture && power.Owner?.Monster is EaterSegment worm)
        {
            bool canSplit=worm.CanSplit;
            if(__instance.GetNodeOrNull<TextureRect>("%Icon") is {} fractureIcon)
                fractureIcon.SelfModulate=canSplit?Colors.White:new Color(.50f,.50f,.50f,.78f);
            if(__instance.GetNodeOrNull<Control>("%AmountLabel") is {} amount)
                amount.Visible=canSplit;
            return;
        }
        if(power is EnemyTrait && power.Owner?.Monster is GraniteGolem giant &&
            __instance.GetNodeOrNull<Control>("%AmountLabel") is {} lbl)
            lbl.Visible=giant.Awake&&!giant.Shielded;
        else if(power is not (MeadowWind or EnemyTrait))return;
        var icon=__instance.GetNodeOrNull<TextureRect>("%Icon");
        if(icon==null||icon.Texture==power.Icon)return;
        icon.Texture=power.Icon;
        if(__instance.GetNodeOrNull<CpuParticles2D>("%PowerFlash") is {} flash)
            flash.Texture=power.BigIcon;
    }
}

[HarmonyPatch(typeof(RunManager),nameof(RunManager.EnterNextAct))]
internal static class ChapterEntryPatch
{
    private static bool Prefix(RunManager __instance,ref Task __result)
    {
        var run=Game.Run;
        if(run==null||run.Players.Count==0)return true;
        var player=run.Players[0];
        var journey=Journey.Read(player);
        if(run.CurrentActIndex==0&&!journey.GuideSeen)
        {
            if(ActLikeItCompat.OffersTerra(run))return true;
            __result=ShowGuide(__instance);
            return false;
        }
        if(run.Act is TerraAct&&!journey.TransitionSeen&&run.CurrentActIndex+1<run.Acts.Count)
        {
            foreach(var p in run.Players)
            {
                var pj=Journey.Read(p);pj.TransitionSeen=true;pj.Save(p);
            }
            __result=Transition(__instance,run);
            return false;
        }
        return true;
    }
    private static async Task ShowGuide(RunManager manager)
    {
        using var loadHandle=new MegaCrit.Sts2.Core.Multiplayer.Game.NetLoadingHandle(manager.NetService);
        await manager.FadeOut();
        AccessTools.Method(typeof(RunManager),"ClearScreens").Invoke(manager,null);
        await manager.EnterRoom(new EventRoom(ModelDb.Event<TerraGuide>()));
        await manager.FadeIn();
    }
    private static async Task Transition(RunManager manager,RunState run)
    {
        using var loadHandle=new MegaCrit.Sts2.Core.Multiplayer.Game.NetLoadingHandle(manager.NetService);
        var root=(SceneTree)Engine.GetMainLoop();
        var layer=new CanvasLayer {Layer=120};
        var panel=new ColorRect {Color=new Color(0.035f,0.025f,0.055f,.97f)};
        panel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var label=new Label
        {
            Text=TLoc.Localize("古老的光明与黑暗之魂已经释放。"),
            AutowrapMode=TextServer.AutowrapMode.WordSmart,
            HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
            Modulate=new Color("#cb86ef"),
        };
        label.AddThemeFontSizeOverride("font_size",40);
        label.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(panel);panel.AddChild(label);root.Root.AddChild(layer);
        try
        {
            for(int step=0;step<32&&ReferenceEquals(Game.Run,run)&&GodotObject.IsInstanceValid(layer);step++)
                await layer.ToSignal(root.CreateTimer(0.1),SceneTreeTimer.SignalName.Timeout);
        }
        finally
        {
            if(GodotObject.IsInstanceValid(layer))layer.QueueFree();
        }
        if(!ReferenceEquals(Game.Run,run))return;
        await manager.EnterAct(run.CurrentActIndex+1);
    }
}

[HarmonyPatch(typeof(EventModel),nameof(EventModel.CreateInitialPortrait))]
internal static class EventPortraitPatch
{
    private static bool Prefix(EventModel __instance,ref Texture2D __result)
    {
        if(__instance is not TerraEvent model)return true;
        __result=HdArt.Texture(model.PortraitFile);return false;
    }
}

[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.Events.NEventLayout),
    nameof(MegaCrit.Sts2.Core.Nodes.Events.NEventLayout.SetEvent))]
internal static class EventPortraitFilterPatch
{
    private static void Postfix(MegaCrit.Sts2.Core.Nodes.Events.NEventLayout __instance,EventModel eventModel)
    {
        if(eventModel is TerraEvent&&__instance.GetNodeOrNull<TextureRect>("%Portrait") is {} portrait)
            portrait.TextureFilter=CanvasItem.TextureFilterEnum.LinearWithMipmaps;
    }
}

[HarmonyPatch(typeof(CardModel),nameof(CardModel.BigPortrait),MethodType.Getter)]
internal static class LargeFieldPortrait
{
    private static bool Prefix(CardModel __instance,ref Texture2D __result)
    {
        if(__instance is EncounterCard card)
        {
            __result=card.LargePortrait;return false;
        }
        if(__instance is WorldEvilChoiceCard worldEvil)
        {
            __result=worldEvil.LargePortrait;return false;
        }
        return true;
    }
}
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.Cards.NCard),"UpdatePortrait")]
internal static class BridgeCardFilterPatch
{
    private sealed record OriginalFilter(CanvasItem.TextureFilterEnum Value);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TextureRect,OriginalFilter> Originals=new();
    private static void Postfix(MegaCrit.Sts2.Core.Nodes.Cards.NCard __instance)
    {
        if(__instance.GetNodeOrNull<TextureRect>("%Portrait") is not {} portrait)return;
        if(__instance.Model is ReinforcedBridge or EncounterCard or WorldEvilChoiceCard)
        {
            Originals.GetValue(portrait,p=>new OriginalFilter(p.TextureFilter));
            portrait.TextureFilter=CanvasItem.TextureFilterEnum.LinearWithMipmaps;
        }
        else if(Originals.TryGetValue(portrait,out var original))
        {
            portrait.TextureFilter=original.Value;
            Originals.Remove(portrait);
        }
    }
}

[HarmonyPatch]
internal static class TerraMapBgPatch
{
    private static readonly Dictionary<string, Texture2D> MapTextures = [];

    private static IEnumerable<MethodBase> TargetMethods() =>
    [
        AccessTools.PropertyGetter(typeof(ActModel), nameof(ActModel.MapTopBg)),
        AccessTools.PropertyGetter(typeof(ActModel), nameof(ActModel.MapMidBg)),
        AccessTools.PropertyGetter(typeof(ActModel), nameof(ActModel.MapBotBg))
    ];

    private static bool Prefix(ActModel __instance, MethodBase __originalMethod, ref Texture2D __result)
    {
        if (__instance is not TerraAct) return true;
        string file = __originalMethod.Name switch
        {
            "get_MapTopBg" => "map_top_terra.webp",
            "get_MapMidBg" => "map_mid_terra.webp",
            _ => "map_bot_terra.webp"
        };
        if (!File.Exists(Path.Combine(Entry.Directory, "assets", file))) return true;
        if (!MapTextures.TryGetValue(file, out var tex) || !GodotObject.IsInstanceValid(tex))
        {
            using var img = Image.LoadFromFile(Path.Combine(Entry.Directory, "assets", file));
            if (img == null || img.IsEmpty()) return true;
            img.GenerateMipmaps();
            tex = ImageTexture.CreateFromImage(img);
            MapTextures[file] = tex;
        }
        __result = tex;
        return false;
    }
}

[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.Screens.Map.NBossMapPoint),"_Ready")]
internal static class BossMapArtPatch
{
    private static void Postfix(MegaCrit.Sts2.Core.Nodes.Screens.Map.NBossMapPoint __instance)
    {
        if(Game.Run?.Act?.BossEncounter is not WallEncounter)return;
        var holder=__instance.GetNode<Node2D>("%SpriteContainer");
        foreach(var child in holder.GetChildren())
            if(child is CanvasItem item)item.Visible=false;
        foreach(var name in new[]{"%SpineSprite","%PlaceholderImage","%PlaceholderOutline"})
            if(__instance.GetNodeOrNull<CanvasItem>(name) is {} item)item.Visible=false;
        var tex=Art.MapEmblem();
        // Normalize displayed size to match vanilla STS2 Boss map emblems (~300px wide on parchment map)
        float maxDim=Math.Max(1f,Math.Max(tex.GetWidth(),tex.GetHeight()));
        float scale=300f/maxDim;
        holder.AddChild(new Sprite2D
        {
            Name="TerraBossIcon",Texture=tex,Scale=Vector2.One*scale,
            TextureFilter=CanvasItem.TextureFilterEnum.LinearWithMipmaps,
        });
    }
}

[HarmonyPatch(typeof(MegaCrit.sts2.Core.Nodes.TopBar.NTopBarBossIcon),"RefreshBossIcon")]
internal static class TopBarBossIconPatch
{
    private static readonly System.Reflection.FieldInfo? RunStateField=AccessTools.Field(typeof(MegaCrit.sts2.Core.Nodes.TopBar.NTopBarBossIcon),"_runState");
    private static readonly System.Reflection.FieldInfo? IconField=AccessTools.Field(typeof(MegaCrit.sts2.Core.Nodes.TopBar.NTopBarBossIcon),"_bossIcon");
    private static readonly System.Reflection.FieldInfo? OutlineField=AccessTools.Field(typeof(MegaCrit.sts2.Core.Nodes.TopBar.NTopBarBossIcon),"_bossIconOutline");

    private static void Postfix(MegaCrit.sts2.Core.Nodes.TopBar.NTopBarBossIcon __instance)
    {
        var runState=RunStateField?.GetValue(__instance) as IRunState;
        if(runState?.Act?.BossEncounter is not WallEncounter)return;
        if(IconField?.GetValue(__instance) is TextureRect icon && Art.BossTopBarIcon(false) is {} tex)
        {
            icon.Texture=tex;
            icon.TextureFilter=CanvasItem.TextureFilterEnum.LinearWithMipmaps;
        }
        if(OutlineField?.GetValue(__instance) is TextureRect outline && Art.BossTopBarIcon(true) is {} outTex)
        {
            outline.Texture=outTex;
            outline.TextureFilter=CanvasItem.TextureFilterEnum.LinearWithMipmaps;
        }
    }
}

[HarmonyPatch(typeof(MegaCrit.sts2.Core.Nodes.TopBar.NTopBarRoomIcon),"UpdateIcon")]
internal static class TopBarRoomIconPatch
{
    private static readonly System.Reflection.FieldInfo? RunStateField=AccessTools.Field(typeof(MegaCrit.sts2.Core.Nodes.TopBar.NTopBarRoomIcon),"_runState");
    private static readonly System.Reflection.FieldInfo? IconField=AccessTools.Field(typeof(MegaCrit.sts2.Core.Nodes.TopBar.NTopBarRoomIcon),"_roomIcon");
    private static readonly System.Reflection.FieldInfo? OutlineField=AccessTools.Field(typeof(MegaCrit.sts2.Core.Nodes.TopBar.NTopBarRoomIcon),"_roomIconOutline");

    private static void Postfix(MegaCrit.sts2.Core.Nodes.TopBar.NTopBarRoomIcon __instance)
    {
        var runState=RunStateField?.GetValue(__instance) as IRunState;
        if(runState?.CurrentRoom is not CombatRoom { Encounter: WallEncounter })return;
        if(IconField?.GetValue(__instance) is TextureRect icon && Art.BossTopBarIcon(false) is {} tex)
        {
            icon.Texture=tex;
            icon.TextureFilter=CanvasItem.TextureFilterEnum.LinearWithMipmaps;
        }
        if(OutlineField?.GetValue(__instance) is TextureRect outline && Art.BossTopBarIcon(true) is {} outTex)
        {
            outline.Texture=outTex;
            outline.TextureFilter=CanvasItem.TextureFilterEnum.LinearWithMipmaps;
        }
    }
}
[HarmonyPatch(typeof(NCombatRoom),nameof(NCombatRoom.SetUpBackground))]
internal static class BiomePatch
{
    private static readonly PropertyInfo? BgContainerProp=AccessTools.Property(typeof(NCombatRoom),"BgContainer");
    private static void Postfix(NCombatRoom __instance)
    {
        if(!Game.Active)return;
        var encounter=Game.Run?.CurrentRoom is CombatRoom room?room.Encounter:null;
        string biome=encounter switch
        {
            HellBats or CrystalGuardEncounter=>"mine",TwinMiners=>"granite",HornetMine=>"jungle",
            SandAmbush=>"sand",DungeonHex=>"dungeon",ForestEyes or SlimeFootsteps=>"rain",Meadow or JungleCrossfire or WindyWeak=>"wind",
            BloodHunt or BloodMoonWeak or BloodWater or MineAmbush=>"blood",
            DemonSwarm or ImpTrail or HellMine or WallEncounter or BoneSerpentEncounter=>"hell",
            EaterEncounter=>"corruption",BrainEncounter=>"crimson",QueenEncounter=>"jungle",
            SkeletronEncounter=>"dungeon",_=>"forest"
        };
        var parent=BgContainerProp?.GetValue(__instance) as Control;
        if(parent==null)return;
        __instance.Background.Visible=false;
        if(parent.GetNodeOrNull("TerraBiome")!=null)return;
        var art=new TextureRect
        {
            Name="TerraBiome",Texture=HdArt.Texture(biome+"_bg.png"),MouseFilter=Control.MouseFilterEnum.Ignore,
            ExpandMode=TextureRect.ExpandModeEnum.IgnoreSize,StretchMode=TextureRect.StretchModeEnum.KeepAspectCovered,
            TextureFilter=CanvasItem.TextureFilterEnum.LinearWithMipmaps
        };
        parent.AddChild(art);
        void SyncLayout()
        {
            if(!GodotObject.IsInstanceValid(art)||!GodotObject.IsInstanceValid(__instance)||!GodotObject.IsInstanceValid(parent))return;
            var ps=parent.GetGlobalTransform().Scale;
            if(MathF.Abs(ps.X)>1e-4f&&MathF.Abs(ps.Y)>1e-4f)
                art.Scale=__instance.GetGlobalTransform().Scale/ps;
            art.GlobalPosition=__instance.GlobalPosition;
            art.Size=__instance.Size;
        }
        SyncLayout();
        __instance.Resized+=SyncLayout;
        art.TreeExiting+=()=>{if(GodotObject.IsInstanceValid(__instance))__instance.Resized-=SyncLayout;};
    }
}

[HarmonyPatch(typeof(NCombatRoom),"PositionEnemies")]
internal static class EliteLayoutPatch
{
    private static bool Prefix(List<MegaCrit.Sts2.Core.Nodes.Combat.NCreature> creatures)
    {
        if(creatures.Count==0)return true;
        if(creatures[0].Entity.CombatState?.Encounter is BloodHunt)
        {
            BloodHuntFormation.Arrange(creatures);
            return false;
        }
        if(creatures.Any(n=>n.Entity.Monster is WallOfFlesh))
        {
            WallFormation.Arrange(creatures);
            return false;
        }
        if(creatures.Any(n=>n.Entity.Monster is QueenBee))
        {
            QueenFormation.Arrange(creatures);
            return false;
        }
        if(creatures.Any(n=>n.Entity.Monster is Brain))
        {
            BrainFormation.Arrange(creatures);
            return false;
        }
        if(creatures.Any(n=>n.Entity.Monster is Demon))
        {
            DemonFormation.Arrange(creatures);
            return false;
        }
        if(creatures.Any(n=>n.Entity.Monster is EaterSegment))
        {
            var eaters=creatures.Where(n=>n.Entity.Monster is EaterSegment).ToList();
            WormMotion.Register(eaters);
            return false;
        }
        if(creatures.Any(n=>n.Entity.Monster is Skeletron))
        {
            foreach(var node in creatures)
                node.Position=node.Entity.Monster is Skeletron?new(500,150):
                    node.Entity.Monster is TerraMonster tm && tm.PositionIndex==1?new(230,240):new(770,240);
            return false;
        }
        return true;
    }
}

internal static class BloodHuntFormation
{
    internal static void Arrange(IEnumerable<MegaCrit.Sts2.Core.Nodes.Combat.NCreature> creatures)
    {
        // Reserve the right slot from turn one, even if the zombie dies before the split.
        foreach(var node in creatures)
            node.Position=node.Entity.Monster switch
            {
                BloodZombie=>new(225,200),
                Drippler=>new(540,200),
                DemonEye=>new(795,200),
                _=>node.Position
            };
    }
}
internal static class WallFormation
{
    internal static void OrderBackToFront(IEnumerable<MegaCrit.Sts2.Core.Nodes.Combat.NCreature> ordered)
    {
        foreach(var node in ordered)
        {
            node.ZIndex=0;
            node.Visuals.ZIndex=0;
            if(node.GetParent() is {} parent)parent.MoveChild(node,parent.GetChildCount()-1);
        }
    }
    internal static void Arrange(IEnumerable<MegaCrit.Sts2.Core.Nodes.Combat.NCreature> creatures)
    {
        var list=creatures.ToArray();
        foreach(var node in list)
        {
            node.ZIndex=0;
            node.Visuals.ZIndex=0;
            if(node.Entity.Monster is WallOfFlesh)
                node.Position=new(830,68);
            else if(node.Entity.Monster is WallEye eye)
            {
                node.Position=eye.IsUpper?new(778,-192):new(778,274);
                eye.SyncInteractability();
            }
            else if(node.Entity.Monster is Hungry hungry)
                node.Position=hungry.Start==0?new(235,95):new(435,255);
        }
        OrderBackToFront(list.OrderBy(n=>n.Entity.Monster is WallOfFlesh?0:n.Entity.Monster is WallEye?1:2));
    }
}
internal static class QueenFormation
{
    internal static void Arrange(IEnumerable<MegaCrit.Sts2.Core.Nodes.Combat.NCreature> creatures)
    {
        var list=creatures.ToArray();
        int beeIdx=0;
        foreach(var node in list)
        {
            node.ZIndex=0;
            node.Visuals.ZIndex=0;
            if(node.Entity.Monster is QueenBee)
                node.Position=list.Length==1?new(520,185):new(735,185);
            else if(node.Entity.Monster is HoneySac)
                node.Position=new(415,275);
            else if(node.Entity.Monster is HoneyBee bee)
            {
                int slot=bee.Slot is 0 or 1?bee.Slot:beeIdx;
                beeIdx++;
                node.Position=slot==0?new(165,120):new(435,10);
            }
        }
        WallFormation.OrderBackToFront(list.OrderBy(n=>n.Entity.Monster is QueenBee?0:n.Entity.Monster is HoneySac?1:2));
    }
}
internal static class BrainFormation
{
    internal static void Arrange(IEnumerable<MegaCrit.Sts2.Core.Nodes.Combat.NCreature> creatures)
    {
        var list=creatures.ToArray();
        foreach(var node in list)
        {
            node.ZIndex=0;
            node.Visuals.ZIndex=0;
            if(node.Entity.Monster is Brain)
                node.Position=new(745,200);
            else if(node.Entity.Monster is Creeper eye)
                node.Position=eye.Start switch
                {
                    0=>new(90,-25),
                    1=>new(265,265),
                    _=>new(455,10)
                };
        }
        WallFormation.OrderBackToFront(list.OrderBy(n=>n.Entity.Monster is Brain?0:1));
    }
}
internal static class DemonFormation
{
    internal static void Arrange(IEnumerable<MegaCrit.Sts2.Core.Nodes.Combat.NCreature> creatures)
    {
        var list=creatures.ToArray();
        foreach(var node in list)
        {
            node.ZIndex=0;
            node.Visuals.ZIndex=0;
            if(node.Entity.Monster is Demon)
                node.Position=new(765,215);
            else if(node.Entity.Monster is DemonScythe scythe)
                node.Position=scythe.PositionIndex switch
                {
                    // Keep three fixed summon slots. The middle bar clears both outer silhouettes.
                    0=>new(24,178),
                    1=>new(244,-40),
                    _=>new(464,178)
                };
        }
        WallFormation.OrderBackToFront(list.OrderBy(n=>n.Entity.Monster is Demon?0:1));
    }
}
[HarmonyPatch(typeof(NCombatRoom),nameof(NCombatRoom.AddCreature))]
internal static class SummonedHungryPositionPatch
{
    private static void Postfix(NCombatRoom __instance,MegaCrit.Sts2.Core.Entities.Creatures.Creature creature)
    {
        if(!creature.IsEnemy)return;
        var aliveEnemies=__instance.CreatureNodes.Where(x=>x.Entity.IsAlive&&x.Entity.IsEnemy);
        if(creature.CombatState?.Encounter is DemonSwarm)
        {
            DemonFormation.Arrange(aliveEnemies);
            return;
        }
        if(creature.CombatState?.Encounter is BloodHunt)
        {
            BloodHuntFormation.Arrange(aliveEnemies);
            if(creature.Monster is DemonEye&&creature.GetCreatureNode() is {} eye)
                aliveEnemies.Select(n=>n.Entity.Monster).OfType<Drippler>().FirstOrDefault()?.LaunchEye(eye);
            return;
        }
        if(creature.CombatState?.Encounter is QueenEncounter)
        {
            QueenFormation.Arrange(aliveEnemies);
            return;
        }
        if(creature.CombatState?.Encounter is EaterEncounter && creature.Monster is EaterSegment &&
            creature.GetCreatureNode() is {} segNode)
        {
            WormMotion.Add(segNode);
            return;
        }
        if(creature.Monster is not (Hungry or WallOfFlesh or WallEye))return;
        if(creature.CombatState?.Encounter is not WallEncounter)return;
        WallFormation.Arrange(aliveEnemies);
    }
}

[HarmonyPatch(typeof(RoomSet),nameof(RoomSet.EnsureNextEventIsValid))]
internal static class TerraEventPriorityPatch
{
    private sealed class RollState { internal int LastVisited = -1, Weight = -1; }
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<RoomSet, RollState> States = new();

    private static readonly FieldInfo? VisitedField = AccessTools.Field(typeof(RunState), "_visitedEventIds");

    internal static bool IsCustom(EventModel model)=>model is TerraEvent and not TerraGuide;
    private static bool Prefix(RoomSet __instance,RunState runState)
    {
        if(runState.Act is not TerraAct||__instance.events.Count==0)return true;
        // TravelingMerchant can reappear whenever the player has enough gold for at least one option (>=80g)!
        var merchantId = ModelDb.Event<TravelingMerchant>().Id;
        if (VisitedField?.GetValue(runState) is HashSet<ModelId> visited)
            visited.Remove(merchantId);

        var events=__instance.events;
        int count=events.Count,start=__instance.eventsVisited%count;
        var state=States.GetOrCreateValue(__instance);
        int customWeight=TerraConfig.EffectiveCustomEventWeight(runState);
        if(state.LastVisited==__instance.eventsVisited && state.Weight==customWeight &&
            (customWeight!=0 || !IsCustom(events[start])) &&
            !runState.VisitedEventIds.Contains(events[start].Id) && events[start].IsAllowed(runState))
            return true;

        // Collect all valid, unvisited candidates; each TerraSpire custom event gets weight TerraConfig.CustomEventWeight vs 1 for vanilla events.
        var candidates=new List<(int index,int weight)>(count);
        int totalWeight=0, repeat=-1;
        for(int offset=0;offset<count;offset++)
        {
            int idx=(start+offset)%count;
            var ev=events[idx];
            int w=IsCustom(ev)?customWeight:1;
            if(w==0)continue;
            if(runState.VisitedEventIds.Contains(ev.Id))
            {
                if(customWeight==0 && repeat<0 && ev.IsAllowed(runState))repeat=idx;
                continue;
            }
            if(!ev.IsAllowed(runState))continue;
            candidates.Add((idx,w));
            totalWeight+=w;
        }
        if(totalWeight==0)
        {
            // Native exhaustion scans past visited events, including disabled ones.
            // At zero, repeat an eligible vanilla event instead.
            if(repeat<0)return true;
            (events[start],events[repeat])=(events[repeat],events[start]);
            return false;
        }

        var rng=new MegaCrit.Sts2.Core.Random.Rng(runState.Rng.Seed,$"TerraSpire.EventWeight.{__instance.eventsVisited}");
        int roll=rng.NextInt(totalWeight);
        int chosenIdx=candidates[^1].index;
        int acc=0;
        foreach(var (idx,w) in candidates)
        {
            acc+=w;
            if(roll<acc){chosenIdx=idx;break;}
        }
        state.LastVisited=__instance.eventsVisited;
        state.Weight=customWeight;
        (events[start],events[chosenIdx])=(events[chosenIdx],events[start]);
        return true;
    }
}
[HarmonyPatch(typeof(NCombatRoom),"RandomizeEnemyScalesAndHues")]
internal static class StableSpriteScalePatch
{
    private static bool Prefix()=>Game.Run?.CurrentRoom is not CombatRoom {Encounter:TerraEncounter};
}
[HarmonyPatch(typeof(ActModel),nameof(ActModel.GenerateRooms),
    new[]{typeof(MegaCrit.Sts2.Core.Random.Rng),typeof(MegaCrit.Sts2.Core.Unlocks.UnlockState),typeof(bool),typeof(bool)})]
internal static class OpeningStrongEncounterPatch
{
    private static void Postfix(ActModel __instance,MegaCrit.Sts2.Core.Random.Rng rng,bool isBlitz)
    {
        if(__instance is not TerraAct)return;
        var encounters=__instance.GetRoomsDebug().normalEncounters;
        int first=isBlitz?1:2;
        if(!isBlitz&&encounters.Count>=2)
        {
            // Native first draw is uniform. Redraw only a conflicting second category.
            bool group=encounters[0] is ForestNight or SlimeFootsteps;
            if(group==(encounters[1] is ForestNight or SlimeFootsteps))
                encounters[1]=group?(rng.NextBool()?ModelDb.Encounter<ForestHarpies>():ModelDb.Encounter<ImpTrail>()):
                    (rng.NextBool()?ModelDb.Encounter<ForestNight>():ModelDb.Encounter<SlimeFootsteps>());
        }
        static bool Avoid(EncounterModel e)=>e is DungeonHex or SandAmbush or ZombieHorde or BloodHunt;
        if(encounters.Count<=first||!Avoid(encounters[first]))return;
        int index=encounters.FindIndex(first+1,e=>!Avoid(e));
        if(index>=0)(encounters[first],encounters[index])=(encounters[index],encounters[first]);
    }
}
[HarmonyPatch(typeof(RelicReward),nameof(RelicReward.Populate))]
internal static class CrystalRewardPatch
{
    private static bool Prefix(RelicReward __instance)
    {
        if(!Game.Active)return true;
        var journey=Journey.Read(__instance.Player);
        if(!journey.CrystalRewardPending)return true;
        journey.CrystalRewardPending=false;
        journey.Save(__instance.Player);
        var relic=ModelDb.Relic<LifeCrystalRelic>().ToMutable();
        AccessTools.Field(typeof(RelicReward),"_relic").SetValue(__instance,relic);
        AccessTools.Field(typeof(RelicReward),"_predeterminedRelic").SetValue(__instance,relic);
        return false;
    }
}

// Lock QueenBee's DASH hit count BEFORE end-of-turn auto-post-play effects (Stampede / HowlFromBeyond) run!
[HarmonyPatch]
internal static class QueenBeeEndTurnLockPatch
{
    private static IEnumerable<MethodBase> TargetMethods() =>
        AccessTools.GetDeclaredMethods(typeof(MegaCrit.Sts2.Core.Combat.CombatManager))
            .Where(m => m.Name == "EndPlayerTurnPhaseOneInternal");

    private static void Prefix()
    {
        var state = MegaCrit.Sts2.Core.Combat.CombatManager.Instance.DebugOnlyGetState();
        if (state == null) return;
        foreach (var e in state.Enemies)
            if (e.IsAlive && e.Monster is QueenBee queen)
                queen.LockDashHits();
    }
}

public sealed class TerraRunHooks : AbstractModel
{
    public override bool ShouldReceiveCombatHooks=>true;
    private static bool ShouldApplyActOneSkip()=>Game.Run is {CurrentActIndex:0} run && TerraConfig.EffectiveSkipActOne(run);
    private static async Task ApplyActOneOneHp(MegaCrit.Sts2.Core.Entities.Creatures.Creature creature)
    {
        if(!ShouldApplyActOneSkip()||!creature.IsEnemy||!creature.IsAlive)return;
        if(creature.MaxHp>1||creature.CurrentHp>1)
            await CreatureCmd.SetMaxAndCurrentHp(creature,1);
    }
    private static async Task ApplyActOneAllEnemies()
    {
        if(!ShouldApplyActOneSkip())return;
        var state=MegaCrit.Sts2.Core.Combat.CombatManager.Instance.DebugOnlyGetState();
        if(state==null)return;
        foreach(var enemy in state.Enemies.ToList())
            await ApplyActOneOneHp(enemy);
    }
    public override Task BeforeCombatStart()=>ApplyActOneAllEnemies();
    public override Task BeforeCombatStartLate()=>ApplyActOneAllEnemies();
    public override Task AfterCreatureAddedToCombat(MegaCrit.Sts2.Core.Entities.Creatures.Creature creature)=>
        ApplyActOneOneHp(creature);
    public override Task AfterPlayerTurnStartLate(PlayerChoiceContext c,Player player)=>ArmDelivery.TryGive(player,true);
    public override Task AfterCardChangedPilesLate(CardModel card,PileType oldPileType,AbstractModel? clonedBy)=>
        oldPileType==PileType.Hand&&card.Owner is {} p?ArmDelivery.TryGive(p,false):Task.CompletedTask;
    public override Task BeforeSideTurnEndVeryEarly(PlayerChoiceContext c,MegaCrit.Sts2.Core.Combat.CombatSide side,IEnumerable<MegaCrit.Sts2.Core.Entities.Creatures.Creature> participants)
    {
        foreach(var t in participants)if(t.Player is {} player)ArmDelivery.Defer(player);
        return Task.CompletedTask;
    }
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<MegaCrit.Sts2.Core.Entities.Players.PlayerCombatState,object> _bridgeGiven=new();
    public override async Task BeforeHandDraw(Player player,PlayerChoiceContext context,MegaCrit.Sts2.Core.Combat.ICombatState combatState)
    {
        if(player.PlayerCombatState is not {} pcs||_bridgeGiven.TryGetValue(pcs,out _)||pcs.TurnNumber!=1||
            combatState.Encounter is not WallEncounter||Journey.Read(player).Bridge!=1)return;
        _bridgeGiven.Add(pcs,new());
        await CardPileCmd.AddToCombatAndPreview<ReinforcedBridge>(player.Creature,PileType.Hand,1,player,CardPilePosition.Top);
    }
}

internal static class Compatibility
{
    private static bool _installed;
    public static void Install(Harmony harmony)
    {
        if(_installed)return;
        var type=AccessTools.TypeByName("IWantItAll.EventSession");
        var method=type==null?null:AccessTools.Method(type,"Eligible");
        if(method!=null){harmony.Patch(method,prefix:new HarmonyMethod(typeof(Compatibility),nameof(ExcludeOwnEvents)));_installed=true;}
    }
    private static bool ExcludeOwnEvents(EventModel model,ref bool __result)
    {
        if(model is not TerraEvent)return true;
        __result=false;return false;
    }
}

[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Localization.LocManager),nameof(MegaCrit.Sts2.Core.Localization.LocManager.Initialize))]
internal static class LateCompatibilityPatch
{
    private static void Prefix()=>Compatibility.Install(new Harmony("terraspire.compatibility"));
}

[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.Combat.NPowerContainer), "UpdatePositions")]
internal static class EaterPowerLayoutPatch
{
    private static readonly System.Reflection.FieldInfo? CreatureField =
        AccessTools.Field(typeof(MegaCrit.Sts2.Core.Nodes.Combat.NPowerContainer), "_creature");
    private static readonly System.Reflection.FieldInfo? NodesField =
        AccessTools.Field(typeof(MegaCrit.Sts2.Core.Nodes.Combat.NPowerContainer), "_powerNodes");

    private static void Postfix(MegaCrit.Sts2.Core.Nodes.Combat.NPowerContainer __instance)
    {
        if (CreatureField?.GetValue(__instance) is not MegaCrit.Sts2.Core.Entities.Creatures.Creature creature ||
            creature.Monster is not EaterSegment)
            return;
        if (NodesField?.GetValue(__instance) is not List<MegaCrit.Sts2.Core.Nodes.Combat.NPower> nodes ||
            nodes.Count == 0)
            return;
        // Keep two rows of counters inside the worm's own lane.
        int cols = Math.Clamp((nodes.Count + 1) / 2, 5, 8);
        float cellW = Math.Min(46f, 264f / cols);
        float iconScale = Math.Min(.94f, cellW / 48f);
        float cellH = 42f * iconScale;
        float startX = cols <= 5 ? 4f : -4f;
        for (int i = 0; i < nodes.Count; i++)
        {
            var p = nodes[i];
            if (!GodotObject.IsInstanceValid(p)) continue;
            int row = i / cols;
            int col = i % cols;
            p.PivotOffset = Vector2.Zero;
            p.Scale = Vector2.One * iconScale;
            p.Position = new Vector2(startX + col * cellW, row * cellH);
        }
    }
}

// Vanilla shake applies to the whole NCreatureVisuals tree, including the scenery.
// Only the jaw rig should recoil, and the stationary eye is a binary shutter.
[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.Combat.NCreature), "AnimShake")]
internal static class WallShakePatch
{
    private static bool Prefix(MegaCrit.Sts2.Core.Nodes.Combat.NCreature __instance)
        => __instance.Entity?.Monster is not (WallOfFlesh or WallEye);
}

[HarmonyPatch]
internal static class QuietEyePatch
{
    // The game added an optional argument to Create. Match by the creature parameter.
    private static IEnumerable<MethodBase> TargetMethods() =>
        AccessTools.GetDeclaredMethods(typeof(MegaCrit.Sts2.Core.Nodes.Vfx.NHitSparkVfx))
            .Where(m => m.Name == "Create" && m.IsStatic &&
                m.ReturnType == typeof(MegaCrit.Sts2.Core.Nodes.Vfx.NHitSparkVfx) &&
                m.GetParameters().FirstOrDefault()?.ParameterType == typeof(MegaCrit.Sts2.Core.Entities.Creatures.Creature));
    private static void Postfix(MegaCrit.Sts2.Core.Entities.Creatures.Creature __0, MegaCrit.Sts2.Core.Nodes.Vfx.NHitSparkVfx? __result)
    {
        if (__0?.Monster is WallEye { Breaking: true } or WallOfFlesh { EyeRecoil: true })
            __result?.Hide();
    }
}

// CreatureCmd requests the default impact shake synchronously after SfxCmd.PlayDamage.
// Consume only that one request, on the same thread and frame. Do not change the
// player's camera preferences, attack effects or the rest of the encounter.
[HarmonyPatch(typeof(SfxCmd), nameof(SfxCmd.PlayDamage))]
internal static class WallImpactCamera
{
    [ThreadStatic] private static ulong? quietFrame;
    private static void Postfix(MonsterModel __0)
    {
        quietFrame = (__0 is WallOfFlesh or WallEye { Breaking: true }) &&
                     MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.IsInProgress == true
                     ? Engine.GetProcessFrames() : null;
    }
    internal static bool AllowShake()
    {
        if (quietFrame is not ulong frame) return true;
        quietFrame = null;
        return frame != Engine.GetProcessFrames();
    }
}

[HarmonyPatch(typeof(MegaCrit.Sts2.Core.Nodes.NGame), nameof(MegaCrit.Sts2.Core.Nodes.NGame.ScreenShake))]
internal static class WallImpactCameraFilter
{
    private static bool Prefix() => WallImpactCamera.AllowShake();
}
