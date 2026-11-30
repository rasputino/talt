using Talt.Client.Ui;
using Talt.Client.Ui.Widgets;

namespace Talt.Client.Screens;

/// <summary>One model offered in a purchase grid.</summary>
/// <param name="ModelKey">Its <c>models.json</c> key (picture), also its identity in the grid.</param>
/// <param name="Paint">Vehicle colour that tints the model's paint voxels.</param>
/// <param name="Group">Tab it belongs to (0 when the grid has no tabs).</param>
/// <param name="Retired">No longer sold: dimmed and sorted last (kept for its replacement rule).</param>
/// <param name="Index">Index of the model in its rules.</param>
internal sealed record CatalogItem(string ModelKey, uint Paint, int Group, bool Retired, TextRef Name, TextRef Caption, TextRef Tooltip, int Index);

/// <summary>
/// A purchase catalog as a grid of tiles with model pictures (playtest review E): optional tabs (locomotives and
/// wagons), the tiles of the chosen tab, and under them the selected model's details and buy buttons. The items are
/// listed again when <c>version</c> changes (the year, for era availability); selecting only rebuilds the details.
/// </summary>
internal static class CatalogGrid
{
    /// <summary>Tiles per row.</summary>
    public const int Columns = 5;

    private const float Spacing = 4f;

    public static float GridWidth => (Columns * CatalogTile.TileWidth) + ((Columns - 1) * Spacing);

    public static void Add(StackPanel parent, GameSession session, Func<long> version, Func<List<CatalogItem>> listItems,
        IReadOnlyList<string>? tabKeys, Action<StackPanel, CatalogItem> detail, string emptyKey = "intermodal.noOffer")
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(session);
        var group = 0;
        var selectedKey = string.Empty;
        var selection = 0L;
        var items = new List<CatalogItem>();

        if (tabKeys is { Count: > 1 })
        {
            var tabs = parent.Add(new StackPanel(Orientation.Horizontal) { Spacing = 4 });
            for (var t = 0; t < tabKeys.Count; t++)
            {
                var tab = t;
                tabs.Add(new Button(TextRef.Of(tabKeys[t]), () =>
                {
                    group = tab;
                    selection++;
                })
                { IsSelected = () => group == tab, MinWidth = 120 });
            }
        }

        CatalogItem? Selected()
        {
            CatalogItem? first = null;
            foreach (var item in items)
            {
                if (item.Group != group)
                {
                    continue;
                }

                if (item.ModelKey == selectedKey)
                {
                    return item;
                }

                first ??= item;
            }

            return first;
        }

        parent.Add(new RebuildingPanel(() => version() ^ ((long)group << 48), panel =>
        {
            items.Clear();
            items.AddRange(listItems());
            var grid = panel.Add(new WrapPanel { Spacing = Spacing, Width = GridWidth, Margin = new Thickness(0, 2, 0, 2) });
            foreach (var item in items)
            {
                if (item.Group != group)
                {
                    continue;
                }

                grid.Add(new CatalogTile(session.CatalogModels, item.ModelKey, item.Paint, item.Name, item.Caption, () =>
                {
                    selectedKey = item.ModelKey;
                    selection++;
                })
                {
                    Tooltip = item.Tooltip,
                    Dimmed = item.Retired,
                    IsSelected = () => ReferenceEquals(Selected(), item),
                });
            }

            if (grid.ChildCount == 0)
            {
                panel.Add(new Label(TextRef.Of(emptyKey)) { Color = TextColor.Muted });
            }
        }));

        parent.Add(new RebuildingPanel(() => version() ^ ((long)group << 48) ^ (selection << 52), panel =>
        {
            if (Selected() is { } item)
            {
                panel.Add(new Label(item.Name, TextSize.Title) { Margin = new Thickness(0, 4, 0, 0) });
                detail(panel, item);
            }
        }));
    }
}
