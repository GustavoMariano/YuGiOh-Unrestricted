using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Core.Services;

namespace YuGiOh_Unrestricted.Tests.Unit;

public class DeckRulesTests
{
    [Fact]
    public void AddCard_StopsAfterThreeCopies()
    {
        var deck = new Deck();
        var card = Guid.NewGuid();

        for (var i = 0; i < 4; i++)
            DeckRules.AddCard(deck, card);

        var entry = Assert.Single(deck.Cards);
        Assert.Equal(card, entry.CardId);
        Assert.Equal(3, entry.Count);
        Assert.False(DeckRules.CanAddCard(deck, card));
        Assert.True(DeckRules.CanAddCard(deck, Guid.NewGuid()));
    }

    [Fact]
    public void AddCard_AllowsFiftiethCardAndRejectsAdditionalCards()
    {
        var deck = new Deck();
        for (var i = 0; i < 49; i++)
            DeckRules.AddCard(deck, Guid.NewGuid());
        var fiftieth = Guid.NewGuid();
        var excess = Guid.NewGuid();

        DeckRules.AddCard(deck, fiftieth);
        DeckRules.AddCard(deck, excess);

        Assert.Equal(50, deck.Cards.Sum(card => card.Count));
        Assert.Contains(deck.Cards, card => card.CardId == fiftieth);
        Assert.DoesNotContain(deck.Cards, card => card.CardId == excess);
        Assert.False(DeckRules.CanAddCard(deck, fiftieth));
    }

    [Fact]
    public void RemoveCard_IgnoresMissingCardAndRemovesEntryAtZero()
    {
        var deck = new Deck();
        var card = Guid.NewGuid();
        DeckRules.AddCard(deck, card);
        DeckRules.AddCard(deck, card);

        DeckRules.RemoveCard(deck, Guid.NewGuid());
        Assert.Equal(2, Assert.Single(deck.Cards).Count);
        DeckRules.RemoveCard(deck, card);
        Assert.Equal(1, Assert.Single(deck.Cards).Count);
        DeckRules.RemoveCard(deck, card);
        DeckRules.RemoveCard(deck, card);
        Assert.Empty(deck.Cards);
    }
}
