using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace TerraSpire;

/// <summary>
/// Modular cross-screen charge / swoop / ram animations (inspired by STS2 Ceremonial Beast &amp; Mecha Knight).
/// Preserves ALL original sprite animations &amp; FieldTimeline logic untouched:
/// set <see cref="Enabled"/> = false or remove any entry in <see cref="GetProfile"/> to revert instantly.
/// </summary>
internal static class CrossScreenCharge
{
    /// <summary>Master toggle. Set false (or set env TERRASPIRE_CLASSIC_ANIM=1) to revert every monster to original in-place animations.</summary>
    internal static bool Enabled = System.Environment.GetEnvironmentVariable("TERRASPIRE_CLASSIC_ANIM") != "1";

    internal enum Style
    {
        PassThrough,       // QueenBee DASH cross the target once, regardless of hit count.
        SwoopStrike,       // Flying dive arc: Hornet STING, Demon RAM, Creeper CHARGE/DOUBLE
        LeapRam            // Ground leap / heavy lunge for enemies without their own travel tracks
    }

    internal sealed record Profile(
        Style Style,
        string AnimState,
        float ArcHeight,
        float StopOffsetX,
        float ChargeSec,
        float ReturnSec,
        Color GhostTint,
        string? HitFx = null);

    private static Profile? GetProfile(TerraMonster monster, string id) => (monster, id) switch
    {
        // --- Elites ---
        (QueenBee, "DASH") => new(Style.PassThrough, "dash", 0f, 0f, 0.26f, 0.18f, new(1.00f, 0.84f, 0.36f, 0.60f)),
        (HoneyBee, "STING") => new(Style.LeapRam, "sting", 44f, 88f, 0.22f, 0.22f, new(1.00f, 0.88f, 0.35f, 0.48f)),
        (Creeper, "CHARGE") => new(Style.SwoopStrike, "dash", 72f, 92f, 0.25f, 0.24f, new(0.95f, 0.32f, 0.38f, 0.50f)),
        (Creeper, "DOUBLE") => new(Style.SwoopStrike, "double_dash", 64f, 86f, 0.22f, 0.20f, new(0.95f, 0.32f, 0.38f, 0.50f)),
        (SkeletronHand, "SWEEP") => new(Style.SwoopStrike, "attack", 74f, 96f, 0.24f, 0.22f, new(0.86f, 0.88f, 0.96f, 0.44f)),
        (SkeletronHand, "SLAP") => new(Style.LeapRam, "attack", 86f, 92f, 0.22f, 0.22f, new(0.86f, 0.88f, 0.96f, 0.44f)),
        // (Skeletron SPIN intentionally kept on its original in-place spinning animation per user feedback)

        // --- Boss Minion ---
        (Hungry, "BITE") => new(Style.LeapRam, "bite", 36f, 92f, 0.22f, 0.22f, new(0.88f, 0.24f, 0.30f, 0.45f)),
        (Hungry, "RAGE_BITE") => new(Style.LeapRam, "rage_bite", 48f, 88f, 0.20f, 0.20f, new(1.00f, 0.20f, 0.25f, 0.55f)),

        // --- Normal / Field Monsters ---
        // (BoneSerpent AMBUSH intentionally kept on its original eruption animation + GroundSlam posture per user feedback)
        (Hornet, "STING") => new(Style.SwoopStrike, "sting", 68f, 88f, 0.24f, 0.22f, new(0.95f, 0.82f, 0.25f, 0.50f), HitFx: "venom_splatter"),
        (Demon, "RAM") => new(Style.SwoopStrike, "ram", 96f, 104f, 0.28f, 0.26f, new(0.82f, 0.28f, 0.96f, 0.52f), HitFx: "fire_burst"),
        (WanderingEyeFish, "RAM") => new(Style.LeapRam, "ram", 34f, 96f, 0.25f, 0.24f, new(0.92f, 0.30f, 0.34f, 0.48f)),
        (ZombieMerman, "POUNCE") => new(Style.LeapRam, "pounce", 128f, 102f, 0.28f, 0.26f, new(0.35f, 0.78f, 0.68f, 0.48f)),
        (HellBat, "BITE") => new(Style.SwoopStrike, "attack", 58f, 84f, 0.22f, 0.22f, new(0.96f, 0.42f, 0.20f, 0.45f)),
        _ => null
    };

    internal static async Task<bool> TryPerform(
        TerraMonster monster,
        string id,
        int hits,
        IReadOnlyList<Creature> targets,
        Func<int, Task> resolve)
    {
        if (!Enabled || hits <= 0) return false;
        if (GetProfile(monster, id) is not { } profile) return false;

        var node = monster.Creature?.GetCreatureNode();
        var visuals = node?.Visuals;
        if (node == null || visuals == null || !FieldFx.Alive(node)) return false;

        var body = visuals.GetNodeOrNull<Node2D>("%Visuals");
        var primaryTarget = MegaCrit.Sts2.Core.Context.LocalContext.GetMe(targets) is { IsAlive: true } me
            ? me
            : targets.FirstOrDefault(t => t.IsAlive);
        var targetNode = primaryTarget?.GetCreatureNode();
        if (body == null || targetNode == null || !FieldFx.Alive(targetNode)) return false;

        // Compute horizontal & vertical delta in `visuals` local coordinates so scaling/camera zoom always matches!
        Vector2 srcCenter = FieldFx.Center(node);
        Vector2 dstCenter = FieldFx.Center(targetNode);
        Vector2 localDelta = visuals.ToLocal(dstCenter) - visuals.ToLocal(srcCenter);
        // Screen-space horizontal exit/entry offsets in visuals local coordinates
        var vpSize = node.GetViewportRect().Size;
        float leftEdgeGlobal = -260f;
        float rightEdgeGlobal = (vpSize.X > 100f ? vpSize.X : 1920f) + 260f;
        float localLeftExitX = visuals.ToLocal(new Vector2(leftEdgeGlobal, srcCenter.Y)).X - visuals.ToLocal(srcCenter).X;
        float localRightEntryX = visuals.ToLocal(new Vector2(rightEdgeGlobal, srcCenter.Y)).X - visuals.ToLocal(srcCenter).X;

        Vector2 origPos = body.Position;
        float origRot = body.Rotation;
        Color origMod = body.Modulate;
        int origNodeZ = node.ZIndex;
        int origBodyZ = body.ZIndex;

        string desiredState = monster is SkeletronHand { PositionIndex: 2 } && profile.AnimState == "attack"
            ? "right_attack"
            : profile.AnimState;
        string clipState = HdArt.HasState(visuals, desiredState) ? desiredState :
            HdArt.HasState(visuals, "attack") ? "attack" : monster.VisualLoopState;

        try
        {
            node.ZIndex = Math.Max(origNodeZ, 24);
            body.ZIndex = Math.Max(origBodyZ, 24);

            switch (profile.Style)
            {
                case Style.PassThrough:
                    await RunPassThrough(monster, node, visuals, body, targets, hits, profile, clipState,
                        origPos, localDelta, localLeftExitX, localRightEntryX, resolve);
                    break;
                case Style.SwoopStrike:
                    await RunSwoopStrike(monster, node, visuals, body, targets, hits, profile, clipState,
                        origPos, localDelta, resolve);
                    break;
                case Style.LeapRam:
                    await RunLeapRam(monster, node, visuals, body, targets, hits, profile, clipState,
                        origPos, localDelta, resolve);
                    break;
            }
            return true;
        }
        finally
        {
            if (GodotObject.IsInstanceValid(body))
            {
                body.Position = origPos;
                body.Rotation = origRot;
                body.Modulate = origMod;
                body.ZIndex = origBodyZ;
            }
            if (GodotObject.IsInstanceValid(node))
                node.ZIndex = origNodeZ;
            if (monster.Creature?.IsAlive == true)
                HdArt.ReturnToLoop(visuals, monster.VisualLoopState);
        }
    }

    private static async Task RunPassThrough(
        TerraMonster monster, NCreature node, NCreatureVisuals visuals, Node2D body,
        IReadOnlyList<Creature> targets, int hits, Profile p, string clipState,
        Vector2 origPos, Vector2 delta, float leftExitX, float rightEntryX, Func<int, Task> resolve)
    {
        HdArt.Once(visuals, clipState, monster.VisualLoopState);

        // The queen only pulls back once, even at low health.
        await Glide(node, body, origPos, origPos + new Vector2(52f, -14f), 0.10f, 0f, 0.10f, easeOut: true);

        if (!AliveCheck(monster, node, body)) return;

        Vector2 startPos = body.Position;
        Vector2 hitPos = origPos + new Vector2(delta.X + 24f, delta.Y);
        Vector2 exitPos = origPos + new Vector2(leftExitX, delta.Y + 12f);

        // Charge across the screen into player
        await GlideWithGhosts(node, visuals, body, startPos, hitPos, p.ChargeSec * 0.56f, -0.10f, p.GhostTint, ghostCount: 4);

        if (!AliveCheck(monster, node, body)) return;

        foreach (var t in targets)
            if (p.HitFx != null && t.IsAlive) FieldFx.On(t, p.HitFx, .85f);
        // Fire damage immediately and slice straight through with ZERO freeze on the player!
        var hitTask = resolve(hits);

        // Follow-through past the player in parallel with hit VFX
        // Finish the pass and recover while the native multi-hit attack resolves.
        try
        {
            await GlideWithGhosts(node, visuals, body, hitPos, exitPos, p.ChargeSec * 0.44f, -0.05f, p.GhostTint, ghostCount: 2);
            if (!AliveCheck(monster, node, body)) return;
            Vector2 reentry = origPos + new Vector2(rightEntryX * 0.70f, -24f);
            // The final eight dash frames open the wings back to the hovering pose.
            HdArt.OnceAt(visuals, clipState, 40, monster.VisualLoopState);
            await Glide(node, body, reentry, origPos, p.ReturnSec, -0.06f, 0f, easeOut: true);
        }
        finally
        {
            await hitTask;
        }
    }

    private static async Task RunSwoopStrike(
        TerraMonster monster, NCreature node, NCreatureVisuals visuals, Node2D body,
        IReadOnlyList<Creature> targets, int hits, Profile p, string clipState,
        Vector2 origPos, Vector2 delta, Func<int, Task> resolve)
    {
        int passes = Math.Clamp(hits, 1, 3);
        int perPass = hits / passes;
        int extra = hits % passes;
        int resolved = 0;

        for (int i = 0; i < passes; i++)
        {
            if (!AliveCheck(monster, node, body)) break;
            HdArt.Once(visuals, clipState, monster.VisualLoopState);

            float arcSign = (i % 2 == 0) ? -1f : -0.55f;
            float liftY = p.ArcHeight * arcSign;
            Vector2 apex = origPos + new Vector2(52f, liftY);
            Vector2 hitPos = origPos + new Vector2(delta.X + p.StopOffsetX, delta.Y + (i % 2 == 1 ? -18f : 0f));
            Vector2 control = (apex + hitPos) * 0.5f + new Vector2(0f, liftY * 0.55f);

            // Lift & coil back
            await Glide(node, body, body.Position, apex, i == 0 ? 0.14f : 0.10f, 0f, 0.16f, easeOut: true);
            if (!AliveCheck(monster, node, body)) break;

            // Swoop along quadratic Bezier curve to strike the player
            await CurveWithGhosts(node, visuals, body, apex, control, hitPos, p.ChargeSec, -0.18f, p.GhostTint, ghostCount: 3);
            if (!AliveCheck(monster, node, body)) break;

            foreach (var t in targets)
                if (p.HitFx != null && t.IsAlive) FieldFx.On(t, p.HitFx, .75f);
            int dmgHits = perPass + (i < extra ? 1 : 0);
            resolved += dmgHits;
            // Fire damage immediately and rebound smoothly in parallel (zero linger on top of player!)
            var hitTask = resolve(dmgHits);
            await HdArt.Wait(node, 0.025);

            // Rebound arc back to formation (or prep for next pass)
            Vector2 returnDest = i < passes - 1 ? origPos + new Vector2(24f, -24f) : origPos;
            Vector2 retCtrl = (hitPos + returnDest) * 0.5f + new Vector2(0f, -p.ArcHeight * 0.45f);
            try
            {
                await CurveWithGhosts(node, visuals, body, hitPos, retCtrl, returnDest, p.ReturnSec, 0.08f, new Color(0, 0, 0, 0), ghostCount: 0);
                if (GodotObject.IsInstanceValid(body)) body.Rotation = 0f;
            }
            finally { await hitTask; }
            if (!AliveCheck(monster, node, body)) break;
        }

        if (resolved < hits && AliveCheck(monster, node, body))
            await resolve(hits - resolved);
    }

    private static async Task RunLeapRam(
        TerraMonster monster, NCreature node, NCreatureVisuals visuals, Node2D body,
        IReadOnlyList<Creature> targets, int hits, Profile p, string clipState,
        Vector2 origPos, Vector2 delta, Func<int, Task> resolve)
    {
        HdArt.Once(visuals, clipState, monster.VisualLoopState);

        // Crouch / lean back wind-up
        Vector2 windup = origPos + new Vector2(46f, 8f);
        await Glide(node, body, origPos, windup, 0.13f, 0f, 0.10f, easeOut: true);
        if (!AliveCheck(monster, node, body)) return;

        Vector2 hitPos = origPos + new Vector2(delta.X + p.StopOffsetX, delta.Y);
        Vector2 ctrl = (windup + hitPos) * 0.5f + new Vector2(0f, -p.ArcHeight);

        // Leap or charge across battlefield right up to player
        await CurveWithGhosts(node, visuals, body, windup, ctrl, hitPos, p.ChargeSec, -0.12f, p.GhostTint, ghostCount: 3);
        if (!AliveCheck(monster, node, body)) return;

        foreach (var t in targets)
            if (p.HitFx != null && t.IsAlive) FieldFx.On(t, p.HitFx, .75f);
        // Fire damage immediately and spring back cleanly in parallel (zero linger on top of player!)
        var hitTask = resolve(hits);
        await HdArt.Wait(node, 0.025);

        // Crisp hop/recoil back to formation
        Vector2 retCtrl = (hitPos + origPos) * 0.5f + new Vector2(0f, -Math.Min(p.ArcHeight * 0.5f, 48f));
        try
        {
            await CurveWithGhosts(node, visuals, body, hitPos, retCtrl, origPos, p.ReturnSec, 0.05f, new Color(0, 0, 0, 0), ghostCount: 0);
            if (GodotObject.IsInstanceValid(body)) body.Rotation = 0f;
        }
        finally { await hitTask; }
    }

    private static bool AliveCheck(TerraMonster m, NCreature node, Node2D body) =>
        m.Creature?.IsAlive == true && FieldFx.Alive(node) && GodotObject.IsInstanceValid(body);

    private static async Task Glide(Node anchor, Node2D body, Vector2 from, Vector2 to, float duration,
        float rotFrom, float rotTo, bool easeOut)
    {
        double start = HdArt.ClockSeconds;
        while (GodotObject.IsInstanceValid(body) && FieldFx.Alive(anchor))
        {
            float raw = duration <= 0.001f ? 1f : Math.Clamp((float)((HdArt.ClockSeconds - start) / duration), 0f, 1f);
            float t = easeOut ? 1f - (1f - raw) * (1f - raw) : raw * raw;
            body.Position = from.Lerp(to, t);
            body.Rotation = Mathf.Lerp(rotFrom, rotTo, t);
            if (raw >= 1f) break;
            await HdArt.Wait(anchor, 0.000001);
        }
    }

    private static async Task GlideWithGhosts(NCreature node, NCreatureVisuals visuals, Node2D body,
        Vector2 from, Vector2 to, float duration, float tilt, Color ghostTint, int ghostCount)
    {
        double start = HdArt.ClockSeconds;
        int spawned = 0;
        while (GodotObject.IsInstanceValid(body) && FieldFx.Alive(node))
        {
            float raw = duration <= 0.001f ? 1f : Math.Clamp((float)((HdArt.ClockSeconds - start) / duration), 0f, 1f);
            float t = raw; // snappy linear/high-speed pass
            body.Position = from.Lerp(to, t);
            body.Rotation = tilt;
            if (ghostCount > 0 && ghostTint.A > 0.01f && spawned < ghostCount && raw >= (spawned + 0.5f) / (ghostCount + 0.5f))
            {
                spawned++;
                SpawnGhost(node, visuals, body, ghostTint, 0.16f);
            }
            if (raw >= 1f) break;
            await HdArt.Wait(node, 0.000001);
        }
    }

    private static async Task CurveWithGhosts(NCreature node, NCreatureVisuals visuals, Node2D body,
        Vector2 p0, Vector2 p1, Vector2 p2, float duration, float peakTilt, Color ghostTint, int ghostCount)
    {
        double start = HdArt.ClockSeconds;
        int spawned = 0;
        while (GodotObject.IsInstanceValid(body) && FieldFx.Alive(node))
        {
            float raw = duration <= 0.001f ? 1f : Math.Clamp((float)((HdArt.ClockSeconds - start) / duration), 0f, 1f);
            float t = raw < 0.5f ? 2f * raw * raw : 1f - MathF.Pow(-2f * raw + 2f, 2f) / 2f;
            float u = 1f - t;
            body.Position = u * u * p0 + 2f * u * t * p1 + t * t * p2;
            body.Rotation = peakTilt * Mathf.Sin(t * Mathf.Pi);
            if (ghostCount > 0 && ghostTint.A > 0.01f && spawned < ghostCount && raw >= (spawned + 0.45f) / (ghostCount + 0.5f))
            {
                spawned++;
                SpawnGhost(node, visuals, body, ghostTint, 0.15f);
            }
            if (raw >= 1f) break;
            await HdArt.Wait(node, 0.000001);
        }
    }

    private static void SpawnGhost(NCreature node, NCreatureVisuals visuals, Node2D body, Color tint, float fadeSec)
    {
        if (tint.A <= 0.01f || !FieldFx.Alive(node)) return;
        var anim = visuals.GetNodeOrNull<AnimatedSprite2D>("Visuals/AnimatedSprite2D");
        if (anim == null || !GodotObject.IsInstanceValid(anim) || anim.SpriteFrames == null) return;
        var frames = anim.SpriteFrames;
        var animName = anim.Animation;
        if (!frames.HasAnimation(animName) || frames.GetFrameCount(animName) == 0) return;
        int frameIdx = Math.Clamp(anim.Frame, 0, frames.GetFrameCount(animName) - 1);
        var tex = frames.GetFrameTexture(animName, frameIdx);
        if (tex == null) return;

        var parent = node.GetParent();
        if (parent == null || !FieldFx.Alive(parent)) return;

        // Capture the live mesh instead of the hidden timing sprite's idle proxy.
        var rig=HdArt.Rig(visuals);
        Node2D ghost=rig==null ? new Sprite2D{Texture=tex} : new Node2D();
        ghost.Name="TerraChargeGhost";
        ghost.Modulate=tint;
        ghost.ZIndex=Math.Max(node.ZIndex-1,18);
        ghost.TextureFilter=CanvasItem.TextureFilterEnum.LinearWithMipmaps;
        parent.AddChild(ghost);
        ghost.GlobalTransform=anim.GlobalTransform;
        rig?.Snapshot(ghost);
        var tw = ghost.CreateTween().SetSpeedScale(MotionRig.Rate);
        tw.TweenProperty(ghost, "modulate:a", 0f, fadeSec);
        tw.TweenCallback(Callable.From(() =>
        {
            if (GodotObject.IsInstanceValid(ghost)) ghost.QueueFree();
        }));
    }

    // ======================== NATIVE STS2 HIT VFX & NON-CHARGE ATTACK POSTURES ========================

    private static readonly Dictionary<string, bool> ValidVfxCache = [];

    /// <summary>Maps every TerraSpire monster move to an authentic vanilla STS2 hit VFX (verified via ResourceLoader).</summary>
    internal static string NativeHitFx(TerraMonster monster, string id)
    {
        string preferred = (monster, id) switch
        {
            // Bites
            (Zombie, "BITE") or (EaterSegment, "BITE") or (Hungry, _) or
            (WallOfFlesh, "MID_BITE" or "CLOSE_BITE") or
            (ManEater, _) or (HellBat, "BITE") or (WanderingEyeFish, "BITE") or (Skeletron, "SKULL") => "vfx/vfx_bite",

            // Claws / Scratches
            (BloodZombie, "HUNT" or "RAKE") or (Brain, "TEAR") or (Demon, "CLAW") or (Harpy, "SWOOP") or
            (SkeletronHand, "SWEEP" or "SLAP") => "vfx/vfx_scratch",

            // Heavy Blunts / Slams
            (GraniteGolem, "HAMMER" or "QUAKE") or (Crawdad, "LOCK" or "CRUSH") or (BoneSerpent, "AMBUSH") => "vfx/vfx_heavy_blunt",

            // Slashes / Stabs
            (ArmedZombie, "SWEEP") => "vfx/vfx_big_slash",
            (BoneSerpent, "PIERCE") => "vfx/vfx_dramatic_stab",
            (QueenBee, "DASH") or (DemonScythe, "SLASH") or (BoneSerpent, "SWEEP") or (ArmedZombie, "JAB") or (Harpy, "FEATHERS") => "vfx/vfx_attack_slash",

            // Bloody / Flesh impacts
            (WallOfFlesh, "REMOTE_TONGUE" or "MID_TONGUE") or (Drippler, "SLAM" or "DRIP") or
            (Brain, "CHARGE") or (Creeper, "CHARGE" or "DOUBLE" or "BITE" or "BITE_WEAK") => "vfx/vfx_bloody_impact",

            // Poison / Stingers
            (QueenBee, "STING") or (HoneyBee, "STING") or (Hornet, "VOLLEY" or "STING") or (ZombieMerman, "SPIT") => "vfx/vfx_poison_impact",

            // Slime / Vile Saliva
            (SlimedZombie, "STICK") => "vfx/vfx_slime_impact",
            (EaterSegment, "SPIT") => "vfx/vfx_goopy_impact",

            // Fire / Hell
            (FireImp, "MARK" or "FIRE") or (WallOfFlesh, "REMOTE_BREATH" or "MID_BREATH" or "CLOSE_ROAR") => "vfx/vfx_fire_burst",

            // Lasers
            (WallEye, "LASER" or "DEATHRAY") => "vfx/vfx_hyperbeam_impact",

            // Elemental / Magic projectiles
            (DarkCaster, "WATER" or "WATER2") => "vfx/vfx_splash",
            (DarkCaster, "SHADOW") or (DemonEye, "GAZE") or (Skeletron, "CURSE") => "vfx/vfx_gaze",
            (GoblinSorcerer, "ORB" or "BOLT") => "vfx/vfx_small_magic_missile",
            (Antlion, "SAND" or "VOLLEY") => "vfx/vfx_sandy_impact",
            (AngryDandelion, "SEEDS") => "vfx/vfx_spore_impact",

            _ => "vfx/vfx_attack_blunt"
        };

        if (!ValidVfxCache.TryGetValue(preferred, out bool exists))
        {
            exists = ResourceLoader.Exists($"res://scenes/{preferred}.tscn");
            ValidVfxCache[preferred] = exists;
        }
        return exists ? preferred : "vfx/vfx_attack_blunt";
    }

    internal enum Posture
    {
        None,
        GroundSlam, // Heavy wind-up crouch -> vertical lift -> slam impact (GraniteGolem, Crawdad, BoneSerpent AMBUSH)
        SnapLunge,  // Crisp melee forward jab/bite lunge -> snap back (Zombies, ManEater, Eater Head, BoneSerpent PIERCE/SWEEP, Demon CLAW)
        RecoilKick  // Snappy ranged cast recoil kickback -> settle (Imps, Casters, Sorcerers, Harpy/Hornet volley, Antlion, Dandelion)
    }

    internal static Posture GetPosture(TerraMonster monster, string id)
    {
        if (GetProfile(monster, id) != null) return Posture.None; // Already handled by CrossScreenCharge!
        return (monster, id) switch
        {
            (GraniteGolem, "HAMMER" or "QUAKE") or (Crawdad, "CRUSH") or (BoneSerpent, "AMBUSH")
                => Posture.GroundSlam,

            (EaterSegment, "BITE") or
            (BoneSerpent, "PIERCE" or "SWEEP") or (Crawdad, "LOCK") or (WanderingEyeFish, "BITE") or
            (Demon, "CLAW") or (Creeper, "BITE") or
            (Skeletron, "SKULL")
                => Posture.SnapLunge,

            (DarkCaster, "WATER" or "WATER2" or "SHADOW") or
            (GoblinSorcerer, "ORB" or "BOLT") or (Hornet, "VOLLEY") or
            (AngryDandelion, "SEEDS") or (Antlion, "SAND" or "VOLLEY") or (ZombieMerman, "SPIT") or
            (QueenBee, "STING") or (WallEye, "LASER" or "DEATHRAY") or (Skeletron, "CURSE")
                => Posture.RecoilKick,

            _ => Posture.None
        };
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Node2D, object> ActivePostures = new();

    /// <summary>Non-blocking STS2-style body posture accent overlaid cleanly at impact time (zero interference with FieldTimeline).</summary>
    internal static void PulsePosture(TerraMonster monster, string id)
    {
        if (!Enabled) return;
        var posture = GetPosture(monster, id);
        if (posture == Posture.None) return;
        var node = monster.Creature?.GetCreatureNode();
        var body = node?.Visuals?.GetNodeOrNull<Node2D>("%Visuals");
        if (node == null || body == null || !FieldFx.Alive(node)) return;
        if (ActivePostures.TryGetValue(body, out _)) return;
        ActivePostures.Add(body, new());
        MegaCrit.Sts2.Core.Helpers.TaskHelper.RunSafely(RunPostureAsync(node, body, posture, monster is EaterSegment));
    }

    private static async Task RunPostureAsync(NCreature node, Node2D body, Posture posture, bool isWormSegment)
    {
        Vector2 origPos = body.Position;
        Vector2 origScale = body.Scale;
        float origRot = body.Rotation;
        try
        {
            if (posture == Posture.GroundSlam)
            {
                // Heavy squash -> lift -> slam -> floor rebound
                await TweenPosture(node, body, origPos, origPos + new Vector2(12f, 10f), origScale, new Vector2(origScale.X * 1.07f, origScale.Y * 0.91f), 0f, 0.04f, 0.06f, isWormSegment);
                if (!GodotObject.IsInstanceValid(body) || !FieldFx.Alive(node)) return;
                await TweenPosture(node, body, body.Position, origPos + new Vector2(-28f, -44f), body.Scale, new Vector2(origScale.X * 0.94f, origScale.Y * 1.09f), 0.04f, -0.07f, 0.09f, isWormSegment);
                if (!GodotObject.IsInstanceValid(body) || !FieldFx.Alive(node)) return;
                await TweenPosture(node, body, body.Position, origPos + new Vector2(-42f, 14f), body.Scale, new Vector2(origScale.X * 1.10f, origScale.Y * 0.88f), -0.07f, -0.03f, 0.07f, isWormSegment);
                if (!GodotObject.IsInstanceValid(body) || !FieldFx.Alive(node)) return;
                await TweenPosture(node, body, body.Position, origPos, body.Scale, origScale, -0.03f, origRot, 0.14f, isWormSegment);
            }
            else if (posture == Posture.SnapLunge)
            {
                // Snappy forward strike lunge + lean -> crisp snap back (fast enough to fire on every multi-hit!)
                if (isWormSegment)
                {
                    await TweenWormOffset(node, body, Vector2.Zero, new Vector2(-58f, -6f), origScale, new Vector2(origScale.X * 1.06f, origScale.Y * 0.96f), 0.06f);
                    if (!GodotObject.IsInstanceValid(body) || !FieldFx.Alive(node)) return;
                    await TweenWormOffset(node, body, new Vector2(-58f, -6f), Vector2.Zero, new Vector2(origScale.X * 1.06f, origScale.Y * 0.96f), origScale, 0.13f);
                }
                else
                {
                    await TweenPosture(node, body, origPos, origPos + new Vector2(-68f, -6f), origScale, new Vector2(origScale.X * 1.06f, origScale.Y * 0.96f), origRot, -0.09f, 0.06f, false);
                    if (!GodotObject.IsInstanceValid(body) || !FieldFx.Alive(node)) return;
                    await TweenPosture(node, body, body.Position, origPos, body.Scale, origScale, -0.09f, origRot, 0.13f, false);
                }
            }
            else if (posture == Posture.RecoilKick)
            {
                // Crisp cast recoil back -> settle
                await TweenPosture(node, body, origPos, origPos + new Vector2(22f, -5f), origScale, new Vector2(origScale.X * 0.96f, origScale.Y * 1.04f), origRot, 0.06f, 0.06f, isWormSegment);
                if (!GodotObject.IsInstanceValid(body) || !FieldFx.Alive(node)) return;
                await TweenPosture(node, body, body.Position, origPos, body.Scale, origScale, 0.06f, origRot, 0.13f, isWormSegment);
            }
        }
        finally
        {
            ActivePostures.Remove(body);
            if (GodotObject.IsInstanceValid(body))
            {
                if (isWormSegment)
                {
                    WormMotion.ClearBodyOffset(body);
                    body.Scale = origScale;
                }
                else
                {
                    body.Position = origPos;
                    body.Scale = origScale;
                    body.Rotation = origRot;
                }
            }
        }
    }

    private static async Task TweenWormOffset(Node anchor, Node2D body, Vector2 off0, Vector2 off1,
        Vector2 s0, Vector2 s1, float duration)
    {
        double start = HdArt.ClockSeconds;
        while (GodotObject.IsInstanceValid(body) && FieldFx.Alive(anchor))
        {
            float raw = duration <= 0.001f ? 1f : Math.Clamp((float)((HdArt.ClockSeconds - start) / duration), 0f, 1f);
            float t = 1f - (1f - raw) * (1f - raw);
            WormMotion.SetBodyOffset(body, off0.Lerp(off1, t));
            body.Scale = s0.Lerp(s1, t);
            if (raw >= 1f) break;
            await HdArt.Wait(anchor, 0.000001);
        }
    }

    private static async Task TweenPosture(Node anchor, Node2D body, Vector2 p0, Vector2 p1,
        Vector2 s0, Vector2 s1, float r0, float r1, float duration, bool isWormSegment)
    {
        double start = HdArt.ClockSeconds;
        while (GodotObject.IsInstanceValid(body) && FieldFx.Alive(anchor))
        {
            float raw = duration <= 0.001f ? 1f : Math.Clamp((float)((HdArt.ClockSeconds - start) / duration), 0f, 1f);
            float t = 1f - (1f - raw) * (1f - raw);
            if (!isWormSegment) body.Position = p0.Lerp(p1, t);
            body.Scale = s0.Lerp(s1, t);
            body.Rotation = Mathf.Lerp(r0, r1, t);
            if (raw >= 1f) break;
            await HdArt.Wait(anchor, 0.000001);
        }
    }
}
