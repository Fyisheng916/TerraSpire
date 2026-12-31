using System.Runtime.CompilerServices;
using Godot;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace TerraSpire;

// One fixed input/UI anchor per worm. Only its painted segments follow the wave.
internal static class WormMotion
{
    private sealed class Spine
    {
        internal int? GridSlot;
        internal bool Paired;
        internal double SpreadUntil;
        internal Control? BarBounds;
        internal AnimatedSprite2D? Tail;
        internal readonly List<AnimatedSprite2D> Body = [];
        internal readonly Vector2[] Trail = new Vector2[EaterSegment.MaxLength];
    }
    private sealed class Offset { internal Vector2 Value; }
    private static readonly ConditionalWeakTable<NCreature, Spine> Spines = new();
    private static readonly ConditionalWeakTable<Node2D, Offset> Offsets = new();
    private static readonly List<WeakReference<NCreature>> Nodes = [];
    private static double _time;

    internal static void Register(IEnumerable<NCreature> nodes)
    {
        Nodes.Clear();
        bool existing = false;
        foreach (var node in nodes)
        {
            existing |= Spines.TryGetValue(node, out _);
            Nodes.Add(new(node));
        }
        if (!existing) _time = 0;
        Pose(0);
    }
    internal static void Add(NCreature node)
    {
        // AddCreature runs before Register when the next room opens. The
        // previous room can still have four live nodes waiting to be freed.
        var combat = node.Entity.CombatState;
        Nodes.RemoveAll(w => !w.TryGetTarget(out var other) || !GodotObject.IsInstanceValid(other)
            || !ReferenceEquals(other.Entity.CombatState, combat) || other.IsQueuedForDeletion());
        if (Nodes.Count == 0) _time = 0;
        if (!Nodes.Any(w => w.TryGetTarget(out var current) && current == node)) Nodes.Add(new(node));
        Pose(0);
    }

    internal static void SetBodyOffset(Node2D body, Vector2 offset) => Offsets.GetOrCreateValue(body).Value = offset;
    internal static void ClearBodyOffset(Node2D body) => Offsets.Remove(body);
    internal static Vector2 Mouth(NCreature node) => HdArt.Sprite(node.Visuals) is { } head
        ? head.ToGlobal(new Vector2(-152, -5)) : FieldFx.Center(node);

    internal static void Tick(double dt)
    {
        if (Nodes.Count == 0) return;
        _time += dt;
        Pose((float)dt);
    }

    // The first two heads own the top and bottom rows respectively. The
    // third goes to the right of the head that split, in either row.
    internal static int InitialCell(int index, int splitRow) => index switch
    {
        2 => 2 * splitRow + 1,
        3 => 2 * (1 - splitRow) + 1,
        _ => 2 * index
    };

    // Virtual combat coordinates. Fit the actual 512px animation canvases,
    // including the extra reach of the bite, in the enemy half of the room.
    internal static (Vector2 center, float scale) Slot(int count, int index, int length, int players = 1, int splitRow = 0)
    {
        if (count == 3)
        {
            // Keep the untouched row at its two-worm size and anchor.
            if (index == 1 - splitRow) count = 2;
            else
            {
                count = EaterSegment.MaxWorms;
                index = InitialCell(index, splitRow);
            }
        }
        bool columns = count == EaterSegment.MaxWorms;
        float x = columns ? (index % 2 == 0 ? 224f : 634f) : 430f;
        float y = count == 1 ? 45f : index < (count == 2 ? 1 : 2) ? -220f : 118f;
        float width = columns ? 374f : count == 1 ? 798f : 730f;
        // With multiple players, the top-left team panel can extend past
        // the middle of the board. Keep both intent icons clear of its HP bars.
        if (columns && players > 1)
        {
            bool left = index % 2 == 0;
            x = players == 2 ? (left ? 317f : 688f) : (left ? 386f : 710f);
            width = players == 2 ? 343f : 296f;
        }
        else if (players >= 3 && count == 2 && index == 0)
        {
            x = 555f;
            width = 580f;
        }
        float limit = columns ? .34f : count == 1 ? .54f : .425f;
        return (new Vector2(x, y), Math.Min(limit, width / (512f + 258f * (length - 1))));
    }

    // Slot already limits the worm to its own lane, including in co-op.
    // Inset the bar on both ends without shrinking the target or scaling text.
    internal static float BarWidth(float bodyWidth) => Math.Max(216f, 2f * MathF.Round(bodyWidth * .45f));

    private static void FitBar(NCreature node, Spine spine, float bodyWidth)
    {
        // NHealthBar adds 12 px at either end of the supplied bounds.
        const float padding = 12f;
        float barWidth = BarWidth(bodyWidth);
        float width = barWidth - 2 * padding;
        if (spine.BarBounds?.Size.X == width) return;
        if (node.GetNodeOrNull<NCreatureStateDisplay>("%HealthBar") is not { } display) return;
        if (spine.BarBounds == null)
        {
            spine.BarBounds = new Control { Name = "WormBarBounds", Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
            node.AddChild(spine.BarBounds);
        }
        spine.BarBounds.Size = new(width, 146);
        spine.BarBounds.Position = new(-width / 2, -150);
        // Use native layout for HP, block and powers. Only run on size
        // changes so ordinary damage tweens and the idle wave stay independent.
        display.SetCreatureBounds(spine.BarBounds);
        // The game's hover control otherwise stays at its original scene width.
        if (display.GetNodeOrNull<Control>("%HpBarHitbox") is { } hover)
        {
            hover.Size = new(barWidth, hover.Size.Y);
            hover.GlobalPosition = new(spine.BarBounds.GlobalPosition.X - padding, hover.GlobalPosition.Y);
        }
    }

    private static void Pose(float dt)
    {
        Nodes.RemoveAll(w => !w.TryGetTarget(out var n) || !GodotObject.IsInstanceValid(n)
            || !n.Entity.IsAlive || n.Entity.Monster is not EaterSegment);
        var active = Nodes.Select(w => w.TryGetTarget(out var n) ? n : null)
            .OfType<NCreature>().Where(n => GodotObject.IsInstanceValid(n.Visuals))
            .Select(n => (Node: n, Worm: (EaterSegment)n.Entity.Monster!, Spine: Spines.GetOrCreateValue(n)))
            .OrderBy(x => x.Worm.PositionIndex).ToArray();

        // After the first full grid, never compact the survivors. Prefer a
        // vacant cell next to the parent, then any vacancy on the other row.
        if (active.Length > EaterSegment.MaxWorms) return;
        if (active.Any(x => x.Spine.GridSlot.HasValue))
        {
            foreach (var (_, worm, spine) in active)
            {
                if (spine.GridSlot.HasValue) continue;
                int? parent = active.FirstOrDefault(x => x.Worm.PositionIndex == worm.SplitParentIndex).Spine?.GridSlot;
                int adjacent = parent.HasValue ? parent.Value ^ 1 : 0;
                bool Free(int slot) => !active.Any(x => x.Spine.GridSlot == slot);
                spine.GridSlot = Free(adjacent) ? adjacent : Enumerable.Range(0, EaterSegment.MaxWorms).First(Free);
            }
        }
        int splitRow = active.Length >= 3 && active[2].Worm.SplitParentIndex == active[1].Worm.PositionIndex ? 1 : 0;
        for (int i = 0; i < active.Length; i++)
        {
            var (node, worm, spine) = active[i];
            if (active.Length == EaterSegment.MaxWorms) spine.GridSlot ??= InitialCell(i, splitRow);
            int layout = spine.GridSlot.HasValue ? EaterSegment.MaxWorms : active.Length;
            int length = worm.Length;
            var (center, scale) = Slot(layout, spine.GridSlot ?? i, length, node.Entity.CombatState?.Players.Count ?? 1, splitRow);
            node.Position = center + new Vector2(0, 77);
            var visuals = node.Visuals;
            if (HdArt.Sprite(visuals) is not { } head || visuals.GetNodeOrNull<Node2D>("%Visuals") is not { } body) continue;
            if (!HdArt.IsHd(visuals)) { Art.TiltWorm(visuals, 0); continue; }
            if (spine.Tail == null)
            {
                spine.Tail = HdArt.WormPart(true, 0);
                body.AddChild(spine.Tail);
                body.MoveChild(spine.Tail, 0);
            }
            while (spine.Body.Count < length - 2)
            {
                var part = HdArt.WormPart(false, spine.Body.Count + 1);
                spine.Body.Add(part);
                body.AddChild(part);
                body.MoveChild(part, 1);
            }
            for (int j = 0; j < spine.Body.Count; j++) spine.Body[j].Visible = j < length - 2;

            // Use the whole resting silhouette, independent of animation frame.
            float halfWidth = Math.Max(115, (218f + 129f * (length - 1)) * scale);
            var bounds = visuals.GetNode<Control>("%Bounds");
            if (Math.Abs(bounds.Size.X - halfWidth * 2) > .5f)
            {
                bounds.Size = new(halfWidth * 2, 146);
                bounds.Position = new(-halfWidth, -150);
            }
            // NCreature copies Bounds into its own Control when the node is
            // ready. Keep that input rect in sync through splits and growth.
            if (node.IsNodeReady() && node.Hitbox is { } hitbox)
            {
                var size = bounds.Size * visuals.Scale.Abs();
                if (!hitbox.Size.IsEqualApprox(size)) hitbox.Size = size;
                if (!hitbox.GlobalPosition.IsEqualApprox(bounds.GlobalPosition))
                    hitbox.GlobalPosition = bounds.GlobalPosition;
                FitBar(node, spine, bounds.Size.X);
            }
            float phase = (float)(_time * Mathf.Tau / 2.35) + worm.PositionIndex * 1.43f;
            float pitch = 258f * scale;
            float wave = 51f * scale;
            // Open the two halves horizontally inside their own hitboxes.
            // Neither the other row nor a surviving grid occupant moves.
            bool paired = spine.GridSlot.HasValue || (layout == 3 && i != 1 - splitRow);
            const double spreadTime = .36;
            if (paired && !spine.Paired) spine.SpreadUntil = _time + spreadTime;
            spine.Paired = paired;
            float spread = 0;
            if (paired && _time < spine.SpreadUntil)
            {
                int cell = spine.GridSlot ?? InitialCell(i, splitRow);
                float t = (float)((spine.SpreadUntil - _time) / spreadTime);
                spread = (cell % 2 == 0 ? 1 : -1) * Math.Min(64f, 185f * scale) * t * t;
            }
            var impulse = Offsets.TryGetValue(body, out var offset) ? offset.Value : Vector2.Zero;
            spine.Trail[0] = impulse * Math.Min(1f, scale / .40f);
            for (int j = 0; j < length; j++)
            {
                var sprite = j == 0 ? head : j == length - 1 ? spine.Tail : spine.Body[j - 1];
                if (j > 0) spine.Trail[j] = spine.Trail[j].Lerp(spine.Trail[j - 1], Math.Min(.92f, dt * 38f));
                float angle = phase - j * 1.03f;
                sprite.Position = new Vector2((j - (length - 1) * .5f) * pitch + spread, -77 + wave * Mathf.Sin(angle)) + spine.Trail[j];
                sprite.Scale = Vector2.One * scale;
                sprite.Rotation = -.195f * Mathf.Cos(angle);
            }
        }
    }
}
