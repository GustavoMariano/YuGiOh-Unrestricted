using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Core.Models.Enums;
using YuGiOh_Unrestricted.Infrastructure.Security;

namespace YuGiOh_Unrestricted.Infrastructure.Services.Interfaces;

public sealed record CardSearchItem(Guid Id, string Name, string ImageUrl);
public enum CardSort { Name, NameDescending, Attack, AttackDescending, Defense, DefenseDescending }
public sealed record CardRange(int Min, int? MaxExclusive);
public sealed record CardSearchOptions(CardSort Sort, CardRange? Level, CardRange? Attack, bool? HasEffect = null, bool Portuguese = false)
{
    public static IReadOnlyList<CardRange> Levels { get; } = [new(0, 3), new(3, 5), new(5, 8), new(8, null)];
    public static IReadOnlyList<CardRange> Attacks { get; } =
        [new(0, 500), new(500, 1000), new(1000, 1500), new(1500, 2000), new(2000, 2500), new(2500, 3000), new(3000, 4000), new(4000, null)];
}
public sealed record CardSearchPage(CardSearchItem[] Items, bool HasMore)
{
    public const int Size = 50;
}

public interface ICardService
{
    Task<List<Card>> SearchAsync(ECardType? type, string? nameLike);
    Task<CardSearchPage> SearchPageAsync(ECardType? type, string? nameLike, int offset, CancellationToken cancellationToken);
    Task<CardSearchPage> FilterPageAsync(ECardType? type, string? nameLike, CardSearchOptions options, int offset, CancellationToken cancellationToken);
    Task<Card?> GetCardAsync(Guid cardId);
    Task<int> ImportAsync(IReadOnlyCollection<Card> cards);
    Task<CatalogImportResult> ImportCatalogAsync(Stream json, SessionIdentity actor, CancellationToken cancellationToken, bool portuguese = false);
    Task<CatalogRefreshResult?> RefreshCatalogAsync(HttpClient api, SessionIdentity actor, bool full, CancellationToken cancellationToken);
}
