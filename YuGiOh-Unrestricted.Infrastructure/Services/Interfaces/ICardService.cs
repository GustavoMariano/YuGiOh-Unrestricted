using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Core.Models.Enums;

namespace YuGiOh_Unrestricted.Infrastructure.Services.Interfaces;

public sealed record CardSearchItem(Guid Id, string Name, string ImageUrl);
public sealed record CardSearchPage(CardSearchItem[] Items, bool HasMore)
{
    public const int Size = 50;
}

public interface ICardService
{
    Task<List<Card>> SearchAsync(ECardType? type, string? nameLike);
    Task<CardSearchPage> SearchPageAsync(ECardType? type, string? nameLike, int offset, CancellationToken cancellationToken);
    Task<Card?> GetCardAsync(Guid cardId);
    Task<int> ImportAsync(IReadOnlyCollection<Card> cards);
}
