using System.Globalization;
using System.Resources;
using Microsoft.AspNetCore.Components;

namespace YuGiOh_Unrestricted.Localization;

public sealed class UiText
{
    public const string Cookie = "unrestricted-language";
    private static readonly ResourceManager Translations = new(typeof(UiText));
    private readonly CultureInfo culture;

    private UiText(string language) => culture = CultureInfo.GetCultureInfo(language);

    public static UiText English { get; } = new("en");
    private static UiText Portuguese { get; } = new("pt-BR");
    public static UiText In(string? language) => language == "pt-BR" ? Portuguese : English;
    public string Language => culture.Name;

    public string? CardText(string? english, string? portuguese)
    {
        var primary = Language == "pt-BR" ? portuguese : english;
        var fallback = Language == "pt-BR" ? english : portuguese;
        return !string.IsNullOrWhiteSpace(primary) ? primary : fallback;
    }

    public string CatalogValue(string value) => Resource("Catalog.Value." + value.ToUpperInvariant()) ?? value;

    internal string? Resource(string key, params object?[] args)
    {
        var format = Translations.GetString(key, culture);
        return format is null || args.Length == 0 ? format : string.Format(culture, format, args);
    }

    public string this[string english, params object?[] args]
    {
        get
        {
            var format = ReferenceEquals(this, English) ? english : Translations.GetString(english, culture) ?? english;
            return args.Length == 0 ? format : string.Format(culture, format, args);
        }
    }
}

public abstract class LocalizedComponent : ComponentBase
{
    [CascadingParameter] protected UiText Text { get; set; } = UiText.English;
}
