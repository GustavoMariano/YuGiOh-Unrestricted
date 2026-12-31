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

    public static async Task<Batch> ReadAsync(Stream input, CancellationToken cancellationToken,
        bool portuguese = false, bool remote = false, bool textsOnly = false)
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
            return ReadCards(json.RootElement, cancellationToken, portuguese || textsOnly, remote);
        }
        catch (JsonException) { throw new CatalogInputException(CatalogInputError.Malformed); }
        catch (DecoderFallbackException) { throw new CatalogInputException(CatalogInputError.Malformed); }
        // JSON can contain an escaped surrogate that fails only when a string is decoded.
        catch (InvalidOperationException)
        {
            throw new CatalogInputException(CatalogInputError.Malformed);
        }
    }

    private static Batch ReadCards(JsonElement root, CancellationToken cancellationToken, bool portuguese, bool remote)
    {
        if (Field(root, "data") is not { ValueKind: JsonValueKind.Array } data)
            throw new CatalogInputException(CatalogInputError.MissingData);
        if (!remote && data.GetArrayLength() == 0) throw new CatalogInputException(CatalogInputError.EmptyData);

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
            var row = ReadCard(element, out var issue, out var id, portuguese, remote);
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

    private static Row? ReadCard(JsonElement element, out string issue, out int? id, bool portuguese, bool remote)
    {
        var externalId = Field(element, "id");
        var type = Field(element, "type");
        id = externalId.ValueKind == JsonValueKind.Number && externalId.TryGetInt32(out var value) ? value : null;
        issue = "identity";
        if (id is not > 0 || !ReadText(element, "name", out var name) || (!remote && !portuguese && name.Value is null)) return null;
        if (portuguese)
        {
            if (!ReadText(element, "desc", out var translation) || (!remote && name.Value is null && translation.Value is null)) return null;
            return new(id.Value, name.Value, null, translation.Value, default, default, default, default, default, null, null);
        }

        issue = "type";
        var externalType = type.ValueKind == JsonValueKind.String ? type.GetString()?.Trim() : null;
        ECardType? category = externalType?.ToUpperInvariant() switch
        {
            "SPELL CARD" => ECardType.Spell,
            "TRAP CARD" => ECardType.Trap,
            _ => externalType is not null && MonsterTypes.Contains(externalType) ? ECardType.Monster : null
        };
        if (category is null && (!remote || type.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null))) return null;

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
        var frame = Field(element, "frameType");
        var explicitEffect = type.ValueKind == JsonValueKind.String && type.GetString() == "Effect Monster";
        var hasEffect = explicitEffect || (frame.ValueKind == JsonValueKind.String &&
            frame.GetString() == "effect");
        bool? effect = remote && !hasEffect && frame.ValueKind != JsonValueKind.String ? null : hasEffect;
        return new(id.Value, name.Value, category, description.Value, race, attribute, attack, defense, level, imageUrl, effect);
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

    internal sealed record Row(int CardId, string? Name, ECardType? Type, string? Description, Optional<string?> Race,
        Optional<string?> Attribute, Optional<int?> Attack, Optional<int?> Defense, Optional<int?> Level, string? ImageUrl, bool? HasEffect)
    {
        public Card Merge(Card? existing, bool remote = false)
        {
            var type = Type ?? existing?.Type ?? default;
            var sameCategory = existing?.Type == type;
            var monster = type == ECardType.Monster;
            return new Card
            {
                Id = existing?.Id ?? Guid.NewGuid(), CardId = CardId, Name = Name ?? existing?.Name ?? "", Type = type,
                Description = Description ?? existing?.Description ?? "",
                NamePt = existing?.NamePt, DescriptionPt = existing?.DescriptionPt,
                HasEffect = monster && (HasEffect ?? existing?.HasEffect ?? false),
                ImageUrl = ImageUrl ?? existing?.ImageUrl ?? "",
                Race = Value(Race, sameCategory ? existing?.Race : null),
                Attribute = monster ? Value(Attribute, sameCategory ? existing?.Attribute : null) : null,
                Attack = monster ? Value(Attack, sameCategory ? existing?.Attack : null) : null,
                Defense = monster ? Value(Defense, sameCategory ? existing?.Defense : null) : null,
                Level = monster ? Value(Level, sameCategory ? existing?.Level : null) : null
            };

            T Value<T>(Optional<T> field, T previous) => remote && field.Value is null ? previous : field.Or(previous);
        }

        public void ApplyPortuguese(Card card, bool onlyMissing)
        {
            if (Name is not null && (!onlyMissing || string.IsNullOrWhiteSpace(card.NamePt))) card.NamePt = Name;
            if (Description is not null && (!onlyMissing || string.IsNullOrWhiteSpace(card.DescriptionPt))) card.DescriptionPt = Description;
        }
    }
}
