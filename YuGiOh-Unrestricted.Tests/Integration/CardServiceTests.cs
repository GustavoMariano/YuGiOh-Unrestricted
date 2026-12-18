using Microsoft.EntityFrameworkCore;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Core.Models.Enums;
using YuGiOh_Unrestricted.Infrastructure.Services.Implementations;
using YuGiOh_Unrestricted.Tests.Persistence;

namespace YuGiOh_Unrestricted.Tests.Integration;

public class CardServiceTests
{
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
