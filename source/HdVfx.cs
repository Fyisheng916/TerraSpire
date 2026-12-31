using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace TerraSpire;

internal static class HdVfx
{
    internal static readonly Dictionary<string,int> SpawnCounts=[];
    private static Dictionary<string,string>? _files;
    private static Dictionary<string,string> Files
    {
        get
        {
            if(_files!=null)return _files;
            _files=[];
            string path=Path.Combine(Entry.Directory,"assets","animations.json");
            if(!File.Exists(path))return _files;
            using var json=JsonDocument.Parse(File.ReadAllText(path));
            foreach(var unit in json.RootElement.GetProperty("units").EnumerateObject())
                foreach(var vfx in unit.Value.GetProperty("vfx").EnumerateObject())
                    _files[vfx.Name]=vfx.Value.GetString()!;
            return _files;
        }
    }
    private static Sprite2D? Make(Node parent,string key,float size)
    {
        if(FieldFx.Effects.ContainsKey(key))return null;
        if(!Files.TryGetValue(key,out var file))return null;
        var texture=key=="demon_scythe"&&MotionRig.Has(key)?HdArt.Texture(MotionRig.Proxy(key)):Art.Texture(file);
        var sprite=new Sprite2D
        {
            Name="TerraVfx_"+key,
            Texture=texture,Scale=Vector2.One*(size/Math.Max(texture.GetWidth(),texture.GetHeight())),
            TextureFilter=CanvasItem.TextureFilterEnum.LinearWithMipmaps,ZIndex=30
        };
        SpawnCounts[key]=SpawnCounts.GetValueOrDefault(key)+1;
        parent.AddChild(sprite);return sprite;
    }
    internal static async Task Burst(NCreature? source,string key,bool atTarget=false)
    {
        if(source==null||!GodotObject.IsInstanceValid(source)||!source.IsInsideTree())return;
        var sprite=Make(source.GetParent(),key,95);
        if(sprite==null)return;
        sprite.GlobalPosition=source.Visuals.GetNode<Marker2D>("%CenterPos").GlobalPosition+
            (atTarget?Vector2.Zero:new Vector2(-65,-10));
        var initial=sprite.Scale;
        double duration=key=="venom_splatter"?.22:.25;
        double started=HdArt.ClockSeconds;
        try
        {
            for(double time=0;time<duration;time=HdArt.ClockSeconds-started)
            {
                float t=(float)(time/duration);sprite.Scale=initial*(1+t*.7f);
                sprite.Modulate=new Color(1,1,1,1-t);
                await HdArt.Wait(sprite,.000001);
                if(!GodotObject.IsInstanceValid(sprite)||!sprite.IsInsideTree())return;
            }
        }
        finally{if(GodotObject.IsInstanceValid(sprite))sprite.QueueFree();}
    }
    internal static async Task Projectile(NCreature? source,NCreature? target,string key,int count=1)
    {
        if(!FieldFx.Alive(source)||!FieldFx.Alive(target))return;
        // Cap visuals, not damage. Multi-hit water/fire/feather moves retain their
        // real hit counts in DamageCmd and only launch the remaining projectiles.
        int clamped=Math.Clamp(count,0,4);
        for(int i=0;i<clamped;i++)
        {
            if(!FieldFx.Alive(source)||!FieldFx.Alive(target))return;
            _ = TaskHelper.RunSafely(Fly(source!,target!,key,i));
            if(i<clamped-1)await HdArt.Wait(source,.055);
        }
    }
    internal static Task Launch(NCreature source,NCreature? target,string key,Vector2 origin,int index)=>
        !FieldFx.Alive(source)||!FieldFx.Alive(target)?Task.CompletedTask:Fly(source,target!,key,index,origin);
    private static async Task Fly(NCreature source,NCreature target,string key,int index,Vector2? origin=null)
    {
        if(!FieldFx.Alive(source)||!FieldFx.Alive(target))return;
        var sprite=Make(source.GetParent(),key,key=="demon_scythe"?85:65);
        if(sprite==null)return;
        Vector2 start=origin??(FieldFx.Center(source)+new Vector2(-25,-index*9));
        if(key=="shadow_orb")sprite.Modulate=new Color(.68f,.45f,1f);
        Vector2 end=FieldFx.Center(target)+new Vector2(0,(index-1)*12);
        double hover=key=="demon_scythe"?.18:0,duration=(origin.HasValue?.15:.32)+hover;
        sprite.GlobalPosition=start;
        double started=HdArt.ClockSeconds;
        try
        {
            double time=0;
            while(time<duration&&GodotObject.IsInstanceValid(sprite)&&sprite.IsInsideTree())
            {
                float t=Math.Clamp((float)((time-hover)/(duration-hover)),0,1);
                if(key=="demon_scythe")t*=t;
                var pos=start.Lerp(end,t);
                if(key is "sand_ball" or "slime_glob" or "sticky_slime_glob")
                    pos.Y-=4*t*(1-t)*(key=="sand_ball"?115:55);
                if(key=="dandelion_seed")pos.Y+=Mathf.Sin(t*Mathf.Tau*1.5f+index)*16;
                sprite.GlobalPosition=pos;
                sprite.Rotation=key switch
                {
                    "demon_scythe"=>(float)time*Mathf.Tau*2,
                    "water_sphere" or "sand_ball"=>(float)time*Mathf.Tau,
                    "chaos_ball"=>-(float)time*Mathf.Tau,
                    _=>(end-start).Angle()+Mathf.Pi
                };
                await HdArt.Wait(sprite,.000001);
                if(!GodotObject.IsInstanceValid(sprite))return;
                time=HdArt.ClockSeconds-started;
            }
            if(!origin.HasValue&&key=="hornet_stinger"&&GodotObject.IsInstanceValid(target))
                _ = TaskHelper.RunSafely(Burst(target,"venom_splatter",true));
        }
        finally{if(GodotObject.IsInstanceValid(sprite))sprite.QueueFree();}
    }
    internal static async Task Laser(AnimatedSprite2D eye,NCreature? target)
    {
        if(!FieldFx.Alive(eye)||!FieldFx.Alive(target))return;
        Node? host=MegaCrit.Sts2.Core.Nodes.Rooms.NCombatRoom.Instance;
        if(!FieldFx.Alive(host))host=eye.GetParent();
        if(host==null)return;
        var beam=Make(host,"wall_laser",100);
        if(beam==null)return;
        var start=eye.GlobalPosition+new Vector2(-25,0);
        float end=FieldFx.Center(target!).X;
        float width=Math.Max(10,start.X-end);
        beam.GlobalPosition=new((start.X+end)/2,start.Y);
        beam.GlobalScale=new(width/beam.Texture.GetWidth(),42f/beam.Texture.GetHeight());
        try
        {
            await HdArt.Wait(beam,.07);
            if(GodotObject.IsInstanceValid(beam))beam.Modulate=new(1,1,1,.45f);
            await HdArt.Wait(beam,.07);
        }
        finally{if(GodotObject.IsInstanceValid(beam))beam.QueueFree();}
    }
}
