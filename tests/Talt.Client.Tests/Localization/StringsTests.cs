using System.Text.RegularExpressions;
using Talt.Client.Localization;
using Talt.Core.Simulation;

namespace Talt.Client.Tests.Localization;

public partial class StringsTests
{
    [Fact]
    public void EveryKey_ExistsInEveryLanguage()
    {
        var english = Strings.LoadTable("en");
        var plurals = english.Keys.Where(k => k.EndsWith(".one", StringComparison.Ordinal)).Select(k => k[..^".one".Length]).ToList();
        Assert.NotEmpty(plurals);
        foreach (var language in LanguageCatalog.Default.Languages)
        {
            // The same keys as English, with the plural forms of the language's own rule.
            var expected = english.Keys
                .Where(k => !plurals.Any(p => k == $"{p}.one" || k == $"{p}.other"))
                .Concat(plurals.SelectMany(p => language.Plural.Forms.Select(f => $"{p}.{f}")));
            var table = Strings.LoadTable(language.Code);
            Assert.Equal(expected.Order(StringComparer.Ordinal), table.Keys.Order(StringComparer.Ordinal));
            Assert.All(table, t => Assert.False(string.IsNullOrWhiteSpace(t.Value), $"{language.Code}: {t.Key}"));
        }
    }

    [Theory]
    [MemberData(nameof(TestLanguages.All), MemberType = typeof(TestLanguages))]
    public void EveryText_HasThePlaceholdersOfTheEnglishOne(string language)
    {
        var english = Strings.LoadTable("en");
        foreach (var (key, text) in Strings.LoadTable(language))
        {
            if (english.TryGetValue(key, out var original))
            {
                Assert.True(Placeholders(original).SequenceEqual(Placeholders(text)), $"{language} '{key}': {text}");
            }
        }
    }

    [Theory]
    [InlineData("en", "7 Mar 1950")]
    [InlineData("es", "7 mar 1950")]
    [InlineData("hu", "1950. márc 7.")]
    [InlineData("ru", "7 мар 1950")]
    public void FormatDate_UsesTheLanguage(string language, string expected)
    {
        var strings = Strings.Load(language);
        Assert.Equal(expected, strings.FormatDate(new GameClock(1950).DateAt((31 + 28 + 6) * 40L)));
    }

    [Fact]
    public void FormatSpeed_CoversEverySpeed()
    {
        var strings = Strings.Load("es");
        foreach (var speed in Enum.GetValues<GameSpeed>())
        {
            Assert.DoesNotContain("[", strings.FormatSpeed(speed), StringComparison.Ordinal);
        }

        Assert.Equal("Avance rápido", strings.FormatSpeed(GameSpeed.FastForward));
    }

    [Fact]
    public void Format_ReplacesPlaceholdersWithCultureNumbers()
    {
        Assert.Equal("20.000 vehículos", Strings.Load("es").Format("status.vehicles", ("count", 20_000)).Replace(' ', '.'));
        Assert.Equal("20,000 vehicles", Strings.Load("en").Format("status.vehicles", ("count", 20_000)));
    }

    [Fact]
    public void UnknownKey_IsShownInBrackets()
    {
        Assert.Equal("[nope]", Strings.Load("en").Get("nope"));
    }

    [Fact]
    public void UnsupportedLanguage_IsRejected()
    {
        Assert.Throws<ArgumentException>(() => Strings.Load("xx"));
    }

    [Fact]
    public void EveryCommandTypeAndRejectionReason_HasAText()
    {
        var strings = Strings.Load("en");
        foreach (var key in new[]
        {
            "command.addVehicle", "command.removeVehicle",
            "command.rejected.line-not-found", "command.rejected.invalid-speed",
            "command.rejected.invalid-start-edge", "command.rejected.vehicle-not-found",
        })
        {
            Assert.True(strings.Contains(key), key);
        }
    }

    private static IEnumerable<string> Placeholders(string text) =>
        PlaceholderPattern().Matches(text).Select(m => m.Value).Distinct().Order(StringComparer.Ordinal);

    [GeneratedRegex(@"\{\w+\}")]
    private static partial Regex PlaceholderPattern();
}
