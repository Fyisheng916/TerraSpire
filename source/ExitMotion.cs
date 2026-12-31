using Godot;
using static System.MathF;
namespace TerraSpire;

// Exit is sampled on the existing death clock. The final frame is always empty.
// Particles are drawn into the same canvas and require no node, tween or atlas per seed.
internal sealed partial class MotionRig
{
    private Color[] veil=[];
    private int[] pieces=[],sourceVertices=[],indexBuffer=[];
    private Vector2[] broken=[],brokenUv=[];
    private Vector2[] pivots=[];
    private bool Fragments=>key is "hand" or "skeletron" or "granite" or "demon_scythe" or "creeper" or "bone_serpent";
    private void PrepareExit(){
        if(!Fragments){veil=new Color[rest.Length];return;}
        // Each island has a different centre of mass. Keep whole plates together as they separate.
        pivots=key switch{
            "granite"=>[P(13,44),P(39,23),P(73,28),P(56,55),P(85,68),P(30,86),P(72,90)],
            "hand"=>[P(15,28),P(40,16),P(65,19),P(84,30),P(48,53),P(52,78)],
            "skeletron"=>[P(18,27),P(45,16),P(79,25),P(23,62),P(71,59),P(50,87)],
            "demon_scythe"=>[P(40,14),P(13,50),P(47,87),P(81,76)],
            "bone_serpent"=>[P(8,52),P(21,47),P(36,50),P(50,50),P(64,50),P(78,48),P(94,54)],
            _=>[P(13,30),P(48,9),P(84,31),P(47,49),P(14,76),P(50,91),P(85,72)]
        };
        int n=bind.tri.Length;
        pieces=new int[n];sourceVertices=new int[n];indexBuffer=new int[n];broken=new Vector2[n];brokenUv=new Vector2[n];
        for(int j=0;j<n;j+=3){
            var v=(rest[bind.tri[j]]+rest[bind.tri[j+1]]+rest[bind.tri[j+2]])/3;
            float distance=float.MaxValue;int pick=0;
            for(int i=0;i<pivots.Length;i++){
                float d=pivots[i].DistanceSquaredTo(v);
                if(d<distance){distance=d;pick=i;}
            }
            for(int i=j;i<j+3;i++){pieces[i]=pick;indexBuffer[i]=i;sourceVertices[i]=bind.tri[i];brokenUv[i]=uv[bind.tri[i]];}
        }
    }
    private void SplitExit(float z,float floor){
        Span<Transform2D> x=stackalloc Transform2D[7];
        float punch=Tent(z,0,.095f,.22f);
        for(int i=0;i<pivots.Length;i++){
            var p=pivots[i];
            float u=(p.X-center.X)/w,v=(p.Y-center.Y)/h;
            float delay=key=="bone_serpent"?.049f*i:.02f*(i%3);
            float f=S(.095f+delay,.78f+delay*.37f,z);
            float dx=0,dy=0,r=0,size=1;
            float toFloor=floor-p.Y-.12f*h;
            float bounce=Tent(z,.64f+delay*.4f,.705f+delay*.4f,.82f+delay*.4f);
            switch(key){
                case "granite":
                    float weight=S(.14f+.13f*(.5f-v),.70f,z);
                    dx=w*(.39f*u+.035f)*weight;
                    dy=toFloor*weight*weight-h*(.027f*bounce+.025f*punch);
                    r=(u*86+(i%2==0?14:-14))*weight;break;
                case "hand":
                    dx=w*(u*.94f+.15f)*f;dy=toFloor*f*f-h*(.22f+.04f*i)*Sin(f*PI);
                    r=(i%2==0?115:-160)*f;break;
                case "skeletron":
                    dx=w*(u*1.3f-.11f)*f;dy=toFloor*f*f-h*(.27f*S(.08f,.39f,z)*(1-f)+.059f*bounce);
                    r=(i==5?-28:154*u)*f;break;
                case "bone_serpent":
                    dx=w*(.095f*u-.018f)*f;dy=toFloor*f*f-h*.74f*Sin(PI*f);
                    r=(i%2==0?53:-80)*f;break;
                case "demon_scythe":
                    dx=-w*v*f*.93f;dy=h*u*f*.93f;r=295*f;size=1-.98f*f;break;
                default: // flying crystal, fracture along the radial seams
                    dx=w*(u*2.05f+.17f)*f;dy=h*(v*1.68f+.51f*f)*f;
                    r=(i%2==0?175:-130)*f;size=1-.9f*f;break;
            }
            float angle=r*PI/180f;
            var m=new Transform2D(angle,Vector2.Zero).Scaled(Vector2.One*size);
            m.Origin=p+new Vector2(dx+w*.048f*punch,dy)-m*p;x[i]=m;
        }
        for(int i=0;i<broken.Length;i++)broken[i]=x[pieces[i]]*from[sourceVertices[i]];
        float cool=S(.06f,.7f,z);
        tone[0]=new(1-.32f*cool,1-.32f*cool,1-.27f*cool);
        Paint(canvas,indexBuffer,broken,brokenUv,tone,tex);
    }
    private static float Noise(int n){uint r=(uint)(n+17)*2654435761u;r^=r>>13;r*=2246822519u;return (r&65535)/65535f;}
    private static void Fleck(Rid rid,Vector2 position,float length,float width,float angle,Color color){
        var a=Vector2.Right.Rotated(angle);
        var u=a*length;var v=a.Orthogonal()*width;
        RenderingServer.CanvasItemAddPolygon(rid,[position-u,position+v,position+u,position-v],[color]);
    }
    private void Remnants(float z){
        var id=canvas.GetCanvasItem();
        int count=key switch{
            "dandelion"=>36,"caster"=>19,"imp"=>20,"goblin_sorcerer"=>9,"drippler"=>15,
            "brain"=>17,"slimed_zombie"=>14,"zombie_merman"=>14,"eye"=>13,"hornet"=>3,
            "harpy"=>11,"queen_bee"=>6,"demon"=>15,"man_eater_whole"=>8,_=>0
        };
        for(int i=0;i<count;i++){
            float n=Noise(i),j=Noise(i+37),k=Noise(i+69),life=(z-.27f*n-.02f)/(.62f+.12f*j);
            if(life<=0||life>=1)continue;
            float alpha=S(0,.09f,life)*(1-S(.54f,1,life));
            float rot=k*Tau+life*(1+n)*PI;
            Vector2 p;Color color;
            if(key=="dandelion"){
                // The wind crosses the seed head and carries the little parachutes away.
                p=P(62+26*(n-.5f)-life*(39+54*k)+8*Sin(life*5+j*Tau),14+29*(j-.5f)-life*(12+53*n));
                var dir=new Vector2(.41f+.34f*Sin(rot),.88f);
                float len=h*(.018f+.024f*k);
                color=new Color(.99f,.96f,.8f,.86f*alpha);
                RenderingServer.CanvasItemAddLine(id,p,p+dir*len,color,1.6f);
                for(int a=-1;a<=1;a++)
                    RenderingServer.CanvasItemAddLine(id,p,p-dir.Rotated(a*.78f)*len*.58f,color,1.7f);
                Fleck(id,p+dir*len,len*.28f,1.5f,dir.Angle(),new(.73f,.56f,.30f,alpha));
            }else if(key is "eye" or "drippler" or "slimed_zombie" or "brain" or "zombie_merman"){
                float x=(n-.5f)*(45+111*life),y=52+31*(j-.5f)+84*life*life-(28+54*k)*life;
                if(key=="zombie_merman")y=94-66*Sin(PI*life)*j;
                p=P(50+x,y);
                color=key switch{
                    "slimed_zombie"=>new(.47f,.79f,.47f,.84f*alpha),
                    "zombie_merman"=>new(.53f,.8f,.8f,.67f*alpha),
                    "eye" when i%3==1=>new(.86f,.82f,.69f,alpha),
                    _=>new(.58f,.15f,.19f,alpha)
                };
                float radius=w*(.006f+.026f*k);
                RenderingServer.CanvasItemAddCircle(id,p,radius,color);
                if(key is "slimed_zombie" or "zombie_merman")RenderingServer.CanvasItemAddCircle(id,p-Vector2.One*radius*.31f,radius*.31f,new Color(.90f,1,1,.63f*alpha));
            }else if(key is "harpy" or "hornet" or "queen_bee" or "man_eater_whole"){
                p=P(15+65*n-life*(12+20*j)+8*Sin(rot),16+21*k+57*life*life-18*Sin(life*PI));
                color=key=="harpy"?new(.64f,.69f,.84f,.9f*alpha):key=="man_eater_whole"?new(.54f,.56f,.25f,alpha):new(.95f,.79f,.46f,.73f*alpha);
                Fleck(id,p,w*(.018f+.045f*k),h*.014f,rot,color);
            }else{
                p=P(18+64*j+16*Sin(rot),18+73*n-life*(40+37*j));
                color=key switch{
                    "imp"=>new(1,.45f+.41f*n,.14f,alpha),
                    "caster"=>new(.47f,.75f,.79f,.6f*alpha),
                    _=>new(.66f,.43f,.76f,.75f*alpha)};
                if(key=="goblin_sorcerer")p=P(35,41)+Vector2.Right.Rotated(rot*1.48f)*w*.61f*(1-life);
                Fleck(id,p,h*(.011f+.019f*k),h*.006f,rot,color);
            }
        }
    }
    // These exits work in UV space. A moving mask peels away a surface, leaving solid
    // portions undistorted. Small residual textures share the body's draw order and lifetime.
    private bool SpecialExit(float z,float floor){
        bool physical=key is "zombie" or "armed_zombie" or "blood_zombie" or "crawdad" or "eye_fish" or "harpy" or "queen_bee";
        if(physical)return false;
        shade.Visible=false;
        if(z>=.986f){
            canvas.Visible=false;RenderingServer.CanvasItemClear(canvas.GetCanvasItem());ClearTrails();return true;
        }
        canvas.Visible=true;
        canvas.Modulate=new Color(1,1,1,1-S(.74f,.98f,z));
        if(Fragments){SplitExit(z,floor);return true;}
        float kick=Tent(z,0,.088f,.25f),part=S(.085f,.86f,z),spin=part*PI;
        var vortex=P(35,41);
        float offset=key=="worm_tail"?.19f:key=="worm_body"?.09f:0;
        for(int i=0;i<posed.Length;i++){
            Vector2 p=from[i],q=uv[i];float x=q.X,y=q.Y,n=Noise(i);
            float dx=0,dy=0,fade=0,light=0;
            switch(key){
                case "dandelion":{
                    float sweep=S(y*.31f+n*.17f,.38f+y*.35f+n*.15f,z);
                    dx=-w*(.1f+.24f*n)*sweep*(1-y);dy=-h*.27f*sweep*jitter(i);fade=sweep;
                    light=.28f*sweep;break;
                }
                case "drippler":{
                    float run=S(.06f+.25f*(1-y),.71f+.16f*x,z);
                    dx=w*(x-.5f)*(.18f*kick-.31f*run);dy=h*run*run*(.6f+.4f*Sin(17*x));
                    fade=S(.16f+n*.28f,.52f+.32f*y,z);break;
                }
                case "eye":
                    p=center+(p-center)*(1+.12f*kick-.94f*S(.095f,.46f,z));
                    dx=-.12f*w*part;fade=S(.26f,.47f,z);light=.33f*kick;break;
                case "brain":{
                    float split=S(.1f,.7f,z);dx=w*split*(x<.5f?-.20f:.20f);
                    dy=h*(split*split*.48f+Abs(x-.5f)*.35f*split);
                    fade=S(.14f+Abs(x-.5f)*.85f,.61f+n*.25f,z);break;
                }
                case "imp":{
                    float ember=S(.075f+.3f*(1-y),.6f+.26f*(1-y),z);
                    dy=-h*.32f*ember;dx=w*(.06f*Sin(13*y+spin*2)+(.5f-x)*.5f)*ember;
                    fade=ember;light=.6f*ember;break;
                }
                case "goblin_sorcerer":{
                    float pull=S(.03f+.12f*y,.79f,z);
                    p=vortex+(p-vortex).Rotated(-pull*pull*4.6f)*(1-pull*pull);
                    dy=-h*.19f*pull;fade=S(.61f,.8f,z);break;
                }
                case "caster":{
                    float cloth=S(.08f+.42f*(1-y),.50f+.36f*(1-y),z);
                    dx=w*.12f*Sin(9*y+z*7)*cloth;dy=-h*cloth*(.20f+.15f*n);
                    fade=cloth;break;
                }
                case "zombie_merman":{
                    float sink=S(.10f,.8f,z);
                    p=(p-P(48,90)).Rotated(-sink*.49f)+P(48,90);
                    dx=-.12f*w*sink;dy=h*.81f*sink*sink;
                    fade=S(floor-34,floor+1,p.Y+dy);break;
                }
                case "slimed_zombie":{
                    float rush=S(.05f+.27f*y,.47f+.30f*y,z);
                    dy=h*rush*(.24f+.16f*Sin(19*x));fade=Max(rush,S(floor-18,floor,p.Y+dy));
                    dx=w*(x-.5f)*kick*.18f;break;
                }
                case "raincoat_zombie":{
                    float lift=S(.04f,.83f,z);
                    p=center+(p-center).Rotated(.30f*Sin(lift*Tau)-lift*.38f);
                    dx=w*(lift*.56f+.057f*Sin(9*y+2*spin)*part);dy=h*(-.41f*Sin(spin)+.15f*part);
                    fade=S(.15f+.42f*(1-y),.43f+.53f*(1-y),z);break;
                }
                case "hornet":{
                    float drop=S(.04f,.83f,z);
                    p=center+(p-center).Rotated(-drop*6.15f);
                    dx=-w*.74f*drop;dy=-h*.16f*Sin(spin)+h*drop*drop*.86f;
                    fade=Max(S(.55f,.86f,z),S(floor-28,floor,p.Y+dy));break;
                }
                case "demon":{
                    float fold=S(.06f,.54f,z);
                    p=center+(p-center).Rotated((x<.51f?.56f:-.49f)*fold);
                    dy=-h*.24f*part;fade=S(.15f+.34f*Abs(.5f-x)+.14f*n,.56f+.35f*Abs(.5f-x)+.06f*n,z);
                    break;
                }
                case "man_eater_whole":{
                    float lose=S(.05f+.20f*y,.68f+.21f*y,z);
                    var hinge=P(53,91);
                    p=hinge+(p-hinge).Rotated(-.82f*lose)*(1-.82f*lose*lose);
                    dx=-w*.13f*lose*(1-y);fade=S(.19f+.47f*y,.58f+.34f*y,z);break;
                }
                case "wall_eye":fade=S(.04f,.45f,z);break;
                case "wall":case "wall_column":
                    dx=w*part*(key=="wall"?.77f:.90f);dy=h*.055f*part;
                    fade=S(.18f+.35f*x,.79f+.12f*x,z);break;
                case "hungry":{
                    float retract=S(.03f,.80f,z);
                    p=center+(p-center).Rotated(.81f*retract);
                    dx=w*2.3f*retract;dy=-h*.47f*Sin(spin);fade=S(.31f,.81f,z);break;
                }
                case "worm_head":case "worm_body":case "worm_tail":{
                    float dive=S(.065f+offset,.71f+offset,z);
                    dy=h*(dive*1.5f-.12f*Sin(dive*PI));dx=w*.12f*dive;
                    fade=Max(S(floor-29,floor,p.Y+dy),S(.5f+offset,.79f+offset,z));break;
                }
                default:fade=part;break;
            }
            posed[i]=p+new Vector2(dx,dy);
            veil[i]=new Color(1+light,1+light*.4f-.19f*part,1-.20f*part,1-fade);
        }
        Paint(canvas,bind.tri,posed,uv,veil,tex);
        if(key=="drippler"&&alt&&!spent&&bud!=null&&z<.48f){
            float drip=S(.03f,.48f,z);
            var spot=carrier.ToLocal(socketWorld)+new Vector2(w*.12f*drip,h*(.56f*drip*drip-.10f*Sin(PI*drip)));
            float size=w*.154f*(1-.56f*drip);
            RenderingServer.CanvasItemAddTextureRect(canvas.GetCanvasItem(),new Rect2(spot-Vector2.One*(size/2),new(size,size)),bud.GetRid(),false,new Color(1,1,1,1-drip*drip));
        }
        Remnants(z);return true;
        static float jitter(int i)=>.35f+.65f*Noise(i+47);
    }
}
