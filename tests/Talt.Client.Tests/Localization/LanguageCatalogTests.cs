using System.Globalization;
using Talt.Client.Localization;
using Talt.Client.Tests.Ui;

namespace Talt.Client.Tests.Localization;

public class LanguageCatalogTests
{
    [Theory]
    [InlineData("de-AT", "de")]
    [InlineData("es-MX", "es")]
    [InlineData("pt-BR", "pt-BR")]
    [InlineData("pt-PT", "pt-BR")]
    [InlineData("nb-NO", "nb")]
    [InlineData("nn-NO", "nb")]
    [InlineData("uk-UA", "uk")]
    [InlineData("ja-JP", "en")]
    [InlineData("", "en")]
    public void Detect_FindsTheNearestLanguage(string culture, string expected) =>
        Assert.Equal(expected, LanguageCatalog.Default.Detect(CultureInfo.GetCultureInfo(culture)).Code);

    [Fact]
    public void InvalidData_IsRejected()
    {
        Assert.NotNull(LanguageCatalog.FromData(Data(Entry("en"), Entry("de"))));
        Assert.Throws<InvalidDataException>(() => LanguageCatalog.FromData(new LanguageCatalog.LanguagesData()));
        Assert.Throws<InvalidDataException>(() => LanguageCatalog.FromData(Data(Entry("de"))));
        Assert.Throws<InvalidDataException>(() => LanguageCatalog.FromData(Data(Entry("en"), Entry("en"))));
        Assert.Throws<InvalidDataException>(() => LanguageCatalog.FromData(Data(Entry("en"), Entry("de", matches: ["en"]))));
        Assert.Throws<InvalidDataException>(() => LanguageCatalog.FromData(Data(Entry("en", plural: "nope"))));
        Assert.Throws<InvalidDataException>(() => LanguageCatalog.FromData(Data(Entry("en", name: " "))));
    }

    [Fact]
    public void NamesNumbersAndMoney_UseCharactersOfTheFont()
    {
        var money = MoneyFormatter.Load();
        foreach (var language in LanguageCatalog.Default.Languages)
        {
            var text = language.Name
                + (-1_234_567).ToString("N0", language.Culture)
                + 0.5.ToString("N1", language.Culture)
                + money.Format(-1_234_567, money.Resolve(null, language.Code), language.Culture);
            Assert.All(text, c => Assert.True(UiTestKit.Font.Contains(c), $"{language.Code}: no glyph for U+{(int)c:X4} in '{text}'"));
        }
    }

    [Theory]
    [InlineData("one", "other one other other other other other other other")]
    [InlineData("zeroOne", "one one other other other other other other other")]
    [InlineData("czech", "other one few other other other other other other")]
    [InlineData("polish", "many one few many many many many few many")]
    [InlineData("eastSlavic", "many one few many many many one few many")]
    public void PluralRules_ChooseTheForm(string rule, string expected)
    {
        long[] counts = [0, 1, 2, 5, 11, 12, 21, 22, 112];
        var plural = PluralRule.Find(rule)!;
        Assert.Equal(expected.Split(' '), counts.Select(plural.FormOf));
        Assert.All(counts, n => Assert.Contains(plural.FormOf(n), plural.Forms));
        Assert.Equal(plural.FormOf(2), plural.FormOf(-2));
        Assert.Null(PluralRule.Find("nope"));
    }

    [Fact]
    public void Plural_UsesTheFormsOfTheLanguage()
    {
        var russian = Strings.Load("ru");
        Assert.Equal("21 машина", russian.Plural("count.vehicles", 21));
        Assert.Equal("3 машины", russian.Plural("count.vehicles", 3));
        Assert.Equal("11 машин", russian.Plural("count.vehicles", 11));
        Assert.Equal("5 vozidel", Strings.Load("cs").Plural("count.vehicles", 5));
    }

    private static LanguageCatalog.LanguagesData Data(params LanguageCatalog.LanguageData[] languages) => new() { Languages = [.. languages] };

    private static LanguageCatalog.LanguageData Entry(string code, string name = "Name", string plural = "one", List<string>? matches = null) =>
        new() { Code = code, Name = name, Culture = "en", Currency = "USD", Plural = plural, Matches = matches };
}
