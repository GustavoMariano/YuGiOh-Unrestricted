using Microsoft.EntityFrameworkCore;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Core.Models.Enums;
using YuGiOh_Unrestricted.Infrastructure.Services.Implementations;
using YuGiOh_Unrestricted.Infrastructure.Services.Interfaces;
using YuGiOh_Unrestricted.Tests.Persistence;

namespace YuGiOh_Unrestricted.Tests.Integration;

public class CardServiceTests
{
    [Fact]
    public async Task NumericFiltersAndOrderingPrecedePaginationAndDistinguishUndefinedValues()
    {
        var stop = TestContext.Current.CancellationToken;
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateContext();
        await db.Database.MigrateAsync(stop);
        var boundaries = new[] { 0, 500, 1000, 1500, 2000, 2500, 3000, 4000 };
        db.Cards.AddRange(boundaries.Select((atk, i) =>
            new Card { Name = $"Sample {i}", Level = 2, Attack = atk, Defense = 4000 - atk }));
        db.Cards.AddRange(Enumerable.Range(0, 51).Select(i =>
            new Card { Name = $"Sample bulk {i:D2}", Level = 4, Attack = 499 }));
        db.Cards.AddRange(new Card { Name = "Sample no level", Attack = 9 },
            new Card { Name = "Sample undefined", Level = 1, Attack = -1, Defense = -1 },
            new Card { Name = "Sample no attack", Level = 3 },
            new Card { Name = "A Sample spell", Type = ECardType.Spell });
        await db.SaveChangesAsync(stop);
        var service = new CardService(database);
        async Task<CardSearchPage> Find(CardSort sort, CardRange? level = null, CardRange? attack = null, int offset = 0, ECardType? type = null) =>
            await service.FilterPageAsync(type, "sample", new(sort, level, attack), offset, stop);
        for (var i = 0; i < boundaries.Length; i++)
        {
            var page = await Find(CardSort.Name, CardSearchOptions.Levels[0], CardSearchOptions.Attacks[i]);
            Assert.Equal(new[] { $"Sample {i}", "A Sample spell" }, page.Items.Select(c => c.Name));
        }
        var first = await Find(CardSort.AttackDescending, CardSearchOptions.Levels[1], CardSearchOptions.Attacks[0]);
        Assert.True(first.HasMore);
        Assert.Equal("Sample bulk 00", first.Items[0].Name);
        var next = await Find(CardSort.AttackDescending, CardSearchOptions.Levels[1], CardSearchOptions.Attacks[0], 50);
        Assert.Equal(new[] { "Sample bulk 50", "A Sample spell" }, next.Items.Select(c => c.Name));
        Assert.Equal("Sample 7", (await Find(CardSort.AttackDescending)).Items[0].Name);
        Assert.Equal("Sample 0", (await Find(CardSort.DefenseDescending)).Items[0].Name);
        Assert.Equal("Sample 7", (await Find(CardSort.Defense)).Items[0].Name);
        Assert.Equal("A Sample spell", (await Find(CardSort.NameDescending, CardSearchOptions.Levels[3], type: ECardType.Spell)).Items.Single().Name);
        var last = await Find(CardSort.Attack, offset: 50);
        Assert.Equal("A Sample spell", last.Items[^1].Name);
        Assert.Contains("Sample undefined", last.Items[^2..^1].Select(c => c.Name));
    }

    [Fact]
    public async Task PagedSearchSupportsLiteralCaseInsensitiveSubstringsAndEmptyTerms()
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateContext();
        var token = TestContext.Current.CancellationToken;
        await db.Database.MigrateAsync(token);
        db.Cards.AddRange(Enumerable.Range(1, 51).Select(i =>
            new Card { Name = $"Cave Skull {i:D2}", Type = ECardType.Monster }));
        db.Cards.AddRange(new Card { Name = "Ritual Skull", Type = ECardType.Spell },
            new Card { Name = "Sinal Ás_%", Type = ECardType.Trap });
        await db.SaveChangesAsync(token);
        var service = new CardService(database);
        foreach (var term in new[] { "skull", "Skull", "SKULL", "sk" })
        {
            var first = await service.SearchPageAsync(ECardType.Monster, term, 0, token);
            Assert.Equal(50, first.Items.Length);
            Assert.True(first.HasMore);
            var second = await service.SearchPageAsync(ECardType.Monster, term, 50, token);
            Assert.Equal("Cave Skull 51", Assert.Single(second.Items).Name);
            Assert.False(second.HasMore);
        }
        Assert.Equal(3, (await service.SearchPageAsync(null, "", 50, token)).Items.Length);
        Assert.Equal("Ritual Skull", Assert.Single((await service.SearchPageAsync(ECardType.Spell, "", 0, token)).Items).Name);
        Assert.Equal("Sinal Ás_%", Assert.Single((await service.SearchPageAsync(ECardType.Trap, "ás_%", 0, token)).Items).Name);
    }

    [Fact]
    public async Task GetCard_ReturnsPersistedCardByInternalIdAndNullWhenMissing()
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateContext();
        await db.Database.MigrateAsync(TestContext.Current.CancellationToken);
        var card = new Card { Name = "Synthetic creature", CardId = 123, Attack = 400, Type = ECardType.Monster };
        db.Cards.Add(card);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        await using var verification = database.CreateContext();
        var service = new CardService(database);
        var found = await service.GetCardAsync(card.Id);
        Assert.NotNull(found);
        Assert.Equal(123, found.CardId);
        Assert.Equal("Synthetic creature", found.Name);
        Assert.Equal(400, found.Attack);
        Assert.Null(await service.GetCardAsync(Guid.NewGuid()));
    }

    [Theory]
    [InlineData(null, "Amber Dragon", "Amber Dragon")]
    [InlineData(null, "Dragon", "Amber Dragon|Silver Dragon")]
    [InlineData(ECardType.Spell, "Dragon", "Silver Dragon")]
    [InlineData(ECardType.Trap, null, "Copper Snare")]
    [InlineData(null, "   ", "Amber Dragon|Copper Snare|Silver Dragon")]
    [InlineData(null, "No match", "")]
    public async Task SearchCards_AppliesNameAndTypeFiltersAndOrdersResults(ECardType? type, string? name, string expected)
    {
        await using var database = new SqliteTestDatabase();
        await using var db = database.CreateContext();
        await db.Database.MigrateAsync(TestContext.Current.CancellationToken);
        db.Cards.AddRange(
            new Card { Name = "Silver Dragon", Type = ECardType.Spell },
            new Card { Name = "Copper Snare", Type = ECardType.Trap },
            new Card { Name = "Amber Dragon", Type = ECardType.Monster });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var results = await new CardService(database).SearchAsync(type, name);

        Assert.Equal(expected.Split('|', StringSplitOptions.RemoveEmptyEntries), results.Select(card => card.Name));
    }
}
