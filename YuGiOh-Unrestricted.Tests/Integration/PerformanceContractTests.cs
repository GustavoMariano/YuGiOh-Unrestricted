using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Core.Models.Enums;
using YuGiOh_Unrestricted.Infrastructure.Services.Implementations;
using YuGiOh_Unrestricted.Pages;
using YuGiOh_Unrestricted.Tests.Persistence;

namespace YuGiOh_Unrestricted.Tests.Integration;

public class PerformanceContractTests
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SearchPagesKeepTheFiltersAndHaveStableBoundariesForIdenticalNames()
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateContext();
        await db.Database.MigrateAsync(Stop);
        var matching = Enumerable.Range(1, 107).Select(i => new Card
        {
            CardId = 100 + i, Name = "Synthetic duplicate name", Type = ECardType.Spell, Description = "Full detail only"
        }).ToArray();
        db.Cards.AddRange(matching);
        db.Cards.Add(new Card { CardId = 1, Name = "Synthetic duplicate name", Type = ECardType.Trap });
        db.Cards.Add(new Card { CardId = 2, Name = "Different", Type = ECardType.Spell });
        await db.SaveChangesAsync(Stop);
        var service = new CardService(database);
        var first = await service.SearchPageAsync(ECardType.Spell, "duplicate", 0, Stop);
        var middle = await service.SearchPageAsync(ECardType.Spell, "duplicate", 50, Stop);
        var last = await service.SearchPageAsync(ECardType.Spell, "duplicate", 100, Stop);
        Assert.Equal(50, first.Items.Length);
        Assert.Equal(50, middle.Items.Length);
        Assert.Equal(7, last.Items.Length);
        Assert.True(first.HasMore && middle.HasMore);
        Assert.False(last.HasMore);
        var ids = first.Items.Concat(middle.Items).Concat(last.Items).Select(item => item.Id).ToArray();
        Assert.Equal(matching.Select(card => card.Id).Order(), ids.Order());
        Assert.Equal(first.Items, (await service.SearchPageAsync(ECardType.Spell, "duplicate", 0, Stop)).Items);
        Assert.Equal("Full detail only", (await service.GetCardAsync(ids[0]))?.Description);
        Assert.Empty((await service.SearchPageAsync(ECardType.Spell, "duplicate", 150, Stop)).Items);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.SearchPageAsync(null, null, -1, Stop));
    }

    [Fact]
    public async Task ImportRollsBackEarlierChunksAndKeepsTheFirstDuplicateAcrossChunkBoundaries()
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateContext();
        await db.Database.MigrateAsync(Stop);
        var service = new CardService(database);
        await service.ImportAsync([new Card { CardId = 1000, Name = "Original" }]);
        var rows = Enumerable.Range(1, 130).Select(id => new Card { CardId = id, Name = $"Synthetic {id}" }).ToArray();
        rows[0].Type = ECardType.Spell;
        rows[0].Attack = 42;
        rows[0].Description = "Synthetic \"quoted\"\u0000text 🎲";
        rows[0].ImageUrl = "data:image/gif;base64,synthetic";
        rows[^1].Type = (ECardType)55;
        await Assert.ThrowsAsync<SqliteException>(() => service.ImportAsync(rows));
        Assert.Equal(1000, (await db.Cards.AsNoTracking().SingleAsync(Stop)).CardId);

        rows[^1].Type = ECardType.Trap;
        rows[^1].CardId = 1;
        rows[^1].Name = "Later duplicate";
        Assert.Equal(129, await service.ImportAsync(rows));
        rows[^1].Id = Guid.NewGuid();
        Assert.Equal(0, await service.ImportAsync([rows[^1]]));
        var original = await service.GetCardAsync(rows[0].Id);
        Assert.NotNull(original);
        Assert.Equal("Synthetic 1", original.Name);
        Assert.Equal(rows[0].Type, original.Type);
        Assert.Equal(rows[0].Attack, original.Attack);
        Assert.Null(original.Defense);
        Assert.Equal(rows[0].Description, original.Description);
        Assert.Equal(rows[0].ImageUrl, original.ImageUrl);
    }

    [Fact]
    public async Task DeckSummaryIsScopedAndUsesTheFullWidthOfTheStoredCounts()
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateContext();
        await db.Database.MigrateAsync(Stop);
        var owner = new User { Nickname = "Summary owner" };
        var other = new User { Nickname = "Summary other" };
        var empty = new Deck { User = owner, Name = "A empty" };
        var deck = new Deck { User = owner, Name = "Z imported", Cards =
            [new() { Card = new Card { CardId = 1 }, Count = int.MaxValue }, new() { Card = new Card { CardId = 2 }, Count = int.MaxValue }] };
        db.Decks.AddRange(deck, empty, new Deck { User = other, Name = "Private other deck" });
        await db.SaveChangesAsync(Stop);
        var summaries = await new DeckService(database).ListSummariesAsync(owner.Id, Stop);
        Assert.Collection(summaries, item => { Assert.Equal(empty.Id, item.Id); Assert.Equal(0, item.CardCount); },
            item => { Assert.Equal(deck.Id, item.Id); Assert.Equal(2L * int.MaxValue, item.CardCount); });
    }

    [Fact]
    public async Task PushedHistoryRecoversAGapWithoutDuplicatingEntriesOrDisclosingHiddenCards()
    {
        await using var duel = new DuelFixture();
        await duel.Initialize(outsider: true);
        var initial = await duel.A.Sync();
        for (var i = 0; i < 40; i++)
        {
            var result = await duel.A.Send(new(DuelAction.Coin, initial.NextSequence + i));
            Assert.Equal(DuelStatus.Applied, result.Status);
        }

        var expectedThrough = initial.Log.Length + 40;
        var update = await duel.B.WaitForView(view => view.LogThrough == expectedThrough);
        Assert.Equal(24, update.Log.Length);
        Assert.All(update.Opponent!.Deck, card => Assert.Null(card.Details));
        var history = new DuelLogBuffer();
        history.Observe(update.LogThrough, update.Log);
        Assert.True(history.HasGap);
        Assert.Empty(history.Entries);
        var range = await duel.B.Connection.InvokeAsync<DuelLogRange>("ReadLog", (long)history.Cursor, Stop);
        Assert.Equal(duel.Code, range.Code);
        Assert.Equal(update.Generation, range.Generation);
        history.Observe(range.Through, range.Entries);
        history.Observe(update.LogThrough, update.Log);
        Assert.False(history.HasGap);
        Assert.Equal((await duel.B.Sync()).Log, history.Entries);
        Assert.Equal(Enumerable.Range(1, expectedThrough).Select(i => (long)i), history.Entries.Select(item => item.Number));

        await Assert.ThrowsAsync<HubException>(() => duel.B.Connection.InvokeAsync<DuelLogRange>("ReadLog", -1L, Stop));
        await Assert.ThrowsAsync<HubException>(() => duel.Outsider.Connection.InvokeAsync<DuelLogRange>("ReadLog", 0L, Stop));
        var connection = await duel.Reconnect(duel.B);
        var restored = await connection.Sync();
        Assert.Equal(history.Entries, restored.Log);
        Assert.Equal(restored.Log.Length, restored.LogThrough);
    }
}
