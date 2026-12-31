using YuGiOh_Unrestricted.Core.Models;

namespace YuGiOh_Unrestricted.Core.Services;

public static class DeckRules
{
    public const int MaxCards = 50;
    public const int MaxExtraCards = 15;
    public const int MaxCopiesPerCard = 3;
    public const int MaxDecksPerUser = 3;

    public static long TotalCards(Deck deck, bool extra = false) =>
        deck.Cards.Where(entry => entry.IsExtra == extra).Sum(entry => (long)entry.Count);

    public static bool CanAddCard(Deck deck, Guid cardId, bool extra = false)
    {
        if (TotalCards(deck, extra) >= (extra ? MaxExtraCards : MaxCards)) return false;
        if (extra) return true;

        var dc = deck.Cards.FirstOrDefault(c => c.CardId == cardId && !c.IsExtra);
        return dc == null || dc.Count < MaxCopiesPerCard;
    }

    public static void AddCard(Deck deck, Guid cardId)
    {
        if (!CanAddCard(deck, cardId)) return;
        var dc = deck.Cards.FirstOrDefault(c => c.CardId == cardId && !c.IsExtra);
        if (dc == null) deck.Cards.Add(new DeckCard { CardId = cardId, Count = 1 });
        else dc.Count++;
    }

    public static void RemoveCard(Deck deck, Guid cardId)
    {
        var dc = deck.Cards.FirstOrDefault(c => c.CardId == cardId && !c.IsExtra);
        if (dc == null) return;
        dc.Count--;
        if (dc.Count <= 0) deck.Cards.Remove(dc);
    }
}
