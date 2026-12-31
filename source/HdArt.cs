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
    // Packed pages store [left,top,width,height,sourceLeft,sourceTop] for each frame.
    // Legacy pages still use the original vertical strip.
    public sealed record Page(string file,int first,int count,int[][]? regions=null);
    // Optional frame coordinates restore motion outside the atlas. The third component, when present,
    // is the fraction of the distance to the selected target, independent of screen resolution.
    public sealed record Clip(Page[] pages,int frames,float fps,bool loop,int? hitFrame=null,int[]? hitFrames=null,
        float[][]? offsets=null);
    public sealed record Unit(int width,int height,float[] pivot,bool flying,
        Dictionary<string,Clip> states,Dictionary<string,string> vfx,float[]? contentBounds=null);
    private sealed record Manifest(Dictionary<string,Unit> units);
    private sealed class Player(AnimatedSprite2D sprite,string key)
    {
        internal readonly WeakReference<AnimatedSprite2D> Sprite=new(sprite);
        internal string Key=key,State="",LoopKey=key,LoopState="idle";
        internal Clip Clip=null!;
        internal double Time;
        internal Vector2 JoinOffset,Travel;
        internal bool Once,Dead;
        internal MotionRig? Rig;
        internal int Fence=int.MaxValue,Generation,LoadedFrames;
        internal Action? Finished;
        internal Action<float>? SampleSpell;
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
    private static readonly List<Action> Pending=[];
    private static readonly Dictionary<string,WeakReference<Texture2D>> Textures=[];
    private static readonly Dictionary<(string,string),WeakReference<SpriteFrames>> Clips=[];
    // Per-combat strong retention pools + zero-hitch background WebP pre-decoder.
    // Keeps every texture/clip alive for the duration of a fight, then releases everything on combat exit.
    private static readonly Dictionary<string,Texture2D> CombatTextures=[];
    private static readonly Dictionary<(string,string),SpriteFrames> CombatClips=[];
    private static readonly ConcurrentQueue<string> PrewarmFiles=new();
    private static readonly ConcurrentQueue<string> UpcomingIdlePages=new();
    private static readonly ConcurrentQueue<string> FirstIdleContinuations=new();
    private static readonly ConcurrentDictionary<string,byte> PrewarmQueued=new();
    private static readonly ConcurrentDictionary<string,Image> DecodedImages=new();
    private static readonly ConcurrentQueue<string> DecodedOrder=new();
    private static readonly HashSet<string> PrewarmedUnits=[];
    private static NCombatRoom? _cachedCombatRoom;
    private static readonly object PrewarmLock=new();
    private static CancellationTokenSource? _prewarmCts;
    private static Task? _prewarmWorker;
    private static bool _stopping;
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
    internal static void Shutdown()
    {
        Task? worker;
        lock(PrewarmLock)
        {
            _stopping=true;
            _prewarmCts?.Cancel();
            worker=_prewarmWorker;
        }
        // Only shutdown waits for the current CPU decode. Room changes stay asynchronous.
        // The worker never waits on a frame or an upload, and needs PrewarmLock to finish.
        try { worker?.GetAwaiter().GetResult(); }
        finally
        {
            ClearCombatRetention();
            Players.Clear();
            Pending.Clear();
            Clips.Clear();
            Textures.Clear();
        }
    }
    internal static void ClearCombatRetention()
    {
        lock(PrewarmLock)
        {
            _prewarmCts?.Cancel();
            PrewarmFiles.Clear();
            UpcomingIdlePages.Clear();
            FirstIdleContinuations.Clear();
            DecodedOrder.Clear();
        }
        PrewarmQueued.Clear();
        PrewarmedUnits.Clear();
        foreach(var key in DecodedImages.Keys.ToArray())
            if(DecodedImages.TryRemove(key,out var img))img.Dispose();
        CombatClips.Clear();
        CombatTextures.Clear();
        _cachedCombatRoom=null;
    }
    internal static void QueueFilePrewarm(string file)=>QueueFilePrewarm(file,PrewarmFiles);
    private static void QueueFilePrewarm(string file,ConcurrentQueue<string> queue)
    {
        if(_stopping||string.IsNullOrEmpty(file))return;
        if(CombatTextures.ContainsKey(file))return;
        if(Textures.TryGetValue(file,out var weak)&&weak.TryGetTarget(out var existing)&&GodotObject.IsInstanceValid(existing))
        {
            if(ShouldRetainForCombat())CombatTextures[file]=existing;
            return;
        }
        if(!PrewarmQueued.TryAdd(file,0))return;
        queue.Enqueue(file);
        EnsurePrewarmWorker();
    }
    private static void EnsurePrewarmWorker()
    {
        lock(PrewarmLock)
        {
            if(_stopping||_prewarmWorker!=null||
                (FirstIdleContinuations.IsEmpty&&UpcomingIdlePages.IsEmpty&&PrewarmFiles.IsEmpty))return;
            _prewarmCts=new CancellationTokenSource();
            var token=_prewarmCts.Token;
            _prewarmWorker=Task.Run(()=>RunPrewarmWorker(token));
        }
    }
    private static void RunPrewarmWorker(CancellationToken token)
    {
        try
        {
            while(true)
            {
                string? file;
                lock(PrewarmLock)
                    if(token.IsCancellationRequested||!(FirstIdleContinuations.TryDequeue(out file)||
                        UpcomingIdlePages.TryDequeue(out file)||PrewarmFiles.TryDequeue(out file)))break;
                if(DecodedImages.ContainsKey(file))continue;
                string fullPath=Path.Combine(Entry.Directory,"assets",file);
                if(!File.Exists(fullPath))continue;
                Image? img=null;
                try
                {
                    img=Image.LoadFromFile(fullPath);
                    if(img==null||img.IsEmpty())continue;
                    if(token.IsCancellationRequested)break;
                    img.GenerateMipmaps();
                    lock(PrewarmLock)
                    {
                        if(token.IsCancellationRequested)break;
                        if(!DecodedImages.TryAdd(file,img))continue;
                        img=null; // the upload queue now owns the image
                        DecodedOrder.Enqueue(file);
                    }
                }
                catch { }
                finally { img?.Dispose(); }
            }
        }
        finally
        {
            lock(PrewarmLock)
            {
                _prewarmCts?.Dispose();
                _prewarmCts=null;
                _prewarmWorker=null;
            }
            EnsurePrewarmWorker();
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
        if(MotionRig.Has(key))MotionRig.Warm(key);
        else {

        // Load the second page of every active monster before the rest of any one idle loop.
        if(unit.states.TryGetValue("idle",out var idle))
            for(int i=1;i<idle.pages.Length;i++)
                if(idle.pages[i].regions!=null)
                    QueueFilePrewarm(idle.pages[i].file,i==1?FirstIdleContinuations:UpcomingIdlePages);
        string[] priority=["hurt","death","break","permanent_break","closed_idle","open","close","right_death","right_attack","single_death","morph_to_head","morph_to_tail","morph_to_single"];
        var seen=new HashSet<string>(StringComparer.Ordinal){"idle"};
        foreach(var st in priority)
            if(seen.Add(st)&&unit.states.TryGetValue(st,out var clip))
                foreach(var page in clip.pages)QueueFilePrewarm(page.file);
        foreach(var kv in unit.states)
            if(seen.Add(kv.Key))
                foreach(var page in kv.Value.pages)QueueFilePrewarm(page.file);
        }
        // Also prewarm companion units & signature combat VFX for multi-part/summoning encounters.
        switch(key)
        {
            case "eye_fish":FieldFx.Prewarm("bloodtide_swirl");break;
            case "dandelion":FieldFx.Prewarm("dandelion_gust");break;
            case "hornet":FieldFx.Prewarm("toxic_mist_cloud","venom_splatter");break;
            case "hungry":FieldFx.Prewarm("hungry_guard","hungry_spawn");break;
            case "wall_eye":break;
            case "wall":
                FieldFx.Prewarm("wall_phase_transition");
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
            case "armed_zombie":
                FieldFx.Prewarm("club_contact","arm_drop_horde");
                break;
            case "blood_zombie":
                FieldFx.Prewarm("crimson_slash","lifesteal");
                break;
            case "drippler":
                FieldFx.Prewarm("crimson_splash","blood_bait_drop");
                break;
            case "slimed_zombie":
                FieldFx.Prewarm("ooze_contact");
                break;
            case "raincoat_zombie":
                FieldFx.Prewarm("rain_contact");
                break;
            case "harpy":
                FieldFx.Prewarm("talon_contact","feather_contact");
                break;
            case "imp":
                FieldFx.Prewarm("ember_contact","imp_absorb_fire");
                break;
            case "eye":
                FieldFx.Prewarm("eye_filament","eye_seal","eye_crash","eye_dive_trail","eye_rush_trail");
                break;
            case "zombie":
                FieldFx.Prewarm("zombie_grab","zombie_bite");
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
    internal static AnimatedSprite2D? Sprite(NCreatureVisuals? visuals)=>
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
        if(MotionRig.Has(key)){
            var proxy=Texture(MotionRig.Proxy(key));
            for(int i=0;i<clip.frames;i++)result.AddFrame(state,proxy);
        }else foreach(var page in clip.pages)
        {
            if(state=="idle"&&page.first>0&&page.regions!=null)break;
            AppendPage(result,state,unit,page);
        }
        Clips[(key,state)]=new(result);
        if(ShouldRetainForCombat())CombatClips[(key,state)]=result;
        return result;
    }
    private static void AppendPage(SpriteFrames frames,string state,Unit unit,Page page)
    {
        var atlas=Texture(page.file);
        for(int i=0;i<page.count;i++)
        {
            var frame=new AtlasTexture{Atlas=atlas,FilterClip=true};
            if(page.regions?[i] is {Length:6} r)
            {
                frame.Region=new Rect2(r[0],r[1],r[2],r[3]);
                frame.Margin=new Rect2(r[4],r[5],unit.width-r[2],unit.height-r[3]);
            }
            else frame.Region=new Rect2(0,i*unit.height,unit.width,unit.height);
            frames.AddFrame(state,frame);
        }
    }
    private static void ShowFrame(Player player,AnimatedSprite2D sprite,int index)
    {
        if(index>=player.LoadedFrames)
        {
            // SpriteFrames may be shared between several monsters at different phases.
            var frames=sprite.SpriteFrames;
            player.LoadedFrames=frames.GetFrameCount(player.State);
            foreach(var page in player.Clip.pages)
            {
                if(index<player.LoadedFrames)break;
                if(page.first!=player.LoadedFrames)continue;
                AppendPage(frames,player.State,Units[player.Key],page);
                player.LoadedFrames+=page.count;
            }
        }
        if(sprite.Frame!=index)sprite.Frame=index;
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
        if(MotionRig.Has(key))player.Rig=new MotionRig(sprite);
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
            "armed_zombie"=>(278,302),"blood_zombie"=>(275,262),
            "zombie_merman"=>(196,265),"eye_fish"=>(230,205),"hornet"=>(208,238),
            "antlion"=>(212,228),"charger"=>(292,214),"imp"=>(212,290),
            "eye" when height>=180=>(195,158),"eye"=>(157,128),"drippler"=>(196,232),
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
        var bind=MotionRig.Box(key);
        if(bind!=null){
            b=[bind[0]+unit.width/2,bind[1]+unit.height/2,bind[0]+unit.width/2+bind[2],bind[1]+unit.height/2+bind[3]];
            scale=key switch{
                "zombie_merman"=>240f/bind[2],"blood_zombie"=>267f/bind[2],"caster"=>244f/bind[2],
                "goblin_sorcerer"=>Math.Min(278f/bind[2],252f/bind[3]),
                "drippler"=>202f/bind[2],"hornet"=>218f/bind[2],"demon_scythe"=>122f/bind[2],
                "imp"=>226f/bind[2],_=>scale};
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
        if(worm)position=new(0,-77);
        if(bind!=null){
            position.X=-(bind[0]+bind[2]*.5f)*scale;
            if(!flying)position.Y=-(bind[1]+bind[3])*scale-12;
        }
        else if(!flying&&FieldTimeline.Contains(key)&&key is not ("wall" or "wall_eye" or "bone_serpent")&&!worm)
            position.Y-=(b[3]-unit.pivot[1])*scale+12;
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
        // The small eye from a split starts in the upper hover pose, 72 frame pixels higher.
        float intentLift=key=="eye"&&height<180?72*scale:0;
        Add(root,new Marker2D{Position=new(contentCenter.X,contentCenter.Y-h/2-48-intentLift)},"IntentPos");
        Add(root,new Marker2D{Position=key is "crawdad" or "granite" or "bone_serpent" or "zombie" or "slimed_zombie" or "raincoat_zombie" or "armed_zombie" or "blood_zombie"?contentCenter:position},"CenterPos");
        Add(root,new Marker2D{Position=new(contentCenter.X,contentCenter.Y-h/2-20)},"OrbPos");
        if(worm)
        {
            root.GetNode<Control>("%Bounds").Position=new(-128,-150);
            root.GetNode<Control>("%Bounds").Size=new(256,146);
            root.GetNode<Marker2D>("%CenterPos").Position=new(0,-77);
            root.GetNode<Marker2D>("%IntentPos").Position=new(0,-202);
        }
        return root;
    }
    private static void Add(Node root,Node node,string name)
    {
        node.Name=name;root.AddChild(node);node.Owner=root;node.UniqueNameInOwner=true;
    }
    private static void PlaceFrame(Player p,AnimatedSprite2D sprite)
    {
        int frame=sprite.Frame;
        Vector2 pos=Vector2.Zero;
        if(p.Clip.offsets is {} offsets&&frame<offsets.Length&&offsets[frame] is {Length:>=2} offset)
        {
            pos=new Vector2(offset[0],offset[1]);
            if(p.Key=="blood_zombie"&&sprite.FlipH)pos.X=-pos.X;
            // Interpolate travel only. The painted pose and the damage fence stay on their authored frames.
            if(p.Travel!=Vector2.Zero)
            {
                float now=offset.Length>2?offset[2]:0;
                float next=frame+1<offsets.Length&&offsets[frame+1] is {Length:>2} upcoming?upcoming[2]:0;
                float phase=frame>=p.Fence?0:(float)Math.Clamp(p.Time*p.Clip.fps-frame,0,1);
                pos+=p.Travel*Mathf.Lerp(now,next,phase);
            }
        }
        if(p.Key=="eye")
        {
            bool raised=p.LoopState=="float_idle";
            // Dive and rush are drawn from the upper hover. A hit may have broken flight already.
            if(!raised&&p.State is "dive" or "rush")
                pos.Y+=72*(1-Mathf.SmoothStep(0,6,Math.Min(frame,p.Clip.frames-1-frame)));
            if(raised&&p.State=="gaze")pos.Y-=72;
            if(raised&&p.State=="circle")pos.Y-=72*(1-Mathf.SmoothStep(0,11,frame));
            if(p.Dead)pos.Y+=(35/sprite.Scale.Y-35/.60f)*Mathf.SmoothStep(4,10,frame);
        }
        sprite.Offset=pos;
    }
    private static bool Start(Player player,string key,string state,bool once,Action? finished=null,Vector2 travel=default)
    {
        if(player.Dead&&state!="death"&&!state.EndsWith("_death",StringComparison.Ordinal))return false;
        if(!Units.TryGetValue(key,out var unit)||!unit.states.TryGetValue(state,out var clip))return false;
        if(!player.Sprite.TryGetTarget(out var sprite)||!GodotObject.IsInstanceValid(sprite))return false;
        if(!once&&!player.Once&&player.Key==key&&player.State==state)return true;
        // Smooth silhouette joins where an attack clip begins from a different base pose than its held idle.
        float phase=sprite.Frame*Mathf.Tau/48;
        player.JoinOffset=(key,state,player.State) switch
        {
            ("charger","ram","charge_hold")=>new(16.3f+4*Mathf.Sin(phase*6),18.7f+2.3f*Mathf.Sin(phase*2)),
            _=>Vector2.Zero
        };
        if(key is "charger" or "man_eater_whole" or "skeletron" or "hand")sprite.Offset=player.JoinOffset;
        player.Travel=travel;
        player.SampleSpell=null;player.Generation++;player.Fence=int.MaxValue;
        player.Key=key;player.State=state;player.Clip=clip;player.Time=0;player.Once=once;player.Finished=finished;
        sprite.SpriteFrames=Frames(key,state);
        player.LoadedFrames=sprite.SpriteFrames.GetFrameCount(state);
        sprite.Animation=state;sprite.Frame=0;sprite.Pause();
        if(key is "eye" or "raincoat_zombie" or "harpy" or "blood_zombie" or "drippler")
            sprite.ZIndex=state is "dive" or "rush" or "swoop" or "ram" or "hunt" or "slam" or "split_slam"?4:0;
        // A redirected attack may have changed facing on the previous clip.
        sprite.FlipH=player.LoopState.StartsWith("right_",StringComparison.Ordinal)&&state=="hurt";
        if(player.Rig!=null){
            player.Rig.Begin(key,state,player.LoopState,clip,once,player.Dead,unit.flying,travel);
            player.Rig.Draw(0,clip,0,player.Fence);
        }else if(UsesFramePlacement(key))PlaceFrame(player,sprite);
        return true;
    }
    private static bool UsesFramePlacement(string key)=>key is
        "zombie" or "eye" or "slimed_zombie" or "raincoat_zombie" or "harpy" or "imp" or
        "armed_zombie" or "blood_zombie" or "drippler";
    private static void Tick()
    {
        SyncCombatRetention();
        DrainPrewarmUploads(1);
        if(((SceneTree)Engine.GetMainLoop()).Paused||CombatManager.Instance?.IsPaused==true)return;
        double sceneDelta=((SceneTree)Engine.GetMainLoop()).Root.GetProcessDeltaTime();
        // Keep the hitch cap for attacks, movement and effects. Death fades have to
        // finish before the game's scene timer removes the creature, even below 20 fps.
        double dt=Math.Clamp(sceneDelta,0.0,0.10)*MotionRig.Rate;
        ClockSeconds+=dt;
        var finished=Pending;finished.Clear();
        for(int i=Players.Count-1;i>=0;i--)
        {
            var player=Players[i];
            if(!player.Sprite.TryGetTarget(out var sprite)||!GodotObject.IsInstanceValid(sprite))
            {Players.RemoveAt(i);continue;}
            double step=player.Dead?sceneDelta*player.Clip.frames/(player.Clip.fps*.81)*MotionRig.Rate:
                player.Once?dt:Math.Clamp(sceneDelta,0,.10);
            try{Advance(player,sprite,step,finished);}catch(Exception ex){MegaCrit.Sts2.Core.Logging.Log.Warn($"[TerraSpire] HdArt.Advance failed: {ex.Message}");}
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
        if(frame>=player.Fence&&player.Fence!=int.MaxValue){frame=player.Fence;player.Time=frame/(double)clip.fps;}
        ShowFrame(player,sprite,player.Once?(int)Math.Min(frame,clip.frames-1):(int)(frame%clip.frames));
        if(player.Rig!=null)player.Rig.Draw(player.Time,clip,dt,player.Fence);
        else if(UsesFramePlacement(player.Key))PlaceFrame(player,sprite);
        else if(player.JoinOffset!=Vector2.Zero)
        {
            float f=sprite.Frame;
            sprite.Offset=player.JoinOffset*(1-Mathf.SmoothStep(0,6,f));
        }
        else if(!player.Once&&!player.Dead&&player.Key is "skeletron" or "hand")
        {
            // Subtle 60fps hover bob for Skeletron & Hands so their 16fps idle sheets feel fluid in motion.
            float phaseOffset=player.Key=="skeletron"?0f:(player.LoopState.StartsWith("right_",StringComparison.Ordinal)?2.1f:1.05f);
            sprite.Offset=new Vector2(MathF.Sin((float)ClockSeconds*1.7f+phaseOffset)*3.5f,
                MathF.Sin((float)ClockSeconds*2.8f+phaseOffset)*6.5f);
        }
        player.SampleSpell?.Invoke(Math.Min((float)(player.Time*clip.fps),clip.frames-1));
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
    internal static MotionRig? Rig(NCreatureVisuals? v)=>Main(v)?.Rig;
    internal static Vector2 Pixel(NCreatureVisuals v,float[] point)
    {
        if(Main(v) is not {} player||Sprite(v) is not {} sp||!GodotObject.IsInstanceValid(sp))
            return GodotObject.IsInstanceValid(v)?v.GlobalPosition:Vector2.Zero;
        var unit=Units[player.Key];
        return sp.ToGlobal(sp.Offset+new Vector2(point[0]-unit.width*.5f,point[1]-unit.height*.5f));
    }
    internal static void PositionCard(AnimatedSprite2D sprite,string state)
    {
        if(FieldTimeline.Get("crawdad",state)?.clamp_anchor is not {} anchors||sprite.Frame>=anchors.Length)return;
        if(sprite.GetNodeOrNull<Control>("ClampedCard") is not {} card)return;
        if(Find(sprite)?.Rig?.Socket("claw") is {} grip){card.Position=sprite.ToLocal(grip);return;}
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
    internal static async Task Timed(NCreatureVisuals visual,string state,int[] markers,Func<int,Task> trigger,bool holdFenceOnTrigger=false,Vector2 travel=default,bool faceRight=false,int[]? beats=null,Action<float>? sampleSpell=null)
    {
        var p=Main(visual);var sprite=Sprite(visual);
        if(p==null||sprite==null||!Start(p,p.LoopKey,state,true,travel:travel))return;
        p.Rig?.SetBeats(beats??markers);
        p.SampleSpell=sampleSpell;
        if(faceRight){sprite.FlipH=true;if(p.Rig==null)PlaceFrame(p,sprite);}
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
            if(p.Generation==token)p.Fence=int.MaxValue;
            while(!p.Dead&&p.Generation==token&&p.Once&&FieldFx.Alive(sprite)&&p.Time<clip.frames/(double)clip.fps)
                await Wait(sprite,.000001);
        }
        finally{if(p.Generation==token){p.Fence=int.MaxValue;p.SampleSpell=null;}}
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
    // A counterattack can trigger a dodge, shield or phase change between hits.
    // Starting a new clip there invalidates Timed's remaining damage markers.
    // Only cosmetic reactions wait. Death, stun and a broken eye still interrupt.
    internal static void Reaction(NCreatureVisuals? visuals,string state,string after)
    {
        var player=Main(visuals);
        if(player==null||player.Dead||!HasState(visuals,state))return;
        if(player.Once&&player.Fence!=int.MaxValue)
        {
            int token=player.Generation;
            // Coalesce several reactions during the same move into the latest one.
            player.Finished=()=>
            {
                if(!player.Dead&&player.Generation==token&&FieldFx.Alive(visuals))
                    Once(visuals,state,after);
            };
            return;
        }
        Once(visuals,state,after);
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
            {ShowFrame(player,sprite,clamped);player.Rig?.Draw(player.Time,player.Clip,0,player.Fence);}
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
        if(player.LoopKey=="wall_eye")return;
        if(player.Once&&player.State!="hurt"&&!player.State.EndsWith("_hurt",StringComparison.Ordinal)){
            player.Rig?.React();
            return;
        }
        var variant=player.LoopState.Replace("_idle","_hurt",StringComparison.Ordinal);
        Start(player,player.LoopKey,variant!=player.LoopState&&Units[player.LoopKey].states.ContainsKey(variant)?variant:"hurt",true);
        // WallColumn is an anchored backdrop. Only connected worm segments share a flinch.
        if(player.LoopKey=="worm_head")
            foreach(var part in WallParts(visuals))Start(part,part.LoopKey,"hurt",true);
    }
    public static void Die(NCreatureVisuals? visuals)
    {
        var player=Main(visuals);if(player==null||player.Dead)return;
        if(visuals?.GetNodeOrNull<Control>("%Bounds") is {} bounds){bounds.MouseFilter=Control.MouseFilterEnum.Ignore;bounds.Visible=false;}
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
            if(!tree.Paused&&CombatManager.Instance?.IsPaused!=true)elapsed+=Math.Clamp(tree.Root.GetProcessDeltaTime(),0.0,0.10)*MotionRig.Rate;
        }
    }
    public static async Task Action(NCreatureVisuals? visuals,string state,Func<Task> hit,int[]? hitFrames=null,Vector2 travel=default,Action<float>? sampleSpell=null)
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
        await Timed(visuals!,state,hitFrames??[clip.hitFrame??clip.frames/2],async _=>{
            if(FieldFx.Alive(visuals)&&CombatManager.Instance?.IsInProgress==true)await hit();
        },travel:travel,sampleSpell:sampleSpell);
    }
    internal static AnimatedSprite2D WormPart(bool tail, int index)
        => CreateSprite(tail ? "worm_tail" : "worm_body", "Segment" + index, new(0, -77), WormScale);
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
        if(Main(root)?.LoopKey=="worm_head" && root.GetNodeOrNull<Node2D>("Visuals") is {} body)
        {
            foreach(var sprite in body.GetChildren().OfType<AnimatedSprite2D>())
                if(sprite.Visible && sprite.Name != "AnimatedSprite2D" && Find(sprite) is {} p)yield return p;
            yield break;
        }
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
        if(MotionRig.Has(key)){MotionRig.Warm(key);return;}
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
            BrainShell=>"brain_eye_phase",
            BrainBuffer=>"brain_buffer_pulse",MentalConfusion=>"brain_confusion",
            EaterFracture=>"eater_fracture",EaterGrowth=>"eater_growth",
            ExposedSkull=>"skeletron_exposed_skull",
            ScarfPower=>"scarf",
            PhantomCriticalPower=>"phantom_critical",
            BeeSwarmPower=>"bee_swarm",
            BeeVenomPower=>"queen_poison_needle",
            BaitTarget=>"bait_target",SandMomentum=>"momentum",RainArmor=>"rain_armor",MeadowWind wind=>wind.Tailwind?"tailwind":"headwind",
            EnemyTrait when power.IsMutable=>power.Owner?.Monster switch
            {
                Zombie=>"arm_break",ArmedZombie=>"disarm",GraniteGolem g=>!g.Awake?"granite_dormant":g.Shielded?"granite_curl":"granite_core",
                Harpy=>"harpy_pursuit",Crawdad=>"claw_lock",BloodZombie=>"bloodlust",Drippler=>"drippler_split",
                Hornet=>"hornet_stinger",
                ManEater=>"ambush_bite",QueenBee=>"queen_honey_guard",HoneyBee=>"queen_honey_guard",
                HoneySac=>"queen_honey_sac",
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
