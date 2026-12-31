using System.Text.Json;
using Godot;

using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace TerraSpire;

internal static class FieldFx
{
    internal sealed record Effect(int width,int height,float[] pivot,int frames,float fps,bool loop,HdArt.Page[] pages);
    private sealed record Catalog(Dictionary<string,Effect> effects);
    private static readonly Lazy<Catalog> Data=new(()=>{
        string path=Path.Combine(Entry.Directory,"assets","rig","effects.json");
        if(!File.Exists(path))path=Path.Combine(Entry.Directory,"assets","effects.json");
        return File.Exists(path)?JsonSerializer.Deserialize<Catalog>(File.ReadAllText(path))!:new(new());
    });
    internal static IReadOnlyDictionary<string,Effect> Effects=>Data.Value.effects;
    private sealed class Instance(Sprite2D sprite,string id,Effect clip,Func<bool>? active,Action<Sprite2D,float>? update)
    {
        internal readonly Sprite2D Sprite=sprite;
        internal readonly string Id=id;
        internal readonly Effect Clip=clip;
        internal readonly Func<bool>? Active=active;
        internal readonly Action<Sprite2D,float>? Update=update;
        internal readonly double Start=HdArt.ClockSeconds;
        internal HdArt.Page? Page;
        private int last=-1;
        internal void Frame(int frame)
        {
            if(last==frame)return;
            last=frame;
            if(Page==null||frame<Page.first||frame>=Page.first+Page.count)
            {
                Page=Clip.pages.First(p=>frame>=p.first&&frame<p.first+p.count);
                Sprite.Texture=HdArt.Texture(Page.file);
            }
            if(Page.regions?[frame-Page.first] is {Length:6} r){
                Sprite.Offset=new(r[4]-Clip.pivot[0],r[5]-Clip.pivot[1]);
                Sprite.RegionRect=new(r[0],r[1],r[2],r[3]);
            }else Sprite.RegionRect=new(0,(frame-Page.first)*Clip.height,Clip.width,Clip.height);
        }
    }
    private static readonly List<Instance> Active=[];
    internal static readonly Dictionary<string,int> Plays=[];
    internal static bool Alive(Node? n)=>n!=null&&GodotObject.IsInstanceValid(n)&&!n.IsQueuedForDeletion()&&n.IsInsideTree();
    internal static Sprite2D? Play(Node? host,string id,Vector2 pos,float scale=1,Func<bool>? active=null,Action<Sprite2D,float>? update=null)
    {
        if(!Alive(host)||!Effects.TryGetValue(id,out var clip))return null;
        HdArt.EnsureHooked();
        var s=new Sprite2D{Name="TerraFx_"+id,Position=pos,Scale=Vector2.One*scale,ZIndex=6,
            Centered=false,Offset=new(-clip.pivot[0],-clip.pivot[1]),RegionEnabled=true,RegionFilterClipEnabled=true,
            TextureFilter=CanvasItem.TextureFilterEnum.LinearWithMipmaps};
        var item=new Instance(s,id,clip,active,update);item.Frame(0);host!.AddChild(s);Active.Add(item);
        for(int p=1;p<clip.pages.Length;p++)HdArt.QueueFilePrewarm(clip.pages[p].file);
        Plays[id]=Plays.GetValueOrDefault(id)+1;return s;
    }
    internal static void Prewarm(params string[] ids)
    {
        foreach(var id in ids)
            if(Effects.TryGetValue(id,out var clip))
                foreach(var page in clip.pages)HdArt.QueueFilePrewarm(page.file);
    }
    internal static void Tick()
    {
        BorderPair.Tick();
        MeadowWindFx.Tick();
        for(int i=Active.Count-1;i>=0;i--)
        {
            var item=Active[i];var s=item.Sprite;
            if(!Alive(s)){Active.RemoveAt(i);continue;}
            var clip=item.Clip;double elapsed=HdArt.ClockSeconds-item.Start;
            int f=(int)(elapsed*clip.fps+1e-6);
            if((!clip.loop&&f>=clip.frames)||item.Active?.Invoke()==false)
            {s.QueueFree();Active.RemoveAt(i);continue;}
            item.Frame(f%clip.frames);item.Update?.Invoke(s,Math.Min(1,(float)(elapsed*clip.fps/clip.frames)));
        }
    }
    internal static Vector2 Center(NCreature n)=>
        !Alive(n)||!GodotObject.IsInstanceValid(n.Visuals)?Vector2.Zero:
        n.Visuals.GetNodeOrNull<Marker2D>("%CenterPos") is {} m?m.GlobalPosition:n.GlobalPosition;
    internal static void On(Creature target,string id,float scale=1,Func<bool>? active=null)
    {
        if(target.GetCreatureNode() is not {} node||!Alive(node)||!GodotObject.IsInstanceValid(node.Visuals))return;
        var marker=node.Visuals.GetNodeOrNull<Marker2D>("%CenterPos");
        if(marker==null)return;
        Play(marker,id,id switch {"momentum"=>new(70,20),_=>Vector2.Zero},scale,active);
    }
    internal static void Travel(NCreature? source,Vector2 from,Vector2 to,string id)
    {
        if(!Alive(source)||!Effects.TryGetValue(id,out var clip))return;
        double start=HdArt.ClockSeconds;
        double duration=clip.loop?.34:Math.Max(.34,clip.frames/(double)clip.fps);
        var fx=Play(source!.GetParent(),id,Vector2.Zero,.78f,
            ()=>HdArt.ClockSeconds-start<duration,
            (s,_)=>{
                float t=Math.Clamp((float)((HdArt.ClockSeconds-start)/duration),0f,1f);
                s.GlobalPosition=from.Lerp(to,t)+new Vector2(0,-58*Mathf.Sin(t*Mathf.Pi));
                if(id is "queen_poison_needle" or "eater_vile_saliva")
                    s.Rotation=(to-from).Angle()+Mathf.Pi;
            });
        if(fx!=null)fx.GlobalPosition=from;
    }
    internal static async Task TravelAndWait(NCreature? source,Vector2 from,Vector2 to,string id,double duration=.34)
    {
        if(!Alive(source)||!Effects.TryGetValue(id,out _))return;
        double start=HdArt.ClockSeconds;
        var fx=Play(source!.GetParent(),id,Vector2.Zero,.82f,
            ()=>HdArt.ClockSeconds-start<duration,
            (s,_)=>{
                float t=Math.Clamp((float)((HdArt.ClockSeconds-start)/duration),0f,1f);
                s.GlobalPosition=from.Lerp(to,t)+new Vector2(0,-54*Mathf.Sin(t*Mathf.Pi));
                if(id is "queen_poison_needle" or "eater_vile_saliva")
                    s.Rotation=(to-from).Angle()+Mathf.Pi;
            });
        if(fx!=null)fx.GlobalPosition=from;
        await HdArt.Wait(source,duration);
    }
    internal static void Beam(NCreature? source,NCreature? target,string id,float thickness=1f,Vector2? origin=null)
    {
        if(!Alive(source)||!Alive(target)||!Effects.TryGetValue(id,out var clip))return;
        var from=origin??(Center(source!)+new Vector2(-28,0));
        var to=Center(target!);
        var delta=to-from;
        float dist=Math.Max(64f,delta.Length());
        Node? host=MegaCrit.Sts2.Core.Nodes.Rooms.NCombatRoom.Instance;
        if(!Alive(host))host=source!.GetParent();
        var fx=Play(host,id,(from+to)*.5f,1f);
        if(fx==null)return;
        fx.GlobalPosition=(from+to)*.5f;
        fx.Rotation=delta.Angle()+Mathf.Pi;
        fx.Scale=new Vector2(dist/Math.Max(1f,clip.width),thickness);
        fx.ZIndex=30;
        fx.Material=new CanvasItemMaterial{BlendMode=CanvasItemMaterial.BlendModeEnum.Add};
    }
    internal static void AtPixel(NCreature owner,string id,float[] origin)
    {
        if(!Alive(owner)||!GodotObject.IsInstanceValid(owner.Visuals))return;
        var sprite=owner.Visuals.GetNodeOrNull<AnimatedSprite2D>("Visuals/AnimatedSprite2D");
        if(sprite==null||!GodotObject.IsInstanceValid(sprite))return;
        var fx=Play(sprite,id,sprite.ToLocal(HdArt.Pixel(owner.Visuals,origin)));
        if(fx!=null&&id=="imp_absorb_fire")
            fx.Material=new CanvasItemMaterial{BlendMode=CanvasItemMaterial.BlendModeEnum.Add};
    }
    internal static void Wind(MeadowWind wind)=>MeadowWindFx.Show(wind);
    internal static void Debris(NCreature n,Vector2 origin,bool lava)
    {
        if(!Alive(n)||n.GetParent() is not {} parent)return;
        for(int i=-2;i<=2;i++)
        {
            var chip=new Polygon2D{Polygon=[new(-5,-4),new(4,-6),new(7,2),new(-2,6)],ZIndex=4,
                Color=lava?new Color("ff8f39"):new Color("98d4ff")};
            parent.AddChild(chip);chip.GlobalPosition=origin;
            var tween=chip.CreateTween();tween.SetParallel();
            tween.TweenProperty(chip,"position",chip.Position+new Vector2(i*35-25,-96+i*i*17),.33);
            tween.TweenProperty(chip,"rotation",i*2f,.33);tween.TweenProperty(chip,"modulate:a",0f,.33);
            tween.Chain().TweenCallback(Callable.From(chip.QueueFree));
        }
    }
}
