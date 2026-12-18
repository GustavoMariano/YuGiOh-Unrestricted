using Microsoft.EntityFrameworkCore;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Core.Models.Enums;
using YuGiOh_Unrestricted.Infrastructure.Data;
using YuGiOh_Unrestricted.Infrastructure.Services.Interfaces;

namespace YuGiOh_Unrestricted.Infrastructure.Services.Implementations;

public class CardService(IDbContextFactory<GameDbContext> contexts) : ICardService
{
    public async Task<List<Card>> SearchAsync(ECardType? type, string? nameLike)
    {
        await using var db = await contexts.CreateDbContextAsync();
        var q = db.Cards.AsNoTracking();
        if (type.HasValue) q = q.Where(c => c.Type == type.Value);
        if (!string.IsNullOrWhiteSpace(nameLike)) q = q.Where(c => c.Name.Contains(nameLike));
        return await q.OrderBy(c => c.Name).ToListAsync();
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
        foreach (var card in cards)
        {
            added += await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO Cards (Id, CardId, Name, Type, Attack, Defense, Level, Description, ImageUrl)
                VALUES ({card.Id}, {card.CardId}, {card.Name}, {(int)card.Type}, {card.Attack}, {card.Defense},
                        {card.Level}, {card.Description}, {card.ImageUrl})
                ON CONFLICT (CardId) WHERE CardId > 0 DO NOTHING
                """);
        }
        await transaction.CommitAsync();
        return added;
    }
}
