using BaseLib.Abstracts;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;

namespace TerraSpire;

public abstract class WorldEvilChoiceCard : CustomCardModel
{
    private readonly string _art;
    protected WorldEvilChoiceCard(string title, string description, bool isCorruption) :
        base(0, CardType.Skill, CardRarity.Status, TargetType.Self, false, false)
    {
        _art = isCorruption ? "wall_corruption_flame" : "wall_crimson_ichor";
        TLoc.Put("cards", Id.Entry + ".title", title);
        TLoc.Put("cards", Id.Entry + ".description", description);
    }

    public override CardPoolModel Pool => ModelDb.CardPool<EventCardPool>();
    public override HashSet<CardKeyword> CanonicalKeywords => [];
    protected override void OnUpgrade() { }

    protected abstract bool Corruption { get; }
    internal bool IsCorruption => Corruption;
    public override Texture2D? CustomPortrait =>
        HdArt.Texture(FieldArt.Resolve($"cards/{_art}_card_500x380.png", "brain_icon.png"));
    internal Texture2D LargePortrait =>
        HdArt.Texture(FieldArt.Resolve($"cards/{_art}_card_1000x760.png", "brain_icon.png"));

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (Owner?.Creature is not { } player) return;
        var wall = CombatState?.Enemies.Where(x => x.IsAlive)
            .Select(x => x.Monster).OfType<WallOfFlesh>().FirstOrDefault();
        if (wall == null) return;
        await wall.SelectWorldEvil(context, player, Corruption);
    }
}

public sealed class CorruptionChoice : WorldEvilChoiceCard
{
    public CorruptionChoice() : base("诅咒焰", "每打出一张牌受到1点伤害。你造成的攻击伤害提高25%，持续2回合。", true) { }
    protected override bool Corruption => true;
}

public sealed class CrimsonChoice : WorldEvilChoiceCard
{
    public CrimsonChoice() : base("灵液雨", "从卡牌获得的格挡减少1点。敌人造成的攻击伤害降低25%，持续2回合。", false) { }
    protected override bool Corruption => false;
}
