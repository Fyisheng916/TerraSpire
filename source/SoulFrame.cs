using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Afflictions;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace TerraSpire;

internal enum CardOverlayKind
{
    None,
    SoulLinkActive,
    SoulLinkLocked,
    HexCurse
}

// Unified zero-offset card overlay manager for TerraSpire's card afflictions:
// - DarkCaster LinkedCards (active violet chains + padlock / tightened burning crimson chains)
// - DemonEye & DemonScythe LocalHex (cursed crimson-magenta border + glowing Demon Eye seal)
// Mounts directly inside NCard.OverlayContainer aligned to %Frame so fan rotation, hover scale,
// drag movement, and Z-layering match vanilla STS2 Void Knight's Bound overlay with 0px drift.
internal static class CardOverlaySystem
{
    internal const string NodeName = "TerraCardOverlay";
    private static readonly Texture2D?[] Textures = new Texture2D?[4];
    private static readonly Dictionary<CardModel, (Hexed mark, NCombatRoom? room)> HexMarks = new();
    private static readonly Dictionary<CardModel, double> StateChangedAt = new();
    private static readonly Dictionary<CardModel, WeakReference<NCard>> TrackedNodes = new();

    internal static Texture2D LoadOverlayTexture(CardOverlayKind kind)
    {
        int idx = (int)kind;
        if (Textures[idx] is { } cached && GodotObject.IsInstanceValid(cached)) return cached;
        string file = kind switch
        {
            CardOverlayKind.SoulLinkActive => "soul_link_active.png",
            CardOverlayKind.SoulLinkLocked => "soul_link_locked.png",
            CardOverlayKind.HexCurse => "hex_curse_overlay.png",
            _ => "soul_link_active.png"
        };
        string full = Path.Combine(Entry.Directory, "assets", "cards", file);
        using var img = Image.LoadFromFile(full);
        if (img == null || img.IsEmpty())
            throw new FileNotFoundException("TerraSpire card overlay missing: " + full);
        img.GenerateMipmaps();
        return Textures[idx] = ImageTexture.CreateFromImage(img);
    }

    internal static void RegisterHex(CardModel card, Hexed mark)
    {
        HdArt.EnsureHooked();
        HexMarks[card] = (mark, NCombatRoom.Instance);
        StateChangedAt[card] = HdArt.ClockSeconds;
        SyncCardModel(card);
    }

    internal static void UnregisterHex(CardModel card)
    {
        HexMarks.Remove(card);
        StateChangedAt.Remove(card);
        DetachCard(card);
    }

    internal static void DetachCard(CardModel card)
    {
        StateChangedAt.Remove(card);
        if (TrackedNodes.TryGetValue(card, out var wr))
        {
            TrackedNodes.Remove(card);
            if (wr.TryGetTarget(out var tracked) && GodotObject.IsInstanceValid(tracked))
                RemoveOverlayFromNode(tracked);
        }
        if (NCard.FindOnTable(card) is { } live && GodotObject.IsInstanceValid(live))
            RemoveOverlayFromNode(live);
    }

    internal static void RemoveOverlayFromNode(NCard node)
    {
        if (!GodotObject.IsInstanceValid(node) || node.OverlayContainer is not Control overlay ||
            !GodotObject.IsInstanceValid(overlay))
            return;
        var existing = overlay.GetNodeOrNull<TextureRect>(NodeName);
        if (existing != null && GodotObject.IsInstanceValid(existing))
        {
            overlay.RemoveChild(existing);
            existing.QueueFree();
        }
    }

    internal static void MarkStateChanged(CardModel card)
    {
        HdArt.EnsureHooked();
        StateChangedAt[card] = HdArt.ClockSeconds;
        SyncCardModel(card);
    }

    internal static CardOverlayKind ResolveKind(CardModel? card)
    {
        if (card == null) return CardOverlayKind.None;
        // Soul link takes priority if both somehow occur on the same card
        var soul = BorderPair.ResolveKind(card);
        if (soul != CardOverlayKind.None) return soul;
        if (HexMarks.TryGetValue(card, out var entry))
        {
            if (card.Affliction == entry.mark && card.Pile?.Type == PileType.Hand)
                return CardOverlayKind.HexCurse;
        }
        return CardOverlayKind.None;
    }

    internal static void SyncCardModel(CardModel card)
    {
        if (NCard.FindOnTable(card) is { } node && FieldFx.Alive(node))
            SyncNode(node);
    }

    internal static void SyncNode(NCard node)
    {
        if (!FieldFx.Alive(node)) return;
        if (node.OverlayContainer is not Control overlay) return;

        var card = node.Model;
        var kind = ResolveKind(card);
        var existing = overlay.GetNodeOrNull<TextureRect>(NodeName);

        if (kind == CardOverlayKind.None)
        {
            if (existing != null && GodotObject.IsInstanceValid(existing))
            {
                overlay.RemoveChild(existing);
                existing.QueueFree();
            }
            return;
        }

        if (existing == null || !GodotObject.IsInstanceValid(existing) || existing.IsQueuedForDeletion())
        {
            existing = new TextureRect
            {
                Name = NodeName,
                MouseFilter = Control.MouseFilterEnum.Ignore,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.Scale,
                TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps,
                ZIndex = 0
            };
            overlay.AddChild(existing);
        }
        TrackedNodes[card!] = new WeakReference<NCard>(node);

        var tex = LoadOverlayTexture(kind);
        if (existing.Texture != tex)
            existing.Texture = tex;

        AlignToCardFrame(node, overlay, existing);
        UpdateModulate(existing, card!, kind);
        existing.Visible = true;
    }

    internal static void AlignToCardFrame(NCard node, Control overlay, TextureRect target)
    {
        // Compute exact local bounding box of %Frame (or fallback to NCard.defaultSize centered)
        // in overlay's local coordinate space, accounting for any scale/pivot/offset difference.
        var frame = node.GetNodeOrNull<Control>("%Frame");
        if (frame != null && FieldFx.Alive(frame) && FieldFx.Alive(overlay))
        {
            if (frame.GetParent() == overlay.GetParent())
            {
                Vector2 scaledSize = frame.Size * frame.Scale;
                Vector2 topLeft = frame.Position + frame.PivotOffset * (Vector2.One - frame.Scale) - overlay.Position;
                if (overlay.Scale.X != 0 && overlay.Scale.Y != 0)
                {
                    topLeft /= overlay.Scale;
                    scaledSize /= overlay.Scale;
                }
                target.Position = topLeft;
                target.Size = scaledSize;
                return;
            }
            // Different parent hierarchy: use global affine inverse (valid whenever inside tree)
            var inv = overlay.GetGlobalTransform().AffineInverse();
            var xf = frame.GetGlobalTransform();
            Vector2 p0 = inv * (xf * Vector2.Zero);
            Vector2 p1 = inv * (xf * frame.Size);
            Vector2 min = new(Mathf.Min(p0.X, p1.X), Mathf.Min(p0.Y, p1.Y));
            Vector2 max = new(Mathf.Max(p0.X, p1.X), Mathf.Max(p0.Y, p1.Y));
            if (max.X - min.X > 10f && max.Y - min.Y > 10f)
            {
                target.Position = min;
                target.Size = max - min;
                return;
            }
        }
        // Fallback: center NCard.defaultSize inside overlay
        Vector2 defSize = NCard.defaultSize;
        if (overlay.Size.X > 100f && overlay.Size.Y > 100f)
        {
            target.Position = Vector2.Zero;
            target.Size = overlay.Size;
        }
        else
        {
            target.Position = -defSize * 0.5f;
            target.Size = defSize;
        }
    }

    private static void UpdateModulate(TextureRect rect, CardModel card, CardOverlayKind kind)
    {
        double now = HdArt.ClockSeconds;
        double changed = StateChangedAt.TryGetValue(card, out var t0) ? t0 : now - 1.0;
        float fade = Mathf.Clamp((float)((now - changed) / 0.22), 0f, 1f);
        float alpha = Mathf.SmoothStep(0f, 1f, fade);

        if (kind == CardOverlayKind.SoulLinkLocked)
        {
            float pulse = 0.90f + 0.10f * Mathf.Sin((float)(now * 5.2));
            rect.SelfModulate = new Color(1f, 0.95f + 0.05f * pulse, 0.95f + 0.05f * pulse, alpha * pulse);
        }
        else if (kind == CardOverlayKind.HexCurse)
        {
            float pulse = 0.88f + 0.12f * Mathf.Sin((float)(now * 3.8));
            rect.SelfModulate = new Color(1f, 1f, 1f, alpha * pulse);
        }
        else
        {
            float pulse = 0.93f + 0.07f * Mathf.Sin((float)(now * 3.2));
            rect.SelfModulate = new Color(1f, 1f, 1f, alpha * pulse);
        }
    }

    internal static void Tick()
    {
        var room = NCombatRoom.Instance;
        if (HexMarks.Count > 0)
        {
            List<CardModel>? stale = null;
            foreach (var kv in HexMarks)
            {
                var card = kv.Key;
                var (mark, ownerRoom) = kv.Value;
                if (!FieldFx.Alive(room) || room != ownerRoom || card.Affliction != mark)
                {
                    (stale ??= []).Add(card);
                    continue;
                }
                SyncCardModel(card);
            }
            if (stale != null)
            {
                foreach (var c in stale) UnregisterHex(c);
            }
        }
        BorderPair.TickPairs();
    }
}

[HarmonyPatch(typeof(NCard), "ReloadOverlay")]
internal static class TerraCardOverlayPatch
{
    private static void Postfix(NCard __instance)
    {
        CardOverlaySystem.SyncNode(__instance);
    }
}

[HarmonyPatch(typeof(NCard), nameof(NCard.OnFreedToPool))]
internal static class TerraCardPoolCleanupPatch
{
    private static void Prefix(NCard __instance)
    {
        CardOverlaySystem.RemoveOverlayFromNode(__instance);
    }
}

internal sealed class BorderPair(CardModel first, CardModel second)
{
    private static readonly List<BorderPair> Active = [];
    internal readonly CardModel First = first, Second = second;
    private NCombatRoom? _room;
    private CardModel? _costly;

    internal void Show()
    {
        _room = NCombatRoom.Instance;
        if (!FieldFx.Alive(_room)) return;
        if (!Active.Contains(this)) Active.Add(this);
        CardOverlaySystem.MarkStateChanged(First);
        CardOverlaySystem.MarkStateChanged(Second);
    }

    internal void Tighten(CardModel costly)
    {
        _costly = costly;
        CardOverlaySystem.MarkStateChanged(First);
        CardOverlaySystem.MarkStateChanged(Second);
    }

    internal void End()
    {
        Active.Remove(this);
        _costly = null;
        _room = null;
        CardOverlaySystem.DetachCard(First);
        CardOverlaySystem.DetachCard(Second);
    }

    internal static CardOverlayKind ResolveKind(CardModel card)
    {
        for (int i = Active.Count - 1; i >= 0; i--)
        {
            var pair = Active[i];
            if (card != pair.First && card != pair.Second) continue;
            if (card.Pile?.Type != PileType.Hand) return CardOverlayKind.None;
            if (pair._costly == null) return CardOverlayKind.SoulLinkActive;
            return pair._costly == card ? CardOverlayKind.SoulLinkLocked : CardOverlayKind.None;
        }
        return CardOverlayKind.None;
    }

    internal static void Tick() => CardOverlaySystem.Tick();

    internal static void TickPairs()
    {
        var room = NCombatRoom.Instance;
        for (int i = Active.Count - 1; i >= 0; i--)
        {
            var pair = Active[i];
            if (!FieldFx.Alive(pair._room) || pair._room != room)
                pair.End();
            else
            {
                CardOverlaySystem.SyncCardModel(pair.First);
                CardOverlaySystem.SyncCardModel(pair.Second);
            }
        }
    }
}
