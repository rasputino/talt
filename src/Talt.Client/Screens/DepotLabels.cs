using System.Numerics;
using Talt.Client.Localization;
using Talt.Client.Ui;
using Talt.Client.Ui.Font;
using Talt.Client.Ui.Widgets;
using Talt.Core.Rails;
using Talt.Core.Terrain;
using Talt.Core.Towns;
using Talt.Core.Vehicles;

namespace Talt.Client.Screens;

/// <summary>
/// Name plates above the player's road and rail depots, with the icon of their kind. They work like
/// <see cref="StationLabels"/>: <see cref="Update"/> projects the depots near the camera every frame and
/// <see cref="DrawSelf"/> places at most <see cref="MaxLabels"/> plates, skipping any that would cover a town, a
/// station or another depot plate. Names are built when first drawn and dropped when a depot is built or removed or
/// the language changes. Road depots come first in the arrays, rail depots after them.
/// </summary>
internal sealed class DepotLabels : Widget
{
    public const int MaxLabels = 64;

    /// <summary>Height of the plate's anchor above the depot's ground (world units).</summary>
    private const float AnchorHeight = 4f;

    private readonly DepotRegistry? _road;
    private readonly RailDepotRegistry _rail;
    private readonly TownRegistry? _towns;
    private readonly Heightmap _ground;
    private readonly int _mapWidth;
    private readonly int _companyId;
    private readonly TownLabels? _townLabels;
    private readonly StationLabels? _stationLabels;
    private readonly RectF[] _placed = new RectF[MaxLabels];
    private readonly (bool Rail, int Id)[] _placedDepot = new (bool Rail, int Id)[MaxLabels];
    private Vector2[] _screen = [];
    private bool[] _visible = [];
    private string?[] _name = [];
    private Strings? _nameStrings;
    private int _roadVersion = -1;
    private int _railVersion = -1;
    private int _placedCount;

    public DepotLabels(
        DepotRegistry? road,
        RailDepotRegistry rail,
        TownRegistry? towns,
        Heightmap ground,
        int mapWidth,
        int companyId,
        TownLabels? townLabels = null,
        StationLabels? stationLabels = null)
    {
        _road = road;
        _rail = rail ?? throw new ArgumentNullException(nameof(rail));
        _towns = towns;
        _ground = ground ?? throw new ArgumentNullException(nameof(ground));
        _mapWidth = mapWidth;
        _companyId = companyId;
        _townLabels = townLabels;
        _stationLabels = stationLabels;
    }

    /// <summary>Whether the depot names are drawn (on at first).</summary>
    public bool ShowNames { get; set; } = true;

    /// <summary>Number of plates drawn in the last frame.</summary>
    public int PlacedCount => _placedCount;

    private int RoadCount => _road?.Count ?? 0;

    /// <summary>
    /// Projects the player's depots for this frame (framebuffer pixels). Depots beyond the fog or behind the camera
    /// are hidden. Allocates only when a depot was built or removed.
    /// </summary>
    public void Update(Matrix4x4 viewProjection, Vector2 viewport, Vector3 cameraPosition, float fogDistance)
    {
        Refresh();
        if (!ShowNames)
        {
            return;
        }

        var limit = fogDistance * 1.2f;
        var roadCount = RoadCount;
        for (var i = 0; i < roadCount + _rail.Count; i++)
        {
            var rail = i >= roadCount;
            var tile = rail ? _rail.TileAt(i - roadCount) : _road!.TileAt(i);
            var owner = rail ? _rail.OwnerAt(i - roadCount) : _road!.OwnerAt(i);
            var x = tile % _mapWidth;
            var z = tile / _mapWidth;
            var world = new Vector3(x + 0.5f, _ground.Get(x, z) + AnchorHeight, z + 0.5f);
            _visible[i] = owner == _companyId
                && Vector3.DistanceSquared(world, cameraPosition) <= limit * limit
                && TownLabels.TryProject(viewProjection, viewport, world, out _screen[i]);
        }
    }

    /// <summary>The depot whose plate is under a cursor position (framebuffer pixels).</summary>
    public bool TryGetUnder(Vector2 cursor, out bool rail, out int depotId)
    {
        for (var i = _placedCount - 1; i >= 0; i--)
        {
            var r = _placed[i];
            if (cursor.X >= r.X && cursor.X <= r.Right && cursor.Y >= r.Y && cursor.Y <= r.Bottom)
            {
                (rail, depotId) = _placedDepot[i];
                return true;
            }
        }

        rail = false;
        depotId = -1;
        return false;
    }

    protected override Vector2 MeasureCore(UiContext ui, Vector2 available) => Vector2.Zero;

    protected override void DrawSelf(UiContext ui, UiDrawList list)
    {
        _placedCount = 0;
        if (!ShowNames)
        {
            return;
        }

        Refresh();
        if (!ReferenceEquals(ui.Strings, _nameStrings))
        {
            _nameStrings = ui.Strings;
            Array.Clear(_name);
        }

        var size = ui.FontSize(TextSize.Body);
        var lineHeight = MathF.Ceiling(TextLayout.LineHeight(ui.Font, size));
        var padX = 6f * ui.Scale;
        var padY = 2f * ui.Scale;
        var icon = MathF.Round(size);
        var iconGap = MathF.Round(2f * ui.Scale);
        var theme = ui.Theme;
        var roadCount = RoadCount;
        for (var i = 0; i < roadCount + _rail.Count && _placedCount < MaxLabels; i++)
        {
            if (!_visible[i])
            {
                continue;
            }

            var rail = i >= roadCount;
            var id = rail ? _rail.IdAt(i - roadCount) : _road!.IdAt(i);
            var name = _name[i] ??= rail
                ? DepotNames.Rail(ui.Strings, _rail, _towns, _mapWidth, id)
                : DepotNames.Road(ui.Strings, _road!, _towns, _mapWidth, id);
            var width = MathF.Ceiling(icon + iconGap + TextLayout.Measure(ui.Font, name, size)) + (2 * padX);
            var height = lineHeight + (2 * padY);
            var anchor = _screen[i];
            var rect = new RectF(MathF.Round(anchor.X - (width / 2f)), MathF.Round(anchor.Y - height), width, height);
            if (!IsFree(rect))
            {
                continue;
            }

            _placedDepot[_placedCount] = (rail, id);
            _placed[_placedCount++] = rect;
            list.AddPanel(rect, theme.Panel, theme.PanelBorder, MathF.Max(1f, ui.Scale), 3f * ui.Scale);
            var iconY = MathF.Round(rect.Y + padY + ((lineHeight - icon) / 2f));
            list.AddIcon(ui.Icons.Get(rail ? "railDepot" : "depot"), new RectF(rect.X + padX, iconY, icon, icon), UiColor.White);
            list.AddText(ui.Font, name, new Vector2(rect.X + padX + icon + iconGap, rect.Y + padY), size, theme.Text);
        }
    }

    private bool IsFree(in RectF rect)
    {
        if ((_townLabels?.OverlapsPlaced(rect) ?? false) || (_stationLabels?.OverlapsPlaced(rect) ?? false))
        {
            return false;
        }

        for (var i = 0; i < _placedCount; i++)
        {
            if (TownLabels.Overlaps(rect, _placed[i]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Drops the cached names and positions when a depot was built or removed: slots move, and a new neighbour can
    /// change whether a name needs its number.
    /// </summary>
    private void Refresh()
    {
        var roadVersion = _road?.Version ?? 0;
        if (_roadVersion == roadVersion && _railVersion == _rail.Version)
        {
            return;
        }

        _roadVersion = roadVersion;
        _railVersion = _rail.Version;
        var count = RoadCount + _rail.Count;
        if (_screen.Length < count)
        {
            var capacity = Math.Max(count, _screen.Length * 2);
            _screen = new Vector2[capacity];
            _visible = new bool[capacity];
            _name = new string?[capacity];
        }

        Array.Clear(_visible);
        Array.Clear(_name);
    }
}
