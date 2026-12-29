using Godot;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace TerraSpire;

/// <summary>Independent creature slots following shared, chain-contiguous spines.</summary>
internal static class WormMotion
{
    private sealed record StateAnchor(NCreatureStateDisplay Disp, float BaseY);
    private static readonly List<WeakReference<NCreature>> Nodes=[];
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<NCreature, StateAnchor> StateDisplays=new();
    private static double _time;
    internal static void Register(IEnumerable<NCreature> nodes)
    {
        Nodes.Clear();_time=0;
        foreach(var node in nodes)Nodes.Add(new(node));
        Pose();
    }
    internal static void Add(NCreature node)
    {
        if(Nodes.Any(w=>w.TryGetTarget(out var cur)&&cur==node))return;
        Nodes.Add(new(node));
        Pose();
    }
    private sealed class OffsetBox { internal Vector2 Value; }
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Node2D, OffsetBox> BodyOffsets=new();
    internal static void SetBodyOffset(Node2D body, Vector2 offset)
    {
        var box=BodyOffsets.GetOrCreateValue(body);
        box.Value=offset;
    }
    internal static void ClearBodyOffset(Node2D body)=>BodyOffsets.Remove(body);
    internal static void Tick(double dt)
    {
        if(Nodes.Count==0)return;
        _time+=dt;
        Pose();
    }
    private static void Pose()
    {
        // Prune permanently dead/disposed references, but NEVER wipe Nodes just because they haven't entered the tree yet!
        Nodes.RemoveAll(w=>!w.TryGetTarget(out var n)||!GodotObject.IsInstanceValid(n)||!n.Entity.IsAlive||n.Entity.Monster is not TerraMonster);
        if(Nodes.Count==0)return;
        var nodes=Nodes.Select(w=>w.TryGetTarget(out var n)?n:null)
            .Where(n=>n!=null&&GodotObject.IsInstanceValid(n)&&n.IsInsideTree()&&n.Entity.IsAlive&&n.Entity.Monster is TerraMonster&&GodotObject.IsInstanceValid(n.Visuals))
            .Cast<NCreature>().OrderBy(n=>((TerraMonster)n.Entity.Monster!).PositionIndex).ToArray();
        if(nodes.Length==0)return;

        // Split alive nodes into contiguous worm chains by PositionIndex.
        var chains=new List<List<NCreature>>();
        foreach(var node in nodes)
        {
            int idx=((TerraMonster)node.Entity.Monster!).PositionIndex;
            if(chains.Count==0||idx!=((TerraMonster)chains[^1][^1].Entity.Monster!).PositionIndex+1)
                chains.Add([node]);
            else
                chains[^1].Add(node);
        }

        // Stack separate chains on generously separated lanes so HP bars, powers, and intents NEVER overlap!
        (float cx, float ly)[] lanes = chains.Count switch
        {
            1 => [(468f, 82f)],
            2 => [(395f, -148f), (530f, 185f)],
            3 => [(245f, -172f), (630f, 10f), (275f, 195f)],
            _ => Enumerable.Range(0, chains.Count)
                .Select(i => (i % 2 == 0 ? 310f : 580f, -175f + i * (375f / Math.Max(1, chains.Count - 1)))).ToArray()
        };

        for(int c=0;c<chains.Count;c++)
        {
            var chain=chains[c];
            float baseScale=chains.Count==1?HdArt.WormScale:chains.Count==2?0.42f:0.37f;
            float scale=chain.Count<=5?baseScale:Math.Max(0.32f,baseScale*(5.25f/chain.Count));
            // Keep adjacent segments snugly linked visually while leaving ample room for full HP bars + Block shields.
            float pitch=264f*scale;
            float span=(chain.Count-1)*pitch;
            (float centerX, float laneY)=lanes[c];
            float startX=Math.Clamp(centerX-span*.5f,85f,Math.Max(85f,800f-span));
            float phaseBase=(float)(_time*Mathf.Tau/1.92)+c*1.4f;

            Vector2 center=new(startX,laneY+3.5f*Mathf.Sin(phaseBase));
            float prevAngle=0f;
            for(int i=0;i<chain.Count;i++)
            {
                var node=chain[i];
                if(node.Visuals.GetNodeOrNull<AnimatedSprite2D>("Visuals/AnimatedSprite2D") is {} sprite)
                    sprite.Scale=Vector2.One*scale;
                float angle=.10f*Mathf.Sin(phaseBase-i*.62f);
                if(i>0)
                {
                    center+=new Vector2(pitch*.5f,0).Rotated(prevAngle)
                        -new Vector2(-pitch*.5f,0).Rotated(angle);
                }
                // Keep NCreature node rock-steady AND at ZIndex=0 so HP bars, Block shields, Power icons,
                // Intents, and hover tooltips NEVER bob around or get covered by neighboring worm segments!
                Vector2 anchor=new(startX+i*pitch,laneY+120f);
                node.Position=anchor;
                node.ZIndex=0;
                node.Visuals.ZIndex=0;
                if(node.Visuals.GetNodeOrNull<Node2D>("%Visuals") is {} bodyNode)
                {
                    Vector2 extra=BodyOffsets.TryGetValue(bodyNode,out var box)?box.Value:Vector2.Zero;
                    bodyNode.Position=(center+new Vector2(0,120f))-anchor+extra;
                    bodyNode.ZIndex=0;
                }
                Art.TiltWorm(node.Visuals,angle);
                // Keep all HP bars neatly aligned on ONE horizontal row; smoothly scale StateDisplay
                // slightly down on long 5-8 segment chains so HP bars, Block shields & Buffs never collide.
                if(!StateDisplays.TryGetValue(node,out var sd))
                {
                    var found=node.GetChildren().OfType<NCreatureStateDisplay>().FirstOrDefault()
                        ?? node.FindChildren("*","",true,false).OfType<NCreatureStateDisplay>().FirstOrDefault();
                    if(found!=null&&found.IsNodeReady()&&found.Size.Y>0)
                    {
                        sd=new StateAnchor(found,found.Position.Y);
                        StateDisplays.Add(node,sd);
                    }
                }
                if(sd!=null&&GodotObject.IsInstanceValid(sd.Disp))
                {
                    float uiScale=chain.Count switch { <=4=>1.0f, 5=>.95f, 6=>.86f, 7=>.80f, _=>.74f };
                    sd.Disp.PivotOffset=new Vector2(sd.Disp.Size.X*.5f,0f);
                    sd.Disp.Scale=Vector2.One*uiScale;
                    sd.Disp.Position=new Vector2(sd.Disp.Position.X,sd.BaseY);
                }
                prevAngle=angle;
            }
        }

        // Order worm segments Tail -> ... -> Body -> Head via scene-tree child order at ZIndex=0,
        // so Head overlaps Body 1 cleanly while HP bars, intents, and hover tooltips ALWAYS draw on top!
        var orderedBackToFront=chains.SelectMany(ch=>ch.AsEnumerable().Reverse()).ToArray();
        if(orderedBackToFront.Length>1&&orderedBackToFront[0].GetParent() is {} parent)
        {
            int lastIdx=-1;
            bool needsReorder=false;
            foreach(var n in orderedBackToFront)
            {
                if(n.GetParent()!=parent){needsReorder=false;break;}
                int idx=n.GetIndex();
                if(idx<lastIdx){needsReorder=true;break;}
                lastIdx=idx;
            }
            if(needsReorder)
                foreach(var n in orderedBackToFront)
                    parent.MoveChild(n,parent.GetChildCount()-1);
        }
    }
}
