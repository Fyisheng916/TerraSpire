using System.Collections.Concurrent;
using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace TerraSpire;

/// <summary>
/// Manifest-driven art. Only the active clip is retained by each sprite; the
/// weak caches allow graphics from previous encounters to be collected.
/// </summary>
public static class HdArt
{
    public sealed record Page(string file,int first,int count);
    public sealed record Clip(Page[] pages,int frames,float fps,bool loop,int? hitFrame=null,int[]? hitFrames=null);
    public sealed record Unit(int width,int height,float[] pivot,bool flying,
        Dictionary<string,Clip> states,Dictionary<string,string> vfx,float[]? contentBounds=null);
    private sealed record Manifest(Dictionary<string,Unit> units);
    private sealed class Player(AnimatedSprite2D sprite,string key)
    {
        internal readonly WeakReference<AnimatedSprite2D> Sprite=new(sprite);
        internal string Key=key,State="",LoopKey=key,LoopState="idle";
        internal Clip Clip=null!;
        internal double Time;
        internal Vector2 JoinOffset;
        internal bool Once,Dead;
        internal int Fence=int.MaxValue,Generation;
        internal Action? Finished;
    }
    private static Dictionary<string,Unit>? _units;
    private static Dictionary<string,Unit> Units
    {
        get
        {
            if(_units!=null)return _units;
            string path=Path.Combine(Entry.Directory,"assets","animations.json");
            var all=File.Exists(path)?JsonSerializer.Deserialize<Manifest>(File.ReadAllText(path))!.units:[];
            // Use the project's existing projectile until a complete independent scythe sheet is delivered.
            if(!all.ContainsKey("demon_scythe")&&all.TryGetValue("demon",out var demon)&&demon.vfx.TryGetValue("demon_scythe",out var file))
            {
                Clip still=new([new(file,0,1)],1,12,true);
                all["demon_scythe"]=new(160,172,[80,86],true,new(){{"idle",still},{"attack",still with{loop=false}},{"death",still with{loop=false}}},new());
            }
            return _units=all;
        }
    }
    private static readonly List<Player> Players=[];
    private static readonly Dictionary<string,WeakReference<Texture2D>> Textures=[];
    private static readonly Dictionary<(string,string),WeakReference<SpriteFrames>> Clips=[];
    // Per-combat strong retention pools + zero-hitch background WebP pre-decoder.
    // Keeps every texture/clip alive for the duration of a fight, then releases everything on combat exit.
    private static readonly Dictionary<string,Texture2D> CombatTextures=[];
    private static readonly Dictionary<(string,string),SpriteFrames> CombatClips=[];
    private static readonly ConcurrentQueue<string> PrewarmFiles=new();
    private static readonly ConcurrentDictionary<string,byte> PrewarmQueued=new();
    private static readonly ConcurrentDictionary<string,Image> DecodedImages=new();
    private static readonly ConcurrentQueue<string> DecodedOrder=new();
    private static readonly HashSet<string> PrewarmedUnits=[];
    private static NCombatRoom? _cachedCombatRoom;
    private static readonly object PrewarmLock=new();
    private static CancellationTokenSource? _prewarmCts;
    private static int _prewarmWorkerRunning;
    private static bool _hooked;
    internal static double ClockSeconds {get;private set;}
    internal const float WormScale=.46f;
    internal static void EnsureHooked()
    {
        if(!_hooked&&Engine.GetMainLoop() is SceneTree tree){tree.ProcessFrame+=Tick;_hooked=true;}
    }
    private static bool ShouldRetainForCombat()=>
        Players.Count>0||CombatManager.Instance?.IsInProgress==true||
        (NCombatRoom.Instance is {} room&&GodotObject.IsInstanceValid(room));
    private static void SyncCombatRetention()
    {
        var room=NCombatRoom.Instance;
        bool roomAlive=room!=null&&GodotObject.IsInstanceValid(room)&&room.IsInsideTree();
        if(_cachedCombatRoom!=null&&(!GodotObject.IsInstanceValid(_cachedCombatRoom)||!_cachedCombatRoom.IsInsideTree()||(roomAlive&&!ReferenceEquals(room,_cachedCombatRoom))))
            ClearCombatRetention();
        else if(!roomAlive&&Players.Count==0&&CombatManager.Instance?.IsInProgress!=true&&(CombatTextures.Count>0||CombatClips.Count>0))
            ClearCombatRetention();
        if(roomAlive&&_cachedCombatRoom==null)
            _cachedCombatRoom=room;
    }
    internal static void ClearCombatRetention()
    {
        CancellationTokenSource? oldCts;
        lock(PrewarmLock)
        {
            oldCts=_prewarmCts;
            _prewarmCts=null;
        }
        try{oldCts?.Cancel();}catch{}
        while(PrewarmFiles.TryDequeue(out _)){}
        while(DecodedOrder.TryDequeue(out _)){}
        PrewarmQueued.Clear();
        PrewarmedUnits.Clear();
        foreach(var key in DecodedImages.Keys.ToArray())
            if(DecodedImages.TryRemove(key,out var img))img.Dispose();
        CombatClips.Clear();
        CombatTextures.Clear();
        _cachedCombatRoom=null;
    }
    internal static void QueueFilePrewarm(string file)
    {
        if(string.IsNullOrEmpty(file))return;
        if(CombatTextures.ContainsKey(file))return;
        if(Textures.TryGetValue(file,out var weak)&&weak.TryGetTarget(out var existing)&&GodotObject.IsInstanceValid(existing))
        {
            if(ShouldRetainForCombat())CombatTextures[file]=existing;
            return;
        }
        if(!PrewarmQueued.TryAdd(file,0))return;
        PrewarmFiles.Enqueue(file);
        EnsurePrewarmWorker();
    }
    private static void EnsurePrewarmWorker()
    {
        CancellationToken token;
        CancellationTokenSource cts;
        lock(PrewarmLock)
        {
            if(_prewarmWorkerRunning!=0)return;
            _prewarmWorkerRunning=1;
            cts=_prewarmCts??=new CancellationTokenSource();
            token=cts.Token;
        }
        _ = Task.Run(()=>RunPrewarmWorker(cts,token));
    }
    private static void RunPrewarmWorker(CancellationTokenSource cts,CancellationToken token)
    {
        try
        {
            while(!token.IsCancellationRequested&&PrewarmFiles.TryDequeue(out var file))
            {
                if(DecodedImages.ContainsKey(file))continue;
                string fullPath=Path.Combine(Entry.Directory,"assets",file);
                if(!File.Exists(fullPath))continue;
                try
                {
                    var img=Image.LoadFromFile(fullPath);
                    if(img==null||img.IsEmpty()){img?.Dispose();continue;}
                    if(token.IsCancellationRequested){img.Dispose();break;}
                    img.GenerateMipmaps();
                    if(token.IsCancellationRequested){img.Dispose();break;}
                    if(DecodedImages.TryAdd(file,img))
                    {
                        DecodedOrder.Enqueue(file);
                        if(token.IsCancellationRequested&&DecodedImages.TryRemove(file,out var leaked))
                            leaked.Dispose();
                    }
                    else img.Dispose();
                }
                catch { }
            }
        }
        finally
        {
            bool restart=false;
            bool disposeCts=false;
            lock(PrewarmLock)
            {
                _prewarmWorkerRunning=0;
                disposeCts=token.IsCancellationRequested&&!ReferenceEquals(_prewarmCts,cts);
                restart=!PrewarmFiles.IsEmpty&&(_prewarmCts==null||!_prewarmCts.IsCancellationRequested);
            }
            if(disposeCts){try{cts.Dispose();}catch{}}
            if(restart)EnsurePrewarmWorker();
        }
    }
    private static void DrainPrewarmUploads(int maxPerFrame=2)
    {
        int uploaded=0;
        while(uploaded<maxPerFrame&&DecodedOrder.TryDequeue(out var file))
        {
            if(!DecodedImages.TryRemove(file,out var img))continue;
            using(img)
            {
                if(Textures.TryGetValue(file,out var weak)&&weak.TryGetTarget(out var existing)&&GodotObject.IsInstanceValid(existing))
                {
                    if(ShouldRetainForCombat())CombatTextures[file]=existing;
                    continue;
                }
                var tex=ImageTexture.CreateFromImage(img);
                Textures[file]=new(tex);
                if(ShouldRetainForCombat())CombatTextures[file]=tex;
                uploaded++;
            }
        }
    }
    private static void QueueUnitPrewarm(string key)
    {
        if(!PrewarmedUnits.Add(key)||!Units.TryGetValue(key,out var unit))return;
        // Prioritize reactive states (hurt/death/break/open/close) first, then attacks and remaining clips.
        string[] priority=["hurt","death","break","permanent_break","closed_idle","open","close","right_death","right_attack","single_death","morph_to_head","morph_to_tail","morph_to_single"];
        var seen=new HashSet<string>(StringComparer.Ordinal){"idle"};
        foreach(var st in priority)
            if(seen.Add(st)&&unit.states.TryGetValue(st,out var clip))
                foreach(var page in clip.pages)QueueFilePrewarm(page.file);
        foreach(var kv in unit.states)
            if(seen.Add(kv.Key))
                foreach(var page in kv.Value.pages)QueueFilePrewarm(page.file);
        // Also prewarm companion units & signature combat VFX for multi-part/summoning encounters.
        switch(key)
        {
            case "wall":
                QueueUnitPrewarm("wall_column");QueueUnitPrewarm("wall_eye");QueueUnitPrewarm("hungry");
                FieldFx.Prewarm("wall_laser_beam","wall_deathray_beam","fire_burst","corruption_cursed_flame_start","crimson_ichor_rain_start");
                break;
            case "worm_head": case "worm_body": case "worm_tail":
                QueueUnitPrewarm("worm_head");QueueUnitPrewarm("worm_body");QueueUnitPrewarm("worm_tail");
                FieldFx.Prewarm("eater_vile_saliva","eater_blood_flow");
                break;
            case "brain":
                QueueUnitPrewarm("creeper");
                FieldFx.Prewarm("brain_confusion_ring");
                break;
            case "queen_bee":
                FieldFx.Prewarm("queen_poison_needle","queen_poison_mist","queen_dash_trail","queen_honey_guard","queen_bee_swarm");
                break;
            case "demon":
                QueueUnitPrewarm("demon_scythe");
                break;
        }
    }
    public static bool Has(string key)=>Units.ContainsKey(key);
    internal static Vector2 PivotCorrection(string key,float scale)
    {
        var u=Units[key];return new Vector2(u.width*.5f-u.pivot[0],u.height*.5f-u.pivot[1])*scale;
    }
    internal static bool HasState(NCreatureVisuals? visuals,string state)=>
        Main(visuals) is {} p && Units[p.LoopKey].states.ContainsKey(state);
    internal static int[]? Markers(NCreatureVisuals? visuals,string state,int hits)=>
        Main(visuals) is {} p&&Units[p.LoopKey].states.TryGetValue(state,out var clip)?ValidMarkers(clip,hits):null;
    internal static int[]? ValidMarkers(Clip clip,int hits)
    {
        // Ignore mismatched timing data: art must never change gameplay hit counts.
        if(clip.hitFrames is not {} frames||frames.Length==0)return null;
        if(hits==1)return frames[0]>=0&&frames[0]<clip.frames?[frames[0]]:null;
        if(hits<2||frames.Length!=hits)return null;
        for(int i=0;i<frames.Length;i++)
            if(frames[i]<0||frames[i]>=clip.frames||(i>0&&frames[i]<=frames[i-1]))return null;
        return frames;
    }
    public static bool IsHd(NCreatureVisuals? visuals)=>Main(visuals)!=null;
    private static AnimatedSprite2D? Sprite(NCreatureVisuals? visuals)=>
        visuals!=null&&GodotObject.IsInstanceValid(visuals)
            ?visuals.GetNodeOrNull<AnimatedSprite2D>("Visuals/AnimatedSprite2D"):null;
    private static Player? Find(AnimatedSprite2D? sprite)=>sprite==null?null:
        Players.FirstOrDefault(p=>p.Sprite.TryGetTarget(out var current)&&current==sprite);
    private static Player? Main(NCreatureVisuals? visuals)=>Find(Sprite(visuals));
    public static Texture2D Texture(string file)
    {
        if(CombatTextures.TryGetValue(file,out var pinned)&&GodotObject.IsInstanceValid(pinned))
            return pinned;
        if(Textures.TryGetValue(file,out var weak)&&weak.TryGetTarget(out var texture)&&GodotObject.IsInstanceValid(texture))
        {
            if(ShouldRetainForCombat())CombatTextures[file]=texture;
            return texture;
        }
        if(DecodedImages.TryRemove(file,out var predecoded))
        {
            using(predecoded)
            {
                texture=ImageTexture.CreateFromImage(predecoded);
                Textures[file]=new(texture);
                if(ShouldRetainForCombat())CombatTextures[file]=texture;
                return texture;
            }
        }
        using var image=Image.LoadFromFile(Path.Combine(Entry.Directory,"assets",file));
        if(image==null||image.IsEmpty())throw new FileNotFoundException("TerraSpire HD asset missing",file);
        image.GenerateMipmaps();
        texture=ImageTexture.CreateFromImage(image);
        Textures[file]=new(texture);
        if(ShouldRetainForCombat())CombatTextures[file]=texture;
        return texture;
    }
    private static SpriteFrames Frames(string key,string state)
    {
        if(CombatClips.TryGetValue((key,state),out var pinned)&&GodotObject.IsInstanceValid(pinned))
            return pinned;
        if(Clips.TryGetValue((key,state),out var weak)&&weak.TryGetTarget(out var cached)&&GodotObject.IsInstanceValid(cached))
        {
            if(ShouldRetainForCombat())CombatClips[(key,state)]=cached;
            return cached;
        }
        var unit=Units[key];var clip=unit.states[state];
        var result=new SpriteFrames();
        result.RemoveAnimation("default");
        result.AddAnimation(state);
        result.SetAnimationLoop(state,clip.loop);
        result.SetAnimationSpeed(state,clip.fps);
        foreach(var page in clip.pages)
        {
            var atlas=Texture(page.file);
            for(int i=0;i<page.count;i++)
                result.AddFrame(state,new AtlasTexture
                {
                    Atlas=atlas,Region=new Rect2(0,i*unit.height,unit.width,unit.height),
                    FilterClip=true
                });
        }
        Clips[(key,state)]=new(result);
        if(ShouldRetainForCombat())CombatClips[(key,state)]=result;
        return result;
    }
    private static AnimatedSprite2D CreateSprite(string key,string name,Vector2 position,float scale)
    {
        SyncCombatRetention();
        var sprite=new AnimatedSprite2D
        {
            Name=name,Position=position,Scale=Vector2.One*scale,
            TextureFilter=CanvasItem.TextureFilterEnum.LinearWithMipmaps
        };
        var player=new Player(sprite,key);Players.Add(player);
        Start(player,key,"idle",false);
        QueueUnitPrewarm(key);
        EnsureHooked();
        return sprite;
    }
    // Fit the visible idle silhouette once. Keep that same scale for all attacks and transformations.
    private static float FieldScale(string key,float[] bounds,float defaultScale,float height)
    {
        (float width,float maxHeight)=key switch
        {
            "crawdad"=>(368,232),"granite"=>(330,336),"bone_serpent"=>(620,178),
            "zombie"=>(228,275),"slimed_zombie"=>(228,278),"raincoat_zombie"=>(218,278),
            "zombie_merman"=>(196,265),"eye_fish"=>(230,205),"hornet"=>(208,238),
            "antlion"=>(212,228),"charger"=>(292,214),"imp"=>(212,290),
            "eye" when height>=180=>(205,158),"drippler"=>(196,232),
            "demon_scythe"=>(124,124),"queen_bee"=>(340,340),
            "bee"=>(150,150),"honey_sac"=>(170,202),
            _=>(0,0)
        };
        if(width==0||bounds[2]<=bounds[0]||bounds[3]<=bounds[1])return defaultScale;
        return Math.Min(width/(bounds[2]-bounds[0]),maxHeight/(bounds[3]-bounds[1]));
    }
    public static NCreatureVisuals Visuals(string key,float height,bool flying)
    {
        var unit=Units[key];bool worm=key.StartsWith("worm_",StringComparison.Ordinal);
        float widthLimit=key=="armed_zombie"?480:key=="harpy"?400:key=="creeper"?180:
            key is "eye" or "flying_fish"?230:340;
        float scale=worm?WormScale:Math.Min(height*1.18f/unit.height,widthLimit/unit.width);
        var b=unit.contentBounds??[0,0,unit.width,unit.height];
        if(FieldTimeline.Contains(key))
        {
            flying=unit.flying;
            scale=FieldScale(key,b,scale,height);
        }
        float lift=flying?35:0;
        var root=new NCreatureVisuals{Name="TerraHdVisuals"};
        var body=new Node2D();
        Add(root,body,"Visuals");
        var position=flying?new Vector2(0,-unit.height*scale/2-lift):
            new Vector2((unit.width*.5f-unit.pivot[0])*scale,(unit.height*.5f-unit.pivot[1])*scale);
        if(flying&&FieldTimeline.Contains(key))position+=PivotCorrection(key,scale);
        if(key=="man_eater_whole"&&!FieldTimeline.Contains(key))position.Y=(unit.height*.5f-b[3])*scale;
        if(FieldTimeline.Contains(key)&&key=="bone_serpent")position=new Vector2(0,-150)+PivotCorrection(key,scale);
        if(worm)position=new(0,-120);
        body.AddChild(CreateSprite(key,"AnimatedSprite2D",position,scale));
        float w=Math.Max(worm?110:key=="creeper"?136:180,(b[2]-b[0])*scale+24),h=(b[3]-b[1])*scale+12;
        if(key=="armed_zombie")w=Math.Min(w,300);
        if(key=="creeper")w=Math.Min(w,144);
        Vector2 contentCenter=position+new Vector2((b[0]+b[2]-unit.width)*.5f*scale,
            (b[1]+b[3]-unit.height)*.5f*scale);
        if(key is "crawdad" or "granite" or "bone_serpent")
        {
            // Center the solo opponent, including its targeting rectangle and UI, on its encounter slot.
            body.GetNode<AnimatedSprite2D>("AnimatedSprite2D").Position-=new Vector2(contentCenter.X,0);
            position.X-=contentCenter.X;contentCenter.X=0;
        }
        Add(root,new Control{Position=contentCenter-new Vector2(w/2,h/2),Size=new(w,h)},"Bounds");
        Add(root,new Marker2D{Position=new(contentCenter.X,contentCenter.Y-h/2-48)},"IntentPos");
        Add(root,new Marker2D{Position=key is "crawdad" or "granite" or "bone_serpent" or "zombie" or "slimed_zombie" or "raincoat_zombie" or "armed_zombie" or "blood_zombie"?contentCenter:position},"CenterPos");
        Add(root,new Marker2D{Position=new(contentCenter.X,contentCenter.Y-h/2-20)},"OrbPos");
        if(worm)
        {
            root.GetNode<Control>("%Bounds").Position=new(-54,-195);
            root.GetNode<Control>("%Bounds").Size=new(108,148);
            root.GetNode<Marker2D>("%IntentPos").Position=new(0,-220);
        }
        return root;
    }
    private static void Add(Node root,Node node,string name)
    {
        node.Name=name;root.AddChild(node);node.Owner=root;node.UniqueNameInOwner=true;
    }
    private static bool Start(Player player,string key,string state,bool once,Action? finished=null)
    {
        if(player.Dead&&state!="death"&&!state.EndsWith("_death",StringComparison.Ordinal))return false;
        if(!Units.TryGetValue(key,out var unit)||!unit.states.TryGetValue(state,out var clip))return false;
        if(!player.Sprite.TryGetTarget(out var sprite)||!GodotObject.IsInstanceValid(sprite))return false;
        if(!once&&!player.Once&&player.Key==key&&player.State==state)return true;
        // Smooth silhouette joins where an attack clip begins from a different base pose than its held idle.
        float phase=sprite.Frame*Mathf.Tau/48;
        player.JoinOffset=(key,state,player.State) switch
        {
            ("eye","rush","float_idle")=>new(6.1f*Mathf.Cos(phase),-34+11*Mathf.Sin(phase)),
            ("charger","ram","charge_hold")=>new(16.3f+4*Mathf.Sin(phase*6),18.7f+2.3f*Mathf.Sin(phase*2)),
            _=>Vector2.Zero
        };
        if(key is "charger" or "eye" or "man_eater_whole" or "skeletron" or "hand")sprite.Offset=player.JoinOffset;
        player.Generation++;player.Fence=int.MaxValue;
        player.Key=key;player.State=state;player.Clip=clip;player.Time=0;player.Once=once;player.Finished=finished;
        sprite.SpriteFrames=Frames(key,state);
        sprite.Animation=state;sprite.Frame=0;sprite.Pause();
        // The right hand has its own painted clips; only hurt needs mirroring.
        sprite.FlipH=player.LoopState.StartsWith("right_",StringComparison.Ordinal)&&state=="hurt";
        return true;
    }
    private static void Tick()
    {
        SyncCombatRetention();
        DrainPrewarmUploads(2);
        if(((SceneTree)Engine.GetMainLoop()).Paused||CombatManager.Instance?.IsPaused==true)return;
        // Clamp per-frame delta to 50ms so any OS/GC micro-hitch never causes multi-frame teleports.
        double dt=Math.Clamp(((SceneTree)Engine.GetMainLoop()).Root.GetProcessDeltaTime(),0.0,0.05);
        ClockSeconds+=dt;
        var finished=new List<Action>();
        for(int i=Players.Count-1;i>=0;i--)
        {
            var player=Players[i];
            if(!player.Sprite.TryGetTarget(out var sprite)||!GodotObject.IsInstanceValid(sprite))
            {Players.RemoveAt(i);continue;}
            try{Advance(player,sprite,dt,finished);}catch(Exception ex){MegaCrit.Sts2.Core.Logging.Log.Warn($"[TerraSpire] HdArt.Advance failed: {ex.Message}");}
        }
        foreach(var callback in finished)
            try{callback();}catch(Exception ex){MegaCrit.Sts2.Core.Logging.Log.Warn($"[TerraSpire] HdArt callback failed: {ex.Message}");}
        try{FieldFx.Tick();}catch(Exception ex){MegaCrit.Sts2.Core.Logging.Log.Warn($"[TerraSpire] FieldFx.Tick failed: {ex.Message}");}
        try{WormMotion.Tick(dt);}catch(Exception ex){MegaCrit.Sts2.Core.Logging.Log.Warn($"[TerraSpire] WormMotion.Tick failed: {ex.Message}");}
    }
    private static void Advance(Player player,AnimatedSprite2D sprite,double dt,List<Action> finished)
    {
        if(player.Dead&&!player.Once){sprite.Frame=player.Clip.frames-1;return;}
        player.Time+=Math.Max(0,dt);
        var clip=player.Clip;long frame=(long)Math.Floor(player.Time*clip.fps+1e-7);
        if(frame>player.Fence){frame=player.Fence;player.Time=frame/(double)clip.fps;}
        sprite.Frame=player.Once?(int)Math.Min(frame,clip.frames-1):(int)(frame%clip.frames);
        if(player.JoinOffset!=Vector2.Zero)
        {
            float f=sprite.Frame;
            sprite.Offset=player.JoinOffset*(1-Mathf.SmoothStep(0,6,f));
            if(player.Key=="eye"&&player.LoopState=="float_idle")
                sprite.Offset+=new Vector2(6.1f,-34)*Mathf.SmoothStep(clip.frames-7,clip.frames-1,f);
        }
        else if(!player.Once&&!player.Dead&&player.Key is "skeletron" or "hand")
        {
            // Subtle 60fps hover bob for Skeletron & Hands so their 16fps idle sheets feel fluid in motion.
            float phaseOffset=player.Key=="skeletron"?0f:(player.LoopState.StartsWith("right_",StringComparison.Ordinal)?2.1f:1.05f);
            sprite.Offset=new Vector2(MathF.Sin((float)ClockSeconds*1.7f+phaseOffset)*3.5f,
                MathF.Sin((float)ClockSeconds*2.8f+phaseOffset)*6.5f);
        }
        if(player.Key=="crawdad")PositionCard(sprite,player.State);
        if(!player.Once||frame<clip.frames)return;
        player.Once=false;
        if(player.Dead)
        {
            sprite.Frame=clip.frames-1;
            // Hold the transparent last frame forever; never loop a corpse.
            player.Time=(clip.frames-1)/clip.fps;
            return;
        }
        var callback=player.Finished;player.Finished=null;
        if(callback!=null)finished.Add(callback);
        else finished.Add(()=>Start(player,player.LoopKey,player.LoopState,false));
    }
    internal static Vector2 Pixel(NCreatureVisuals v,float[] point)
    {
        if(Main(v) is not {} player||Sprite(v) is not {} sp||!GodotObject.IsInstanceValid(sp))
            return GodotObject.IsInstanceValid(v)?v.GlobalPosition:Vector2.Zero;
        var unit=Units[player.Key];
        return sp.ToGlobal(new Vector2(point[0]-unit.width*.5f,point[1]-unit.height*.5f));
    }
    internal static void PositionCard(AnimatedSprite2D sprite,string state)
    {
        if(FieldTimeline.Get("crawdad",state)?.clamp_anchor is not {} anchors||sprite.Frame>=anchors.Length)return;
        if(sprite.GetNodeOrNull<Control>("ClampedCard") is not {} card)return;
        var p=anchors[sprite.Frame];var u=Units["crawdad"];
        card.Position=new(p[0]-u.width*.5f,p[1]-u.height*.5f);
    }
    internal static async Task<bool> NextPulse(NCreatureVisuals visual,string state,int frame,int next)
    {
        if(Main(visual) is not {} p||Sprite(visual) is not {} sprite||p.State!=state||p.Dead)return false;
        p.Fence=frame;
        while(FieldFx.Alive(sprite)&&p.State==state&&!p.Dead&&sprite.Frame<frame)await Wait(sprite,.000001);
        if(!FieldFx.Alive(sprite)||p.Dead||p.State!=state)return false;
        p.Fence=next;return true;
    }
    // Do not skip a timing marker even if a texture upload or native command stalls a frame.
    internal static async Task Timed(NCreatureVisuals visual,string state,int[] markers,Func<int,Task> trigger,bool holdFenceOnTrigger=false)
    {
        var p=Main(visual);var sprite=Sprite(visual);
        if(p==null||sprite==null||!Start(p,p.LoopKey,state,true))return;
        int token=p.Generation;var clip=p.Clip;
        if(clip.fps<=0||clip.frames<=0)return;
        try
        {
            foreach(int rawMarker in markers)
            {
                int marker=Math.Clamp(rawMarker,0,clip.frames-1);
                if(p.Dead||p.Generation!=token||!GodotObject.IsInstanceValid(sprite)||!sprite.IsInsideTree())return;
                p.Fence=marker;
                while(!p.Dead&&p.Generation==token&&sprite.Frame<marker)
                {
                    await Wait(sprite,.000001);
                    if(!GodotObject.IsInstanceValid(sprite)||!sprite.IsInsideTree())return;
                }
                if(p.Dead||p.Generation!=token)return;
                if(!holdFenceOnTrigger)
                    p.Fence=markers.FirstOrDefault(x=>x>rawMarker,int.MaxValue);
                await trigger(rawMarker);
            }
            if(!p.Dead&&p.Generation==token&&GodotObject.IsInstanceValid(visual)&&visual.IsInsideTree())
                await Wait(visual,Math.Max(0,clip.frames/(double)clip.fps-p.Time));
        }
        finally{if(p.Generation==token)p.Fence=int.MaxValue;}
    }
    internal static void AdvanceForTest(NCreatureVisuals visuals,double seconds)
    {
        var p=Main(visuals)!;var callbacks=new List<Action>();
        Advance(p,Sprite(visuals)!,seconds,callbacks);foreach(var cb in callbacks)cb();
    }
    public static void Loop(NCreatureVisuals? visuals,string state="idle",string? key=null)
    {
        var player=Main(visuals);if(player==null||player.Dead)return;
        key??=player.LoopKey;
        if(!Units[key].states.ContainsKey(state))state="idle";
        player.LoopKey=key;player.LoopState=state;
        if(!player.Once)Start(player,key,state,false);
    }
    public static void Once(NCreatureVisuals? visuals,string state,string? after=null)
    {
        var player=Main(visuals);if(player==null||player.Dead)return;
        if(after!=null)Loop(visuals,after);
        Start(player,player.LoopKey,state,true);
    }
    internal static void OnceAt(NCreatureVisuals? visuals,string state,int startFrame,string? after=null)
    {
        var player=Main(visuals);if(player==null||player.Dead)return;
        if(after!=null)Loop(visuals,after);
        if(!Start(player,player.LoopKey,state,true))return;
        int clamped=Math.Clamp(startFrame,0,Math.Max(0,player.Clip.frames-1));
        player.Time=clamped/(double)Math.Max(1f,player.Clip.fps);
        if(player.Sprite.TryGetTarget(out var sprite)&&GodotObject.IsInstanceValid(sprite))
            sprite.Frame=clamped;
    }
    internal static void ReturnToLoop(NCreatureVisuals? visuals,string? state=null)
    {
        var player=Main(visuals);if(player==null||player.Dead)return;
        if(state!=null&&Units[player.LoopKey].states.ContainsKey(state))
            player.LoopState=state;
        Start(player,player.LoopKey,player.LoopState,false);
    }
    internal static void Hold(NCreatureVisuals? visuals,string state)
    {
        var player=Main(visuals);if(player==null||player.Dead)return;
        Start(player,player.LoopKey,state,true,()=>{});
    }
    public static void Hurt(NCreatureVisuals? visuals)
    {
        var player=Main(visuals);
        if(player==null||player.Dead)return;
        if(player.Once&&player.State!="hurt"&&!player.State.EndsWith("_hurt",StringComparison.Ordinal))return;
        var variant=player.LoopState.Replace("_idle","_hurt",StringComparison.Ordinal);
        Start(player,player.LoopKey,variant!=player.LoopState&&Units[player.LoopKey].states.ContainsKey(variant)?variant:"hurt",true);
        foreach(var part in WallParts(visuals))Start(part,part.LoopKey,"hurt",true);
    }
    public static void Die(NCreatureVisuals? visuals)
    {
        var player=Main(visuals);if(player==null||player.Dead)return;
        foreach(var part in new[]{player}.Concat(WallParts(visuals)))
        {
            string state=part.LoopState=="single_idle"?"single_death":
                part.LoopState.StartsWith("right_",StringComparison.Ordinal)?"right_death":"death";
            var variant=part.LoopState.Replace("_idle","_death",StringComparison.Ordinal);
            if(variant!=part.LoopState&&Units[part.LoopKey].states.ContainsKey(variant))state=variant;
            part.Dead=true;Start(part,part.LoopKey,state,true);
        }
    }
    internal static async Task Wait(Node? owner,double seconds)
    {
        if(owner==null||!GodotObject.IsInstanceValid(owner)||!owner.IsInsideTree())return;
        var tree=owner.GetTree();double elapsed=0;
        while(elapsed+1e-7<seconds&&GodotObject.IsInstanceValid(owner)&&owner.IsInsideTree())
        {
            await tree.ToSignal(tree,SceneTree.SignalName.ProcessFrame);
            if(!tree.Paused&&CombatManager.Instance?.IsPaused!=true)elapsed+=Math.Clamp(tree.Root.GetProcessDeltaTime(),0.0,0.05);
        }
    }
    public static async Task Action(NCreatureVisuals? visuals,string state,Func<Task> hit,int[]? hitFrames=null)
    {
        var p=Main(visuals);
        if(p==null){if(CombatManager.Instance?.IsInProgress==true)await hit();return;}
        string key=p.LoopKey;
        if(!Units[key].states.TryGetValue(state,out var clip))
        {
            state=Units[key].states.ContainsKey("cast")?"cast":"attack";
            if(!Units[key].states.TryGetValue(state,out clip)){if(CombatManager.Instance?.IsInProgress==true)await hit();return;}
        }
        if(p.LoopState.StartsWith("right_",StringComparison.Ordinal)&&state=="attack")state="right_attack";
        clip=Units[key].states[state];
        Start(p,key,state,true);
        double started=ClockSeconds;
        foreach(int frame in hitFrames??[clip.hitFrame??clip.frames/2])
        {
            double time=frame/clip.fps;
            // DamageCmd itself may await VFX. Deadlines stay relative to the
            // clip start, so those waits never accumulate between hit frames.
            await Wait(visuals,Math.Max(0,started+time-ClockSeconds));
            if(p.Dead||!FieldFx.Alive(visuals)||CombatManager.Instance?.IsInProgress!=true)return;
            await hit();
        }
        await Wait(visuals,Math.Max(0,started+clip.frames/clip.fps-ClockSeconds));
    }
    public static void ChangeWorm(NCreatureVisuals visuals,string key,bool single)
    {
        var p=Main(visuals);if(p==null||p.Dead)return;
        string old=p.LoopKey;
        if(single)
        {
            if(p.LoopState=="single_idle")return;
            Loop(visuals,"single_idle","worm_head");
            Start(p,"worm_head","morph_to_single",true);
        }
        else if(old!=key||p.LoopState=="single_idle")
        {
            Loop(visuals,"idle",key);
            string? morph=old=="worm_body"?key=="worm_head"?"morph_to_head":
                key=="worm_tail"?"morph_to_tail":null:null;
            if(morph!=null)Start(p,old,morph,true);
        }
    }
    public static NCreatureVisuals WallVisuals()
    {
        var root=Visuals("wall",195,false);var body=root.GetNode<Node2D>("%Visuals");
        var mouth=Sprite(root)!;mouth.Position=new(-54,-75);mouth.Scale=Vector2.One*.38f;
        body.AddChild(CreateSprite("wall_column","WallColumn",new(56,-55),.70f));
        body.MoveChild(body.GetNode("WallColumn"),0);
        root.GetNode<Control>("%Bounds").Position=new(-132,-155);
        root.GetNode<Control>("%Bounds").Size=new(184,160);
        // Centered neatly right above the Wall's Mouth (aligned with upper & lower eyes!).
        root.GetNode<Marker2D>("%IntentPos").Position=new(-54,-154);
        root.GetNode<Marker2D>("%CenterPos").Position=new(-40,-75);
        return root;
    }
    public static NCreatureVisuals WallEyeVisuals()
    {
        var root=Visuals("wall_eye",175,false);
        var eye=Sprite(root)!;eye.Position=new(-8,-64);eye.Scale=Vector2.One*.34f;
        root.GetNode<Control>("%Bounds").Position=new(-66,-128);
        root.GetNode<Control>("%Bounds").Size=new(132,126);
        // Centered neatly right above the Eye (not offset 108px left!).
        root.GetNode<Marker2D>("%IntentPos").Position=new(-8,-136);
        root.GetNode<Marker2D>("%CenterPos").Position=new(0,-64);
        return root;
    }
    private static IEnumerable<Player> WallParts(NCreatureVisuals? root)
    {
        if(root==null||!GodotObject.IsInstanceValid(root))yield break;
        foreach(string name in new[]{"WallColumn","UpperEye","LowerEye"})
            if(Find(root.GetNodeOrNull<AnimatedSprite2D>("Visuals/"+name)) is {} player)yield return player;
    }
    public static void WallHealth(NCreatureVisuals? root,bool enraged)
    {
        var p=WallParts(root).FirstOrDefault(x=>x.LoopKey=="wall_column");
        if(p==null||p.Dead)return;
        string state=enraged?"enraged_idle":"idle";p.LoopState=state;
        if(!p.Once)Start(p,p.LoopKey,state,false);
    }
    public static async Task WallLaser(NCreature source,IReadOnlyList<Creature> targets,Func<Task> hit)
    {
        var parts=WallParts(source.Visuals).Where(p=>p.LoopKey=="wall_eye").ToArray();
        foreach(var p in parts)Start(p,"wall_eye","cast",true);
        double started=ClockSeconds;
        foreach(int frame in new[]{6,9,12})
        {
            double time=frame/16d;await Wait(source,Math.Max(0,started+time-ClockSeconds));
            if(!FieldFx.Alive(source)||CombatManager.Instance?.IsInProgress!=true)return;
            foreach(var p in parts)
                if(p.Sprite.TryGetTarget(out var eye)&&FieldFx.Alive(eye))
                    foreach(var target in targets.Where(t=>t.IsAlive))_ = TaskHelper.RunSafely(HdVfx.Laser(eye,target.GetCreatureNode()));
            await hit();
        }
        await Wait(source,Math.Max(0,started+20/16d-ClockSeconds));
    }
    public static string CurrentState(NCreatureVisuals? root)=>Main(root)?.State??"legacy";
    internal static void Prewarm(string key,params string[] states)
    {
        if(!Units.TryGetValue(key,out var unit))return;
        foreach(var st in states)
            if(unit.states.TryGetValue(st,out var clip))
                foreach(var page in clip.pages)QueueFilePrewarm(page.file);
    }
}

internal static class FieldArt
{
    internal static string Resolve(string path,string fallback)
    {
        var file=Path.GetFileName(path);
        if(File.Exists(Path.Combine(Entry.Directory,"assets",path)))return path;
        if(File.Exists(Path.Combine(Entry.Directory,"assets",file)))return file;
        if(File.Exists(Path.Combine(Entry.Directory,"assets",fallback)))return fallback;
        return "guide_icon.png";
    }
    internal static string PowerIcon(TerraPower power,string fallback)
    {
        string? key=power switch
        {
            AirborneEye=>"airborne_eye",FireMark=>"fire_mark",LinkedCards=>"linked_cards",LocalHex=>"local_hex",
            CorruptionCurse=>"wall_corruption_flame",CrimsonIchor=>"wall_crimson_ichor",
            BrainBuffer=>"brain_buffer_pulse",MentalConfusion=>"brain_confusion",
            SegmentedPower=>"eater_blood_equalize",SalivaCharged=>"eater_magic_saliva",
            ExposedSkull=>"skeletron_exposed_skull",
            BeeVenomPower=>"queen_poison_needle",
            BaitTarget=>"bait_target",SandMomentum=>"momentum",RainArmor=>"rain_armor",MeadowWind wind=>wind.Tailwind?"tailwind":"headwind",
            EnemyTrait when power.IsMutable=>power.Owner?.Monster switch
            {
                Zombie=>"arm_break",ArmedZombie=>"disarm",GraniteGolem g=>!g.Awake?"granite_dormant":g.Shielded?"granite_curl":"granite_core",
                Harpy=>"harpy_pursuit",Crawdad=>"claw_lock",BloodZombie=>"bloodlust",Drippler=>"drippler_split",
                ManEater=>"ambush_bite",QueenBee=>"queen_honey_guard",HoneyBee=>"queen_honey_guard",
                HoneySac=>"queen_honey_sac",EaterSegment segment=>segment.Head?"eater_head_weakpoint":"eater_magic_saliva",
                Brain or Creeper=>"brain_eye_phase",
                Skeletron=>"skeletron_hands_guard",
                WallOfFlesh=>"wall_phase_rage",
                WallEye eye=>eye.PermanentlyBroken?"wall_eye_permanent_break":eye.Open?"wall_eye_deathray":"wall_eye_closed",
                Hungry=>"wall_hungry_guard",_=>null
            },_=>null
        };
        if(key==null)return Resolve(fallback,"guide_icon.png");
        string custom=$"icons/custom_status/status_{key}_icon.png";
        string compat=$"icons/compat_64x64/status_{key}_icon.png";
        return File.Exists(Path.Combine(Entry.Directory,"assets",custom))?custom:
            File.Exists(Path.Combine(Entry.Directory,"assets",compat))?compat:Resolve(fallback,"guide_icon.png");
    }
}
