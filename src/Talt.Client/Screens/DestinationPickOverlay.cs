using System.Numerics;
using Talt.Client.Ui;
using Talt.Client.Ui.Font;
using Talt.Client.Ui.Widgets;
using Talt.Core.Simulation;
using Talt.Core.Stations;
using Talt.Core.Terrain;
using Talt.Core.Vehicles;

namespace Talt.Client.Screens;

/// <summary>
/// Marks the stations a vehicle can still add as destinations while its window is in map-pick mode (feature 023):
/// one amber ring with a plus over the centre of every station of the company that <see cref="VehicleDestinations.StationProblem"/>
/// accepts and that the insertion point would not merge as an adjacent repeat, so the player sees exactly which
/// stations a click can add. The name of the ring under the cursor is shown above it. The candidate list is rebuilt
/// only when the target vehicle, its list or the stations change; projection runs every frame without allocating.
/// </summary>
internal sealed class DestinationPickOverlay : Widget
{
    /// <summary>Height of the ring above the station centre's ground (world units).</summary>
    private const float AnchorHeight = 3f;

    private readonly GameSimulation _simulation;
    private readonly StationRegistry _stations;
    private readonly Heightmap _ground;
    private readonly List<Candidate> _candidates = [];
    private Vector2[] _screen = new Vector2[16];
    private bool[] _onScreen = new bool[16];
    private int _builtTargetKind = -1;
    private int _builtTargetId = int.MinValue;
    private int _builtStationVersion = -1;
    private int _builtListId = int.MinValue;
    private int _builtInsertAt = int.MinValue;
    private int _hovered = -1;
    private int _nameStation = -1;
    private int _nameVersion = -1;
    private int _nameLanguage = -1;
    private string? _nameText;

    public DestinationPickOverlay(GameSimulation simulation, StationRegistry stations, Heightmap ground)
    {
        _simulation = simulation ?? throw new ArgumentNullException(nameof(simulation));
        _stations = stations ?? throw new ArgumentNullException(nameof(stations));
        _ground = ground ?? throw new ArgumentNullException(nameof(ground));
        Visible = false;
    }

    /// <summary>Stations highlighted in the last frame (for tests).</summary>
    internal int CandidateCount => _candidates.Count;

    /// <summary>Whether <paramref name="stationId"/> is highlighted (for tests).</summary>
    internal bool IsCandidate(int stationId)
    {
        foreach (var candidate in _candidates)
        {
            if (candidate.StationId == stationId)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Targets <paramref name="vehicle"/> (null ends the pick mode) and projects its candidate stations for this frame.
    /// <paramref name="insertAt"/> is the row the next station would take (−1 appends), so stations the list would
    /// merge as an adjacent repeat are not offered.
    /// </summary>
    public void Update(VehicleRef? vehicle, int insertAt, int hoveredStation, Matrix4x4 viewProjection, Vector2 viewport)
    {
        _hovered = hoveredStation;
        if (vehicle is not { } target || VehicleDestinations.OwnerOf(_simulation, target) is null)
        {
            Visible = false;
            return;
        }

        var list = VehicleDestinations.ListIdOf(_simulation, target);
        if (_builtTargetKind != (int)target.Kind || _builtTargetId != target.Id
            || _builtStationVersion != _stations.Version || _builtListId != list || _builtInsertAt != insertAt)
        {
            Rebuild(target, list, insertAt);
        }

        Visible = _candidates.Count > 0;
        if (!Visible)
        {
            return;
        }

        for (var i = 0; i < _candidates.Count; i++)
        {
            _onScreen[i] = TownLabels.TryProject(viewProjection, viewport, _candidates[i].World, out _screen[i]);
        }
    }

    private void Rebuild(VehicleRef target, int list, int insertAt)
    {
        _builtTargetKind = (int)target.Kind;
        _builtTargetId = target.Id;
        _builtStationVersion = _stations.Version;
        _builtListId = list;
        _builtInsertAt = insertAt;
        _candidates.Clear();
        var owner = VehicleDestinations.OwnerOf(_simulation, target);
        if (owner is not { } company)
        {
            return;
        }

        var rows = VehicleDestinations.RowsOf(_simulation, target);
        if (rows.Length >= DestinationListRegistry.MaxDestinations)
        {
            return;
        }

        var index = insertAt < 0 ? rows.Length : Math.Min(insertAt, rows.Length);
        for (var slot = 0; slot < _stations.Count; slot++)
        {
            if (_stations.OwnerAt(slot) != company)
            {
                continue;
            }

            var stationId = _stations.IdAt(slot);
            if (VehicleDestinations.StationProblem(_simulation, target, stationId) is not null
                || DestinationSequence.InsertWouldDuplicate(rows, index, stationId)
                || !_stations.TryGetCentre(stationId, out var x, out var z))
            {
                continue;
            }

            var world = new Vector3(x + 0.5f, _ground.Get(x + 0.5f, z + 0.5f) + AnchorHeight, z + 0.5f);
            _candidates.Add(new Candidate(stationId, world));
        }

        if (_screen.Length < _candidates.Count)
        {
            _screen = new Vector2[_candidates.Count];
            _onScreen = new bool[_candidates.Count];
        }
    }

    protected override Vector2 MeasureCore(UiContext ui, Vector2 available) => Vector2.Zero;

    protected override void DrawSelf(UiContext ui, UiDrawList list)
    {
        var scale = ui.Scale;
        var radius = 9f * scale;
        var border = MathF.Max(1f, 2f * scale);
        var accent = ui.Theme.Accent;
        var fill = ui.Theme.Panel.WithAlpha(0.55f);
        var arm = radius * 0.45f;
        var thickness = MathF.Max(1f, 1.5f * scale);
        for (var i = 0; i < _candidates.Count; i++)
        {
            if (!_onScreen[i])
            {
                continue;
            }

            var p = _screen[i];
            var ring = new RectF(p.X - radius, p.Y - radius, radius * 2, radius * 2);
            list.AddPanel(ring, fill, accent, border, radius);
            list.AddRect(new RectF(p.X - arm, p.Y - (thickness / 2f), arm * 2, thickness), accent);
            list.AddRect(new RectF(p.X - (thickness / 2f), p.Y - arm, thickness, arm * 2), accent);
        }

        DrawHoveredName(ui, list);
    }

    private void DrawHoveredName(UiContext ui, UiDrawList list)
    {
        if (_hovered < 0)
        {
            return;
        }

        var index = -1;
        for (var i = 0; i < _candidates.Count; i++)
        {
            if (_candidates[i].StationId == _hovered)
            {
                index = i;
                break;
            }
        }

        if (index < 0 || !_onScreen[index])
        {
            return;
        }

        var scale = ui.Scale;
        var size = ui.FontSize(TextSize.Small);
        var lineHeight = MathF.Ceiling(TextLayout.LineHeight(ui.Font, size));
        var padX = 6f * scale;
        var padY = 2f * scale;
        var text = HoveredName(ui);
        var width = MathF.Ceiling(TextLayout.Measure(ui.Font, text, size)) + (2 * padX);
        var height = lineHeight + (2 * padY);
        var anchor = _screen[index];
        var rect = new RectF(MathF.Round(anchor.X - (width / 2f)), MathF.Round(anchor.Y - (9f * scale) - (6f * scale) - height), width, height);
        list.AddPanel(rect, ui.Theme.Panel, ui.Theme.PanelBorder, MathF.Max(1f, scale), 3f * scale);
        list.AddText(ui.Font, text, new Vector2(rect.X + padX, rect.Y + padY), size, ui.Theme.Text);
    }

    /// <summary>The hovered station's name, rebuilt only when the station, its registry or the language changes.</summary>
    private string HoveredName(UiContext ui)
    {
        if (_nameText is null || _nameStation != _hovered || _nameVersion != _stations.Version || _nameLanguage != ui.LanguageVersion)
        {
            _nameStation = _hovered;
            _nameVersion = _stations.Version;
            _nameLanguage = ui.LanguageVersion;
            _nameText = StationWindow.Name(ui.Strings, _stations, _simulation.Towns, _hovered);
        }

        return _nameText!;
    }

    private readonly record struct Candidate(int StationId, Vector3 World);
}
