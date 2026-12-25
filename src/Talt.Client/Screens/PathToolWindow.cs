using Talt.Client.Construction;
using Talt.Client.Localization;
using Talt.Client.Ui;
using Talt.Client.Ui.Widgets;
using Talt.Client.Ui.Windows;
using Talt.Core.Construction;
using Talt.Core.Rails;

namespace Talt.Client.Screens;

/// <summary>
/// The path options of the track, road and motorway tools (playtest 2026-11-30), in the style of the rail station
/// window: automatic routing or a fixed direction (north–south, east–west and the two diagonals; roads have diagonal
/// links too), and free 90° turns with a warning that corners slow vehicles. The choices live in
/// <see cref="PathToolOptions"/>, so closing the window keeps them; every change plans the preview again. GPU-free to
/// build (tests use it).
/// </summary>
internal static class PathToolWindow
{
    /// <summary>Window kind, used by the single-instance rule.</summary>
    public const string Kind = "pathToolOptions";

    public static UiWindow Create(UiContext ui, bool rail, RailRules railRules)
    {
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(railRules);
        var window = new UiWindow(Kind, TextRef.Of(rail ? "pathOptions.title.rail" : "pathOptions.title.road")) { SingleInstance = true };
        var theme = ui.Theme;
        window.Position = new System.Numerics.Vector2(
            (30 + (5 * theme.ToolbarWidth) + 12) * ui.Scale,
            (theme.TopBarHeight + 8) * ui.Scale);
        var content = new StackPanel(Orientation.Vertical) { Spacing = 6 };
        content.Add(new Label(TextRef.Of("pathOptions.intro")) { Color = TextColor.Muted, Wrap = true, Width = 320 });

        var row = content.Add(new StackPanel(Orientation.Horizontal) { Spacing = 4 });
        row.Add(new Label(TextRef.Of("pathOptions.direction")) { Width = 110 });
        foreach (var direction in PathToolOptions.Directions)
        {
            var d = direction;
            row.Add(new Button(TextRef.Of(PathToolOptions.NameKey(d) + ".short"), () => PathToolOptions.SetDirection(d))
            {
                Tooltip = TextRef.Of(PathToolOptions.NameKey(d) + ".tooltip"),
                IsSelected = () => PathToolOptions.Direction == d,
                ShortcutAction = d == PathDirection.Automatic ? "pathDirection" : null,
            });
        }

        content.Add(new Checkbox(TextRef.Of("pathOptions.freeTurns"), () => PathToolOptions.FreeTurns, PathToolOptions.SetFreeTurns)
        {
            Tooltip = TextRef.Of(rail ? "pathOptions.freeTurns.tooltip.rail" : "pathOptions.freeTurns.tooltip.road"),
            ShortcutAction = "pathFreeTurns",
        });
        content.Add(new Label(TextRef.Dynamic(() => PathToolOptions.Version, s => Warning(s, rail, railRules)))
        {
            Color = TextColor.Accent,
            Wrap = true,
            Width = 320,
        });
        content.Add(new Label(TextRef.Of("pathOptions.keys")) { Color = TextColor.Muted, Wrap = true, Width = 320 });
        window.Content = content;
        return window;
    }

    /// <summary>The warning under the options: corners slow vehicles (only while free turns are on), or rail corners are off.</summary>
    internal static string Warning(Strings s, bool rail, RailRules railRules)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(railRules);
        if (rail && !railRules.SharpCornersAllowed)
        {
            return s.Get("pathOptions.warning.cornersOff");
        }

        if (!PathToolOptions.FreeTurns)
        {
            return rail ? s.Format("pathOptions.warning.railCorners", ("speed", railRules.SharpCornerSpeedKmh.ToString(s.Culture))) : string.Empty;
        }

        return rail
            ? s.Format("pathOptions.warning.railFree", ("speed", railRules.SharpCornerSpeedKmh.ToString(s.Culture)))
            : s.Get("pathOptions.warning.roadFree");
    }
}
