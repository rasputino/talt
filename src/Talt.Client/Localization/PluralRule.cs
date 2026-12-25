namespace Talt.Client.Localization;

/// <summary>
/// Plural rules for whole numbers (the integer part of the Unicode CLDR rules). Each rule names the
/// forms a text needs (<c>key.one</c>, <c>key.few</c>...); languages.json gives every language its rule.
/// </summary>
internal sealed class PluralRule
{
    private static readonly Dictionary<string, PluralRule> Rules = new(StringComparer.Ordinal)
    {
        // English, German, Finnish, Turkish...: 1 / the rest.
        ["one"] = new(["one", "other"], n => n == 1 ? "one" : "other"),

        // French, Brazilian Portuguese: 0 and 1 / the rest.
        ["zeroOne"] = new(["one", "other"], n => n <= 1 ? "one" : "other"),

        // Czech: 1 / 2–4 / the rest.
        ["czech"] = new(["one", "few", "other"], n => n == 1 ? "one" : n is >= 2 and <= 4 ? "few" : "other"),

        // Polish: 1 / ends in 2–4 except 12–14 / the rest.
        ["polish"] = new(["one", "few", "many"], n => n == 1 ? "one" : EndsInTwoToFour(n) ? "few" : "many"),

        // Russian, Ukrainian: ends in 1 except 11 / ends in 2–4 except 12–14 / the rest.
        ["eastSlavic"] = new(["one", "few", "many"], n => n % 10 == 1 && n % 100 != 11 ? "one" : EndsInTwoToFour(n) ? "few" : "many"),
    };

    private readonly Func<ulong, string> _choose;

    private PluralRule(string[] forms, Func<ulong, string> choose)
    {
        Forms = forms;
        _choose = choose;
    }

    /// <summary>Every form the rule can choose.</summary>
    public IReadOnlyList<string> Forms { get; }

    /// <summary>The rule with this name, or null.</summary>
    public static PluralRule? Find(string? name) => name is not null && Rules.TryGetValue(name, out var rule) ? rule : null;

    /// <summary>The form of a count; the sign does not matter.</summary>
    public string FormOf(long count) => _choose(count < 0 ? 0UL - (ulong)count : (ulong)count);

    private static bool EndsInTwoToFour(ulong n) => n % 10 is >= 2 and <= 4 && n % 100 is not (>= 12 and <= 14);
}
