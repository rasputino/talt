using Talt.Client.Ui;
using Talt.Client.Ui.Widgets;

namespace Talt.Client.Screens;

/// <summary>
/// The credits, opened from the main menu: the music, the recorded sounds and the third-party software
/// and fonts, each with its author and licence and a button that opens its web page. The data comes
/// from <c>music-credits.json</c>, <c>sound-credits.json</c> and <c>software-credits.json</c>; titles,
/// names and licences are proper nouns, so only the headings and labels are localized.
/// </summary>
internal sealed class CreditsScreen : IScreen
{
    /// <summary>Tallest the list grows, in logical pixels, when the window has room.</summary>
    private const float ListHeight = 440;

    /// <summary>Logical height of everything around the list: panel padding, heading, thanks, Back.</summary>
    private const float Chrome = 230;

    private readonly IScreenHost _host;
    private ScrollArea _list = null!;

    public CreditsScreen(IScreenHost host, IReadOnlyList<CreditEntry> music, IReadOnlyList<CreditEntry> sounds, IReadOnlyList<CreditEntry> software)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        ArgumentNullException.ThrowIfNull(music);
        ArgumentNullException.ThrowIfNull(sounds);
        ArgumentNullException.ThrowIfNull(software);
        Root = Build(music, sounds, software);
        FitList();
    }

    public Widget Root { get; }

    public bool ShowsWorld => false;

    /// <summary>The buttons that open each entry's page: music, then sounds, then software (for tests).</summary>
    internal List<Button> PageButtons { get; } = [];

    public void Update(double deltaSeconds) => FitList();

    public bool HandleAction(string actionId, bool shift)
    {
        if (actionId == "back")
        {
            _host.ShowMainMenu();
            return true;
        }

        return false;
    }

    private Panel Build(IReadOnlyList<CreditEntry> music, IReadOnlyList<CreditEntry> sounds, IReadOnlyList<CreditEntry> software)
    {
        var root = new Panel { Style = PanelStyle.Background, Padding = new Thickness(0) };
        var panel = root.Add(new Panel { Style = PanelStyle.Panel, HorizontalAlignment = Alignment.Center, VerticalAlignment = Alignment.Center, Width = 640, Padding = new Thickness(20) });
        var column = panel.Add(new StackPanel(Orientation.Vertical) { Spacing = 8 });
        column.Add(new Label(TextRef.Of("credits.title"), TextSize.Heading) { HorizontalAlignment = Alignment.Center });
        column.Add(new Label(TextRef.Of("credits.thanks")) { HorizontalAlignment = Alignment.Center, Color = TextColor.Muted, Wrap = true, Margin = new Thickness(0, 0, 0, 10) });

        var list = new StackPanel(Orientation.Vertical) { Spacing = 6 };
        _list = column.Add(new ScrollArea(list) { MaxHeight = ListHeight });
        AddSection(list, "credits.music", music);
        AddSection(list, "credits.sounds", sounds);
        AddSection(list, "credits.software", software);

        var buttons = column.Add(new StackPanel(Orientation.Horizontal) { Spacing = 10, Margin = new Thickness(0, 12, 0, 0) });
        buttons.Add(new Button(TextRef.Of("credits.back"), _host.ShowMainMenu) { Icon = "arrowLeft", ShortcutAction = "back", Tooltip = TextRef.Of("credits.back.tooltip") });
        return root;
    }

    private void AddSection(StackPanel list, string headingKey, IReadOnlyList<CreditEntry> entries)
    {
        list.Add(new Label(TextRef.Of(headingKey), TextSize.Title) { Color = TextColor.Accent, Margin = new Thickness(0, PageButtons.Count == 0 ? 0 : 10, 0, 2) });
        foreach (var entry in entries)
        {
            var row = list.Add(new StackPanel(Orientation.Horizontal) { Spacing = 10 });
            var text = row.Add(new StackPanel(Orientation.Vertical) { Spacing = 0, Fill = true });
            text.Add(new Label(Plain(entry.Title)) { Wrap = true });
            text.Add(new Label(TextRef.Of("credits.entry", ("author", entry.Author), ("licence", entry.Licence)), TextSize.Small) { Color = TextColor.Muted });
            var source = entry.Source;
            PageButtons.Add(row.Add(new Button(null, () => _host.OpenInBrowser(source), "external")
            {
                Style = ButtonStyle.Flat,
                Tooltip = TextRef.Of("credits.open.tooltip"),
                VerticalAlignment = Alignment.Center,
            }));
        }
    }

    /// <summary>Shrinks the list on short windows (or large interface scales) so Back stays on screen.</summary>
    private void FitList()
    {
        var ui = _host.Ui;
        var available = ui.ViewportSize.Y / MathF.Max(ui.Scale, 0.01f) - Chrome;
        _list.MaxHeight = available > 0 ? Math.Clamp(available, 120, ListHeight) : ListHeight;
    }

    /// <summary>A proper noun shown as it is in every language.</summary>
    private static TextRef Plain(string text) => TextRef.Dynamic(() => 0, _ => text);
}
