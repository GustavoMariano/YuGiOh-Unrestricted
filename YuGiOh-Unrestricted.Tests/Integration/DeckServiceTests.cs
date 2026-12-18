using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Infrastructure.Data;
using YuGiOh_Unrestricted.Infrastructure.Services.Implementations;
using YuGiOh_Unrestricted.Tests.Persistence;

namespace YuGiOh_Unrestricted.Tests.Integration;

public class DeckServiceTests
{
    [Fact]
    public async Task CreateListLookupAndRename_PersistDecksForTheCorrectUser()
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateContext();
        await db.Database.MigrateAsync(TestContext.Current.CancellationToken);
        var owner = new User { Nickname = "Owner" };
        var other = new User { Nickname = "Other" };
        db.Users.AddRange(owner, other);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var service = new DeckService(database);

        var deck = await service.CreateDeckAsync(owner.Id, "Zulu");
        await service.CreateDeckAsync(owner.Id, "Alpha");
        await service.CreateDeckAsync(other.Id, "Other deck");
        await service.RenameDeckAsync(owner.Id, deck.Id, "Beta");

        await using var verification = database.CreateContext();
        var reader = new DeckService(database);
        Assert.Collection(await reader.GetUserDecksAsync(owner.Id),
            item => Assert.Equal("Alpha", item.Name),
            item => Assert.Equal("Beta", item.Name));
        Assert.Equal(owner.Id, (await reader.GetDeckAsync(owner.Id, deck.Id))?.UserId);
        Assert.Null(await reader.GetDeckAsync(owner.Id, Guid.NewGuid()));
    }

    [Fact]
    public async Task CreateDeck_RejectsFourthDeckForTheSameUser()
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateContext();
        await db.Database.MigrateAsync(TestContext.Current.CancellationToken);
        var owner = new User { Nickname = "Owner" };
        db.Users.Add(owner);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var service = new DeckService(database);

        for (var i = 1; i <= 3; i++)
            await service.CreateDeckAsync(owner.Id, $"Deck {i}");

        await Assert.ThrowsAsync<DeckLimitReachedException>(() => service.CreateDeckAsync(owner.Id, "Fourth"));
        Assert.Equal(3, (await service.GetUserDecksAsync(owner.Id)).Count);
    }

    [Fact]
    public async Task AddAndRemoveCopies_RespectLimitAndDeleteEmptyEntry()
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateContext();
        await db.Database.MigrateAsync(TestContext.Current.CancellationToken);
        var card = new Card { Name = "Synthetic card" };
        var deck = new Deck { User = new User { Nickname = "Owner" } };
        db.AddRange(card, deck);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var service = new DeckService(database);

        for (var i = 1; i <= 3; i++)
            Assert.True(await service.AddCopyAsync(deck.UserId, deck.Id, card.Id));
        Assert.False(await service.AddCopyAsync(deck.UserId, deck.Id, card.Id));
        db.ChangeTracker.Clear();
        var savedDeck = await service.GetDeckAsync(deck.UserId, deck.Id);
        Assert.NotNull(savedDeck);
        var fullEntry = Assert.Single(savedDeck.Cards);
        Assert.Equal(card.Name, fullEntry.Card.Name);
        Assert.Equal(3, fullEntry.Count);

        await service.RemoveCopyAsync(deck.UserId, deck.Id, Guid.NewGuid());
        await service.RemoveCopyAsync(deck.UserId, deck.Id, card.Id);
        Assert.Equal(2, (await db.DeckCards.SingleAsync(TestContext.Current.CancellationToken)).Count);
        await service.RemoveCopyAsync(deck.UserId, deck.Id, card.Id);
        await service.RemoveCopyAsync(deck.UserId, deck.Id, card.Id);
        Assert.Empty(await db.DeckCards.ToListAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AddCopy_RejectsFiftyFirstCardAcrossTheDeck()
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateContext();
        await db.Database.MigrateAsync(TestContext.Current.CancellationToken);
        var deck = new Deck { User = new User { Nickname = "Owner" } };
        for (var i = 1; i <= 17; i++)
            deck.Cards.Add(new DeckCard { Count = i == 17 ? 1 : 3, Card = new Card { Name = $"Card {i}" } });
        var fiftieth = new Card { Name = "Fiftieth" };
        var excess = new Card { Name = "Excess" };
        db.AddRange(deck, fiftieth, excess);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var service = new DeckService(database);

        Assert.True(await service.AddCopyAsync(deck.UserId, deck.Id, fiftieth.Id));
        Assert.False(await service.AddCopyAsync(deck.UserId, deck.Id, excess.Id));
        Assert.Equal(50, await db.DeckCards.SumAsync(entry => entry.Count, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task MutationsRejectMissingDeck()
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateContext();
        await db.Database.MigrateAsync(TestContext.Current.CancellationToken);
        var service = new DeckService(database);
        var missing = Guid.NewGuid();

        await Assert.ThrowsAsync<DeckUnavailableException>(() => service.RenameDeckAsync(Guid.NewGuid(), missing, "Missing"));
        await Assert.ThrowsAsync<DeckUnavailableException>(() => service.AddCopyAsync(Guid.NewGuid(), missing, Guid.NewGuid()));
        await Assert.ThrowsAsync<DeckUnavailableException>(() => service.RemoveCopyAsync(Guid.NewGuid(), missing, Guid.NewGuid()));
    }

    [Fact]
    public async Task ConcurrentDeckWritesKeepExistingLimitsAndNeverLoseCopyChanges()
    {
        var stop = TestContext.Current.CancellationToken;
        await using var host = new ApplicationTests.TestHost();
        await host.MigrateAsync(stop);
        var contexts = host.Services.GetRequiredService<IDbContextFactory<GameDbContext>>();
        await using var db = await contexts.CreateDbContextAsync(stop);
        var user = new User { Nickname = "Concurrent decks" };
        var card = new Card { Name = "Synthetic concurrent card" };
        db.AddRange(user, card);
        await db.SaveChangesAsync(stop);
        var decks = new DeckService(contexts);

        var created = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(async () =>
        {
            try { return await decks.CreateDeckAsync(user.Id); }
            catch (DeckLimitReachedException) { return null; }
        }, stop)));
        var saved = await decks.GetUserDecksAsync(user.Id);
        Assert.Equal(3, created.Count(d => d is not null));
        Assert.Equal(["Deck 1", "Deck 2", "Deck 3"], saved.Select(d => d.Name));

        var deck = saved[0];
        var increments = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() => decks.AddCopyAsync(user.Id, deck.Id, card.Id), stop)));
        Assert.Equal(3, increments.Count(added => added));
        Assert.Equal(3, (await db.DeckCards.AsNoTracking().SingleAsync(stop)).Count);
        await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => Task.Run(() => decks.RemoveCopyAsync(user.Id, deck.Id, card.Id), stop)));
        Assert.Empty(await db.DeckCards.ToListAsync(stop));
    }
}
