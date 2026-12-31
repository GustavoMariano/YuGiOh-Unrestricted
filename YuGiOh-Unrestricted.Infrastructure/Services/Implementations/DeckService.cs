using Microsoft.EntityFrameworkCore;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Core.Models.Enums;
using YuGiOh_Unrestricted.Core.Services;
using YuGiOh_Unrestricted.Infrastructure.Data;
using YuGiOh_Unrestricted.Infrastructure.Services.Interfaces;

namespace YuGiOh_Unrestricted.Infrastructure.Services.Implementations;

public class DeckService(IDbContextFactory<GameDbContext> contexts) : IDeckService
{
    public async Task<List<DeckSummary>> ListSummariesAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.Decks.AsNoTracking().Where(deck => deck.UserId == userId).OrderBy(deck => deck.Name)
            .Select(deck => new DeckSummary(deck.Id, deck.Name,
                deck.Cards.Where(entry => !entry.IsExtra).Sum(entry => (long)entry.Count),
                deck.Cards.Where(entry => entry.IsExtra).Sum(entry => (long)entry.Count)))
            .ToListAsync(cancellationToken);
    }

    public async Task<List<Deck>> GetUserDecksAsync(Guid userId)
    {
        await using var db = await contexts.CreateDbContextAsync();
        return await DecksWithCards(db).AsNoTracking()
            .Where(d => d.UserId == userId)
            .OrderBy(d => d.Name)
            .ToListAsync();
    }

    public Task<Deck> CreateDeckAsync(Guid userId, string? name = null) => CreateAsync(userId, name, null);

    public Task<Deck> GenerateDeckAsync(Guid userId, RandomDeckComposition composition, string? name = null)
    {
        if (composition.LowLevelMonsters < 0 || composition.HighLevelMonsters < 0 ||
            composition.Spells < 0 || composition.Traps < 0 || composition.Total > DeckRules.MaxCards)
            throw new InvalidDeckCompositionException();

        return CreateAsync(userId, name, composition);
    }

    private async Task<Deck> CreateAsync(Guid userId, string? name, RandomDeckComposition? composition)
    {
        await using var db = await contexts.CreateDbContextAsync();
        // SQLite's write transaction covers the read and insert across independent connections.
        await using var transaction = await db.Database.BeginTransactionAsync();
        if (!await db.Users.AnyAsync(u => u.Id == userId)) throw new DeckUnavailableException();
        var count = await db.Decks.CountAsync(d => d.UserId == userId);
        if (count >= DeckRules.MaxDecksPerUser)
            throw new DeckLimitReachedException();

        var d = new Deck { UserId = userId, Name = name ?? $"Deck {count + 1}" };
        if (composition is not null)
        {
            var catalog = await db.Cards.Select(card => new { card.Id, card.Type, card.Level }).ToListAsync();
            var categories = new[]
            {
                (Category: RandomDeckCategory.LowLevelMonsters, Count: composition.LowLevelMonsters,
                    Cards: catalog.Where(card => card.Type == ECardType.Monster && card.Level is >= 0 and <= 4)),
                (Category: RandomDeckCategory.HighLevelMonsters, Count: composition.HighLevelMonsters,
                    Cards: catalog.Where(card => card.Type == ECardType.Monster && card.Level is > 4)),
                (Category: RandomDeckCategory.Spells, Count: composition.Spells,
                    Cards: catalog.Where(card => card.Type == ECardType.Spell)),
                (Category: RandomDeckCategory.Traps, Count: composition.Traps,
                    Cards: catalog.Where(card => card.Type == ECardType.Trap))
            };
            foreach (var (category, requested, cards) in categories)
            {
                if (requested == 0) continue;
                var eligible = cards.Select(card => card.Id).ToArray();
                if (eligible.Length < requested)
                    throw new InsufficientDeckCardsException(category, requested, eligible.Length);
                Random.Shared.Shuffle(eligible);
                foreach (var cardId in eligible.Take(requested))
                    d.Cards.Add(new DeckCard { CardId = cardId, Count = 1 });
            }
        }
        db.Decks.Add(d);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return d;
    }

    public async Task<Deck?> GetDeckAsync(Guid userId, Guid deckId)
    {
        await using var db = await contexts.CreateDbContextAsync();
        return await DecksWithCards(db).AsNoTracking().SingleOrDefaultAsync(d => d.Id == deckId && d.UserId == userId);
    }

    public async Task<Deck?> GetDeckForDuelAsync(Guid userId, Guid deckId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        // One statement captures the owned deck and every composition row, including missing catalog links.
        var rows = await (from deck in db.Decks.AsNoTracking()
                          where deck.Id == deckId && deck.UserId == userId
                          join entry in db.DeckCards on deck.Id equals entry.DeckId into entries
                          from entry in entries.DefaultIfEmpty()
                          join card in db.Cards on entry.CardId equals card.Id into catalog
                          from card in catalog.DefaultIfEmpty()
                          orderby entry.Id
                          select new { deck, entry, card })
            .Take(DeckRules.MaxCards + DeckRules.MaxExtraCards + 1).ToListAsync(cancellationToken);
        if (rows.Count == 0) return null;
        var selected = rows[0].deck;
        foreach (var row in rows)
        {
            if (row.entry is null) continue;
            row.entry.Card = row.card!;
            selected.Cards.Add(row.entry);
        }
        return selected;
    }

    public async Task RenameDeckAsync(Guid userId, Guid deckId, string newName)
    {
        await using var db = await contexts.CreateDbContextAsync();
        var changed = await db.Decks.Where(d => d.Id == deckId && d.UserId == userId)
            .ExecuteUpdateAsync(set => set.SetProperty(d => d.Name, newName));
        if (changed == 0) throw new DeckUnavailableException();
    }

    public async Task<bool> AddCopyAsync(Guid userId, Guid deckId, Guid cardId, bool extra = false)
    {
        await using var db = await contexts.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var d = await LoadOwnedCompositionAsync(db, userId, deckId);
        if (!DeckRules.CanAddCard(d, cardId, extra) || !await db.Cards.AnyAsync(c => c.Id == cardId)) return false;

        var dc = d.Cards.FirstOrDefault(x => x.CardId == cardId && x.IsExtra == extra);
        if (dc == null)
        {
            dc = new DeckCard { DeckId = deckId, CardId = cardId, Count = 1, IsExtra = extra };
            db.DeckCards.Add(dc);
        }
        else
        {
            dc.Count++;
        }

        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return true;
    }

    public async Task RemoveCopyAsync(Guid userId, Guid deckId, Guid cardId, bool extra = false)
    {
        await using var db = await contexts.CreateDbContextAsync();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var d = await LoadOwnedCompositionAsync(db, userId, deckId);

        var dc = d.Cards.FirstOrDefault(x => x.CardId == cardId && x.IsExtra == extra);
        if (dc == null) return;

        dc.Count--;
        if (dc.Count <= 0)
            db.DeckCards.Remove(dc);

        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    public async Task DeleteDeckAsync(Guid userId, Guid deckId, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        // SQLite cascades this single delete to the composition rows.
        var removed = await db.Decks.Where(deck => deck.Id == deckId && deck.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken);
        if (removed == 0) throw new DeckUnavailableException();
    }

    private static async Task<Deck> LoadOwnedCompositionAsync(GameDbContext db, Guid userId, Guid deckId) =>
        await db.Decks.Include(deck => deck.Cards).SingleOrDefaultAsync(deck => deck.Id == deckId && deck.UserId == userId)
        ?? throw new DeckUnavailableException();

    private static IQueryable<Deck> DecksWithCards(GameDbContext db) => db.Decks.Include(d => d.Cards).ThenInclude(dc => dc.Card);
}

public sealed class DeckUnavailableException() : InvalidOperationException("Deck not found.");
public sealed class DeckLimitReachedException() : InvalidOperationException("Maximum number of decks reached.");
public enum RandomDeckCategory { LowLevelMonsters, HighLevelMonsters, Spells, Traps }
public sealed class InvalidDeckCompositionException() : InvalidOperationException("Invalid deck composition.");
public sealed class InsufficientDeckCardsException(RandomDeckCategory category, int requested, int available)
    : InvalidOperationException("The catalog has insufficient cards in the requested category.")
{
    public RandomDeckCategory Category { get; } = category;
    public int Requested { get; } = requested;
    public int Available { get; } = available;
}
