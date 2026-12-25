using System.Globalization;

namespace Talt.Client.Localization;

/// <summary>An interface language (languages.json).</summary>
internal sealed record Language(string Code, string Name, CultureInfo Culture, string Currency, PluralRule Plural, IReadOnlyList<string> Matches);

/// <summary>The interface languages from <c>Localization/Data/languages.json</c>, validated at load.</summary>
internal sealed class LanguageCatalog
{
    private const string FileName = "languages.json";
    private static readonly Lazy<LanguageCatalog> Shipped = new(() => FromData(DataFiles.Load<LanguagesData>(FileName)));

    private readonly Dictionary<string, Language> _byCode;

    private LanguageCatalog(IReadOnlyList<Language> languages)
    {
        Languages = languages;
        _byCode = languages.ToDictionary(l => l.Code, StringComparer.Ordinal);
    }

    /// <summary>The catalog shipped with the game.</summary>
    public static LanguageCatalog Default => Shipped.Value;

    public IReadOnlyList<Language> Languages { get; }

    internal static LanguageCatalog FromData(LanguagesData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var list = data.Languages ?? throw DataFiles.Invalid(FileName, "missing 'languages'.");
        var languages = new List<Language>();
        var selectors = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in list)
        {
            if (string.IsNullOrWhiteSpace(l.Code) || string.IsNullOrWhiteSpace(l.Name) || string.IsNullOrWhiteSpace(l.Culture) || string.IsNullOrWhiteSpace(l.Currency))
            {
                throw DataFiles.Invalid(FileName, $"language '{l.Code}' needs a code, a name, a culture and a currency.");
            }

            var plural = PluralRule.Find(l.Plural) ?? throw DataFiles.Invalid(FileName, $"language '{l.Code}' has the unknown plural rule '{l.Plural}'.");
            var matches = l.Matches ?? [];
            foreach (var selector in matches.Prepend(l.Code))
            {
                if (!selectors.Add(selector))
                {
                    throw DataFiles.Invalid(FileName, $"'{selector}' is listed twice.");
                }
            }

            languages.Add(new Language(l.Code, l.Name, DisplayCulture(l.Culture), l.Currency, plural, matches));
        }

        if (!languages.Any(l => l.Code == Strings.DefaultLanguage))
        {
            throw DataFiles.Invalid(FileName, $"'{Strings.DefaultLanguage}' is required (fallback language).");
        }

        return new LanguageCatalog(languages);
    }

    /// <summary>The language with this code, or null.</summary>
    public Language? Find(string? code) => code is not null && _byCode.TryGetValue(code, out var language) ? language : null;

    /// <summary>
    /// The language for a system culture: the culture itself or the nearest parent with a match
    /// ("pt-PT" → "pt" → Brazilian Portuguese), English otherwise.
    /// </summary>
    public Language Detect(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        for (var current = culture; current.Name.Length > 0; current = current.Parent)
        {
            foreach (var language in Languages)
            {
                if (Selects(language, current.Name))
                {
                    return language;
                }
            }
        }

        return _byCode[Strings.DefaultLanguage];
    }

    private static bool Selects(Language language, string name) =>
        string.Equals(language.Code, name, StringComparison.OrdinalIgnoreCase) || language.Matches.Contains(name, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Number conventions of a culture using only characters of the interface font, which has no
    /// U+2212 minus sign (the default of the Nordic languages).
    /// </summary>
    private static CultureInfo DisplayCulture(string name)
    {
        CultureInfo culture;
        try
        {
            culture = (CultureInfo)CultureInfo.GetCultureInfo(name).Clone();
        }
        catch (CultureNotFoundException)
        {
            throw DataFiles.Invalid(FileName, $"unknown culture '{name}'.");
        }

        culture.NumberFormat.NegativeSign = "-";
        return CultureInfo.ReadOnly(culture);
    }

    /// <summary>JSON shape of languages.json.</summary>
    internal sealed class LanguagesData
    {
        public List<LanguageData>? Languages { get; set; }
    }

    internal sealed class LanguageData
    {
        public string Code { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Culture { get; set; } = string.Empty;
        public string Currency { get; set; } = string.Empty;
        public string Plural { get; set; } = string.Empty;
        public List<string>? Matches { get; set; }
    }
}
