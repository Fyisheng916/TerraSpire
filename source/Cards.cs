using BaseLib.Abstracts;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;

namespace TerraSpire;

public sealed class ReinforcedBridge : CustomCardModel
{
    public ReinforcedBridge():base(2,CardType.Skill,CardRarity.Uncommon,TargetType.AllEnemies,true,false)
    {
        TLoc.Put("cards",Id.Entry+".title","加固桥面");
        TLoc.Put("cards",Id.Entry+".description","击晕所有敌人1回合。");
    }
    public override int MaxUpgradeLevel => 0;
    public override CardPoolModel Pool => ModelDb.CardPool<EventCardPool>();
    public override Texture2D? CustomPortrait => HdArt.Texture("reinforced_bridge_card_500x380.png");
    public override HashSet<CardKeyword> CanonicalKeywords => [CardKeyword.Innate,CardKeyword.Retain,CardKeyword.Exhaust];
    protected override async Task OnPlay(PlayerChoiceContext context,CardPlay play)
    {
        foreach(var enemy in base.CombatState!.HittableEnemies.ToArray())await CreatureCmd.Stun(enemy,enemy.Monster?.NextMove.Id);
    }
    protected override void OnUpgrade(){ }
}
