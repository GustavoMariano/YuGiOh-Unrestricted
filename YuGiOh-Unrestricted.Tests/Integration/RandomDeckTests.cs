using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Core.Models.Enums;
using YuGiOh_Unrestricted.Core.Services;
using YuGiOh_Unrestricted.Infrastructure.Data;
using YuGiOh_Unrestricted.Infrastructure.Services.Implementations;
using YuGiOh_Unrestricted.Infrastructure.Services.Interfaces;

namespace YuGiOh_Unrestricted.Tests.Integration;

public class RandomDeckTests
{
    [Fact]
    public async Task GeneratesExactDistinctCompositionsAndUsesOrdinaryDeckEditingAndRuntime()
    {
        await using var duel = new DuelFixture();
        await duel.Initialize(start: false);
        var (decks, db) = Services(duel);
        await using var context = await db.CreateDbContextAsync(TestContext.Current.CancellationToken);
        context.Cards.AddRange(Catalog());
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        var owner = duel.A.UserId;
        var example = await decks.GenerateDeckAsync(owner, new(20, 5, 9, 6), "Original");
        var custom = await decks.GenerateDeckAsync(owner, new(0, 2, 0, 1));
        var generated = (await decks.GetDeckAsync(owner, example.Id))!;
        Assert.Equal(40, generated.Cards.Count);
        Assert.Equal(40, generated.Cards.Select(card => card.CardId).Distinct().Count());
        Assert.All(generated.Cards, card => Assert.Equal(1, card.Count));
        Assert.Equal(20, generated.Cards.Count(entry => entry.Card.Type == ECardType.Monster && entry.Card.Level is >= 0 and <= 4));
        Assert.Equal(5, generated.Cards.Count(entry => entry.Card.Type == ECardType.Monster && entry.Card.Level is > 4));
        Assert.Equal(9, generated.Cards.Count(entry => entry.Card.Type == ECardType.Spell));
        Assert.Equal(6, generated.Cards.Count(entry => entry.Card.Type == ECardType.Trap));
        Assert.Null(await decks.GetDeckAsync(duel.B.UserId, example.Id));
        Assert.Equal(3, custom.Cards.Select(entry => entry.CardId).Distinct().Count());
        Assert.NotEqual(example.Id, custom.Id);
        Assert.Equal(3, (await decks.GetUserDecksAsync(owner)).Count);
        await Assert.ThrowsAsync<DeckLimitReachedException>(() => decks.GenerateDeckAsync(owner, new(1, 0, 0, 0)));

        var copy = generated.Cards.First();
        Assert.True(await decks.AddCopyAsync(owner, example.Id, copy.CardId));
        await decks.RemoveCopyAsync(owner, example.Id, generated.Cards.Last().CardId);
        await decks.RenameDeckAsync(owner, example.Id, "Edited");
        var edited = (await decks.GetDeckAsync(owner, example.Id))!;
        Assert.Equal("Edited", edited.Name);
        Assert.Equal(2, edited.Cards.Single(entry => entry.CardId == copy.CardId).Count);
        Assert.Equal(40, DeckRules.TotalCards(edited));
        Assert.Equal(3, DeckRules.TotalCards((await decks.GetDeckAsync(owner, custom.Id))!));
        Assert.Equal(DuelStatus.Applied, (await duel.A.Act(new(DuelAction.SelectDeck, Reference: example.Id))).Status);
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.SelectDeck, Reference: duel.B.DeckId))).Status);
        Assert.Equal(DuelStatus.Applied, (await duel.A.Act(new(DuelAction.Ready))).Status);
        Assert.Equal(DuelStatus.Applied, (await duel.B.Act(new(DuelAction.Ready))).Status);
        await decks.RemoveCopyAsync(owner, example.Id, copy.CardId);
        var live = await duel.A.Sync();
        Assert.True(live.Started);
        Assert.Equal(40, live.Self.Deck.Length);
    }

    [Fact]
    public async Task RejectsInvalidOrUnavailableCompositionsWithoutPersistingAnyPart()
    {
        await using var duel = new DuelFixture();
        await duel.Initialize(start: false);
        var (decks, db) = Services(duel);
        await using var context = await db.CreateDbContextAsync(TestContext.Current.CancellationToken);
        context.Cards.AddRange(Catalog());
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        var owner = duel.A.UserId;
        var before = await context.DeckCards.CountAsync(TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<InvalidDeckCompositionException>(() => decks.GenerateDeckAsync(owner, new(-1, 1, 0, 0)));
        await Assert.ThrowsAsync<InvalidDeckCompositionException>(() => decks.GenerateDeckAsync(owner, new(25, 7, 12, 7)));
        var shortage = await Assert.ThrowsAsync<InsufficientDeckCardsException>(
            () => decks.GenerateDeckAsync(owner, new(20, 5, 9, 8)));
        Assert.Equal(RandomDeckCategory.Traps, shortage.Category);
        Assert.Equal(8, shortage.Requested);
        Assert.Equal(7, shortage.Available);
        var unclassified = await Assert.ThrowsAsync<InsufficientDeckCardsException>(
            () => decks.GenerateDeckAsync(owner, new(26, 0, 0, 0)));
        Assert.Equal(25, unclassified.Available);
        Assert.Equal(before, await context.DeckCards.CountAsync(TestContext.Current.CancellationToken));
        Assert.Equal(duel.A.DeckId, Assert.Single(await decks.GetUserDecksAsync(owner)).Id);
        Assert.Equal(50, (await decks.GenerateDeckAsync(owner, new(25, 7, 12, 6))).Cards.Count);
    }

    private static (IDeckService, IDbContextFactory<GameDbContext>) Services(DuelFixture duel) =>
        (duel.Host.Services.GetRequiredService<IDeckService>(), duel.Host.Services.GetRequiredService<IDbContextFactory<GameDbContext>>());

    private static IEnumerable<Card> Catalog() =>
        from category in new[] { (25, ECardType.Monster, (int?)4), (7, ECardType.Monster, (int?)5),
            (12, ECardType.Spell, (int?)null), (7, ECardType.Trap, (int?)null), (2, ECardType.Monster, (int?)null) }
        from index in Enumerable.Range(1, category.Item1)
        select new Card { Name = $"Catalog {category.Item2}/{category.Item3}/{index}", Type = category.Item2, Level = category.Item3 };
}
