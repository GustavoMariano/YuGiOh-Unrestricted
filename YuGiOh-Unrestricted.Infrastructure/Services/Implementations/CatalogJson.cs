using System.Text;
using System.Text.Json;
using YuGiOh_Unrestricted.Core.Models;
using YuGiOh_Unrestricted.Core.Models.Enums;
using YuGiOh_Unrestricted.Infrastructure.Services.Interfaces;

namespace YuGiOh_Unrestricted.Infrastructure.Services.Implementations;

internal static class CatalogJson
{
    public const int MaxBytes = 10_000_000;
    private const int MaxIssues = 20;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly HashSet<string> MonsterTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "Normal Monster", "Normal Tuner Monster", "Effect Monster", "Tuner Monster", "Tuner Effect Monster",
        "Fusion Monster", "Ritual Monster", "Ritual Effect Monster", "Flip Monster", "Flip Effect Monster",
        "Flip Tuner Effect Monster", "Toon Monster", "Union Effect Monster", "Spirit Monster", "Gemini Monster",
        "Synchro Monster", "Synchro Tuner Monster", "Synchro Pendulum Effect Monster", "XYZ Monster", "XYZ Pendulum Effect Monster",
        "Pendulum Normal Monster", "Pendulum Effect Monster", "Pendulum Effect Ritual Monster", "Pendulum Ritual Monster",
        "Pendulum Tuner Effect Monster", "Pendulum Flip Effect Monster", "Pendulum Effect Fusion Monster", "Link Monster",
        "Token"
    };

    public static async Task<Batch> ReadAsync(Stream input, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var block = new byte[64 * 1024];
        while (true)
        {
            var read = await input.ReadAsync(block.AsMemory(0, Math.Min(block.Length, MaxBytes + 1 - (int)buffer.Length)), cancellationToken);
            if (read == 0) break;
            if (buffer.Length + read > MaxBytes) throw new CatalogInputException(CatalogInputError.TooLarge);
            buffer.Write(block, 0, read);
        }

        var bytes = buffer.GetBuffer().AsMemory(0, (int)buffer.Length);
        if (bytes.Span.StartsWith("\uFEFF"u8)) bytes = bytes[3..];
        try
        {
            _ = Utf8.GetCharCount(bytes.Span);
            using var json = JsonDocument.Parse(bytes);
            return ReadCards(json.RootElement, cancellationToken);
        }
        catch (JsonException) { throw new CatalogInputException(CatalogInputError.Malformed); }
        catch (DecoderFallbackException) { throw new CatalogInputException(CatalogInputError.Malformed); }
        // JSON can contain an escaped surrogate that fails only when a string is decoded.
        catch (InvalidOperationException)
        {
            throw new CatalogInputException(CatalogInputError.Malformed);
        }
    }

    private static Batch ReadCards(JsonElement root, CancellationToken cancellationToken)
    {
        if (Field(root, "data") is not { ValueKind: JsonValueKind.Array } data)
            throw new CatalogInputException(CatalogInputError.MissingData);
        if (data.GetArrayLength() == 0) throw new CatalogInputException(CatalogInputError.EmptyData);

        var cards = new List<Row>();
        var ids = new HashSet<int>();
        var issues = new List<CatalogImportIssue>();
        var position = 0;
        var invalid = 0;
        var duplicates = 0;
        foreach (var element in data.EnumerateArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            position++;
            var row = ReadCard(element, out var issue, out var id);
            if (row is null)
            {
                invalid++;
                if (issues.Count < MaxIssues) issues.Add(new(position, id, issue));
            }
            else if (ids.Add(row.CardId)) cards.Add(row);
            else duplicates++;
        }
        return new(cards, position, duplicates, invalid, issues);
    }

    private static Row? ReadCard(JsonElement element, out string issue, out int? id)
    {
        var externalId = Field(element, "id");
        var name = Field(element, "name");
        var type = Field(element, "type");
        id = externalId.ValueKind == JsonValueKind.Number && externalId.TryGetInt32(out var value) ? value : null;
        issue = "identity";
        if (id is not > 0 || name.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(name.GetString()) ||
            type.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(type.GetString())) return null;

        issue = "type";
        var externalType = type.GetString()!;
        ECardType? category = externalType.Trim().ToUpperInvariant() switch
        {
            "SPELL CARD" => ECardType.Spell,
            "TRAP CARD" => ECardType.Trap,
            _ => MonsterTypes.Contains(externalType.Trim()) ? ECardType.Monster : null
        };
        if (category is null) return null;

        issue = "field";
        if (!ReadText(element, "desc", out var description) || !ReadText(element, "race", out var race) ||
            !ReadText(element, "attribute", out var attribute) || !ReadNumber(element, "atk", out var attack) ||
            !ReadNumber(element, "def", out var defense) || !ReadNumber(element, "level", out var level)) return null;

        string? imageUrl = null;
        if (Field(element, "card_images") is { ValueKind: JsonValueKind.Array } images && images.GetArrayLength() != 0 &&
            Field(images[0], "image_url") is { ValueKind: JsonValueKind.String } image)
        {
            var text = image.GetString();
            if (Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.IsWellFormedOriginalString() &&
                uri.Scheme is "https" or "http" && uri.Host.Length != 0 && uri.UserInfo.Length == 0) imageUrl = text;
        }
        return new(id.Value, name.GetString()!, category.Value, description.Value, race, attribute, attack, defense, level, imageUrl);
    }

    private static JsonElement Field(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object) return default;
        if (element.TryGetProperty(name, out var exact)) return exact;
        foreach (var property in element.EnumerateObject())
            if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return property.Value;
        return default;
    }

    private static bool ReadNumber(JsonElement element, string name, out Optional<int?> field)
    {
        field = default;
        var value = Field(element, name);
        if (value.ValueKind == JsonValueKind.Undefined) return true;
        if (value.ValueKind == JsonValueKind.Null) { field = new(true, null); return true; }
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var number)) return false;
        field = new(true, number);
        return true;
    }

    private static bool ReadText(JsonElement element, string name, out Optional<string?> field)
    {
        field = default;
        var value = Field(element, name);
        if (value.ValueKind == JsonValueKind.Undefined) return true;
        if (value.ValueKind == JsonValueKind.Null) { field = new(true, null); return true; }
        if (value.ValueKind != JsonValueKind.String) return false;
        var text = value.GetString();
        if (!string.IsNullOrWhiteSpace(text)) field = new(true, text);
        return true;
    }

    internal sealed record Batch(List<Row> Cards, int Total, int Duplicates, int Invalid, List<CatalogImportIssue> Issues);
    internal readonly record struct Optional<T>(bool Received, T Value)
    {
        public T Or(T previous) => Received ? Value : previous;
    }

    internal sealed record Row(int CardId, string Name, ECardType Type, string? Description, Optional<string?> Race,
        Optional<string?> Attribute, Optional<int?> Attack, Optional<int?> Defense, Optional<int?> Level, string? ImageUrl)
    {
        public Card Merge(Card? existing)
        {
            var sameCategory = existing?.Type == Type;
            var monster = Type == ECardType.Monster;
            return new Card
            {
                Id = existing?.Id ?? Guid.NewGuid(), CardId = CardId, Name = Name, Type = Type,
                Description = Description ?? existing?.Description ?? "",
                ImageUrl = ImageUrl ?? existing?.ImageUrl ?? "",
                Race = Race.Or(sameCategory ? existing?.Race : null),
                Attribute = monster ? Attribute.Or(sameCategory ? existing?.Attribute : null) : null,
                Attack = monster ? Attack.Or(sameCategory ? existing?.Attack : null) : null,
                Defense = monster ? Defense.Or(sameCategory ? existing?.Defense : null) : null,
                Level = monster ? Level.Or(sameCategory ? existing?.Level : null) : null
            };
        }
    }
}
