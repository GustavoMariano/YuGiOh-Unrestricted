using YuGiOh_Unrestricted.Core.Models;

namespace YuGiOh_Unrestricted.Infrastructure.Services.Interfaces;

public sealed record DeckSummary(Guid Id, string Name, long CardCount, long ExtraCardCount = 0);
public sealed record RandomDeckComposition(int LowLevelMonsters, int HighLevelMonsters, int Spells, int Traps)
{
    public long Total => (long)LowLevelMonsters + HighLevelMonsters + Spells + Traps;
}

public interface IDeckService
{
    Task<List<Deck>> GetUserDecksAsync(Guid userId);
    Task<List<DeckSummary>> ListSummariesAsync(Guid userId, CancellationToken cancellationToken);
    Task<Deck> CreateDeckAsync(Guid userId, string? name = null);
    Task<Deck> GenerateDeckAsync(Guid userId, RandomDeckComposition composition, string? name = null);
    Task<Deck?> GetDeckAsync(Guid userId, Guid deckId);
    Task<Deck?> GetDeckForDuelAsync(Guid userId, Guid deckId, CancellationToken cancellationToken);
    Task RenameDeckAsync(Guid userId, Guid deckId, string newName);
    Task<bool> AddCopyAsync(Guid userId, Guid deckId, Guid cardId, bool extra = false);
    Task RemoveCopyAsync(Guid userId, Guid deckId, Guid cardId, bool extra = false);
    Task DeleteDeckAsync(Guid userId, Guid deckId, CancellationToken cancellationToken);
}
