using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;
using static System.MathF;
namespace TerraSpire;

// Small bind meshes share a texture between all clips. Only pose matrices and a
// single dynamic vertex buffer change while a creature is alive.
internal sealed partial class MotionRig
{
    private sealed record Bone(string tag,int parent,float x,float y,float u,float v);
    private sealed record Bind(Bone[] bones,float[] xy,float[] weights,int[] tri);
    private sealed record Skin(string file,float[] box);

    private static readonly Dictionary<string,Dictionary<string,Dictionary<string,Skin>>> catalog=Read<Dictionary<string,Dictionary<string,Dictionary<string,Skin>>>>("assets/rig/units.json")??[];
    private static readonly Dictionary<string,string> prefs=Read<Dictionary<string,string>>("TerraSpire.art.json")??[];
    private static T? Read<T>(string f){
        try{var path=Path.Combine(Entry.Directory,f);return File.Exists(path)?JsonSerializer.Deserialize<T>(File.ReadAllBytes(path)):default;}
        catch(Exception ex){MegaCrit.Sts2.Core.Logging.Log.Warn($"[TerraSpire] {f} {ex.Message}");return default;}
    }
    private static string Version(string key)=>System.Environment.GetEnvironmentVariable("TERRA_ART_VARIANT")??prefs.GetValueOrDefault(key,prefs.GetValueOrDefault("default",key is "hornet" or "drippler" or "demon_scythe"?"B":"A"));
    private static Dictionary<string,Skin> Skins(string key,string? version=null){var sets=catalog[key];return sets.GetValueOrDefault(version??Version(key))??sets["A"];}
    private string? version;
    internal static float[]? Box(string key){
        if(!Has(key)||(key!="goblin_sorcerer"&&!Skins(key)["idle"].file.StartsWith("rig/B/")))return null;
        return Skins(key)["idle"].box;
    }
    internal static bool Has(string key)=>catalog.ContainsKey(key);
    internal static float Rate{
        get{
            if(SaveManager.Instance is not { IsPrefsLoaded:true } sm)return 1;
            return sm.PrefsSave.FastMode switch {FastModeType.Fast=>1.42f,FastModeType.Instant=>1.85f,_=>1};
        }
    }
    private static readonly Dictionary<string,Bind> binds=[];
    private static readonly Dictionary<string,Task<Bind?>> work=[];
    internal static void Prepare(){
        foreach(string key in catalog.Keys)foreach(var skin in Skins(key).Values){
            string f=skin.file;
            work[f]=Task.Run(()=>Read<Bind>("assets/"+f+".json"));
        }
    }
    internal static void Warm(string key){
        if(Has(key))foreach(var skin in Skins(key).Values)HdArt.QueueFilePrewarm(skin.file+".png");
        if(key=="drippler")HdArt.QueueFilePrewarm("rig/B/bud.png");
    }
    internal static string Proxy(string key)=>Skins(key)["idle"].file+".png";
    private readonly Node2D canvas=new(){Name="Articulated"};
    private readonly Node2D shade=new(){Name="Contact",ZIndex=-1};
    private readonly AnimatedSprite2D carrier;
    private readonly Node2D[] echoes=[new(),new(),new(),new()];
    private readonly float[] lives=new float[4];
    private static readonly Color[] white=[Colors.White];
    private readonly Color[] tone=[Colors.White];
    private Texture2D tex=null!,shadow=null!;
    private Bind bind=null!;
    private Transform2D[] joints=[];
    private Vector2[] uv=[],rest=[],posed=[],from=[],jointOrigin=[],jointTip=[];
    private string file="",key="",state="",hold="";
    internal string ActionId="";
    private int[] markers=[];
    private float w,h,l,t,join,phase,step,slump;
    private Vector2 center,root,travel;
    private bool alt,loop,fall,flying;
    private int echo;
    private float until,flinchTime;
    internal void React(){if(!fall&&key!="brain")flinchTime=.145f;}
    private static readonly int[] emptyI=[];
    private static readonly float[] emptyF=[];
    internal MotionRig(AnimatedSprite2D owner){
        carrier=owner;carrier.SelfModulate=Colors.Transparent;
        carrier.AddChild(shade);
        foreach(var e in echoes){carrier.AddChild(e);e.Visible=false;}
        carrier.AddChild(canvas);
        phase=(owner.GetInstanceId()%97)*.117f;
        shadow=HdArt.Texture("rig/contact.png");
    }
    private void BindTo(Skin s){
        if(file==s.file)return;
        if(!binds.TryGetValue(s.file,out var data)){
            data=work.TryGetValue(s.file,out var job)?job.GetAwaiter().GetResult():Read<Bind>("assets/"+s.file+".json");
            if(data==null)throw new InvalidDataException(s.file);
            binds[s.file]=data;
        }
        bind=data;file=s.file;
        tex=HdArt.Texture(file+".png");int n=bind.xy.Length/2;
        l=s.box[0];t=s.box[1];w=s.box[2];h=s.box[3];center=P(50,50);
        rest=new Vector2[n];posed=new Vector2[n];uv=new Vector2[n];from=new Vector2[n];
        for(int i=0;i<n;i++){
            uv[i]=new(bind.xy[i*2],bind.xy[i*2+1]);posed[i]=rest[i]=new(l+uv[i].X*w,t+uv[i].Y*h);
        }
        jointOrigin=new Vector2[bind.bones.Length+1];jointTip=new Vector2[jointOrigin.Length];joints=new Transform2D[jointOrigin.Length];
        for(int i=1;i<joints.Length;i++){
            var b=bind.bones[i-1];jointOrigin[i]=P(b.x,b.y);jointTip[i]=P(b.u,b.v);
        }
        join=0;
    }
    internal void Begin(string actor,string anim,string stance,HdArt.Clip clip,bool once,bool dead,bool flies,Vector2 path){
        key=actor;state=anim;hold=stance;loop=!once;fall=dead||state is "death" or "right_death" or "single_death" or "broken_death" or "disarmed_death" or "float_death" or "split_death";
        flying=flies;travel=path;version??=Version(key);var skins=Skins(key,version);alt=skins["idle"].file.StartsWith("rig/B/");
        string form=skins.ContainsKey(state)?state:state.StartsWith("right_")?"right_idle":
            state.StartsWith("disarmed_")?"disarmed_idle":state.StartsWith("split_")?"split_idle":
            state.StartsWith("phase2_")?"phase2_idle":state.StartsWith("float_")?"float_idle":hold;
        // One continuous vine. Old charge frames already contain a cut and a displaced jaw.
        if(key=="man_eater_whole")form="idle";
        // The old dizzy sheet is painted with its jaw already open.
        if(key=="skeletron"&&form=="dizzy_recover")form="idle";
        if(key=="granite"){
            if(state.StartsWith("curled_")||state=="uncurl")form="shield_curl";
            else if(state is "hammer" or "chips" or "quake" or "curl")form="idle";
        }
        if(key=="wall_eye"&&state is "break" or "permanent_break" or "close" or "closed_idle")form="closed_idle";
        if(key=="wall_eye"&&state=="open")form="idle";
        if(key=="drippler"&&alt)form="idle";
        if(fall&&!string.IsNullOrEmpty(file))form=skins.FirstOrDefault(x=>x.Value.file==file).Key??form;
        var skin=skins.GetValueOrDefault(form)??skins["idle"];
        bool same=file==skin.file;
        if(same){Array.Copy(posed,from,posed.Length);join=1;}
        BindTo(skin);
        if(fall){ClearTrails();flinchTime=0;PrepareExit();}
        if(key=="drippler"&&alt&&!fall){
            bud??=HdArt.Texture("rig/B/bud.png");
            if(state=="split")spent=false;
            else if(state=="split_idle"||state is "split_hurt" or "split_slam" or "split_drip")spent=true;
            else if(state is "idle" or "split_ready_idle")spent=false;
        }
        markers=clip.hitFrames is {Length:>0}?clip.hitFrames:clip.hitFrame.HasValue?[clip.hitFrame.Value]:[clip.frames/2];
        if(loop||fall)ActionId="";
        if(state is "death" or "despawn")ClearTrails();
        until=0;

    }
    internal void SetBeats(int[] hits){if(hits.Length>0)markers=hits;}
    private Vector2 P(float x,float y)=>new(l+w*x*.01f,t+h*y*.01f);
    private static float Ease(float x){x=Math.Clamp(x,0,1);return x*x*(3-2*x);}
    private static float S(float a,float b,float x)=>Ease((x-a)/(b-a));
    private static float Tent(float x,float a,float b,float c)=>S(a,b,x)*(1-S(b,c,x));
    private static Transform2D Turn(Vector2 pivot,float deg,Vector2 delta=default,float pitch=0,float yaw=0){
        // Foreshortening of rigid bones rotated out of the picture plane.
        float r=deg*(MathF.PI/180),c=Cos(r),s=Sin(r),u=Cos(yaw*.0174533f),v=Cos(pitch*.0174533f);
        var mat=new Transform2D(new(c*u,s*u),new(-s*v,c*v),Vector2.Zero);
        mat.Origin=pivot+delta-mat*pivot;
        return mat;
    }
    private void Bend(int i,float degrees,float dx=0,float dy=0,float pitch=0,float yaw=0){
        joints[i]=joints[bind.bones[i-1].parent]*Turn(jointOrigin[i],degrees,new(w*dx*.01f,h*dy*.01f),pitch,yaw);
    }
    internal Vector2? Socket(string part){
        for(int j=1;j<joints.Length;j++)if(bind.bones[j-1].tag==part){
            var p=joints[j]*jointTip[j];if(carrier.FlipH)p.X=-p.X;
            return carrier.ToGlobal(p);
        }
        return null;
    }
    private readonly List<Node2D> dashGhosts=[];
    internal void Snapshot(Node2D ghost){
        dashGhosts.RemoveAll(g=>!FieldFx.Alive(g));
        dashGhosts.Add(ghost);
        // Godot clears a freshly attached canvas before the first Draw signal.
        // Freeze this pose once, otherwise subsequent frames would drag the trail.
        var vertices=(Vector2[])posed.Clone();
        var faces=bind.tri;var map=uv;var texture=tex;
        ghost.Draw+=()=>Paint(ghost,faces,vertices,map,white,texture);
        ghost.QueueRedraw();
    }
    private void ClearTrails(){
        for(int i=0;i<4;i++){lives[i]=0;echoes[i].Visible=false;}
        foreach(var g in dashGhosts)if(FieldFx.Alive(g)){g.Hide();g.QueueFree();}
        dashGhosts.Clear();
    }
    private Texture2D? bud;
    private bool spent;
    private Vector2 socketWorld;
    internal Vector2? BudOrigin()=>alt&&key=="drippler"?socketWorld:null;
    private void DrawBud(float f){
        if(!alt||key!="drippler"||bud==null||spent||fall)return;
        var p=Socket("off");
        if(!p.HasValue)return;
        socketWorld=p.Value;
        if(state=="split"&&f>=21){spent=true;return;}
        float ready=state=="split_ready_idle"?1:state=="split"?1+S(6,20,f):0;
        float size=w*(.154f+.031f*ready);
        var pt=carrier.ToLocal(socketWorld);
        RenderingServer.CanvasItemAddTextureRect(canvas.GetCanvasItem(),new Rect2(pt-new Vector2(size/2,size/2),new(size,size)),bud.GetRid(),false,tone[0]);
    }
    private static void Paint(Node2D node,int[] ix,Vector2[] vertices,Vector2[] coords,Color[] colors,Texture2D image){
        var id=node.GetCanvasItem();
        RenderingServer.CanvasItemClear(id);
        RenderingServer.CanvasItemAddTriangleArray(id,ix,vertices,colors,coords,emptyI,emptyF,image.GetRid(),-1);
    }
    internal void Draw(double seconds,HdArt.Clip clip,double dt,int limit){
        float f=Min((float)(seconds*clip.fps),limit);
        if(loop)f%=clip.frames;
        float z=Math.Clamp(f/Max(1,clip.frames-1),0,1);
        step=(float)dt;
        phase+=step*(key is "hornet" or "queen_bee"?5.2f:3.3f);
        float floor=(-carrier.Position.Y-12)/Max(.01f,Abs(carrier.Scale.Y));
        bool ground=key is not ("wall" or "wall_eye" or "wall_column" or "worm_body" or "worm_tail" or "worm_head" or "hand");
        root=Vector2.Zero;tone[0]=Colors.White;
        if(fall&&SpecialExit(z,floor))return;
        if(fall)Fall(z);else Act(f,z);
        if(!fall&&flinchTime>0){
            float amount=Tent(flinchTime,0,.11f,.145f);
            var impact=Turn(center,amount*2.4f,new(w*amount*.022f,0));
            for(int j=1;j<joints.Length;j++)joints[j]=impact*joints[j];
            tone[0]=new(1+.22f*amount,1-.21f*amount,1-.21f*amount);
            flinchTime=Max(0,flinchTime-step);
        }
        float maxY=-10000,minX=float.MaxValue,maxX=float.MinValue;
        float blend=Ease(join);
        var weight=bind.weights;
        for(int i=0,j=0;i<posed.Length;i++,j+=6){
            Vector2 origin=rest[i];
            var p=(joints[(int)weight[j]]*origin)*weight[j+1]+(joints[(int)weight[j+2]]*origin)*weight[j+3]+(joints[(int)weight[j+4]]*origin)*weight[j+5];
            if(carrier.FlipH)p.X=-p.X;
            if(blend>0)p=p.Lerp(from[i],blend);
            posed[i]=p;maxY=Max(maxY,p.Y);minX=Min(minX,p.X);maxX=Max(maxX,p.X);
        }
        join=Max(0,join-step*17);
        float centerX=(minX+maxX)*.5f,land=0;
        if(fall&&ground){
            // Follow the lowest moving support point until the body hits the ground.
            float d=Max(0,(z-.13f)/.45f);
            float fallY=flying||key is "bone_serpent" or "demon_scythe"?Min(1,d*d):S(.03f,.29f,z);
            land=(floor-maxY+Min(h,w)*.023f)*fallY;
            if(z>.58f&&z<.75f)land-=h*(key is "eye" or "creeper" or "eye_fish"?.085f:.015f)*Sin((z-.58f)*PI/.17f);
            for(int i=0;i<posed.Length;i++)posed[i].Y+=land;
        }
        float a=fall?1-S(.73f,.994f,z):state=="despawn"?1-S(.56f,.99f,z):state=="spawn"?S(0,.29f,z):1;
        carrier.Offset=root;
        if(a<=0){canvas.Visible=false;shade.Visible=false;ClearTrails();return;}
        canvas.Visible=true;
        canvas.Modulate=new(1,1,1,a);
        Paint(canvas,bind.tri,posed,uv,tone,tex);
        DrawBud(f);
        if(fall)Remnants(z);
        if(ground){
            float dist=Math.Clamp((floor-maxY-land)/Max(h,60),0,1);
            float width=Min(650,(maxX-minX)*(.84f-.22f*dist));
            shade.Visible=true;
            var rid=shade.GetCanvasItem();
            RenderingServer.CanvasItemClear(rid);
            RenderingServer.CanvasItemAddTextureRect(rid,new Rect2(centerX-width*.5f,floor-15,width,31),shadow.GetRid(),false,new Color(1,1,1,a*(1-.5f*dist)));
        }
        for(int i=0;i<4;i++)if(lives[i]>0){
            lives[i]=Max(0,lives[i]-step);echoes[i].Visible=lives[i]>0;
            echoes[i].Modulate=new Color(1,1,1,lives[i]*2.2f);
        }
        until-=step;
        if(trailing&&!fall&&until<=0){
            var e=echoes[echo];e.Visible=true;Paint(e,bind.tri,posed,uv,white,tex);
            e.Modulate=new(1,.93f,.84f,.35f);lives[echo]=.155f;echo=(echo+1)%4;until=.033f;
        }
    }
    private bool trailing;
    private void Fall(float z){
        trailing=false;
        float kick=Tent(z,0,.105f,.34f),lose=S(.025f,.26f,z),roll=S(.13f,.595f,z*z*.48f+z*.72f),impact=Tent(z,.55f,.62f,.73f);
        float bearing=key switch{
            "zombie"=>91,"slimed_zombie"=>79,"armed_zombie"=>99,"raincoat_zombie"=>-86,
            "blood_zombie"=>alt?82:94,"zombie_merman"=>alt?144:92,"caster"=>alt?-104:83,
            "goblin_sorcerer"=>alt?95:113,"imp"=>alt?-116:105,"eye"=>159,"eye_fish"=>alt?174:-132,
            "harpy"=>alt?-28:-49,"hornet"=>-112,"queen_bee"=>-48,"demon"=>alt?154:172,
            "man_eater_whole"=>alt?-55:-62,"dandelion"=>-64,"bone_serpent"=>13,
            "crawdad"=>-162,"worm_head"=>42,"wall"=>-30,"hungry"=>-112,"wall_eye"=>62,_=>0};
        bool biped=!flying&&key is not ("wall" or "wall_column" or "worm_head" or "worm_body" or "worm_tail" or "wall_eye" or "bone_serpent" or "crawdad");
        float angle=kick*8+bearing*roll-impact*Sign(bearing)*4;
        if(key is "harpy" or "queen_bee")angle+=31*Tent(z,.025f,.25f,.51f);
        float slip=(alt?.087f:.061f)*lose+(flying?.13f*roll:0);
        if(key is "wall_eye" or "wall" or "worm_head")slip=-.07f*roll;
        var pivot=biped?P(bearing>0?70:32,91):center;
        root=new(w*slip,h*(-.09f*kick));
        if(key=="crawdad"){root.Y-=.38f*h*Sin(roll*PI);root.X-=w*.33f*roll;}
        if(key=="armed_zombie"){angle=kick*9-81*S(.08f,.60f,z);pivot=P(31,94);}
        if(key=="blood_zombie"){angle=kick*6-61*S(.15f,.70f,z);pivot=P(23,86);root.X-=w*.11f*roll;}
        if(key=="harpy"){root.X-=w*.31f*roll;angle-=19*Sin(roll*PI);}
        if(key=="queen_bee"){root.X+=w*.22f*Sin(roll*Tau);angle+=23*Sin(roll*PI*2);}
        if(key=="eye_fish")root.X-=w*.26f*roll;
        if(key is "wall_eye" or "wall" or "worm_head")root.Y+=h*.8f*roll*roll;
        joints[0]=Turn(pivot,angle,root);
        // Roll onto the far shoulder. Hands, tails and wings fold first, so that
        // peripheral points cannot hold the torso aloft on the last contact.
        if(key is not ("eye" or "eye_fish" or "bone_serpent" or "wall" or "wall_eye")){
            float bank=key switch{"harpy" or "demon" or "queen_bee"=>49,"imp" or "goblin_sorcerer" or "zombie_merman"=>48,"zombie"=>28,_=>37};
            joints[0]=Turn(joints[0]*center,0,default,bank*S(.21f,.58f,z))*joints[0];
        }
        float dead=S(.2f,.7f,z);
        tone[0]=new(1-dead*.28f,1-dead*.27f,1-dead*.20f);
        float drop=lose-.35f*impact;
        for(int i=1;i<joints.Length;i++){
            string tag=bind.bones[i-1].tag;
            float arc=tag switch{
                "head" when key=="bone_serpent"=>-27*drop+impact*11,
                "head" when key is "wall" or "hungry" or "worm_head"=>-17*lose,
                "head"=>15*kick-21*drop+8*roll,
                "jaw" or "chin"=>-24*lose+14*roll,"throat"=>15*lose,
                "body"=>biped?8*kick-8*drop:0,"crest" or "fin"=>-19*lose+18*roll,
                "arm"=>16*kick-27*drop+18*roll,"wrist" or "claw"=>-18*drop+7*roll,
                "off"=>19*drop-11*roll,"palm"=>17*kick+13*roll,"blade"=>-23*roll,
                "leg"=>-12*lose+9*roll,"thigh"=>15*lose,"heel" or "toe"=>17*roll,"foot"=>-18*lose,
                "wing"=>34*lose-10*roll,"pin"=>29*roll,"far"=>-37*drop,
                "base"=>-18*lose,"neck"=>-23*lose+7*impact,
                "tail"=>25*drop-7*roll,"tip"=>18*roll-10*kick,_=>0};

            if(key is "harpy" or "queen_bee" or "hornet")arc=tag switch{
                "wing"=>-16*lose+42*roll,"far"=>-20*lose+43*roll,"pin"=>19*roll,
                "arm" or "off"=>47*drop,"palm" or "wrist"=>27*roll,"tail"=>13*lose-9*roll,_=>arc};
            if(key=="demon")arc=tag switch{"wing"=>49*roll,"pin"=>18*lose,"far"=>-38*roll,"arm"=>13*roll,"off"=>17*roll,_=>arc};
            if(key=="armed_zombie")arc=tag switch{"arm"=>21*lose-13*roll,"blade"=>36*lose,"wrist"=>-19*roll,_=>arc};
            if(key=="blood_zombie"&&alt)arc=tag switch{"arm"=>-17*lose,"wrist"=>-22*drop,"off"=>26*drop,"crest"=>-33*roll,"leg"=>24*drop,"heel"=>19*drop,_=>arc};
            if(key=="imp")arc=tag switch{"tail"=>18*lose,"tip"=>44*drop,"arm"=>alt?-59*lose:12*lose,"crest"=>-33*roll,_=>arc};
            if(key=="caster")arc=tag switch{"arm"=>alt?-47*drop:24*drop,"blade"=>alt?28*roll:43*roll,"wrist"=>-22*drop,_=>arc};
            Bend(i,arc,0,tag=="body"&&biped?5*lose:0,tag is "wing" or "far"?55*drop:0,tag is "wing" or "pin"?54*drop:0);
        }
    }
    // All channels are angles in degrees or displacements in percent of the bind box.
    // 'load' is anticipation, 'strike' reaches 1 on the marker, 'follow' trails it.
    private void Act(float frame,float z){
        int k=0;while(k+1<markers.Length&&frame>(markers[k]+markers[k+1])*.5f)k++;
        float at=markers[k],a=k==0?0:(markers[k-1]+at)*.5f;
        float next=k+1==markers.Length?at+Max(2,(frame<1?14:frame/Max(z,.001f))-at):(at+markers[k+1])*.5f;
        float span=Max(1,at-a),release=Max(1,next-at);
        float prep=alt?key switch{"eye_fish"=>.4f,"caster"=>.63f,"blood_zombie"=>.51f,"imp"=>.35f,_=>.53f}:.61f;
        float load=Tent(frame,a,a+span*prep,at);
        float strike=Tent(frame,a+span*prep,at,at+.84f*release);
        float follow=Tent(frame,at,at+.30f*release,at+release);
        if(loop)load=strike=follow=0;
        float e=strike-.58f*load-.15f*follow,o=load-.42f*strike+.32f*follow;
        float swing=Sin(phase),lag=Sin(phase-.72f),beat=Sin(phase*(key is "hornet" or "queen_bee"?5.4f:2.35f));
        float x=0,y=flying?1.35f*swing:0,r=0,body=1.15f*swing,head=-1.45f*lag,jaw=0,arm=1.85f*lag,wrist=1.45f*swing,off=-arm,palm=-wrist,claw=0;
        float blade=0,tail=3.7f*lag,tip=5*Sin(phase-1.2f),wing=6.5f*beat,far=-wing,pin=3*Sin(phase*2.35f-.54f);
        float knee=0,shoe=0,leg=0,heel=0,neck=0,stem=0,crest=2*lag,fin=3*swing,iris=0,reach=0,lift=0,bank=0,tilt=0;
        float travelT=0,arc=0;
        trailing=false;
        if(key=="brain"){
            // Keep both phases on the same anchor. Damage flashes but never displaces the caster.
            Array.Fill(joints,Transform2D.Identity);
            if(state is "hurt" or "phase2_hurt" or "phase2_dodge"){
                float blink=Tent(z,0,.2f,.95f);
                tone[0]=state=="phase2_dodge"?new(1+.16f*blink,1+.19f*blink,1+.60f*blink):new(1+.29f*blink,1-.26f*blink,1-.24f*blink);
            }
            return;
        }
        if(key=="skeletron"&&(state=="dizzy_recover"||slump>0)){
            // Settle once, then hold the bite closed. Never restart the dip on an idle loop.
            slump=Mathf.MoveToward(slump,state=="dizzy_recover"?1:0,step*6.5f);
            float low=Ease(slump);
            if(low>0){
                root=new Vector2(-w*.045f*low,h*.105f*low);
                Array.Fill(joints,Turn(center,-8.5f*low,root));
                if(state=="hurt")tone[0]=new(1.25f,.81f,.8f);
                return;
            }
        }
        if(key=="wall_column"||(key=="wall_eye" && state is not ("laser" or "deathray" or "cast"))){
            Array.Fill(joints,Transform2D.Identity);
            return;
        }
        if(key=="granite"&&file.EndsWith("granite_2")){
            // The guarded drawing has both forearms locked in a high guard.
            // Keep the fingers, fists and forearms on the same rigid transform.
            bool recoil=state=="hurt";
            float push=recoil?-Tent(z,0,.20f,.98f):e;
            if(state=="uncurl")push=-S(.18f,.80f,z);
            bool hammer=state.EndsWith("hammer"),quake=state.EndsWith("quake");
            float lunge=hammer?10:quake?4:state.EndsWith("chips")?3:1.8f;
            root=new Vector2(-w*.01f*lunge*push,-h*(quake?.12f:hammer?.054f:.011f)*load);
            joints[0]=Turn(P(52,94),push*(hammer?-4:-1.5f),root);
            for(int i=1;i<joints.Length;i++){
                var tag=bind.bones[i-1].tag;
                if(tag is "foot" or "leg" or "heel" or "thigh")joints[i]=Transform2D.Identity;
                else if(tag=="head")joints[i]=joints[0]*Turn(P(42,37),1.6f*push);
                else joints[i]=joints[0];
            }
            if(recoil)tone[0]=new(1-.25f*push,1+.13f*push,1+.18f*push);
            return;
        }
        if(state.EndsWith("hurt")||state=="hit"){
            var flinch=Tent(z,0,.19f,.98f);
            x=5*flinch;y-=2*flinch;body+=7*flinch;head+=10*flinch;arm+=9*flinch;
            wing-=21*flinch;tail-=12*flinch;
            tone[0]=new(1+.35f*flinch,1-.24f*flinch,1-.24f*flinch);
        }else switch(key){
            case "zombie":
                if(state is "bite" or "broken_bite"){body-=14*e;head-=13*e;jaw-=23*o;off-=13*e;arm+=11*load;x-=11*e;y-=6*strike;}
                else if(state=="detach"){body+=10*strike;arm-=36*strike;wrist-=18*follow;}
                else {arm+=26*e;wrist-=17*e;off+=15*o;body-=7*e;reach=12*e;x-=state=="short_grab"?4*e:10*e;}
                break;
            case "slimed_zombie":
                if(state=="stick"){arm+=26*e;wrist-=29*e;reach=6*e;head-=8*e;crest+=17*follow;}
                else{body+=7*e;off-=16*e;palm+=27*e;head-=18*o;crest-=17*e;}
                break;
            case "raincoat_zombie":
                if(state=="ram"){body-=15*e;head+=5*e;arm+=18*load;off+=25*e;leg-=22*e;heel+=15*strike;arc=3;travelT=strike;}
                else{r-=6*e;knee+=21*strike;shoe-=18*strike;arm+=28*e;off-=18*e;y-=16*strike;x-=21*e;}
                break;
            case "armed_zombie":
                switch(state){
                    case "raise":case "charge_hold":arm+=23*(loop?1:e);wrist+=19*(loop?1:e);blade+=12*load;body+=6*strike;break;
                    case "guard":blade+=25*e;arm-=7*e;wrist+=12*e;off+=36*e;break;
                    case "disarm":blade-=40*strike;body+=9*strike;arm-=27*follow;break;
                    case "jab":arm+=27*e;wrist-=12*e;reach=12*e;head+=7*e;off-=19*e;x-=9*e;break;
                    default:arm-=24*e;wrist-=19*e;blade-=28*e;body-=10*e;x-=11*e;off+=14*e;break;
                }break;
            case "blood_zombie":
                if(state=="hunt"){
                    travelT=strike;arc=alt?9:4;body-=(alt?6:13)*e;arm+=(alt?14:30)*e;wrist-=(alt?19:9)*e;off-=(alt?31:15)*e;
                    reach=(alt?8:13)*e;knee+=16*strike;heel-=24*strike;crest+=23*follow;head+=9*load;
                }else if(alt){
                    arm+=(k==0?19:-12)*e;wrist+=(k==0?-25:17)*e;claw-=18*e;off+=(k==1?37:-16)*e;palm+=(k==1?21:-16)*e;
                    body-=6*e;crest+=18*o;reach=10*e;x-=10*e;
                }else{
                    body-=(k==0?10:16)*e;arm+=(k==0?26:-10)*e;wrist-=23*o;off+=(k==1?34:-16)*e;palm+=24*e;x-=14*e;
                }break;
            case "zombie_merman":
                if(state=="spit"){
                    head+=(alt?15:8)*o;jaw-=(alt?16:26)*strike;neck=alt?24*load:0;crest+=16*follow;
                    body-=(alt?10:15)*e;off+=alt?21*e:-9*e;arm+=14*load;
                }else if(state=="dive"){
                    y+=alt?6*load-12*strike:8*load-7*strike;r-=(alt?16:29)*e;head-=13*e;arm-=26*e;leg-=29*o;knee+=17*o;heel+=22*o;
                }else{
                    travelT=strike;arc=alt?37:26;body-=7*e;head+=8*e;arm+=(alt?20:38)*e;off+=(alt?24:-32)*e;
                    knee-=23*e;leg-=31*e;shoe+=17*e;heel-=(alt?29:12)*e;r-=(alt?14:7)*e;
                }break;
            case "eye":
                if(state is "rush" or "dive"){travelT=strike;arc=state=="dive"?24:3;r+=(state=="dive"?-26:7)*e;tail+=19*o;tip-=19*e;crest+=15*e;}
                else if(state=="circle"){x+=12*Sin(z*Tau);y-=11*(1-Cos(z*Tau));r+=14*e;tail-=22*e;}
                else if(state=="float_break"){r+=29*e;y+=22*strike;tip-=24*strike;}
                else{iris=4*e;head+=12*o;tail-=13*strike;crest+=12*strike;x-=6*e;r+=6*load;}
                break;
            case "creeper":
                // Legacy move IDs map to socket checks and rams. No jaw track exists.
                if(state is "dash" or "double_dash" or "bite"){
                    travelT=strike;arc=state=="double_dash"?(k==0?25:-14):9;
                    r+=(state=="bite"?-68:38)*e;tilt=24*load;x-=travel==Vector2.Zero?26*e:0;
                }else if(state is "shuffle" or "bite_weak" or "debuff"){iris=4*e;body=0;y=.48f*swing;}
                else{iris=7*e;y-=16*load;r+=26*load;tilt=33*load;x-=12*e;}
                break;
            case "eye_fish":
                if(state=="bite"){
                    head-=(alt?9:17)*e;jaw-=(alt?37:12)*o;fin+=(alt?18:30)*e;
                    tail+=(k==0?24:-22)*o;tip-=23*e;r+=(k==0?-8:9)*e;x-=(alt?15:24)*e;y+=(k==0?-6:6)*strike;
                }else if(state=="ram"){
                    travelT=strike;arc=alt?6:14;r+=(alt?8:-13)*load;tail+=(alt?27:-35)*o;tip-=(alt?24:33)*e;
                    fin+=29*strike;iris+=3*strike;head+=alt?6*e:-6*e;
                }else{tail+=23*e;tip+=17*follow;crest-=17*e;fin+=21*e;y-=12*strike;r+=(alt?14:-17)*e;}
                break;
            case "drippler":
                if(state.EndsWith("slam")){travelT=strike;arc=25;r-=21*e;tail+=28*o;tip+=27*o;off+=22*follow;fin-=15*follow;}
                else if(state.EndsWith("drip")){y-=10*load;r+=13*e;tail+=20*strike;tip-=21*strike;fin+=26*o;head-=14*o;}
                else if(state=="split"){r-=8*load;off+=alt?4*strike:17*strike;head-=8*strike;iris=3*e;y+=4*load;}
                else{fin-=25*e;tail-=16*o;tip+=29*e;iris=7*strike;r+=9*e;}
                break;
            case "harpy":
                if(state=="swoop"){
                    travelT=strike;arc=alt?39:31;wing-=(alt?20:32)*load;pin+=33*strike;bank=47*strike;far+=17*o;
                    arm+=(alt?23:32)*e;off+=(alt?8:29)*e;wrist-=22*e;palm-=15*e;tail-=29*o;r-=(alt?7:19)*strike;crest+=16*follow;
                }else{
                    wing+=(alt?23:17)*e;pin+=(alt?9:18)*e;far-=18*e;head+=11*load;body+=8*e;
                    tail+=(k%2==0?13:-13)*e;bank=alt?30*load:16*follow;y-=(alt?5:9)*strike;
                }break;
            case "imp":
                if(state=="mark"){
                    arm+=(alt?-10:23)*e;wrist-=(alt?24:31)*e;head-=14*strike;crest+=22*o;off+=25*e;tail+=21*o;
                }else if(state=="fire"){
                    arm+=(alt?17:29)*e;wrist-=(alt?22:12)*e;reach=alt?7*e:11*e;head-=(alt?5:14)*e;body-=8*e;
                    off+=alt?-17*e:21*e;tip+=(k%2==0?-21:17)*e;crest+=alt?26*e:12*o;wing-=19*o;y-=alt?0:7*strike;
                }else{arm-=23*strike;off+=32*strike;head+=(alt?19:8)*e;crest-=24*strike;tail+=22*strike;tip-=24*strike;}
                break;
            case "man_eater_whole":{
                // Only two moving bones share the bite hinge. Base weight pins the root.
                float coil=state switch{
                    "charge_idle"=>.56f,"devour_idle"=>1,"charge"=>.56f+.44f*S(16,27,frame),
                    "devour"=>1-S(.01f,.32f,z),"reset"=>1-S(.04f,.77f,z),_=>0};
                float snap=0,drive=0,open=0;
                if(state=="charge"){
                    open=Tent(frame,1,8,13);
                    drive=S(7,12,frame)*(1-S(14,23,frame));
                    snap=S(10,13,frame)*(1-S(15,20,frame));
                }else if(state is "bite" or "devour"){
                    drive=strike*(state=="devour"?1.09f:.57f);
                    open=load;
                    snap=S(at-3,at,frame)*(1-S(at+1,at+8,frame))*(state=="devour"?1:.85f);
                }
                float dx=6*coil+8*open-(alt?32:34)*drive;
                float dy=-3*coil-3*open+3*drive+1.2f*swing;
                float pitch=2*coil+1.15f*lag-2*drive;
                var delta=new Vector2(w*dx*.01f,h*dy*.01f);
                var hinge=jointOrigin[1];
                joints[0]=Transform2D.Identity;
                joints[1]=Turn(hinge,pitch+4*open-(alt?12:10.5f)*snap,delta);
                joints[2]=Turn(hinge,pitch-5*open+(alt?14.5f:12)*snap,delta);
                return;
            }
            case "caster":
                if(state=="ward"){blade-=(alt?10:24)*e;off-=(alt?5:13)*e;palm+=12*e;arm-=15*e;head+=15*load;lift=-9*e;}
                else if(state=="water"){body-=(alt?7:11)*e;head+=6*o;arm+=(alt?13:26)*e;wrist-=(alt?24:15)*e;reach=(alt?6:12)*e;fin-=23*o;crest+=13*follow;}
                else{off-=(alt?11:21)*e;palm+=16*e;blade-=(alt?19:27)*e;arm-=18*o;head-=13*e;lift=-5*load;}
                break;
            case "goblin_sorcerer":
                if(state is "gather" or "orb_hold"){
                    float q=loop?.7f:strike;arm-=alt?17*q:10*q;wrist+=alt?23*q:31*q;off+=alt?11*q:29*q;palm-=19*q;head-=11*q;crest+=19*q;
                }else if(state=="bolt"){
                    arm+=(alt?11:21)*e;wrist-=(alt?29:17)*e;claw+=alt?26*e:0;reach=alt?5*e:11*e;
                    off+=(k==1?17:-12)*e;palm-=14*o;head+=7*e;crest+=14*follow;body-=5*e;
                }else{arm+=13*e;off+=(alt?28:19)*e;palm+=(alt?25:-21)*e;body-=(alt?9:14)*e;head+=12*load;tail+=19*e;}
                break;
            case "dandelion":
                if(state=="seeds"){head+=21*o;neck-=8*e;body-=12*e;crest-=26*e;arm+=(k-1)*16*strike;off+=19*follow;}
                else if(state=="raise_wind"){arm+=29*e;off-=29*e;head-=17*e;tail-=19*follow;tip+=18*follow;}
                else{arm-=19*e;off+=24*e;head+=14*o;crest+=17*e;fin=13*strike;}
                break;
            case "granite":
                if(state.EndsWith("hammer")){arm+=25*o;wrist-=11*e;off-=14*o;palm+=12*e;body-=7*e;y-=3*load;}
                else if(state.EndsWith("chips")){
                    bool left=k!=1;arm+=(left?13:-4)*e;wrist-=(left?6:2)*e;
                    off+=(left?-3:14)*e;palm-=6*e;head+=4*o;body-=3*e;x-=3*e;
                }
                else if(state.EndsWith("quake")){arm+=14*o;off-=14*o;y-=14*load;body-=4*e;head-=6*e;}
                else if(state is "curl" or "shield_curl"){float tuck=S(.06f,.87f,z);arm-=14*tuck;off+=14*tuck;head-=7*tuck;body-=5*tuck;}
                else{arm+=8*e;off-=8*e;head+=7*e;body+=3*e;}
                break;
            case "crawdad":
                if(state=="lock"){wrist-=22*e;jaw+=22*e;arm+=11*o;off+=16*o;reach=11*e;x-=13*e;}
                else if(state=="hone"){off+=20*e;arm-=13*e;wrist+=16*o;palm-=16*o;head+=15*e;tail-=18*e;}
                else if(state=="release"){arm+=29*e;off-=24*e;claw+=32*e;palm-=28*e;}
                else{off+=19*o;palm-=24*e;claw+=31*e;tail+=24*o;x-=19*e;r-=8*e;}
                break;
            case "bone_serpent":
                if(state=="sweep"){neck+=(k==0?-16:15)*e;tail+=(k==0?22:-25)*e;tip-=19*follow;r+=(k==0?-11:11)*e;}
                else if(state=="lava"){head+=29*o;neck+=11*e;jaw-=31*e;tip+=21*e;y-=26*strike;}
                else if(state=="ambush"){r+=27*e;neck+=18*e;y+=63*load-48*strike;tail-=28*e;x-=19*e;}
                else{neck+=9*o;jaw-=23*o;head+=15*o;x-=29*e;tip-=24*o;}
                break;
            case "demon":
                if(state=="ram"){travelT=strike;arc=alt?22:35;bank=alt?53*strike:37*strike;head-=(alt?13:19)*strike;wing-=24*o;arm-=32*strike;off-=19*e;r-=(alt?7:18)*e;}
                else if(state=="summon"){wing-=(alt?17:24)*strike;far+=21*strike;arm+=(alt?25:36)*e;off-=(alt?18:29)*e;wrist+=19*o;claw-=23*follow;tip+=28*e;head+=13*strike;y-=11*strike;}
                else{arm+=(alt?19:31)*load-(alt?14:9)*strike;wrist-=(alt?26:15)*e;claw+=28*follow;off+=21*e;r-=(alt?11:19)*e;x-=20*e;tail-=31*follow;}
                break;
            case "demon_scythe":
                if(state is "slash" or "attack"){travelT=strike;arc=33;r=-360*S(.04f,.88f,z);x-=26*e;y-=18*load;trailing=strike>.14f;}
                else if(state is "spawn" or "despawn"){r=360*S(0,1,z);tilt=71*(state=="spawn"?1-z:z);}
                else{r=41*e;tilt=57*load;arm-=19*o;off+=19*o;}
                break;
            case "hornet":case "queen_bee":
                wing=10*beat;pin=6*lag;far=-wing*.86f;
                if(key=="hornet"&&alt){
                    wing=6*beat;far=-3*beat;pin=1.5f*lag;
                    switch(state){
                        case "sting":travelT=strike;arc=28;r+=19*e;tail+=8*e;tip+=6*e;head-=8*e;bank=14*load;break;
                        case "volley":tail+=13*e;tip+=9*e;r+=12*e;arm+=11*o;y+=6*strike;break;
                        case "wing_guard":wing-=16*strike;far+=6*strike;arm+=13*strike;head-=8*e;break;
                        case "toxic_mist":r-=14*e;tip-=9*o;tail-=12*o;wing-=7*e;break;
                    }
                    break;
                }
                switch(state){
                    case "dash":travelT=strike;arc=6;r+=17*load-9*strike;wing-=21*load;bank=49*strike;arm-=32*e;tail+=14*o;break;
                    case "sting":travelT=strike;arc=key=="hornet"?30:0;r+=(key=="hornet"?39:26)*e;tail+=25*e;tip+=24*e;head-=21*e;bank=34*load;if(key=="queen_bee")x-=10*e;break;
                    case "volley":tail+=20*e;tip+=19*e;r+=24*e;y+=7*strike;arm+=16*o;break;
                    case "guard":case "wing_guard":wing+=26*strike;far-=23*strike;arm+=25*strike;off-=21*strike;head-=17*e;break;
                    case "toxic_mist":r-=23*e;tip+=31*e;tail-=28*o;wing-=17*e;break;
                    default:head+=18*e;crest-=26*e;arm+=22*e;off-=25*e;wing-=24*strike;y-=15*strike;break;
                }break;
            case "worm_head":case "worm_body":case "worm_tail":
                y=0;body=0;
                if(state.Contains("bite")||state=="single_attack"){head+=21*o;jaw-=21*o;iris=3*strike;x-=13*e;}
                else if(state is "saliva" or "attack" or "cast"){iris=6*e;tail+=21*e;head+=11*load;jaw-=17*e;r-=9*e;}
                else if(state.StartsWith("morph")||state.StartsWith("regrow")){r+=16*e;tilt=34*strike;tip+=28*e;head-=13*e;}
                else if(state is "fury_strike" or "head_frenzy"){r-=19*e;tail+=26*e;head+=23*o;x-=19*e;}
                else if(state=="guard"){tail-=33*e;tip-=25*e;r+=19*e;}
                else{iris=4*strike;tail+=14*e;head-=8*e;r+=(state=="sever"?24:8)*e;}
                break;
            case "wall_column":y=0;body=0;head=.7f*lag;tail=-head;break;
            case "wall_eye":
                y=0;
                {iris=state=="deathray"?9*e:6*e;x-=state=="deathray"?14*e:7*e;tip-=23*strike;crest+=27*strike;}
                break;
            case "wall":case "hungry":
                y=key=="wall"?0:y;
                switch(state){
                    case "tongue_lash":neck=31*e;jaw-=16*strike;head+=15*strike;x-=16*e;break;
                    case "deep_breath":case "hell_breath":case "flesh_roar":
                        jaw-=(state=="flesh_roar"?23:18)*strike;head+=19*strike;tail+=23*o;tip-=22*o;x+=9*e;break;
                    case "guard":case "summon_spawn":head+=16*o;jaw-=19*o;tip+=28*e;tail-=27*e;r+=6*e;break;
                    case "phase_mid_to_close":case "phase_remote_to_mid":x-=15*strike;r-=10*strike;tip+=18*o;break;
                    default:travelT=strike;arc=11;head-=20*e;jaw+=23*e;tail-=24*o;tip+=26*o;x-=(state is "rage_bite" or "berserk_bite"?25:12)*e;break;
                }break;
            case "skeletron":
                if(state=="spin_attack"){r=720*S(.04f,.94f,z);x-=19*Sin(z*PI);jaw-=14*e;trailing=z is >.12f and <.86f;}
                else if(ActionId=="CURSE"){r=15*o;tilt=24*load;jaw-=26*strike;y-=14*strike;}
                else{r=(k%2==0?17:-15)*e;jaw-=23*o;head+=11*e;x-=17*e;}
                break;
            case "hand":
                float sign=state.StartsWith("right")?-1:1;
                if(state.Contains("shield")){r=sign*7*e;arm-=12*e;tip+=19*e;y-=12*strike;}
                else{travelT=strike;arc=ActionId=="SLAP"?42:12;r=sign*(ActionId=="SLAP"?-31:43)*e;wrist+=sign*22*o;
                    arm-=19*strike;off-=11*strike;palm+=9*strike;claw+=14*strike;tip+=22*o;}
                break;
        }
        if(key=="drippler"&&alt){
            tail*=.46f;tip*=.56f;fin*=.4f;head*=.4f;iris*=.36f;off*=.28f;
        }
        if(travel!=Vector2.Zero){
            trailing=travelT>.045f&&frame<at+.02f;
            x=0;y-=arc*Sin(travelT*PI);
        }
        root=new Vector2(w*x*.01f,h*y*.01f)+travel*travelT;
        if(carrier.FlipH)root.X=-root.X;
        joints[0]=Turn(flying?center:P(50,78),r,root,0,tilt);
        for(int i=1;i<joints.Length;i++){
            var tag=bind.bones[i-1].tag;
            float q=tag switch{
                "body"=>body,"head"=>head,"jaw" or "chin"=>jaw,"arm"=>arm,"wrist"=>wrist,
                "off"=>off,"palm"=>palm,"claw"=>claw,"blade"=>blade,"crest"=>crest,"fin"=>fin,
                "wing"=>wing,"pin"=>pin,"far"=>far,"tail"=>tail,"tip"=>tip,"thigh"=>knee,
                "foot"=>shoe,"leg"=>leg,"heel" or "toe"=>heel,"base"=>stem,"neck"=>neck,
                "throat"=>key=="man_eater_whole"?fin:neck*.45f,_=>0};
            Bend(i,q,tag=="wrist"?-reach:tag=="iris"?-iris:tag=="throat"&&key=="wall"?-neck:0,
                tag=="palm"?lift:tag=="throat"&&key=="zombie_merman"?neck*.21f:0,
                tag=="far"?bank:tag=="throat"&&key=="zombie_merman"?strike*35:0,tag is "wing" or "pin"?bank:0);
        }
    }
}
