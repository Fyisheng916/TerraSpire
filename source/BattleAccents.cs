using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.Combat;
using static System.MathF;

namespace TerraSpire;

// Short, target-local silhouettes. No extra damage command, camera shake, or texture upload.
internal static class BattleAccents
{
    internal static bool HasOwnContact(TerraMonster unit,string id)=>(unit,id) is
        (Brain,"TEAR" or "CHARGE") or (Creeper,"BITE_WEAK") or
        (WallOfFlesh,"MID_BITE" or "CLOSE_BITE") or (Crawdad,"CRUSH") or
        (ManEater,"DEVOUR") or (GraniteGolem,"CHIPS" or "QUAKE");
    internal static readonly Dictionary<string,int> Contacts=[];
    private static readonly Color Sand=new("ffdd97"),Tip=new("fff1cd"),Amber=new("dd8554"),
        Iron=new("27415a"),Blue=new("5389a0"),Edge=new("abe8e4"),Rust=new("a84c40");
    private static void Face(Rid rid,Color color,params Vector2[] pts)=>
        RenderingServer.CanvasItemAddPolygon(rid,pts,[color]);
    private static void Flash(Rid rid,Vector2 origin,Vector2 axis,float len,float width,Color ink){
        var rim=axis.Orthogonal()*width;
        Face(rid,ink,origin-axis*len*.18f,origin+rim,origin+axis*len,origin-rim);
    }
    private static void Burst(Rid rid,float p,float power,Color ink){
        float radius=(12+81*p)*power,fade=1-p;
        for(int i=0;i<10;i++){
            var d=Vector2.Right.Rotated(i*Tau*.1f+.26f);
            Flash(rid,d*radius*(i%2==0?1:.72f),d,(i%2==0?53:23)*fade*power,
                (i%2==0?5:3)*fade*power,i%2==0?ink:Tip);
        }
    }
    // The warning follows the actual attack frames. The bite replaces it on
    // the damage fence, including when accelerated playback skips a frame.
    internal static void WindClaws(NCreature source,IReadOnlyList<Creature> targets,int wind,int hit)
    {
        if(HdArt.Sprite(source.Visuals) is not {} body)return;
        foreach(var target in targets)
            if(target.IsAlive && target.GetCreatureNode() is {} node && FieldFx.Alive(node))
                _=TaskHelper.RunSafely(TrackClaws(body,node,wind,hit));
    }
    private static async Task TrackClaws(AnimatedSprite2D body,NCreature node,int wind,int hit)
    {
        if(node.Visuals?.GetNodeOrNull<Marker2D>("%CenterPos") is not {} marker)return;
        var fx=new Node2D{Name="TerraClawWindup",ZIndex=35};
        marker.AddChild(fx);
        double deadline=HdArt.ClockSeconds+.65;
        try{
            while(FieldFx.Alive(body)&&FieldFx.Alive(fx)&&node.Entity.IsAlive&&
                body.Animation=="crush" && body.Frame>=wind && body.Frame<hit && HdArt.ClockSeconds<deadline)
            {
                float q=Clamp01((body.Frame-wind+1f)/(hit-wind+1f));
                var rid=fx.GetCanvasItem();
                RenderingServer.CanvasItemClear(rid);
                fx.Modulate=new(1,1,1,Clamp01(q*3.4f));
                Jaws(rid,1-q*q*q,0);
                await HdArt.Wait(fx,.000001);
            }
        }finally{if(FieldFx.Alive(fx)){fx.Visible=false;fx.QueueFree();}}
    }

    // Paired chitin blades, mirrored about the point of contact.
    private static readonly Color ShellDark=new("391933"),ShellRed=new("aa3540"),
        ShellLight=new("f0623b"),Fang=new("ffbb68"),ClawFlash=new("fff8df");
    private static void Jaws(Rid rid,float open,float recoil)
    {
        float angle=-.42f+.10f*open-.04f*recoil;
        for(int side=-1;side<=1;side+=2)
        {
            Vector2 At(float x,float y)=>new Vector2(x*side,y*side).Rotated(angle);
            float gap=4+open*125+recoil*82;
            Vector2 Point(float u,float f){
                float arc=Sin(PI*u);
                return At(-164+316*u-20*open-38*recoil,
                    -gap-30*arc-15*(1-u)+12*u-(1-u)*(36+68*arc)*f);
            }
            // A brilliant cutting edge and darker joint, tapering to a hook.
            for(int i=0;i<12;i++){
                float a=i/12f,b=(i+1)/12f;
                void Strip(float top,float bottom,Color c){
                    if(i==11)Face(rid,c,Point(a,top),Point(b,top),Point(a,bottom));
                    else Face(rid,c,Point(a,top),Point(b,top),Point(b,bottom),Point(a,bottom));
                }
                Strip(-.10f,1.13f,ShellDark);
                Strip(0,1,i<3?ShellRed:ShellLight);
                Strip(.36f,.81f,i<3?new Color("802139"):ShellRed);
                Strip(0,.17f,Fang);
                if(i is 2 or 4 or 6 or 8){
                    var tip=Point(b,0)+At(8,i==4?30:20);
                    Face(rid,Fang,Point(a,0),Point(b,0),tip);
                    Face(rid,ClawFlash,Point(a,0),Point(a+.037f,0),tip);
                }
            }
            // Bright shell ridges follow the curve instead of outlining the entire effect.
            Face(rid,Fang,Point(.03f,.94f),Point(.32f,.94f),Point(.16f,.80f));
            Face(rid,ClawFlash,Point(.54f,.13f),Point(.98f,0),Point(.82f,.25f));
            if(open>.08f)for(int i=0;i<4;i++){
                var tail=At(-142+i*62,-gap-57-18*Sin(i));
                Flash(rid,tail,At(-.16f,-.99f),41+14*(i%2),3.5f,new Color("ffac73be"));
            }
        }
    }
    private static void Pincers(Rid rid,float p)
    {
        float recoil=Clamp01((p-.20f)/.49f);
        float flash=1-Clamp01(p/.36f);
        float spread=1-Pow(1-p,3);
        if(p<.52f){
            var center=new Vector2(0,-8);
            for(int i=0;i<3;i++)
                RenderingServer.CanvasItemAddCircle(rid,center,(122-24*i)*(1+p*.3f),
                    new Color(1,.26f,.04f,(.14f+.06f*i)*(1-p/.52f)));
        }
        if(recoil<1){
            Jaws(rid,0,recoil*recoil);
        }
        for(int i=0;i<16;i++){
            var dir=Vector2.Right.Rotated(i*Tau/16f-.42f);
            float reach=(i%3==0?189:124)+16*Sin(12*i);
            var spot=dir*(32+spread*reach)+Vector2.Down*(65*p*p);
            Flash(rid,spot,dir.Rotated(.45f*p),(i%3==0?73:39)*(1-p),5*(1-p),
                i%2==0?Fang:ClawFlash);
            if(i%2==1)Face(rid,ShellLight,spot+dir*14,spot-dir*11,
                spot+dir.Orthogonal()*9);
        }
        if(flash>0){
            var slash=Vector2.Right.Rotated(-.42f);
            foreach(int k in new[]{-1,1}){
                Flash(rid,Vector2.Zero,slash*k,254*(.73f+flash*.27f),25*flash,ShellLight);
                Flash(rid,Vector2.Zero,slash*k,240*(.73f+flash*.27f),13*flash,ClawFlash);
                Flash(rid,Vector2.Zero,slash.Orthogonal()*k,124*flash,12*flash,Tip);
            }
        }
    }
    private static void Bite(Rid rid,float p,bool plant,bool enraged){
        var lip=plant?new Color("9da34f"):enraged?new Color("d7453b"):new Color("b74c4b");
        float open=1-Clamp01(p/.21f),width=plant?78:105;
        for(int side=-1;side<=1;side+=2){
            Vector2 At(float x,float y)=>new Vector2(x,y*side).Rotated(plant?.24f:-.14f);
            float gap=35+56*open*open+31*Max(0,p-.53f);
            for(int i=0;i<8;i++){
                float a=i*.25f-1,b=a+.25f;
                var lo=At(a*width,gap-14*a*a);var hi=At(b*width,gap-14*b*b);
                var av=(lo+hi)*.5f;
                var fang=av+At(7*side,-(i is 1 or 6?43:i is 2 or 5?22:29));
                Face(rid,lip,lo+At(0,-3),hi+At(0,-3),hi+At(0,14*(1-b*b)+1),lo+At(0,14*(1-a*a)+1));
                Face(rid,Amber,lo,hi,fang);
                Face(rid,Tip,lo,hi.Lerp(lo,.36f),fang);
            }
        }
    }
    private static float Clamp01(float t)=>Math.Clamp(t,0,1);
    internal static void Hit(IReadOnlyList<Creature> targets,string type){
        foreach(var t in targets)if(t.IsAlive&&t.GetCreatureNode() is {} n&&FieldFx.Alive(n))
            _=TaskHelper.RunSafely(AnimateHit(n,type));
    }
    private static async Task AnimateHit(NCreature n,string type){
        if(n.Visuals?.GetNodeOrNull<Marker2D>("%CenterPos") is not {} marker)return;
        var fx=new Node2D{Name="TerraContact_"+type,ZIndex=36};
        marker.AddChild(fx);
        Contacts[type]=Contacts.GetValueOrDefault(type)+1;
        var rid=fx.GetCanvasItem();
        double start=HdArt.ClockSeconds,length=type=="pincer"?.43:type=="chip"?.19:type=="quake"?.32:.35;
        try{
            while(FieldFx.Alive(fx)){
                float p=(float)((HdArt.ClockSeconds-start)/length);
                if(p>=1)break;
                RenderingServer.CanvasItemClear(rid);
                fx.Modulate=new(1,1,1,Clamp01((1-p)*2.4f));
                if(type=="pincer")Pincers(rid,p);
                if(type is "maw" or "maw_rage" or "plant")Bite(rid,p,type=="plant",type=="maw_rage");
                if(type=="quake"){
                    for(int i=-2;i<=2;i++){
                        float x=i*40, h=(100-Abs(i)*22)*(1-p);
                        Vector2 basePt=new(x,82);
                        Face(rid,Iron,basePt-new Vector2(24,0),basePt+new Vector2(7,-h),basePt+new Vector2(21,0));
                        Face(rid,Blue,basePt-new Vector2(24,0),basePt+new Vector2(7,-h),basePt);
                    }
                }
                if(type!="pincer")Burst(rid,p,type=="chip"?.54f:1,type is "chip" or "quake"?Edge:Sand);
                await HdArt.Wait(fx,.000001);
            }
        }finally{if(FieldFx.Alive(fx))fx.QueueFree();}
    }
    internal static async Task Stone(NCreature source,Creature target,Vector2 origin,int shot){
        if(!FieldFx.Alive(source)||target.GetCreatureNode() is not {} victim||!FieldFx.Alive(victim))return;
        var chip=new Node2D{Name="TerraFlyingGranite",ZIndex=31};
        source.GetParent().AddChild(chip);
        chip.Draw+=()=>{
            var rid=chip.GetCanvasItem();
            Face(rid,Iron,new(-29,-3),new(-14,-22),new(15,-19),new(26,1),new(12,22),new(-13,16));
            Face(rid,Blue,new(-29,-3),new(-14,-22),new(15,-19),new(2,1));
            Face(rid,Edge,new(-29,-3),new(2,1),new(-8,6));
            Face(rid,Blue,new(2,1),new(15,-19),new(26,1),new(12,22));
            Face(rid,Edge,new(3,3),new(10,-10),new(15,-19));
        };
        chip.QueueRedraw();
        chip.Scale=Vector2.One*(shot==2?1.24f:1.02f);
        double start=HdArt.ClockSeconds;
        try{
            while(FieldFx.Alive(chip)&&FieldFx.Alive(source)&&FieldFx.Alive(victim)&&source.Entity.IsAlive&&target.IsAlive){
                float p=Clamp01((float)((HdArt.ClockSeconds-start)/.126));
                var aim=FieldFx.Center(victim)+new Vector2(0,12*(shot-1));
                chip.GlobalPosition=origin.Lerp(aim,p)-Vector2.Down*((shot==1?100:52)*Sin(PI*p));
                chip.Rotation=shot*2.2f-p*4.6f;
                if(p>=1){_=TaskHelper.RunSafely(AnimateHit(victim,"chip"));break;}
                await HdArt.Wait(chip,.000001);
            }
        }finally{if(FieldFx.Alive(chip))chip.QueueFree();}
    }
}
