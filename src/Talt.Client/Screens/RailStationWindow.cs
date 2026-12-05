using System.Globalization;
using Talt.Client.Construction;
using Talt.Client.Ui;
using Talt.Client.Ui.Widgets;
using Talt.Client.Ui.Windows;
using Talt.Core.Rails;
using Talt.Core.Stations;

namespace Talt.Client.Screens;

/// <summary>
/// The rail station tool's options (playtest review, group C): the data's station type, platforms, platform length
/// and orientation, in their own window outside the toolbar. The choices live in <see cref="RailToolOptions"/>, so
/// closing the window keeps them and selecting the tool again reopens it; every change bumps its version, which
/// plans the preview again with the new shape, cost and validity. GPU-free to build (tests use it).
/// </summary>
internal static class RailStationWindow
{
    /// <summary>Window kind, used by the single-instance rule.</summary>
    public const string Kind = "railStationOptions";

    public static UiWindow Create(UiContext ui, StationRules stationRules, RailRules railRules)
    {
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(stationRules);
        ArgumentNullException.ThrowIfNull(railRules);
        var window = new UiWindow(Kind, TextRef.Of("railStationOptions.title")) { SingleInstance = true };

        // Just right of the five toolbar columns, level with them, so it never covers the tool button that opened it.
        var theme = ui.Theme;
        window.Position = new System.Numerics.Vector2(
            (30 + (5 * theme.ToolbarWidth) + 12) * ui.Scale,
            (theme.TopBarHeight + 8) * ui.Scale);
        var content = new StackPanel(Orientation.Vertical) { Spacing = 6 };
        content.Add(new Label(TextRef.Of("railStationOptions.intro")) { Color = TextColor.Muted, Wrap = true, Width = 280 });
        AddTypeRow(content, stationRules);
        AddStepper(content, "railStationOptions.platforms",
            () => RailToolOptions.Platforms,
            delta => RailToolOptions.NudgePlatforms(railRules, delta),
            "railStationOptions.platforms.decrease.tooltip", "railStationOptions.platforms.increase.tooltip");
        AddStepper(content, "railStationOptions.length",
            () => RailToolOptions.Length,
            delta => RailToolOptions.NudgeLength(railRules, delta),
            "railStationOptions.length.decrease.tooltip", "railStationOptions.length.increase.tooltip");

        // Orientation: the value follows the axis; the rotate button (and its key) turn it at once.
        var orientation = Row(content, "railStationOptions.orientation");
        orientation.Add(new Label(TextRef.Dynamic(
            () => RailToolOptions.Version,
            s => s.Get(RailToolOptions.Axis == 0 ? "rail.axis.x" : "rail.axis.z"))) { Fill = true });
        orientation.Add(new Button(TextRef.Of("railStationOptions.rotate"), RailToolOptions.Rotate)
        {
            Icon = "rotate",
            Tooltip = TextRef.Of("railStationOptions.rotate.tooltip"),
            ShortcutAction = "rotatePlacement",
        });

        content.Add(new Label(TextRef.Dynamic(
            () => RailToolOptions.Version,
            s => s.Format(
                "railStationOptions.limits",
                ("platforms", RailToolOptions.MaxPlatforms(railRules).ToString(s.Culture)),
                ("length", RailToolOptions.MaxLength(railRules).ToString(s.Culture))))) { Color = TextColor.Muted, Wrap = true, Width = 280 });
        window.Content = content;
        return window;
    }

    /// <summary>
    /// Shows the station type the data gives a rail station (a rail platform). <c>stations.json</c> has a single rail
    /// piece, so there is nothing to choose; a list appears here the day the data offers more than one.
    /// </summary>
    private static void AddTypeRow(StackPanel content, StationRules rules)
    {
        var type = rules.FindPiece(StationPieceKind.Rail, StationPieceForm.Platform);
        if (type < 0)
        {
            return;
        }

        Row(content, "railStationOptions.type").Add(new Label(TextRef.Of(rules.Pieces[type].NameKey)) { Fill = true });
    }

    /// <summary>A number with − and + buttons, kept within the data limits by the option itself.</summary>
    private static void AddStepper(StackPanel content, string labelKey, Func<int> value, Action<int> nudge, string decreaseTooltip, string increaseTooltip)
    {
        var row = Row(content, labelKey);
        row.Add(new Button(TextRef.Of("railStationOptions.less"), () => nudge(-1)) { Icon = "minus", Tooltip = TextRef.Of(decreaseTooltip) });
        row.Add(new Label(TextRef.Dynamic(
            () => RailToolOptions.Version,
            _ => value().ToString(CultureInfo.InvariantCulture)), TextSize.Title)
        {
            Width = 32,
            TextAlignment = Alignment.Center,
        });
        row.Add(new Button(TextRef.Of("railStationOptions.more"), () => nudge(1)) { Icon = "plus", Tooltip = TextRef.Of(increaseTooltip) });
    }

    private static StackPanel Row(StackPanel content, string labelKey)
    {
        var row = content.Add(new StackPanel(Orientation.Horizontal) { Spacing = 8 });
        row.Add(new Label(TextRef.Of(labelKey)) { Width = 150 });
        return row;
    }
}
