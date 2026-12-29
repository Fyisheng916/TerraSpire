using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Enchantments;

namespace TerraSpire;

public static class EnchantmentService
{
    public sealed record Offer(string Name,Type Type,int Amount,int Value,int Weight)
    {
        public int Refund=>(int)Math.Floor(Value*.6m);
        public EnchantmentModel Create()=>((EnchantmentModel)ModelDb.GetById<EnchantmentModel>(ModelDb.GetId(Type))).ToMutable();
    }
    public static readonly Offer[] Offers=
    [
        new("活力+8",typeof(Vigorous),8,24,18),new("锋利+3",typeof(Sharp),3,36,14),
        new("灵巧+4",typeof(Nimble),4,32,10),new("伶俐+4",typeof(Adroit),4,32,10),
        new("迅速+1",typeof(Swift),1,40,10),new("稳定",typeof(Steady),1,36,10),
        new("墨影",typeof(Inky),1,44,6),new("动量+2",typeof(Momentum),2,40,8),
        new("播种+1",typeof(Sown),1,56,8),new("华彩",typeof(Glam),1,76,6)
    ];
    public static bool Supported(CardModel card) => card.Enchantment==null || Offers.Any(x=>x.Type==card.Enchantment.GetType());
    public static int Value(CardModel card)
    {
        if(card.Enchantment==null)return 0;
        var offer=Offers.FirstOrDefault(x=>x.Type==card.Enchantment.GetType());
        if(offer==null)return 0;
        var ratio=offer.Type==typeof(Vigorous)||offer.Type==typeof(Sharp)||offer.Type==typeof(Nimble)||
            offer.Type==typeof(Adroit)||offer.Type==typeof(Swift)||offer.Type==typeof(Momentum)||offer.Type==typeof(Sown)
            ? Math.Max(0,card.Enchantment.Amount)/(decimal)offer.Amount : 1m;
        return (int)Math.Floor(offer.Value*ratio);
    }
    public static int Refund(CardModel card)=>(int)Math.Floor(Value(card)*.6m);
    public static int ReforgeCredit(CardModel card)=>(int)Math.Floor(Value(card)*.75m);
    public static int Cost(CardModel card,Offer outcome)=>Math.Max(8,outcome.Value-ReforgeCredit(card));
    public static CardModel CleanPreview(CardModel original)
    {
        var save=original.ToSerializable();
        save.Enchantment=null;
        var replacement=CardModel.FromSerializable(save);
        if(original.Owner!=null)replacement.GiveToAnotherPlayer(original.Owner);
        return replacement;
    }
    public static List<Offer> Eligible(CardModel original)
    {
        if(!Supported(original))return [];
        var card=CleanPreview(original);
        var all=Offers.Where(x=>
        {
            if(!x.Create().CanEnchant(card))return false;
            if(x.Type==typeof(Steady)&&card.Keywords.Contains(CardKeyword.Retain))return false;
            if(x.Type==typeof(Inky)&&card.TargetType is not(TargetType.AnyEnemy or TargetType.AllEnemies))return false;
            return true;
        }).ToList();
        if(original.Enchantment!=null)
        {
            var curType=original.Enchantment.GetType();
            var filtered=all.Where(x=>x.Type!=curType).ToList();
            if(filtered.Count>0)return filtered;
        }
        return all;
    }
    public static int MaximumNetFee(CardModel card) => Eligible(card).Select(x=>Cost(card,x)).DefaultIfEmpty(0).Max();
    public static CardModel Replace(CardModel original,Offer? offer)
    {
        var player=original.Owner;
        var clean=CleanPreview(original);
        if(offer!=null && CardCmd.Enchant(offer.Create(),clean,offer.Amount)==null)throw new InvalidOperationException(TLoc.Localize("附魔不适用于这张牌。"));
        var deck=original.Pile??throw new InvalidOperationException(TLoc.Localize("原卡不在牌组中。"));
        int index=deck.Cards.ToList().IndexOf(original);
        if(index<0)throw new InvalidOperationException(TLoc.Localize("找不到原卡。"));
        clean.GiveToAnotherPlayer(null!);
        player.RunState.AddCard(clean,player);
        original.RemoveFromCurrentPile();
        player.RunState.RemoveCard(original);
        deck.AddInternal(clean,index);
        deck.InvokeCardAddFinished();
        return clean;
    }
}
