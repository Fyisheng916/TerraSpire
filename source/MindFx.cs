using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.Combat;
using static System.MathF;

namespace TerraSpire;

// A projection borrows the actor's animation clock, including its hit fences, pauses and speed.
// It never waits, rolls damage, or moves a combatant. Drawing is on the scene thread only.
internal sealed class MindFx : IDisposable
{
    private readonly Node2D layer = new(){ Name="TerraMindFx", ZIndex=32 };
    private readonly NCreature source;
    private readonly Creature actor;
    private readonly Creature[] recipients;
    private readonly string move;
    private bool disposed;
    internal static readonly Dictionary<string,int> Plays=[];

    internal static MindFx? Create(TerraMonster monster,string id,IReadOnlyList<Creature> targets)
    {
        if((monster,id) is not (
            (Brain,"DISTURB" or "TEAR" or "CHARGE" or "EYE_POWER" or "EYE_GUARD" or "AWAKEN" or "DISTURB_PHASE")
            or (Creeper,"WEAKEN" or "WOUND" or "BITE_WEAK")
            or (DarkCaster,"WARD") or (DemonScythe,"HEX")))return null;
        var actor=monster.Creature;
        var node=actor.GetCreatureNode();
        if(!FieldFx.Alive(node)||!HdArt.IsHd(node!.Visuals))return null;
        var list=id switch{
            "WARD" or "EYE_POWER" or "EYE_GUARD"=>actor.CombatState?.Enemies.Where(
                c=>c.IsAlive&&(id=="WARD"||c.Monster is Creeper)).ToArray()??[],
            "AWAKEN" or "DISTURB_PHASE"=>[actor],
            _=>targets.Where(c=>c.IsAlive).ToArray()
        };
        return new MindFx(node,actor,list,id);
    }

    private MindFx(NCreature node,Creature owner,Creature[] targets,string id)
    {
        source=node;actor=owner;move=id;recipients=targets;
        node.AddChild(layer);
        Plays[id]=Plays.GetValueOrDefault(id)+1;
    }
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        if(!GodotObject.IsInstanceValid(layer)||layer.IsQueuedForDeletion())return;
        layer.Hide();layer.QueueFree();
    }

    // The rendering server copies the mesh immediately. Reuse the scratch arrays between
    // targets, including in co-op. Each drawn target costs one canvas submission.
    private static readonly Vector2[] vertices=new Vector2[8192];
    private static readonly Color[] colors=new Color[8192];
    private static readonly int[] indices=new int[49152];
    private static int nv,ni;
    private static readonly Color Plum=new("44214f"), Ink=new("200f39"), Pink=new("eb427e"),
        Violet=new("ab60ed"), Lilac=new("e1a7ff"), Cyan=new("63e8cf"), Mint=new("c1ffe1"),
        Gold=new("ffb741"), Ivory=new("fff2b6"), Flame=new("ff655b"), Blue=new("557cd9");

    private static float Sat(float x)=>Math.Clamp(x,0f,1f);
    private static float S(float a,float b,float x){float t=Sat((x-a)/(b-a));return t*t*(3-2*t);}
    private static float Pulse(float t,float a,float b,float c,float d)=>S(a,b,t)*(1-S(c,d,t));
    private static Color A(Color c,float strength)=>new(c.R,c.G,c.B,Sat(strength));
    private static Vector2 Axis(float angle)=>new(Cos(angle),Sin(angle));
    private static void V(Vector2 p,Color c){vertices[nv]=p;colors[nv++]=c;}
    private static void Tri(int a,int b,int c){indices[ni++]=a;indices[ni++]=b;indices[ni++]=c;}
    private static void Send(Rid rid)
    {
        if(ni!=0)RenderingServer.CanvasItemAddTriangleArray(rid,indices.AsSpan(0,ni),vertices.AsSpan(0,nv),
            colors.AsSpan(0,nv),ReadOnlySpan<Vector2>.Empty,ReadOnlySpan<int>.Empty,
            ReadOnlySpan<float>.Empty,default,-1);
        nv=ni=0;
    }
    private static void Halo(Vector2 at,float rx,float ry,Color c,float strength,float tilt=0)
    {
        if(strength<.002f)return;
        const int N=32;
        int center=nv;
        V(at,A(c,strength));
        var x=Axis(tilt)*rx;var y=Axis(tilt+PI*.5f)*ry;
        for(int i=0;i<=N;i++){
            float a=i*Tau/N;
            V(at+x*Cos(a)+y*Sin(a),A(c,0));
            if(i>0)Tri(center,nv-2,nv-1);
        }
    }
    private static void Stroke(ReadOnlySpan<Vector2> p,float size,Color rim,Color core,float alpha,bool taper=true)
    {
        if(size<=.01f||alpha<=.002f)return;
        int n=p.Length-1;
        for(int i=0;i<=n;i++){
            Vector2 tangent=p[Math.Min(n,i+1)]-p[Math.Max(0,i-1)];
            if(!taper&&(i==0||i==n))tangent=p[1]-p[n-1];
            var normal=tangent.Orthogonal().Normalized();
            float k=taper?Sqrt(Max(0,Sin(PI*i/n))):1;
            var width=normal*(size*k);
            var c=p[i];var edge=A(rim,alpha*.88f);
            int start=nv;
            V(c-2.25f*width,A(rim,0));V(c-width*.53f,edge);
            V(c,A(core,alpha));V(c+width*.53f,edge);V(c+2.25f*width,A(rim,0));
            if(i==0)continue;
            for(int j=start;j<start+4;j++){Tri(j-5,j,j+1);Tri(j+1,j-4,j-5);}
        }
    }
    private static void Arc(Vector2 at,Vector2 radius,float tilt,float start,float span,
        float width,Color rim,Color core,float alpha,float from=1)
    {
        if(alpha<.002f)return;
        int n=(int)(14+Abs(span)*7);
        Span<Vector2> p=stackalloc Vector2[n+1];
        for(int i=0;i<=n;i++){
            float t=i/(float)n;
            p[i]=at+(Axis(start+span*t)*radius).Rotated(tilt)*(from+(1-from)*t);
        }
        Stroke(p,width,rim,core,alpha,span!=Tau||from!=1);
    }
    private static void ThreadLine(Vector2 a,Vector2 b,Vector2 bow,float width,Color rim,Color core,float opacity)
    {
        if(opacity<=.002f)return;
        Span<Vector2> p=stackalloc Vector2[25];
        for(int i=0;i<=24;i++){float t=i/24f;p[i]=a.Lerp(b,t)+4*t*(1-t)*bow;}
        Stroke(p,width,rim,core,opacity);
    }
    private static void Spark(Vector2 c,float size,float tilt,Color col,float a)
    {
        if(a<=.002f)return;
        var x=Axis(tilt)*size;var y=x.Orthogonal();
        int v=nv;
        V(c,A(Ivory,a));V(c+x,A(col,a*.36f));V(c+.16f*(x+y),A(col,a));
        V(c+.66f*y,A(col,a*.4f));V(c+.16f*(y-x),A(col,a));V(c-x,A(col,a*.36f));
        V(c-.16f*(x+y),A(col,a));V(c-.66f*y,A(col,a*.4f));V(c+.16f*(x-y),A(col,a));
        for(int j=0;j<8;j++)Tri(v,v+1+j,v+1+(j+1)%8);
    }
    private static void Scatter(Vector2 at,float t,float scale,Color col,float strength,int count=9)
    {
        if(strength<.002f)return;
        for(int i=0;i<count;i++){
            float angle=2.4f*i+.11f*t;
            var pos=at+Axis(angle)*((.38f+t)*scale*(.64f+.09f*(i%5)));
            Spark(pos,scale*(1.15f-t)*(.13f+.09f*(i%3)),angle,col,strength);
        }
    }
    private static void Gaze(Vector2 at,float radius,float opening,float alpha,Color rim,Color iris,float tilt=0)
    {
        if(alpha<.002f||opening<=0)return;
        var x=Axis(tilt)*radius;var y=x.Orthogonal()*opening;
        Halo(at,radius*1.5f,radius,rim,.43f*alpha,tilt);
        Span<Vector2> top=stackalloc Vector2[25],bottom=stackalloc Vector2[25];
        for(int i=0;i<=24;i++){
            float t=i/12f-1;var h=at+t*x;var gap=y*(.52f*(1-t*t));
            var v=nv;
            V(top[i]=h+gap,A(Plum,alpha));V(bottom[i]=h-gap,A(Ink,alpha));
            if(i!=0){Tri(v-2,v-1,v);Tri(v,v+1,v-1);}
        }
        Stroke(top,radius*.098f,rim,Ivory,alpha);Stroke(bottom,radius*.077f,rim,Lilac,alpha);
        var r=radius*.4f;
        Halo(at,r*1.22f,r*opening*1.3f,iris,alpha,tilt);
        Arc(at,new(r*.79f,r*opening*.94f),tilt,0,Tau,.064f*radius,iris,Ivory,alpha);
        Halo(at,r*.41f,r*opening,Ink,alpha,tilt);
        ThreadLine(at-y*.33f,at+y*.33f,Vector2.Zero,r*.19f,Plum,Ink,alpha);
        Spark(at-x*.13f+y*.14f,r*.46f,tilt+PI*.5f,Ivory,alpha);
    }

    // A ring train closes on the player's face. The spiral winds into the pupil on frame 16.
    private static void Confuse(Vector2 from,Vector2 head,float f)
    {
        float open=Pulse(f,0,6,14,21);
        Gaze(from,71,open,open,Violet,Gold);
        float pulse=Pulse(f,3,8,15,21);
        var axis=(head-from).Normalized();
        var normal=axis.Orthogonal();
        var bow=normal*85;
        for(int sign=-1;sign<=1;sign+=2){
            float reach=S(3,16,f);
            ThreadLine(from,from.Lerp(head,reach)+4*reach*(1-reach)*bow,
                (bow+sign*normal*34)*reach*reach,3,Plum,Lilac,pulse*.58f);
        }
        for(int i=0;i<5;i++){
            float t=(f-2-i*1.58f)/12f;
            if(t<=0||t>=1)continue;
            var p=from.Lerp(head,t)+bow*(4*t*(1-t));
            float r=30+45*Sin(PI*t)+16*t;
            float a=Pulse(t,0,.17f,.76f,1);
            var ink=i%2==0?Violet:Cyan;
            Arc(p,new(r*.51f,r),axis.Angle()-.27f+.46f*t,.27f*f+i,5.65f,8,ink,i%2==0?Lilac:Mint,a);
            Spark(p+normal*r,14,.18f*f,ink,a);
        }
        float visible=Pulse(f,10,16,23,32);
        if(visible<.002f)return;
        float expand=S(11,19,f),release=S(21,32,f);
        float radius=46+78*expand+42*release;
        Halo(head,radius*1.42f,radius*1.24f,Ink,.94f*visible);
        for(int i=0;i<2;i++)
            Arc(head,new(radius,radius*.92f),-.18f,f*.38f+i*PI,-3.13f*PI,
                9-i,i==0?Violet:Cyan,i==0?Lilac:Mint,visible,.18f);
        Gaze(head,radius*.54f,Pulse(f,12,16,22,29),visible,Pink,Gold,-.18f);
        Scatter(head,S(13,31,f),134,Cyan,visible,13);
    }
    private static void Rend(Vector2 from,Vector2 center,float f)
    {
        float open=Pulse(f,0,7,26,34);
        Halo(from,55,55,Pink,.58f*open);
        Spark(from,33+10*Cos(f*.9f),1.48f,Gold,open);
        for(int i=0;i<3;i++){
            float d=f-13-i*7,a=Pulse(d,-7,-1,1,8);
            if(a<.002f)continue;
            var at=center+new Vector2(23-i*22,i==1?-27:9);
            var x=Axis(i switch{0=>-.77f,1=>.85f,_=>-1.24f});
            var y=x.Orthogonal();
            float run=S(-7,0,d),rip=S(-2,2,d);
            var end=from.Lerp(at,run);var bow=y*(64-i*55);
            for(int j=-1;j<=1;j+=2){
                ThreadLine(from,end,bow*j,4,Plum,Pink,a*.8f);
                Spark(end+y*17*j,19,j*run,Pink,a);
            }
            float k=Pulse(d,-3,0,1,8);
            Halo(at,97,84,Pink,.49f*k);
            float len=i==2?147:115;
            var start=at-x*len*(1-S(1,9,d));
            var finish=at+x*len*(2*rip-1);
            ThreadLine(start,finish,y*18,16,Plum,Pink,k);
            ThreadLine(start,finish,y*17,8,Pink,Ivory,k);
            for(int j=-1;j<=1;j+=2)
                ThreadLine(at-y*12*j,at+x*len*.7f*j+y*(39+18*rip)*j,x*12,5,Flame,Ivory,k);
            Scatter(at,S(-2,8,d),112,Flame,k);
        }
    }
    private static void Mirage(Vector2 from,Vector2 at,float f)
    {
        var dir=(at-from).Normalized();
        var cross=dir.Orthogonal();
        float a=Pulse(f,0,6,16,22);
        for(int i=3;i>=0;i--){
            float t=S(5,16,f-i*1.28f);
            var p=from.Lerp(at,t)+cross*(Sin(PI*t)*62);
            float fade=a*(1-.21f*i)*(1-S(15+i,20+i,f));
            Gaze(p,(1-.14f*i)*(25+79*S(0,.66f,t)),a,fade,i==0?Pink:Violet,i==0?Gold:Lilac,-.22f);
            for(int sign=-1;sign<=1;sign+=2)
                ThreadLine(p-dir*(268*t)+cross*sign*89,p+cross*sign*21,cross*sign*34,7,
                    Violet,Lilac,fade*t);
        }
        float hit=Pulse(f,13,16,18,29),r=39+128*S(14,29,f);
        Halo(at,158,120,Pink,hit*.67f);
        Arc(at,new(r*.84f,r),.17f,.11f*f,Tau,9,Pink,Ivory,hit);
        Spark(at,134*hit,-.18f,Gold,hit);
        Scatter(at,S(14,30,f),152,Gold,hit,15);
    }
    private static void Shield(Vector2 p,float f,float scale)
    {
        float up=S(-10,1,f),a=Pulse(f,-11,-1,4,14);
        float radius=(78+43*up+12*S(3,14,f))*scale;
        var center=p+new Vector2(0,scale*58*(1-up));
        Halo(center,radius*1.1f,radius*1.18f,Blue,.43f*a);
        for(int i=-1;i<=1;i+=2){
            Arc(center,new(radius*.91f,radius*1.08f),0,i*PI*.5f,i*PI*up,7,Blue,Mint,a);
            var mid=center+new Vector2(radius*.88f*i,0);
            Spark(mid,28*a,PI/2,Cyan,a);
        }
        Arc(center,new(radius,radius*.31f),-.18f,f*.14f,5.1f,5,Cyan,Mint,a);
        Scatter(center,S(-2,14,f),radius,Mint,a);
    }
    private static void Empower(Vector2 p,Vector2 eye,float f)
    {
        float t=S(2,15,f),a=Pulse(f,1,6,14,20);
        var arc=new Vector2(0,-86);
        var pos=p.Lerp(eye,t)+arc*(4*t*(1-t));
        ThreadLine(p,pos,arc*t*t,6,Violet,Lilac,a);
        Halo(pos,32,32,Pink,a);Spark(pos,38,f*.1f,Gold,a);
        float highlight=Pulse(f,11,15,19,29);
        float rise=S(10,27,f);
        for(int j=0;j<2;j++){
            var peak=eye+new Vector2(0,23*j-76*rise);
            for(int i=-1;i<=1;i+=2)
                ThreadLine(peak+new Vector2(43*i,22),peak+new Vector2(-4*i,-5),Vector2.Zero,
                    8,j==0?Gold:Pink,Ivory,highlight);
        }
        Scatter(eye,rise,101,Gold,highlight);
    }
    private static void Awaken(Vector2 from,float f,bool wake)
    {
        float a=Pulse(f,0,10,15,26),surge=S(9,24,f);
        var rim=wake?Pink:Violet;
        for(int i=0;i<(wake?3:2);i++){
            float r=193-58*S(1,11,f)+surge*(117-i*18);
            Arc(from,new(r,r*(wake?.72f:.53f)),i*PI/(wake?3:2)+.052f*f,.11f*f,4.9f,7,rim,i==0?Ivory:Lilac,a*.9f);
        }
        Halo(from,78,78,wake?Gold:Violet,.63f*a);
        Spark(from,52+32*surge,1.57f,wake?Gold:Cyan,a);
        Scatter(from,surge,213,wake?Gold:Lilac,a,11);
    }
    private static void Hex(Vector2 target,float f)
    {
        float t=S(3,16,f),a=Pulse(f,2,10,17,29),spin=t*2.1f+S(16,29,f)*.45f;
        for(int j=0;j<3;j++){
            float rot=spin+j*Tau/3;
            var p=target+Axis(rot)*(101-76*t);
            Arc(p,new(67,62),rot,-1.6f,3.76f,11,Violet,Lilac,a,.5f);
            Spark(p+Axis(rot)*45,18,rot,Lilac,a);
        }
        Spark(target,68,-.31f,Pink,Pulse(f,11,16,17,24));
        Scatter(target,S(14,28,f),98,Violet,Pulse(f,12,16,20,29));
    }
    private static void Ray(Vector2 from,Vector2 end,float f,string id)
    {
        bool damage=id=="BITE_WEAK";
        float d=f-(damage?14:15),a=Pulse(d,-13,-4,0,6);
        Color rim=damage?Pink:id=="WOUND"?Violet:Cyan;
        var stop=from.Lerp(end,S(-6,0,d));
        Halo(from,49,49,rim,a);
        Spark(from,46,f*.15f,rim,a);
        ThreadLine(from,stop,Vector2.Zero,damage?10:6,rim,Ivory,a);
        float hit=Pulse(d,-4,0,2,damage?8:14),t=S(-3,12,d);
        if(id=="WOUND"){
            for(int i=0;i<3;i++){
                var p=end+Axis(i*Tau/3+f*.25f)*73*(1-t);
                Arc(p,new(35,59),i*.75f,f*.16f,5.32f,6,rim,Lilac,hit);
            }
        }else{
            float r=damage?35+92*t:103-74*t;
            Arc(end,new(r,.91f*r),-.2f,f*.24f,Tau,7,rim,Ivory,hit);
            Spark(end,damage?98:57,1.14f,rim,hit);
        }
        Scatter(end,t,86,rim,hit);
    }

    internal void Draw(float frame)
    {
        if(disposed)return;
        if(!FieldFx.Alive(layer)||!FieldFx.Alive(source)||!actor.IsAlive){Dispose();return;}
        var rid=layer.GetCanvasItem();
        RenderingServer.CanvasItemClear(rid);
        var origin=layer.ToLocal(FieldFx.Center(source));
        // The opened brain already has an iris. Start the threads there.
        var iris=origin+new Vector2(-5,-26);
        var focus=iris+new Vector2(-102,0);
        foreach(var c in recipients){
            if(!c.IsAlive||c.GetCreatureNode() is not {} target||!FieldFx.Alive(target))continue;
            var p=layer.ToLocal(FieldFx.Center(target));
            nv=ni=0;
            switch(move){
                case "DISTURB":Confuse(focus,p+new Vector2(0,-40),frame);break;
                case "TEAR":Rend(iris,p,frame);break;
                case "CHARGE":Mirage(iris,p,frame);break;
                case "EYE_GUARD":Shield(p,frame-15,.79f);break;
                case "EYE_POWER":Empower(focus,p,frame);break;
                case "WARD":Shield(p,frame-18,1.04f);break;
                case "AWAKEN":case "DISTURB_PHASE":Awaken(iris,frame,move=="AWAKEN");break;
                case "HEX":Hex(p,frame);break;
                default:Ray(origin,p,frame,move);break;
            }
            Send(rid);
        }
    }
}
