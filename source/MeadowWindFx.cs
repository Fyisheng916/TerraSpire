using Godot;
using System.Text.Json;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace TerraSpire;

// One continuous field per combat. The visual velocity never feeds back into damage.
internal sealed class MeadowWindFx
{
    private sealed record Timing(float decelSec,float calmPauseSec,float accelSec);
    private sealed record Wisp(string layer,string file,float recommendedOpacity,float uvSpeedPerSec,float[] yRangeNorm);
    private sealed record Layers(Wisp[] dualParallaxRecommended);
    private sealed record Item(string individualFile,float weight,float[] scaleRange);
    private sealed record Particles(Item[] items);
    private sealed record Config(Timing transitionTiming,Layers wispTextures,Particles particles);
    private static readonly Lazy<Config> Settings=new(()=>JsonSerializer.Deserialize<Config>(File.ReadAllText(
        Path.Combine(Entry.Directory,"assets","environment.json")))!);
    private const string Code="""
        shader_type canvas_item;
        render_mode unshaded;
        uniform float displacement;
        uniform float opacity;
        void fragment() {
            vec2 uv = UV;
            uv.x -= displacement;
            float fade = smoothstep(0.0,0.12,uv.y) * (1.0-smoothstep(0.82,1.0,uv.y));
            vec4 ink = texture(TEXTURE,uv);
            COLOR = vec4(ink.rgb,ink.a*fade*opacity);
        }
        """;
    private sealed class Band(ShaderMaterial shader,Wisp spec)
    {
        private float _offset;
        internal void Advance(float travel)
        {
            _offset=Mathf.PosMod(_offset+spec.uvSpeedPerSec*travel,1f);
            shader.SetShaderParameter("displacement",_offset);
        }
    }
    private sealed class Flake(Sprite2D sprite,float x,float y,float speed,float phase,float drift)
    {
        private float _x=x;
        private readonly float _speed=speed;
        private float _vx=speed;
        internal void Advance(float dt,float velocity,float age,Vector2 size)
        {
            _vx=Mathf.Lerp(_vx,_speed*velocity,1-Mathf.Exp(-24*dt));
            _x=Mathf.PosMod(_x+_vx*dt+.04f,1.08f)-.04f;
            float t=phase+age*drift;
            sprite.Position=new(_x*size.X,(y+.013f*Mathf.Sin(t)+.006f*Mathf.Sin(2.1f*t))*size.Y);
            sprite.Rotation=.52f*Mathf.Sin(t)+.32f*velocity;
        }
    }
    internal static MeadowWindFx? Current {get;private set;}
    private readonly MeadowWind _power;
    private readonly TextureRect _background;
    internal readonly Node2D Root=new(){Name="TerraMeadowWind"};
    private readonly List<Band> _bands=[];
    private readonly List<Flake> _flakes=[];
    private double _last=HdArt.ClockSeconds;
    private float _age,_elapsed,_start;
    internal float Velocity {get;private set;}
    internal int Direction {get;private set;}
    private MeadowWindFx(TextureRect bg,MeadowWind power)
    {
        _power=power;_background=bg;bg.AddChild(Root);
        Direction=power.Tailwind?1:-1;Velocity=_start=Direction;_elapsed=1;
        Root.TreeExiting+=()=>{if(Current==this)Current=null;};
        var cfg=Settings.Value;
        var rng=new System.Random(14807); // Never advance a gameplay RNG for decoration.
        var shader=new Shader{Code=Code};
        foreach(var spec in cfg.wispTextures.dualParallaxRecommended)
        {
            bool far=spec.layer=="far";
            var material=new ShaderMaterial{Shader=shader};
            material.SetShaderParameter("opacity",spec.recommendedOpacity);
            var rect=new TextureRect{Name="Wind_"+spec.layer,Texture=HdArt.Texture(spec.file),Material=material,
                ExpandMode=TextureRect.ExpandModeEnum.IgnoreSize,MouseFilter=Control.MouseFilterEnum.Ignore,
                TextureFilter=CanvasItem.TextureFilterEnum.LinearWithMipmaps,TextureRepeat=CanvasItem.TextureRepeatEnum.Enabled};
            Root.AddChild(rect);
            void Layout()
            {
                if(!GodotObject.IsInstanceValid(rect)||!GodotObject.IsInstanceValid(bg))return;
                rect.Position=new(0,bg.Size.Y*spec.yRangeNorm[0]);
                rect.Size=new(bg.Size.X,bg.Size.Y*(spec.yRangeNorm[1]-spec.yRangeNorm[0]));
            }
            Layout();bg.Resized+=Layout;rect.TreeExiting+=()=>{if(GodotObject.IsInstanceValid(bg))bg.Resized-=Layout;};
            _bands.Add(new(material,spec));
            for(int i=0;i<(far?26:14);i++)
            {
                float p=rng.NextSingle();var item=cfg.particles.items.FirstOrDefault(x=>(p-=x.weight)<=0)??cfg.particles.items[^1];
                float scale=Mathf.Lerp(item.scaleRange[0],item.scaleRange[1],rng.NextSingle())*(far?.73f:1f);
                var flake=new Sprite2D{Texture=HdArt.Texture(item.individualFile),Scale=Vector2.One*scale,
                    TextureFilter=CanvasItem.TextureFilterEnum.LinearWithMipmaps,Modulate=new(1,1,1,far?.50f:.72f)};
                Root.AddChild(flake);
                _flakes.Add(new(flake,rng.NextSingle(),(far?.10f:.18f)+.54f*rng.NextSingle(),
                    (far?.055f:.137f)*(.77f+.46f*rng.NextSingle()),rng.NextSingle()*Mathf.Tau,1.3f+rng.NextSingle()));
            }
        }
        Advance(0);
    }
    internal static void Show(MeadowWind power)
    {
        HdArt.EnsureHooked();
        var room=NCombatRoom.Instance;
        if(!FieldFx.Alive(room)||HarmonyLib.AccessTools.Property(typeof(NCombatRoom),"BgContainer")?.GetValue(room) is not Control bg||
            bg.GetNodeOrNull<TextureRect>("TerraBiome") is not {} art)return;
        if(Current==null||Current._background!=art)
        {
            Current?.Release();Current=new(art,power);
        }
        Current.Turn(power.Tailwind?1:-1);
    }
    private void Release()
    {
        if(FieldFx.Alive(Root)){Root.Hide();Root.QueueFree();}
        if(Current==this)Current=null;
    }
    internal void Turn(int sign)
    {
        if(Direction==sign)return;
        _start=Velocity;_elapsed=0;Direction=sign;
    }
    internal static void Tick()
    {
        if(Current is not {} fx)return;
        bool anyWind=fx._power.IsMutable&&fx._power.Owner?.CombatState?.Players.Any(p=>p.Creature.HasPower<MeadowWind>())==true;
        if(!FieldFx.Alive(fx.Root)||!GodotObject.IsInstanceValid(fx._background)||!anyWind){fx.Release();return;}
        var now=HdArt.ClockSeconds;fx.Advance((float)(now-fx._last));fx._last=now;
    }
    private void Advance(float dt)
    {
        var cfg=Settings.Value.transitionTiming;
        _elapsed+=dt;_age+=dt;
        float t=_elapsed-cfg.decelSec-cfg.calmPauseSec;
        Velocity=_elapsed<cfg.decelSec?_start*(1-Mathf.SmoothStep(0,cfg.decelSec,_elapsed)):
            t<=0?0:Direction*Mathf.SmoothStep(0,cfg.accelSec,t);
        foreach(var band in _bands)band.Advance(Velocity*dt);
        var size=_background.Size;
        foreach(var flake in _flakes)flake.Advance(dt,Velocity,_age,size);
    }
}
