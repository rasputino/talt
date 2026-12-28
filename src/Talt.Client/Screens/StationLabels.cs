using System.Globalization;
using System.Numerics;
using System.Text;
using Talt.Client.Localization;
using Talt.Client.Ui;
using Talt.Client.Ui.Font;
using Talt.Client.Ui.Widgets;
using Talt.Core.Stations;
using Talt.Core.Terrain;
using Talt.Core.Towns;

namespace Talt.Client.Screens;

/// <summary>
/// Name plates above the player's stations, optionally with the cargo waiting there (map labels, feature 010).
/// Every frame <see cref="Update"/> projects the stations near the camera; <see cref="DrawSelf"/> then places at
/// most <see cref="MaxLabels"/> plates, skipping any that would cover a town plate or another station plate.
/// Names and cargo texts are cached per day and rebuilt only when the station set, the language or the day
/// changes. Cargo is a group figure, so it is shown once per group, at the group's key station. Before the name,
/// one font-sized icon per piece kind the station is made of (bus stop, truck stop, rail, dock, airport, or a
/// warehouse) shows at a glance what was joined into it.
/// </summary>
internal sealed class StationLabels : Widget
{
    public const int MaxLabels = 64;

    /// <summary>Maximum cargo rows in one plate; the rest are summarised as "+N more".</summary>
    private const int MaxCargos = 3;

    /// <summary>Height of the plate's anchor above the station centre's ground (world units).</summary>
    private const float AnchorHeight = 7f;

    /// <summary>Icon of each <see cref="StationPieceKind"/>, in bit order.</summary>
    private static readonly string[] PieceKindIcons = ["busStop", "truckStop", "railStation", "dock", "smallAirport"];

    private const string WarehouseIcon = "warehouse";

    private readonly StationRegistry _stations;
    private readonly TownRegistry? _towns;
    private readonly Heightmap _ground;
    private readonly int _companyId;
    private readonly TownLabels? _townLabels;
    private readonly RectF[] _placed = new RectF[MaxLabels];
    private readonly int[] _placedSlot = new int[MaxLabels];
    private int[] _order;
    private Vector2[] _screen;
    private bool[] _visible;
    private string?[] _name;
    private string?[] _cargo;
    private int[] _kinds;
    private bool[] _textReady;
    private Strings? _textStrings;
    private int _textDay = -1;
    private int _textVersion = -1;
    private int _orderVersion = -1;
    private int _orderCount;
    private int _placedCount;

    public StationLabels(
        StationRegistry stations,
        TownRegistry? towns,
        Heightmap ground,
        int companyId,
        TownLabels? townLabels = null)
    {
        _stations = stations ?? throw new ArgumentNullException(nameof(stations));
        _towns = towns;
        _ground = ground ?? throw new ArgumentNullException(nameof(ground));
        _companyId = companyId;
        _townLabels = townLabels;
        var capacity = Math.Max(1, stations.Count);
        _order = new int[capacity];
        _screen = new Vector2[capacity];
        _visible = new bool[capacity];
        _name = new string?[capacity];
        _cargo = new string?[capacity];
        _kinds = new int[capacity];
        _textReady = new bool[capacity];
    }

    /// <summary>Whether the station names are drawn (on at first).</summary>
    public bool ShowNames { get; set; } = true;

    /// <summary>Whether the cargo waiting at each station is drawn under its name (off at first).</summary>
    public bool ShowCargo { get; set; }

    /// <summary>Number of plates drawn in the last frame.</summary>
    public int PlacedCount => _placedCount;

    /// <summary>The waiting-cargo line of a station, for tests; null when none waits there.</summary>
    internal string? CargoLine(Strings strings, int stationId) => CargoText(strings, stationId);

    /// <summary>
    /// Bit set of the icons on a station's plate: bits 0–4 the <see cref="StationPieceKind"/>s of its pieces, bit 5
    /// a warehouse. Never 0 for a station that exists.
    /// </summary>
    internal static int IconKinds(StationRegistry stations, int slot) =>
        stations.KindAt(slot) == StationKind.Warehouse ? 1 << PieceKindIcons.Length : stations.PieceKindsAt(slot);

    /// <summary>Icon name of bit <paramref name="bit"/> of <see cref="IconKinds"/>.</summary>
    internal static string IconName(int bit) => bit < PieceKindIcons.Length ? PieceKindIcons[bit] : WarehouseIcon;

    /// <summary>
    /// Projects the centres of the player's stations for this frame (framebuffer pixels). Stations beyond the fog
    /// or behind the camera are hidden. Allocates nothing once the arrays grew to the station count.
    /// </summary>
    public void Update(Matrix4x4 viewProjection, Vector2 viewport, Vector3 cameraPosition, float fogDistance)
    {
        EnsureCapacity();
        RefreshOrder();
        var limit = fogDistance * 1.2f;
        var limitSquared = limit * limit;
        for (var slot = 0; slot < _stations.Count; slot++)
        {
            if (!IsShown(slot))
            {
                _visible[slot] = false;
                continue;
            }

            _stations.TryGetCentre(_stations.IdAt(slot), out var cx, out var cz);
            var world = new Vector3(cx + 0.5f, _ground.Get(cx, cz) + AnchorHeight, cz + 0.5f);
            var dx = world.X - cameraPosition.X;
            var dy = world.Y - cameraPosition.Y;
            var dz = world.Z - cameraPosition.Z;
            _visible[slot] = (dx * dx) + (dy * dy) + (dz * dz) <= limitSquared
                && TownLabels.TryProject(viewProjection, viewport, world, out _screen[slot]);
        }
    }

    /// <summary>The station whose plate is under a cursor position (framebuffer pixels), or −1.</summary>
    public int StationUnder(Vector2 cursor)
    {
        for (var i = _placedCount - 1; i >= 0; i--)
        {
            var r = _placed[i];
            if (cursor.X >= r.X && cursor.X <= r.Right && cursor.Y >= r.Y && cursor.Y <= r.Bottom)
            {
                return _stations.IdAt(_placedSlot[i]);
            }
        }

        return -1;
    }

    /// <summary>True when a plate already drawn this frame overlaps <paramref name="rect"/> (depot labels yield to stations).</summary>
    public bool OverlapsPlaced(in RectF rect)
    {
        for (var i = 0; i < _placedCount; i++)
        {
            if (TownLabels.Overlaps(rect, _placed[i]))
            {
                return true;
            }
        }

        return false;
    }

    protected override Vector2 MeasureCore(UiContext ui, Vector2 available) => Vector2.Zero;

    protected override void DrawSelf(UiContext ui, UiDrawList list)
    {
        _placedCount = 0;
        if (!ShowNames && !ShowCargo)
        {
            return;
        }

        EnsureCapacity();
        RefreshOrder();
        RefreshTexts(ui.Strings);
        var nameSize = ui.FontSize(TextSize.Body);
        var cargoSize = ui.FontSize(TextSize.Small);
        var nameLine = MathF.Ceiling(TextLayout.LineHeight(ui.Font, nameSize));
        var cargoLine = MathF.Ceiling(TextLayout.LineHeight(ui.Font, cargoSize));
        var gap = 1f * ui.Scale;
        var padX = 6f * ui.Scale;
        var padY = 2f * ui.Scale;
        var icon = MathF.Round(nameSize);
        var iconGap = MathF.Round(2f * ui.Scale);
        var theme = ui.Theme;
        for (var order = 0; order < _orderCount; order++)
        {
            if (_placedCount == MaxLabels)
            {
                break;
            }

            var slot = _order[order];
            if (!_visible[slot])
            {
                continue;
            }

            BuildText(slot, ui.Strings);
            var name = ShowNames ? _name[slot] : null;
            var cargo = ShowCargo ? _cargo[slot] : null;
            if (name is null && cargo is null)
            {
                continue;
            }

            var icons = name is null ? 0 : System.Numerics.BitOperations.PopCount((uint)_kinds[slot]);
            var iconsWidth = icons * (icon + iconGap);
            var width = MathF.Ceiling(MathF.Max(
                name is null ? 0f : iconsWidth + TextLayout.Measure(ui.Font, name, nameSize),
                cargo is null ? 0f : TextLayout.Measure(ui.Font, cargo, cargoSize))) + (2 * padX);
            var height = (2 * padY)
                + (name is null ? 0f : nameLine)
                + (cargo is null ? 0f : cargoLine + (name is null ? 0f : gap));
            var anchor = _screen[slot];
            var rect = new RectF(MathF.Round(anchor.X - (width / 2f)), MathF.Round(anchor.Y - height), width, height);
            var free = !(_townLabels?.OverlapsPlaced(rect) ?? false);
            for (var i = 0; i < _placedCount && free; i++)
            {
                free = !TownLabels.Overlaps(rect, _placed[i]);
            }

            if (!free)
            {
                continue;
            }

            _placedSlot[_placedCount] = slot;
            _placed[_placedCount++] = rect;
            list.AddPanel(rect, theme.Panel, theme.PanelBorder, MathF.Max(1f, ui.Scale), 3f * ui.Scale);
            var textY = rect.Y + padY;
            if (name is not null)
            {
                var x = rect.X + padX;
                var iconY = MathF.Round(textY + ((nameLine - icon) / 2f));
                for (var kinds = _kinds[slot]; kinds != 0; kinds &= kinds - 1)
                {
                    var bit = System.Numerics.BitOperations.TrailingZeroCount(kinds);
                    list.AddIcon(ui.Icons.Get(IconName(bit)), new RectF(x, iconY, icon, icon), UiColor.White);
                    x += icon + iconGap;
                }

                list.AddText(ui.Font, name, new Vector2(x, textY), nameSize, theme.Text);
                textY += nameLine + gap;
            }

            if (cargo is not null)
            {
                list.AddText(ui.Font, cargo, new Vector2(rect.X + padX, textY), cargoSize,
                    name is null ? theme.Text : theme.TextMuted);
            }
        }
    }

    private bool IsShown(int slot) => _companyId < 0 || _stations.OwnerAt(slot) == _companyId;

    private void EnsureCapacity()
    {
        var count = _stations.Count;
        if (_order.Length >= count)
        {
            return;
        }

        var capacity = Math.Max(count, _order.Length * 2);
        Array.Resize(ref _order, capacity);
        Array.Resize(ref _screen, capacity);
        Array.Resize(ref _visible, capacity);
        Array.Resize(ref _name, capacity);
        Array.Resize(ref _cargo, capacity);
        Array.Resize(ref _kinds, capacity);
        Array.Resize(ref _textReady, capacity);
        _orderVersion = -1;
        _textVersion = -1;
    }

    /// <summary>Rebuilds the slot list when stations were built, removed or renamed (same version).</summary>
    private void RefreshOrder()
    {
        if (_orderVersion == _stations.Version)
        {
            return;
        }

        _orderVersion = _stations.Version;
        _orderCount = 0;
        for (var slot = 0; slot < _stations.Count; slot++)
        {
            if (IsShown(slot))
            {
                _order[_orderCount++] = slot;
            }
        }
    }

    /// <summary>Clears the cached texts when the day, the station set or the language changes.</summary>
    private void RefreshTexts(Strings strings)
    {
        if (_textDay == _stations.Today && _textVersion == _stations.Version && ReferenceEquals(strings, _textStrings))
        {
            return;
        }

        _textDay = _stations.Today;
        _textVersion = _stations.Version;
        _textStrings = strings;
        Array.Clear(_name);
        Array.Clear(_cargo);
        Array.Clear(_textReady);
    }

    /// <summary>Builds (once per version) the plate texts of a visible station.</summary>
    private void BuildText(int slot, Strings strings)
    {
        if (_textReady[slot])
        {
            return;
        }

        _textReady[slot] = true;
        var stationId = _stations.IdAt(slot);
        _name[slot] = StationWindow.Name(strings, _stations, _towns, stationId);
        _cargo[slot] = CargoText(strings, stationId);
        _kinds[slot] = IconKinds(_stations, slot);
    }

    /// <summary>
    /// "24 Passengers · 3 Mail" for the cargo waiting at the station's group, or null when none waits. Only the
    /// group's key station shows the figure: waiting cargo belongs to the whole group.
    /// </summary>
    private string? CargoText(Strings strings, int stationId)
    {
        var group = _stations.GroupOf(stationId);
        if (group < 0 || _stations.GroupKeyAt(group) != stationId)
        {
            return null;
        }

        var content = _stations.Content;
        StringBuilder? builder = null;
        var shown = 0;
        var extra = 0;
        for (var cargo = 0; cargo < content.CargoCount; cargo++)
        {
            var amount = _stations.WaitingAt(stationId, cargo);
            if (amount <= 0)
            {
                continue;
            }

            if (shown == MaxCargos)
            {
                extra++;
                continue;
            }

            builder ??= new StringBuilder();
            if (shown > 0)
            {
                builder.Append(" · ");
            }

            builder.Append(strings.Format("map.station.cargo.amount",
                ("amount", amount.ToString("N0", strings.Culture)),
                ("cargo", strings.Get(content.Cargo(cargo).NameKey))));
            shown++;
        }

        if (builder is null)
        {
            return null;
        }

        if (extra > 0)
        {
            builder.Append(" · ");
            builder.Append(strings.Format("map.station.cargo.more", ("count", extra.ToString(CultureInfo.InvariantCulture))));
        }

        return builder.ToString();
    }
}
