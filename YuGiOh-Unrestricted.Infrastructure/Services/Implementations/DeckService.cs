using Microsoft.EntityFrameworkCore;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Core.Services;
using YuGiOh_Unrestricted.Infrastructure.Data;
using YuGiOh_Unrestricted.Infrastructure.Services.Interfaces;

namespace YuGiOh_Unrestricted.Infrastructure.Services.Implementations;

public class DeckService : IDeckService
{
    private readonly GameDbContext _db;
    public DeckService(GameDbContext db) { _db = db; }

    public async Task<List<Deck>> GetUserDecksAsync(Guid userId)
    {
        return await _db.Decks
            .Include(d => d.Cards).ThenInclude(dc => dc.Card)
            .Where(d => d.UserId == userId)
            .OrderBy(d => d.Name)
            .ToListAsync();
    }

    public async Task<Deck> CreateDeckAsync(Guid userId, string name)
    {
        var count = await _db.Decks.CountAsync(d => d.UserId == userId);
        if (count >= DeckRules.MaxDecksPerUser)
            throw new InvalidOperationException("Maximum number of decks reached.");

        var d = new Deck { UserId = userId, Name = name };
        _db.Decks.Add(d);
        await _db.SaveChangesAsync();
        return d;
    }

    public async Task<Deck?> GetDeckAsync(Guid userId, Guid deckId)
    {
        return await _db.Decks
            .Include(d => d.Cards).ThenInclude(dc => dc.Card)
            .FirstOrDefaultAsync(d => d.Id == deckId && d.UserId == userId);
    }

    public async Task RenameDeckAsync(Guid userId, Guid deckId, string newName)
    {
        var d = await _db.Decks.FirstOrDefaultAsync(x => x.Id == deckId && x.UserId == userId)
            ?? throw new DeckUnavailableException();
        d.Name = newName;
        await _db.SaveChangesAsync();
    }

    public async Task<bool> AddCopyAsync(Guid userId, Guid deckId, Guid cardId)
    {
        var d = await GetDeckAsync(userId, deckId) ?? throw new DeckUnavailableException();
        if (!DeckRules.CanAddCard(d, cardId) || !await _db.Cards.AnyAsync(c => c.Id == cardId)) return false;

        var dc = d.Cards.FirstOrDefault(x => x.CardId == cardId);
        if (dc == null)
        {
            dc = new DeckCard { DeckId = deckId, CardId = cardId, Count = 1 };
            _db.DeckCards.Add(dc);
        }
        else
        {
            dc.Count++;
            _db.DeckCards.Update(dc);
        }

        await _db.SaveChangesAsync();
        return true;
    }

    public async Task RemoveCopyAsync(Guid userId, Guid deckId, Guid cardId)
    {
        var d = await GetDeckAsync(userId, deckId) ?? throw new DeckUnavailableException();

        var dc = d.Cards.FirstOrDefault(x => x.CardId == cardId);
        if (dc == null) return;

        dc.Count--;
        if (dc.Count <= 0)
            _db.DeckCards.Remove(dc);
        else
            _db.DeckCards.Update(dc);

        await _db.SaveChangesAsync();
    }
}

public sealed class DeckUnavailableException() : InvalidOperationException("Deck not found.");
