using Talt.Client.Tests.Localization;
using Talt.Client.Ui;
using Talt.Client.Ui.Widgets;
using Button = Talt.Client.Ui.Widgets.Button;

namespace Talt.Client.Tests.Ui;

/// <summary>Action buttons show an icon before their label, sized like the text.</summary>
public class ButtonIconTests
{
    private static IEnumerable<Button> AllButtons(UiContext ui) =>
        LocalizationCoverageTests.AllScreens(ui).SelectMany(UiTestKit.Walk).OfType<Button>();

    [Fact]
    public void EveryButtonIcon_IsInTheIconFile()
    {
        var ui = UiTestKit.CreateContext();
        var count = 0;
        foreach (var button in AllButtons(ui))
        {
            foreach (var icon in new[] { button.Icon, button.IconSelector?.Invoke() })
            {
                if (icon is not null)
                {
                    Assert.True(UiTestKit.Icons.Contains(icon), $"unknown icon '{icon}'");
                    count++;
                }
            }
        }

        Assert.True(count > 40, $"only {count} icons checked");
    }

    [Fact]
    public void ActionButtons_ShowAnIcon()
    {
        var ui = UiTestKit.CreateContext();
        var missing = AllButtons(ui)
            .Where(b => b.Text?.Key is not null && b.Icon is null && b.IconSelector is null && !Exempt.Contains(b.Text.Key))
            .Select(b => b.Text!.Key)
            .Distinct()
            .ToList();
        Assert.True(missing.Count == 0, "buttons without an icon: " + string.Join(", ", missing));
    }

    [Theory]
    [InlineData(1f, (int)TextSize.Body, 16f)]
    [InlineData(1f, (int)TextSize.Title, 16f)]
    [InlineData(2f, (int)TextSize.Body, 32f)]
    [InlineData(3f, (int)TextSize.Small, 32f)]
    public void IconNextToALabel_MatchesTheTextSize(float scale, int size, float expected)
    {
        var ui = UiTestKit.CreateContext(scale: scale);
        var button = new Button(TextRef.Of("vehicle.sell"), icon: "coin") { TextSize = (TextSize)size };

        Assert.Equal(expected, button.IconSize(ui));
    }

    /// <summary>Buttons that are not actions: tab headers, whose label is the page name.</summary>
    private static readonly HashSet<string> Exempt = new(StringComparer.Ordinal)
    {
        "sample.tab1", "sample.tab2",
    };
}
