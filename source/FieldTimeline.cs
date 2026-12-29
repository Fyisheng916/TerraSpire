using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace TerraSpire;

// All coordinates are unscaled frame pixels, not offsets from the click bounds.
internal static class FieldTimeline
{
    internal sealed record Event(int frame,string type,float[]? originPx=null,string? side=null,string? effect=null,string? vfx=null);
    internal sealed record Track(int[]? hitFrames=null,int[]? launchFrames=null,float[]? originPx=null,
        string? projectile=null,Event[]? events=null,float[][]? clamp_anchor=null,
        Dictionary<string,int[]>? hitSubsets=null);
    private sealed record Unit(Dictionary<string,Track> states);
    private sealed record Document(Dictionary<string,Unit> units);
    private static readonly Lazy<Document> Data=new(()=>{
        var path=Path.Combine(Entry.Directory,"assets","timing.json");
        return File.Exists(path)?JsonSerializer.Deserialize<Document>(File.ReadAllText(path))!:new(new());
    });
    internal static string Key(FieldEnemy enemy)=>CanonicalKey(enemy is ManEater?"man_eater_whole":enemy.SpriteKey);
    internal static string CanonicalKey(string key)=>key switch
    {
        "worm_head"=>"eater_head",
        "worm_body"=>"eater_body",
        "worm_tail"=>"eater_tail",
        "creeper"=>"brain_eye",
        _=>key
    };
    internal static Track? Get(string unit,string state)=>Data.Value.units.GetValueOrDefault(CanonicalKey(unit))?.states.GetValueOrDefault(state);
    internal static bool Contains(string key)=>Data.Value.units.ContainsKey(CanonicalKey(key));
    internal static readonly Dictionary<string,int> Seen=[];
    internal static void Record(string name,int frame)=>Seen[name]=frame;
    internal static async Task<bool> Move(FieldEnemy enemy,string state,int hits,IReadOnlyList<Creature> targets,Func<int,Task> resolve)
    {
        var node=enemy.Creature.GetCreatureNode();var key=Key(enemy);
        if(node==null||Get(key,state) is not {} t||!HdArt.HasState(node.Visuals,state))return false;
        int[] hit=t.hitSubsets?.GetValueOrDefault(hits.ToString()) ?? t.hitFrames ?? [];
        // Non-attacks have one logical effect marker. Even toxic_mist's launch frame
        // is a visual cue only. Never enter the damage/projectile dispatcher here.
        if(hits==0&&hit.Length==0&&t.events is {Length:>0})
        {
            bool resolved=false;
            var eventMarkers=t.events.Select(x=>x.frame).Distinct().Order().ToArray();
            await HdArt.Timed(node.Visuals,state,eventMarkers,async frame=>{
                if(!enemy.Creature.IsAlive)return;
                foreach(var ev in t.events.Where(x=>x.frame==frame))
                {
                    Record(ev.type,frame);
                    if(ev.vfx is {} fx&&(ev.originPx??t.originPx) is {} point)
                        FieldFx.AtPixel(node,fx,point);
                }
                if(!resolved)
                {
                    resolved=true;
                    await resolve(0);
                }
            });
            if(!resolved&&enemy.Creature.IsAlive&&FieldFx.Alive(node))await resolve(0);
            return true;
        }
        if(hit.Length!=Math.Max(1,hits))return false;
        int[] launch=t.launchFrames??[];var events=t.events??[];
        Task LaunchAsync(int frame)
        {
            if(Array.IndexOf(launch,frame) is int shot&&shot>=0&&t.originPx is {} origin)
            {
                var start=HdArt.Pixel(node.Visuals,origin);
                Record(key+"/"+state+"/launch/"+shot,frame);
                if(t.projectile is {} fx)
                    return Task.WhenAll(targets.Where(x=>x.IsAlive).Select(target=>HdVfx.Launch(node,target.GetCreatureNode(),fx,start,shot)));
                FieldFx.Debris(node,start,state=="lava");
            }
            return Task.CompletedTask;
        }
        void Launch(int frame)=>_=TaskHelper.RunSafely(LaunchAsync(frame));
        // All supplied multi-hit launches coincide with their corresponding damage marker.
        // Keep a single native command so BeforeAttack / AfterAttack and relics fire once per move.
        if(hits>1&&events.Length==0&&launch.All(hit.Contains))
        {
            await HdArt.Timed(node.Visuals,state,[hit[0]],async _=>{
                int index=0;
                enemy.BeforePulse=async ()=>{
                    int i=index++;
                    if(i>=hit.Length)return;
                    if(!await HdArt.NextPulse(node.Visuals,state,hit[i],i+1<hit.Length?hit[i+1]:int.MaxValue))return;
                    await LaunchAsync(hit[i]);Record(key+"/"+state+"/hit/"+i,hit[i]);
                };
                try{await resolve(hits);}finally{enemy.BeforePulse=null;}
            },holdFenceOnTrigger:true);
            return true;
        }
        var markers=hit.Concat(launch).Concat(events.Select(e=>e.frame)).Distinct().Order().ToArray();
        await HdArt.Timed(node.Visuals,state,markers,async frame=>{
            if(!enemy.Creature.IsAlive||!FieldFx.Alive(node))return;
            foreach(var ev in events.Where(x=>x.frame==frame))
            {
                Record(ev.type,frame);
                if(ev.type=="spawn_eye"&&enemy is Drippler parent&&ev.originPx is {} xy)
                {
                    parent.SplitOrigin=HdArt.Pixel(node.Visuals,xy);
                    parent.SplitRight=ev.side=="right";
                }
                if(ev.type=="coil_locked")HdArt.Loop(node.Visuals,"devour_idle");
                if(ev.type=="card_clamp"&&enemy is Crawdad crab)crab.AttachCard();
            }
            if(Array.IndexOf(hit,frame) is int index&&index>=0)
            {
                await LaunchAsync(frame);
                if(!enemy.Creature.IsAlive||!FieldFx.Alive(node))return;
                Record(key+"/"+state+"/hit/"+index,frame);
                await resolve(hits==0?0:1);
                if(enemy is Drippler&&state=="split")HdArt.Loop(node.Visuals,"split_idle");
            }
            else Launch(frame);
        });
        return true;
    }
    // Transitions run independently of combat modifiers. If there is no scene (model tests), still execute the logical callback.
    internal static async Task Transition(FieldEnemy enemy,string state,Func<Event,Task>? atEvent=null)
    {
        var node=enemy.Creature.GetCreatureNode();
        var visual=node?.Visuals;
        var events=Get(Key(enemy),state)?.events??[];
        if(events.Length==0||!HdArt.HasState(visual,state))
        {
            if(atEvent!=null)await atEvent(events.FirstOrDefault()??new Event(0,state));
            HdMoves.Sync(enemy);return;
        }
        bool hadScene=node!=null&&FieldFx.Alive(node);
        bool fired=false;
        await HdArt.Timed(visual!,state,events.Select(x=>x.frame).Distinct().Order().ToArray(),async frame=>{
            if(hadScene&&(!FieldFx.Alive(node)||MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.IsInProgress!=true))return;
            foreach(var ev in events.Where(x=>x.frame==frame))
            {
                Record(ev.type,frame);fired=true;
                HdMoves.Sync(enemy);
                if(node!=null&&FieldFx.Alive(node)&&ev.vfx is {} fx&&(ev.originPx??Get(Key(enemy),state)?.originPx) is {} point)
                    FieldFx.AtPixel(node,fx,point);
                if(atEvent!=null)await atEvent(ev);
            }
        });
        if(!fired&&atEvent!=null&&(!hadScene||(FieldFx.Alive(node)&&MegaCrit.Sts2.Core.Combat.CombatManager.Instance?.IsInProgress==true)))
            await atEvent(events[0]);
    }
}
