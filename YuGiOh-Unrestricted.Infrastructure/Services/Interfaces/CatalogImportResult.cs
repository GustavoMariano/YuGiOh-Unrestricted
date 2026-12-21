namespace YuGiOh_Unrestricted.Infrastructure.Services.Interfaces;

public sealed record CatalogImportIssue(int Position, int? CardId, string Code);

public sealed record CatalogImportResult(int Total, int Inserted, int Updated, int Unchanged, int Duplicates, int Invalid,
    IReadOnlyList<CatalogImportIssue> Issues);

public enum CatalogInputError { TooLarge, Malformed, MissingData, EmptyData }

public sealed class CatalogInputException(CatalogInputError error) : Exception(error.ToString())
{
    public CatalogInputError Error { get; } = error;
}
