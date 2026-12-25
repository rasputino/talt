using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Talt.Core.Simulation;

namespace Talt.Client.Localization;

/// <summary>
/// Localizable string tables for all player-facing text (FR-020). The languages are listed in
/// <c>languages.json</c> and the texts live in embedded JSON resources <c>Strings.&lt;code&gt;.json</c>;
/// placeholders are written as <c>{name}</c>, plurals as <c>key.&lt;form&gt;</c> with the forms of the
/// language's <see cref="PluralRule"/>. Missing texts fall back to English.
/// </summary>
internal sealed class Strings
{
    public const string DefaultLanguage = "en";

    public static readonly IReadOnlyList<string> SupportedLanguages = LanguageCatalog.Default.Languages.Select(l => l.Code).ToArray();

    private readonly Language _language;
    private readonly IReadOnlyDictionary<string, string> _texts;
    private readonly IReadOnlyDictionary<string, string> _fallback;

    private Strings(Language language, IReadOnlyDictionary<string, string> texts, IReadOnlyDictionary<string, string> fallback)
    {
        _language = language;
        _texts = texts;
        _fallback = fallback;
    }

    public string Language => _language.Code;

    public CultureInfo Culture => _language.Culture;

    /// <summary>The system language when the game has it, English otherwise.</summary>
    public static string DetectLanguage() => LanguageCatalog.Default.Detect(CultureInfo.CurrentUICulture).Code;

    public static Strings Load(string language)
    {
        var definition = LanguageCatalog.Default.Find(language)
            ?? throw new ArgumentException($"Unsupported language '{language}'. Use one of: {string.Join(", ", SupportedLanguages)}.", nameof(language));
        var fallback = LoadTable(DefaultLanguage);
        var texts = language == DefaultLanguage ? fallback : LoadTable(language);
        return new Strings(definition, texts, fallback);
    }

    /// <summary>Raw key → text table of a language (used by tests to compare languages).</summary>
    internal static IReadOnlyDictionary<string, string> LoadTable(string language)
    {
        var name = $"Talt.Client.Localization.Strings.{language}.json";
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Missing string table resource '{name}'.");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)
            ?? throw new InvalidOperationException($"String table '{name}' is empty.");
    }

    /// <summary>Text for a key; falls back to English, then to the key itself in brackets.</summary>
    public string Get(string key) =>
        _texts.TryGetValue(key, out var text) ? text :
        _fallback.TryGetValue(key, out var english) ? english :
        $"[{key}]";

    public bool Contains(string key) => _texts.ContainsKey(key) || _fallback.ContainsKey(key);

    /// <summary>Text for a key with <c>{name}</c> placeholders replaced (numbers use the language's culture).</summary>
    public string Format(string key, params (string Name, object Value)[] values)
    {
        var text = Get(key);
        foreach (var (name, value) in values)
        {
            var formatted = value switch
            {
                LocalizedName localized => Get(localized.Key),
                int or long => ((IFormattable)value).ToString("N0", Culture), // Thousands separators.
                IFormattable formattable => formattable.ToString(null, Culture),
                _ => value?.ToString() ?? string.Empty,
            };
            text = text.Replace("{" + name + "}", formatted, StringComparison.Ordinal);
        }

        return text;
    }

    /// <summary>
    /// Plural text (FR-021): <c>key.&lt;form&gt;</c> with the form the language's rule gives the count.
    /// The count is available as the <c>{count}</c> placeholder.
    /// </summary>
    public string Plural(string key, long count, params (string Name, object Value)[] values)
    {
        var form = _language.Plural.FormOf(count);
        var all = new (string, object)[values.Length + 1];
        all[0] = ("count", count);
        values.CopyTo(all, 1);
        return Format($"{key}.{form}", all);
    }

    public string FormatDate(GameDate date) =>
        // Day and year as plain digits (no thousands separator in years).
        Format("date.format",
            ("day", date.Day.ToString(CultureInfo.InvariantCulture)),
            ("month", Get($"month.{date.Month}")),
            ("year", date.Year.ToString(CultureInfo.InvariantCulture)));

    public string FormatSpeed(GameSpeed speed) => Get(speed switch
    {
        GameSpeed.Paused => "speed.paused",
        GameSpeed.Fast => "speed.fast",
        GameSpeed.VeryFast => "speed.veryFast",
        GameSpeed.FastForward => "speed.fastForward",
        _ => "speed.normal",
    });
}

/// <summary>A localization key used as a placeholder value: replaced by its text in the current language.</summary>
internal sealed record LocalizedName(string Key);
