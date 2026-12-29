using Godot;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using System.Text.Json;

namespace TerraSpire;

public static class Art
{
    private sealed record SpriteInfo(string file, int frames, int width, int frame_height,float fps=6);
    private sealed class Clock(AnimatedSprite2D sprite,string key,int count,float fps)
    {
        internal readonly WeakReference<AnimatedSprite2D> Sprite=new(sprite);
        internal string Key=key;
        internal int First,Count=count;
        internal float Fps=fps;
        internal bool Loop=true;
        internal double Elapsed;
    }
    private static readonly List<Clock> Clocks=[];
    private static bool _clockHooked;
    private static Dictionary<string,SpriteInfo> Sprites=>_sprites??=JsonSerializer.Deserialize<Dictionary<string,SpriteInfo>>(
        File.ReadAllText(Path.Combine(Entry.Directory,"assets","sprites.json")))!;
    private static Dictionary<string,SpriteInfo>? _sprites;
    private static readonly Dictionary<string, Texture2D> Textures = new();
    private static readonly Dictionary<(string,int),Texture2D> FrameCache=[];
    public static Texture2D Texture(string file)
    {
        if(file.StartsWith("hd/",StringComparison.Ordinal))return HdArt.Texture(file);
        if (Textures.TryGetValue(file, out var result) && GodotObject.IsInstanceValid(result)) return result;
        using var image = Image.LoadFromFile(Path.Combine(Entry.Directory, "assets", file));
        if (image == null || image.IsEmpty()) throw new FileNotFoundException("TerraSpire asset missing: " + file);
        return Textures[file] = ImageTexture.CreateFromImage(image);
    }
    public static NCreatureVisuals Visuals(string spriteKey, float height, bool flying = false)
    {
        if(HdArt.Has(spriteKey))return HdArt.Visuals(spriteKey,height,flying);
        spriteKey=spriteKey switch
        {
            "queen_bee" when !Sprites.ContainsKey(spriteKey) => "hornet",
            "bee" when !Sprites.ContainsKey(spriteKey) => "eye",
            "honey_sac" when !Sprites.ContainsKey(spriteKey) => "slimed_zombie",
            "wall_eye" when !Sprites.ContainsKey(spriteKey) => "eye",
            _=>spriteKey
        };
        var info = Sprites[spriteKey];
        var root = new NCreatureVisuals { Name = "TerraVisuals" };
        var body = new Node2D { Name = "Visuals" };
        Add(root, body, "Visuals");
        bool worm=spriteKey.StartsWith("worm_",StringComparison.Ordinal);
        float maxWidth=spriteKey=="armed_zombie"?480:spriteKey is "harpy" or "crawdad"?400:spriteKey is "bat" or "hornet" or "eye_fish"?280:
            spriteKey=="eye"?230:spriteKey=="flying_fish"?220:spriteKey=="creeper"?180:340;
        float scale = Math.Min(height / info.frame_height,maxWidth/info.width);
        float h=worm?info.width*scale:info.frame_height*scale;
        float w=worm?info.frame_height*scale:info.width*scale;
        float lift=flying?35:0;
        var animation = new AnimatedSprite2D
        {
            Name = "AnimatedSprite2D", TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
            Position = new(0, -h/2-lift), Scale = Vector2.One * scale,
        };
        var frames = new SpriteFrames();
        frames.RemoveAnimation("default");
        foreach (var name in new[] { "idle_loop", "Idle", "Attack", "attack", "Cast", "cast", "Hit", "hurt", "Dead", "die" })
        {
            frames.AddAnimation(name);
            frames.SetAnimationSpeed(name,info.fps);
            frames.SetAnimationLoop(name, true);
            for (int i = 0; i < info.frames; i++)
                frames.AddFrame(name,Frame(spriteKey,i));
        }
        animation.SpriteFrames = frames;
        if(worm)animation.Rotation=-Mathf.Pi/2;
        body.AddChild(animation);
        animation.Play("idle_loop");
        animation.Pause();
        Clocks.Add(new(animation,spriteKey,info.frames,info.fps));
        if(!_clockHooked){((SceneTree)Engine.GetMainLoop()).ProcessFrame+=Animate;_clockHooked=true;}
        float width=Math.Max(worm?120:180,w);
        if(spriteKey=="armed_zombie")width=Math.Min(width,300);
        Add(root, new Control { Position = new(-width/2,-h-lift), Size = new(width,h+lift) }, "Bounds");
        Add(root, new Marker2D { Position = new(0,-h-lift-60) }, "IntentPos");
        Add(root, new Marker2D { Position = new(0,-h/2-lift) }, "CenterPos");
        Add(root, new Marker2D { Position = new(0,-h-lift-20) }, "OrbPos");
        if(spriteKey=="brain")UseFrames(root,"brain",0,4);
        if(spriteKey=="granite")UseFrames(root,"granite",0,12);
        if(spriteKey=="shelly")UseFrames(root,"shelly",0,4);
        if(spriteKey=="dandelion")UseFrames(root,"dandelion",0,9);
        if(worm)
        {
            root.GetNode<Control>("%Bounds").Position=new(-76,-190);
            root.GetNode<Control>("%Bounds").Size=new(152,210);
            root.GetNode<Marker2D>("%IntentPos").Position=new(0,-215);
        }
        return root;
    }
    public static void TiltWorm(NCreatureVisuals? visuals,float angle)
    {
        if(visuals!=null&&GodotObject.IsInstanceValid(visuals)&&visuals.GetNodeOrNull<AnimatedSprite2D>("Visuals/AnimatedSprite2D") is {} sprite)
            sprite.Rotation=(HdArt.IsHd(visuals)?0:-Mathf.Pi/2)+angle;
    }
    private static void Animate()
    {
        if(((SceneTree)Engine.GetMainLoop()).Paused||CombatManager.Instance?.IsPaused==true)return;
        for(int i=Clocks.Count-1;i>=0;i--)
        {
            var clock=Clocks[i];
            if(!clock.Sprite.TryGetTarget(out var sprite)||!GodotObject.IsInstanceValid(sprite))
            {Clocks.RemoveAt(i);continue;}
            if(!sprite.IsInsideTree()||sprite.SpriteFrames==null)continue;
            Advance(clock,sprite,Math.Clamp(sprite.GetProcessDeltaTime(),0.0,0.05));
        }
    }
    private static void Advance(Clock clock,AnimatedSprite2D sprite,double seconds)
    {
        clock.Elapsed+=Math.Max(0,seconds);
        int count=sprite.SpriteFrames.GetFrameCount(sprite.Animation);
        if(count>0)
        {
            long frame=(long)Math.Floor(clock.Elapsed*clock.Fps+1e-7);
            sprite.Frame=clock.Loop?(int)(frame%count):(int)Math.Min(frame,count-1);
        }
    }
    internal static void AdvanceForTest(AnimatedSprite2D sprite,double seconds)
    {
        var clock=Clocks.Single(c=>c.Sprite.TryGetTarget(out var current)&&current==sprite);
        Advance(clock,sprite,seconds);
    }
    public static Texture2D Frame(string key,int index)
    {
        if(FrameCache.TryGetValue((key,index),out var existing)&&GodotObject.IsInstanceValid(existing))return existing;
        var info=Sprites[key];
        return FrameCache[(key,index)]=new AtlasTexture{Atlas=Texture(info.file),Region=new Rect2(0,index*info.frame_height,info.width,info.frame_height)};
    }
    public static void UseFrames(NCreatureVisuals? visuals,string key,int start,int count)
    {
        if(HdArt.IsHd(visuals))return;
        SetFrames(visuals,key,start,count,Sprites[key].fps,true);
    }
    public static void PlayOnce(NCreatureVisuals? visuals,string key,int start,int count,float fps)
    {
        if(HdArt.IsHd(visuals))return;
        SetFrames(visuals,key,start,count,fps,false,true);
    }
    private static void SetFrames(NCreatureVisuals? visuals,string key,int start,int count,float fps,bool loop,bool restart=false)
    {
        if(visuals==null||!GodotObject.IsInstanceValid(visuals)||visuals.GetNodeOrNull<AnimatedSprite2D>("Visuals/AnimatedSprite2D") is not {} sprite)return;
        if(start<0||count<=0||start+count>Sprites[key].frames||fps<=0)
            throw new ArgumentOutOfRangeException(nameof(start),"Invalid frame range for "+key);
        var clock=Clocks.FirstOrDefault(c=>c.Sprite.TryGetTarget(out var current)&&current==sprite);
        if(!restart&&clock!=null&&clock.Key==key&&clock.First==start&&clock.Count==count&&clock.Fps==fps&&clock.Loop==loop)return;
        foreach(var name in sprite.SpriteFrames.GetAnimationNames())
        {
            while(sprite.SpriteFrames.GetFrameCount(name)>0)sprite.SpriteFrames.RemoveFrame(name,0);
            for(int i=start;i<start+count;i++)sprite.SpriteFrames.AddFrame(name,Frame(key,i));
            sprite.SpriteFrames.SetAnimationSpeed(name,fps);
            sprite.SpriteFrames.SetAnimationLoop(name,loop);
        }
        if(clock!=null)
        {clock.Key=key;clock.First=start;clock.Count=count;clock.Fps=fps;clock.Loop=loop;clock.Elapsed=0;}
        sprite.Frame=0;
    }
    public static void ChangeWorm(NCreatureVisuals? visuals,string key)
    {
        if(visuals==null||!GodotObject.IsInstanceValid(visuals))return;
        if(HdArt.IsHd(visuals)){HdArt.ChangeWorm(visuals,key,false);return;}
        if(visuals.Body.GetNodeOrNull<AnimatedSprite2D>("AnimatedSprite2D") is not {} sprite)return;
        sprite.Scale=Vector2.One*(198f/Sprites[key].frame_height);
        SetFrames(visuals,key,0,1,Sprites[key].fps,true);
    }
    public static NCreatureVisuals BoneSerpentVisuals()
    {
        var root=Visuals("bone_serpent",230,true);
        if(HdArt.IsHd(root)&&FieldTimeline.Contains("bone_serpent"))return root;
        var sprite=root.GetNode<AnimatedSprite2D>("Visuals/AnimatedSprite2D");
        sprite.Scale=Vector2.One*(HdArt.IsHd(root)?552f/1024f:1.28f);sprite.Position=HdArt.IsHd(root)?new Vector2(0,-150)+HdArt.PivotCorrection("bone_serpent",sprite.Scale.Y):new(0,-150);
        root.GetNode<Control>("%Bounds").Position=new(-270,-280);
        root.GetNode<Control>("%Bounds").Size=new(540,280);
        root.GetNode<Marker2D>("%IntentPos").Position=new(0,-320);
        return root;
    }
    public static NCreatureVisuals ManEaterVisuals()
    {
        var root=Visuals("man_eater_whole",290);
        return root;
    }
    public static Texture2D MapEmblem()
    {
        if(Textures.TryGetValue("wall_map_emblem",out var existing)&&GodotObject.IsInstanceValid(existing))return existing;
        string pngPath=Path.Combine(Entry.Directory,"assets","wall_boss_map_icon.png");
        if(File.Exists(pngPath))
        {
            using var img=Image.LoadFromFile(pngPath);
            if(img!=null&&!img.IsEmpty())
            {
                img.GenerateMipmaps();
                return Textures["wall_map_emblem"]=ImageTexture.CreateFromImage(img);
            }
        }
        using var image=new Image();
        image.LoadSvgFromString(File.ReadAllText(Path.Combine(Entry.Directory,"assets","wall_map_emblem.svg")));
        image.GenerateMipmaps();
        return Textures["wall_map_emblem"]=ImageTexture.CreateFromImage(image);
    }
    public static Texture2D? BossTopBarIcon(bool outline)
    {
        string key=outline?"wall_boss_top_outline":"wall_boss_top_icon";
        if(Textures.TryGetValue(key,out var existing)&&GodotObject.IsInstanceValid(existing))return existing;
        string file=outline?"wall_boss_top_icon_outline.png":"wall_boss_top_icon.png";
        string path=Path.Combine(Entry.Directory,"assets",file);
        if(!File.Exists(path))return null;
        using var img=Image.LoadFromFile(path);
        if(img==null||img.IsEmpty())return null;
        img.GenerateMipmaps();
        return Textures[key]=ImageTexture.CreateFromImage(img);
    }
    public static async Task JawSnap(NCreatureVisuals? visuals)
    {
        if(visuals==null||!GodotObject.IsInstanceValid(visuals))return;
        var body=visuals.GetNode<Node2D>("%Visuals");
        var tween=visuals.CreateTween();
        tween.TweenProperty(body,"position:x",-42,.12);
        tween.TweenProperty(body,"position:x",0,.18);
        await tween.AwaitFinished(visuals);
    }
    public static async Task Projectile(NCreature? source,NCreature? target)
    {
        if(source==null||target==null||!GodotObject.IsInstanceValid(source)||!GodotObject.IsInstanceValid(target))return;
        var root=new Sprite2D{Texture=Texture("vile_spit.png"),Scale=Vector2.One*2,
            TextureFilter=CanvasItem.TextureFilterEnum.Nearest};
        source.GetParent().AddChild(root);
        root.GlobalPosition=source.Visuals.GetNode<Marker2D>("%CenterPos").GlobalPosition;
        var tween=root.CreateTween();
        tween.TweenProperty(root,"global_position",target.Visuals.GetNode<Marker2D>("%CenterPos").GlobalPosition,.3);
        await tween.AwaitFinished(root);
        if(GodotObject.IsInstanceValid(root))root.QueueFree();
    }
    public static NCreatureVisuals WallVisuals()
    {
        if(HdArt.Has("wall"))return HdArt.WallVisuals();
        var visuals=Visuals("wall",140);
        var body=visuals.GetNode<Node2D>("%Visuals");
        var column=new Sprite2D
        {
            Texture=Texture("wall_column.png"),Position=new(15,-210),
            TextureFilter=CanvasItem.TextureFilterEnum.Nearest
        };
        body.AddChild(column);body.MoveChild(column,0);
        body.GetNode<AnimatedSprite2D>("AnimatedSprite2D").Position=new(-10,-210);
        visuals.GetNode<Control>("%Bounds").Position=new(-115,-420);
        visuals.GetNode<Control>("%Bounds").Size=new(230,420);
        visuals.GetNode<Marker2D>("%IntentPos").Position=new(0,-465);
        visuals.GetNode<Marker2D>("%CenterPos").Position=new(0,-210);
        return visuals;
    }
    private static void Add(Node root, Node node, string name)
    {
        node.Name = name; root.AddChild(node); node.Owner = root; node.UniqueNameInOwner = true;
    }
    public static async Task Attack(NCreatureVisuals? visuals)
    {
        if (visuals == null || !GodotObject.IsInstanceValid(visuals)) return;
        var tween = visuals.CreateTween();
        tween.TweenProperty(visuals, "position:x", -24, 0.10);
        tween.TweenProperty(visuals, "position:x", 0, 0.15);
        await tween.AwaitFinished(visuals);
    }
    public static async Task Spin(NCreatureVisuals? visuals)
    {
        if(visuals==null||!GodotObject.IsInstanceValid(visuals))return;
        var body=visuals.GetNode<AnimatedSprite2D>("Visuals/AnimatedSprite2D");
        var tween=visuals.CreateTween();
        tween.TweenProperty(body,"rotation",Mathf.Tau,.4).SetTrans(Tween.TransitionType.Linear);
        await tween.AwaitFinished(visuals);
        if(GodotObject.IsInstanceValid(body))body.Rotation=0;
    }
}
