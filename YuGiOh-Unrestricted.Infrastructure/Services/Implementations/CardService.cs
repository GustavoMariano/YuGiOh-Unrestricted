using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Core.Models.Enums;
using YuGiOh_Unrestricted.Infrastructure.Data;
using YuGiOh_Unrestricted.Infrastructure.Services.Interfaces;

namespace YuGiOh_Unrestricted.Infrastructure.Services.Implementations;

public class CardService(IDbContextFactory<GameDbContext> contexts) : ICardService
{
    private const int ImportBatchSize = 128;
    // Keep one bind parameter per batch. Preserve file order so the first occurrence of each external ID wins.
    private const string ImportSql = """
        INSERT INTO Cards (Id, CardId, Name, Type, Attack, Defense, Level, Description, ImageUrl)
        SELECT upper(json_extract(value, '$.Id')), json_extract(value, '$.CardId'), json_extract(value, '$.Name'),
               json_extract(value, '$.Type'), json_extract(value, '$.Attack'), json_extract(value, '$.Defense'),
               json_extract(value, '$.Level'), json_extract(value, '$.Description'), json_extract(value, '$.ImageUrl')
        FROM json_each($cards)
        WHERE true
        ORDER BY key
        ON CONFLICT (CardId) WHERE CardId > 0 DO NOTHING
        """;

    public async Task<List<Card>> SearchAsync(ECardType? type, string? nameLike)
    {
        await using var db = await contexts.CreateDbContextAsync();
        return await Search(db, type, nameLike).OrderBy(c => c.Name).ToListAsync();
    }

    public async Task<CardSearchPage> SearchPageAsync(ECardType? type, string? nameLike, int offset, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var rows = await Search(db, type, nameLike).OrderBy(c => c.Name).ThenBy(c => c.Id)
            .Skip(offset).Take(CardSearchPage.Size + 1).Select(c => new CardSearchItem(c.Id, c.Name, c.ImageUrl))
            .ToArrayAsync(cancellationToken);
        return rows.Length > CardSearchPage.Size ? new(rows[..CardSearchPage.Size], true) : new(rows, false);
    }

    private static IQueryable<Card> Search(GameDbContext db, ECardType? type, string? nameLike)
    {
        var q = db.Cards.AsNoTracking();
        if (type.HasValue) q = q.Where(c => c.Type == type.Value);
        if (!string.IsNullOrWhiteSpace(nameLike)) q = q.Where(c => c.Name.Contains(nameLike));
        return q;
    }

    public async Task<Card?> GetCardAsync(Guid cardId)
    {
        await using var db = await contexts.CreateDbContextAsync();
        return await db.Cards.AsNoTracking().SingleOrDefaultAsync(c => c.Id == cardId);
    }

    public async Task<int> ImportAsync(IReadOnlyCollection<Card> cards)
    {
        if (cards.Any(c => c.CardId <= 0)) throw new ArgumentException("An imported card requires a positive external ID.", nameof(cards));

        await using var db = await contexts.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var added = 0;
        foreach (var batch in cards.Chunk(ImportBatchSize))
        {
            var data = new SqliteParameter("$cards", JsonSerializer.Serialize(batch));
            added += await db.Database.ExecuteSqlRawAsync(ImportSql, data);
        }
        await transaction.CommitAsync();
        return added;
    }
}
