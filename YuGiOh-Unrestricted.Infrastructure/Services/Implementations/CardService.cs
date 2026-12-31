using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Core.Models.Enums;
using YuGiOh_Unrestricted.Infrastructure.Data;
using YuGiOh_Unrestricted.Infrastructure.Security;
using YuGiOh_Unrestricted.Infrastructure.Services.Interfaces;

namespace YuGiOh_Unrestricted.Infrastructure.Services.Implementations;

public partial class CardService(IDbContextFactory<GameDbContext> contexts, TimeProvider? clock = null) : ICardService
{
    public const int CatalogLimitBytes = CatalogJson.MaxBytes;
    private const int ImportBatchSize = 128;
    // Keep one bind parameter per batch. Preserve file order so the first occurrence of each external ID wins.
    private const string ImportSql = """
        INSERT INTO Cards (Id, CardId, Name, Type, Attack, Defense, Level, Description, ImageUrl, Race, Attribute, NamePt, DescriptionPt, HasEffect)
        SELECT upper(json_extract(value, '$.Id')), json_extract(value, '$.CardId'), json_extract(value, '$.Name'),
               json_extract(value, '$.Type'), json_extract(value, '$.Attack'), json_extract(value, '$.Defense'),
               json_extract(value, '$.Level'), json_extract(value, '$.Description'), json_extract(value, '$.ImageUrl'),
               json_extract(value, '$.Race'), json_extract(value, '$.Attribute'), json_extract(value, '$.NamePt'),
               json_extract(value, '$.DescriptionPt'), json_extract(value, '$.HasEffect')
        FROM json_each($cards)
        WHERE true
        ORDER BY key
        ON CONFLICT (CardId) WHERE CardId > 0 DO UPDATE SET
            Name = excluded.Name, Type = excluded.Type, Attack = excluded.Attack, Defense = excluded.Defense,
            Level = excluded.Level, Description = excluded.Description, ImageUrl = excluded.ImageUrl,
            Race = excluded.Race, Attribute = excluded.Attribute, NamePt = excluded.NamePt,
            DescriptionPt = excluded.DescriptionPt, HasEffect = excluded.HasEffect
        WHERE $update
        """;

    public async Task<List<Card>> SearchAsync(ECardType? type, string? nameLike)
    {
        await using var db = await contexts.CreateDbContextAsync();
        var query = await SearchAsync(db, type, nameLike, CancellationToken.None);
        return await query.OrderBy(c => c.Name).ToListAsync();
    }

    public Task<CardSearchPage> SearchPageAsync(ECardType? type, string? nameLike, int offset, CancellationToken cancellationToken) =>
        FilterPageAsync(type, nameLike, new(CardSort.Name, null, null), offset, cancellationToken);

    public async Task<CardSearchPage> FilterPageAsync(ECardType? type, string? nameLike, CardSearchOptions options, int offset,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var query = await SearchAsync(db, type, nameLike, cancellationToken);
        var monsterFilters = (type is null or ECardType.Monster) &&
            (options.Level is not null || options.Attack is not null || options.HasEffect.HasValue);
        if (monsterFilters)
        {
            if (options.Level is { } level)
                query = query.Where(c => c.Type != ECardType.Monster ||
                    (c.Level >= level.Min && (level.MaxExclusive == null || c.Level < level.MaxExclusive)));
            if (options.Attack is { } attack)
                query = query.Where(c => c.Type != ECardType.Monster ||
                    (c.Attack >= attack.Min && (attack.MaxExclusive == null || c.Attack < attack.MaxExclusive)));
            if (options.HasEffect is { } effect)
                query = query.Where(c => c.Type != ECardType.Monster || c.HasEffect == effect);
        }

        var portuguese = options.Portuguese;
        var named = query.Select(c => new { Card = c, Name =
            c.NamePt != null && c.NamePt != "" && (portuguese || c.Name == "") ? c.NamePt : c.Name });
        if (options.Sort is CardSort.Attack or CardSort.AttackDescending or CardSort.Defense or CardSort.DefenseDescending)
        {
            var byAttack = options.Sort is CardSort.Attack or CardSort.AttackDescending;
            var values = named.Select(c => new { c.Card, c.Name, Value = byAttack ? c.Card.Attack : c.Card.Defense });
            var groups = values.OrderBy(x => x.Card.Type != ECardType.Monster ? 2 : x.Value == null || x.Value == -1 ? 1 : 0);
            var sorted = options.Sort is CardSort.AttackDescending or CardSort.DefenseDescending
                ? groups.ThenByDescending(x => x.Card.Type == ECardType.Monster && x.Value != -1 ? x.Value : null)
                : groups.ThenBy(x => x.Card.Type == ECardType.Monster && x.Value != -1 ? x.Value : null);
            var rowsByValue = await sorted.ThenBy(x => x.Name).ThenBy(x => x.Card.Id).Skip(offset)
                .Take(CardSearchPage.Size + 1).Select(x => new CardSearchItem(x.Card.Id, x.Name, x.Card.ImageUrl))
                .ToArrayAsync(cancellationToken);
            return ToPage(rowsByValue);
        }
        var byGroup = named.OrderBy(c => monsterFilters && type == null && c.Card.Type != ECardType.Monster);
        var ordered = options.Sort == CardSort.NameDescending ? byGroup.ThenByDescending(c => c.Name) : byGroup.ThenBy(c => c.Name);
        var rows = await ordered.ThenBy(c => c.Card.Id)
            .Skip(offset).Take(CardSearchPage.Size + 1).Select(c => new CardSearchItem(c.Card.Id, c.Name, c.Card.ImageUrl))
            .ToArrayAsync(cancellationToken);
        return ToPage(rows);
    }

    private static CardSearchPage ToPage(CardSearchItem[] rows) =>
        rows.Length > CardSearchPage.Size ? new(rows[..CardSearchPage.Size], true) : new(rows, false);

    private static async Task<IQueryable<Card>> SearchAsync(GameDbContext db, ECardType? type, string? nameLike,
        CancellationToken cancellationToken)
    {
        IQueryable<Card> cards = db.Cards;
        if (!string.IsNullOrWhiteSpace(nameLike))
        {
            // SQLite's built-in case folding covers ASCII only. Match literal Unicode text without changing stored names.
            await db.Database.OpenConnectionAsync(cancellationToken);
            var connection = (SqliteConnection)db.Database.GetDbConnection();
            connection.CreateFunction<string, string, bool>("card_name_contains",
                static (name, term) => name.Contains(term, StringComparison.OrdinalIgnoreCase), isDeterministic: true);
            cards = db.Cards.FromSqlInterpolated($"""
                SELECT * FROM Cards WHERE card_name_contains(Name, {nameLike})
                OR card_name_contains(coalesce(NamePt, ''), {nameLike})
                """);
        }
        if (type.HasValue) cards = cards.Where(c => c.Type == type.Value);
        return cards.AsNoTracking();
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
            added += await WriteBatchAsync(db, batch, update: false, CancellationToken.None);
        await transaction.CommitAsync();
        return added;
    }

    public async Task<CatalogImportResult> ImportCatalogAsync(Stream json, SessionIdentity actor, CancellationToken cancellationToken,
        bool portuguese = false)
    {
        var input = await CatalogJson.ReadAsync(json, cancellationToken, portuguese);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        // Check revocation and read current cards under the same SQLite write transaction.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await RequireAdminAsync(db, actor, cancellationToken);

        var inserted = 0;
        var updated = 0;
        var unchanged = 0;
        var notFound = 0;
        foreach (var batch in input.Cards.Chunk(ImportBatchSize))
        {
            var ids = batch.Select(row => row.CardId).ToArray();
            var existing = await db.Cards.AsNoTracking().Where(card => ids.Contains(card.CardId))
                .ToDictionaryAsync(card => card.CardId, cancellationToken);
            var changes = new List<Card>(batch.Length);
            foreach (var row in batch)
            {
                var previous = existing.GetValueOrDefault(row.CardId);
                if (portuguese)
                {
                    if (previous is null) { notFound++; continue; }
                    var original = (previous.NamePt, previous.DescriptionPt);
                    row.ApplyPortuguese(previous, onlyMissing: false);
                    if (original == (previous.NamePt, previous.DescriptionPt)) { unchanged++; continue; }
                    updated++;
                    changes.Add(previous);
                    continue;
                }
                var merged = row.Merge(previous);
                if (previous is null) inserted++;
                else if (!SameCard(merged, previous)) updated++;
                else { unchanged++; continue; }
                changes.Add(merged);
            }
            if (changes.Count != 0)
                await WriteBatchAsync(db, changes, update: true, cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        return new(input.Total, inserted, updated, unchanged, input.Duplicates, input.Invalid, input.Issues) { NotFound = notFound };
    }

    private static bool SameCard(Card a, Card b) => a.Name == b.Name && a.Type == b.Type && a.Description == b.Description &&
        a.ImageUrl == b.ImageUrl && a.Race == b.Race && a.Attribute == b.Attribute && a.Attack == b.Attack &&
        a.Defense == b.Defense && a.Level == b.Level && a.HasEffect == b.HasEffect &&
        a.NamePt == b.NamePt && a.DescriptionPt == b.DescriptionPt;

    private async Task RequireAdminAsync(GameDbContext db, SessionIdentity actor, CancellationToken cancellationToken)
    {
        if (!await SessionStore.ActiveSessions(db, actor.UserId, actor.SessionId, (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime)
                .AnyAsync(s => s.User.IsAdmin, cancellationToken)) throw new UnauthorizedAccessException();
    }

    private static Task<int> WriteBatchAsync(GameDbContext db, IReadOnlyCollection<Card> cards, bool update, CancellationToken stop) =>
        db.Database.ExecuteSqlRawAsync(ImportSql,
            [new SqliteParameter("$cards", JsonSerializer.Serialize(cards)), new SqliteParameter("$update", update)], stop);
}
