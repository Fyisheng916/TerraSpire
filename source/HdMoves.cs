using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace TerraSpire;

internal static class HdMoves
{
    internal static int Pulses(TerraMonster monster,string id)=>
        monster is Skeletron&&id=="SPIN"?4:monster is WallOfFlesh&&id=="LASER"?3:1;
    internal static async Task Perform(TerraMonster monster,string id,int hits,
        IReadOnlyList<Creature> targets,Func<int,Task> resolve)
    {
        var node=monster.Creature.GetCreatureNode();var visuals=node?.Visuals;
        if(monster is WallOfFlesh&&id=="LASER"&&node!=null)
        {await HdArt.WallLaser(node,targets,()=>resolve(1));return;}
        // Cross-screen charge/swoop/ram animations (modular & 100% reversible via CrossScreenCharge.Enabled).
        // The queen uses her original single pass. One resolve(n) preserves multi-hit bookkeeping.
        if(monster is QueenBee&&id=="DASH"&&await CrossScreenCharge.TryPerform(monster,id,hits,targets,resolve))return;
        using var projection=MindFx.Create(monster,id,targets);
        Action<float>? spell=projection==null?null:projection.Draw;
        if(HdArt.Rig(visuals) is {} rig)rig.ActionId=id;
        else if(await CrossScreenCharge.TryPerform(monster,id,hits,targets,resolve))
            return;
        string? state=State(monster,id,hits);
        if(monster is FieldEnemy field)
        {
            var skill=field.AnimationKey(id);
            if(await FieldTimeline.Move(field,skill,hits,targets,resolve,spell))return;
            if(HdArt.HasState(visuals,skill))state=skill;
            else if(hits==0)state=null;
        }
        if(state==null){await resolve(hits);return;}
        int[]? frames=monster is Skeletron&&id=="SPIN"?[6,9,12,15]:
            monster is Skeletron&&id=="SKULL"?[9,13,17]:
            monster is Skeletron&&id=="CURSE"?[9,15]:
            monster is QueenBee&&id=="STING"?[14,22]:
            monster is WallEye&&id=="LASER"?(hits<=1?[11]:hits==2?[11,22]:[11,18,25]):
            monster is WallEye&&id=="DEATHRAY"?[20]:
            monster is WallOfFlesh&&id=="MID_BREATH"?[14,24]:
            monster is WallOfFlesh&&id=="CLOSE_ROAR"?[12,20,28]:
            monster is Brain&&id=="TEAR"?[13,20,27]:
            monster is Creeper&&id=="DOUBLE"?[11,24]:
            monster is FieldEnemy?HdArt.Markers(visuals,state,hits):null;
        var path=Godot.Vector2.Zero;
        if(CrossScreenCharge.Enabled&&hits>0&&monster is QueenBee or Creeper or SkeletronHand or Hungry
            &&id is "DASH" or "CHARGE" or "DOUBLE" or "BITE" or "SWEEP" or "SLAP" or "RAGE_BITE"
            &&HdArt.Sprite(visuals) is {} spr&&targets.FirstOrDefault(t=>t.IsAlive)?.GetCreatureNode() is {} victim)
        {
            path=spr.ToLocal(FieldFx.Center(victim));
            path.X+=monster switch{QueenBee=>119,Creeper=>138,SkeletronHand=>115,_=>132};
        }
        await HdArt.Action(visuals,state,async ()=>
        {
            if(monster is QueenBee&&id=="STING"&&FieldFx.Alive(node))
            {
                var from=FieldFx.Center(node!);
                var flights=new List<Task>();
                foreach(var target in targets.Where(t=>t.IsAlive))
                    if(target.GetCreatureNode() is {} tn&&FieldFx.Alive(tn))
                        flights.Add(FieldFx.TravelAndWait(node,from,FieldFx.Center(tn),"queen_poison_needle",.18));
                if(flights.Count>0)await Task.WhenAll(flights);
                if(!FieldFx.Alive(node)||MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.IsInProgress!=true)return;
                foreach(var target in targets.Where(t=>t.IsAlive))
                    FieldFx.On(target,"queen_poison_mist",.72f);
            }
            else if(monster is QueenBee&&id=="DASH")
            {
                FieldFx.On(monster.Creature,"queen_dash_trail",.88f);
            }
            else if(monster is QueenBee&&id=="GUARD")
            {
                FieldFx.On(monster.Creature,"queen_honey_guard",.92f);
            }
            else if(monster is QueenBee&&id=="GUARD_SUMMON")
            {
                FieldFx.On(monster.Creature,"queen_bee_swarm",.90f);
                FieldFx.On(monster.Creature,"queen_honey_guard",.75f);
            }
            else if(monster is WallEye wallEye&&wallEye.Open&&id is "LASER" or "DEATHRAY"&&node!=null)
            {
                foreach(var target in targets.Where(t=>t.IsAlive))
                    if(target.GetCreatureNode() is {} tn)
                        FieldFx.Beam(node,tn,id=="DEATHRAY"?"wall_deathray_beam":"wall_laser_beam",id=="DEATHRAY"?1.05f:.90f);
            }
            else if(monster is WallOfFlesh&&id is "REMOTE_BREATH" or "MID_BREATH" or "CLOSE_ROAR"&&node!=null)
            {
                foreach(var target in targets.Where(t=>t.IsAlive))
                {
                    if(id!="CLOSE_ROAR")
                        await HdVfx.Launch(node,target.GetCreatureNode(),"imp_fireball",FieldFx.Center(node),0);
                    FieldFx.On(target,"fire_burst",id=="CLOSE_ROAR"?.72f:.82f);
                }
            }
            else if(monster is EaterSegment&&id=="SPIT"&&FieldFx.Alive(node))
            {
                var from=WormMotion.Mouth(node!);
                var flights=new List<Task>();
                foreach(var target in targets.Where(t=>t.IsAlive))
                    if(target.GetCreatureNode() is {} tn&&FieldFx.Alive(tn))
                        flights.Add(FieldFx.TravelAndWait(node,from,FieldFx.Center(tn),"eater_vile_saliva",.34));
                if(flights.Count>0)await Task.WhenAll(flights);
                if(!FieldFx.Alive(node)||MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.IsInProgress!=true)return;
            }
            else
            {
                string? vfx=Projectile(monster,id);
                if(vfx!=null)
                    foreach(var target in targets.Where(t=>t.IsAlive))
                        if(node!=null)await HdVfx.Launch(node,target.GetCreatureNode(),vfx,FieldFx.Center(node),0);
            }
            if(monster is WallOfFlesh && id is "MID_BITE" or "CLOSE_BITE")
                BattleAccents.Hit(targets,id=="CLOSE_BITE"?"maw_rage":"maw");
            await resolve(frames!=null?1:hits);
        },frames,path,spell);
    }
    private static string? State(TerraMonster monster,string id,int hits)=>monster switch
    {
        Brain when id=="WARP"=>"teleport",
        Brain when id=="DISTURB"=>"confusion_pulse",
        Brain when id=="EYE_POWER"=>"eye_spawn",
        Brain when id=="EYE_GUARD"=>"eye_guard",
        Brain when id=="CHARGE"=>"phantom_charge",
        Brain when id=="TEAR"=>"attack",
        Brain when id=="DISTURB_PHASE"=>"buffer_pulse",
        Brain when id=="AWAKEN"=>"buffer_pulse",
        Creeper when id=="CHARGE"=>"dash",
        Creeper when id=="DOUBLE"=>"double_dash",
        Creeper when id=="WEAKEN"=>"debuff",
        Creeper when id=="WOUND"=>"shuffle",
        Creeper when id=="BITE_WEAK"=>"bite_weak",
        Creeper when id=="BITE"=>"bite",
        FireImp when id=="TELEPORT"=>"teleport_blink",
        FireImp when id=="FIZZLE"=>null,
        Skeletron when id=="SPIN"=>"spin_attack",
        Skeletron when id=="HAND_STUN"=>"dizzy_recover",
        ArmedZombie when id=="RAISE"=>null,
        RaincoatZombie when id=="COVER"=>null,
        GraniteGolem when id=="CURL"=>null,
        SkeletronHand hand when id is "GATHER" or "COVER"=>hand.PositionIndex==2?"right_shield_head":"shield_head",
        SkeletronHand hand=>hand.PositionIndex==2?"right_attack":"attack",
        Hungry when id=="GUARD"=>"guard",
        Hungry when id=="BITE"=>"bite",
        Hungry when id=="RAGE_BITE"=>"rage_bite",
        Hungry when id=="DORMANT"=>null,
        WallOfFlesh when id=="REMOTE_BREATH"=>"deep_breath",
        WallOfFlesh when id=="REMOTE_SUMMON"=>"summon_spawn",
        WallOfFlesh when id=="REMOTE_TONGUE"=>"tongue_lash",
        WallOfFlesh when id=="MID_BITE"=>"mouth_bite",
        WallOfFlesh when id=="MID_BREATH"=>"hell_breath",
        WallOfFlesh when id=="MID_SUPPLY"=>"summon_spawn",
        WallOfFlesh when id=="MID_TONGUE"=>"tongue_lash",
        WallOfFlesh when id=="CLOSE_BITE"=>"berserk_bite",
        WallOfFlesh when id=="CLOSE_ROAR"=>"flesh_roar",
        WallEye when id=="LASER"=>"laser",
        WallEye when id=="DEATHRAY"=>"deathray",
        WallEye when id=="DORMANT"=>null,
        FlyingFish when hits==0=>null,
        Drippler when id=="HOVER"=>null,
        EaterSegment when id=="BITE"=>"heavy_bite",
        EaterSegment when id=="SPIT"=>"attack",
        EaterSegment when id=="REST"=>null,
        Demon or AngryDandelion or Antlion or DarkCaster or GoblinSorcerer=>"cast",
        FireImp=>"cast",
        QueenBee when id=="STING"=>"sting",
        QueenBee when id=="DASH"=>"dash",
        QueenBee when id=="GUARD"=>"guard",
        QueenBee when id=="GUARD_SUMMON"=>"summon",
        HoneyBee when id=="BREW"=>"brew",
        HoneyBee when id=="GUARD"=>"guard",
        HoneyBee when id=="STING"=>"sting",
        HoneyBee when id=="DORMANT"=>null,
        HoneySac=>null,
        _=>"attack"
    };
    private static string? Projectile(TerraMonster monster,string id)=>monster switch
    {
        SlimedZombie when id=="STICK"=>"sticky_slime_glob",
        Harpy when id is "FEATHERS" or "WINGS"=>"harpy_feather",
        Hornet when id=="VOLLEY"=>"hornet_stinger",
        DemonScythe when id=="SLASH"=>"demon_scythe",
        AngryDandelion when id=="SEEDS"=>"dandelion_seed",
        Antlion when id!="COVER"=>"sand_ball",
        FireImp when id is "FIRE" or "MARK"=>"imp_fireball",
        DarkCaster when id is "WATER" or "WATER2"=>"water_sphere",
        DarkCaster when id=="SHADOW"=>"shadow_orb",
        Skeletron when id=="CURSE"=>"shadow_orb",
        GoblinSorcerer when id is "ORB" or "BOLT"=>"chaos_ball",
        _=>null
    };
    internal static void Sync(TerraMonster monster)=>
        HdArt.Loop(monster.Creature.GetCreatureNode()?.Visuals,monster.VisualLoopState);
}
