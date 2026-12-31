using Microsoft.AspNetCore.WebUtilities;

namespace YuGiOh_Unrestricted;

internal static class DeckEditorUrl
{
    public static string Build(Guid deckId, string? term, string? type, string? page, bool searched,
        Guid? details = null, string? operation = null, string? level = null, string? atk = null, string? sort = null, string? effect = null)
    {
        var path = $"/deckbuilder/{deckId}";
        if (operation is not null) path += $"/{operation}";
        return QueryHelpers.AddQueryString(path, new Dictionary<string, string?>
        {
            ["q"] = string.IsNullOrEmpty(term) ? null : term,
            ["type"] = string.IsNullOrEmpty(type) ? null : type,
            ["level"] = string.IsNullOrEmpty(level) ? null : level,
            ["atk"] = string.IsNullOrEmpty(atk) ? null : atk,
            ["sort"] = string.IsNullOrEmpty(sort) ? null : sort,
            ["effect"] = string.IsNullOrEmpty(effect) ? null : effect,
            ["page"] = string.IsNullOrEmpty(page) || page == "1" ? null : page,
            ["search"] = searched ? "1" : null,
            ["details"] = details?.ToString()
        });
    }

    public static string AfterEdit(Guid deckId, IQueryCollection query) =>
        Build(deckId, query["q"], query["type"], query["page"], query["search"] == "1" ||
            query.ContainsKey("q") || query.ContainsKey("type"), level: query["level"], atk: query["atk"], sort: query["sort"],
            effect: query["effect"]);
}
