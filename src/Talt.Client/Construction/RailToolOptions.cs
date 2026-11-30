using Talt.Core.Construction;
using Talt.Core.Rails;
using Talt.Core.Roads;

namespace Talt.Client.Construction;

/// <summary>
/// Choices of the rail tools (feature 015): track type, signal kind and the rail station's type, platforms,
/// platform length and axis. Interface state, not simulation state: the choices travel in each command.
/// Platforms and length are independent and clamped to the limits of <c>rail.json</c> (playtest review C).
/// </summary>
internal static class RailToolOptions
{
    /// <summary>Defaults of a new game: one platform of four tiles along X (the first shape of feature 015).</summary>
    private const int DefaultPlatforms = 1;
    private const int DefaultLength = 4;

    private static int _platforms = DefaultPlatforms;
    private static int _length = DefaultLength;

    /// <summary>Incremented when a choice changes (previews are planned again).</summary>
    public static int Version { get; private set; }

    public static string TypeId { get; private set; } = "normal";

    public static SignalKind Signal { get; private set; } = SignalKind.Block;

    /// <summary>Platforms run along X (0) or Z (1).</summary>
    public static int Axis { get; private set; }

    public static int Platforms => _platforms;

    public static int Length => _length;

    public static int TypeFor(ConstructionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var index = state.RailRules.FindType(TypeId);
        if (index < 0 || state.Year < state.RailRules.Types[index].FirstYear)
        {
            index = 0;
            TypeId = state.RailRules.Types[0].Id;
        }

        return index;
    }

    public static void CycleType(ConstructionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var types = state.RailRules.Types;
        var start = TypeFor(state);
        for (var offset = 1; offset <= types.Count; offset++)
        {
            var candidate = types[(start + offset) % types.Count];
            if (state.Year >= candidate.FirstYear)
            {
                TypeId = candidate.Id;
                break;
            }
        }
        Version++;
    }

    public static void CycleSignal()
    {
        Signal = Signal switch
        {
            SignalKind.Block => SignalKind.Path,
            SignalKind.Path => SignalKind.OneWayPath,
            _ => SignalKind.Block,
        };
        Version++;
    }

    /// <summary>Most platforms a station may have, from <c>rail.json</c>.</summary>
    public static int MaxPlatforms(RailRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return Math.Max(1, rules.MaxPlatforms);
    }

    /// <summary>Longest platform, in tiles, from <c>rail.json</c>.</summary>
    public static int MaxLength(RailRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return Math.Max(1, rules.MaxPlatformLength);
    }

    /// <summary>Sets the number of platforms, kept within the data limits; a no-op change keeps the version.</summary>
    public static void SetPlatforms(RailRules rules, int platforms)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var value = Math.Clamp(platforms, 1, MaxPlatforms(rules));
        if (value != _platforms)
        {
            _platforms = value;
            Version++;
        }
    }

    /// <summary>Sets the platform length in tiles, kept within the data limits.</summary>
    public static void SetLength(RailRules rules, int length)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var value = Math.Clamp(length, 1, MaxLength(rules));
        if (value != _length)
        {
            _length = value;
            Version++;
        }
    }

    /// <summary>Adds <paramref name="delta"/> platforms (the dialog's + and − buttons).</summary>
    public static void NudgePlatforms(RailRules rules, int delta) => SetPlatforms(rules, _platforms + delta);

    /// <summary>Adds <paramref name="delta"/> tiles of platform length.</summary>
    public static void NudgeLength(RailRules rules, int delta) => SetLength(rules, _length + delta);

    /// <summary>Sets the axis: 0 runs the platforms along X, 1 along Z.</summary>
    public static void SetAxis(int axis)
    {
        var value = axis == 1 ? 1 : 0;
        if (value != Axis)
        {
            Axis = value;
            Version++;
        }
    }

    /// <summary>Turns the station 90°: its platforms run along X after along Z, and the other way round.</summary>
    public static void Rotate() => SetAxis(Axis == 0 ? 1 : 0);

    /// <summary>The signal a click on a tile sets: the chosen kind facing one way, then the other, then both, then none.</summary>
    public static (SignalKind Kind, int Faces) NextSignal(ConstructionState state, (int X, int Z) tile)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!state.Map.Contains(tile.X, tile.Z))
        {
            return (Signal, RailSignal.FaceLow);
        }

        var current = state.Rails.SignalAt(state.Map.Index(tile.X, tile.Z));
        if (current == 0 || RailSignal.Kind(current) != Signal)
        {
            return (Signal, RailSignal.FaceLow);
        }

        var faces = RailSignal.Faces(current);
        var last = Signal == SignalKind.OneWayPath ? RailSignal.FaceHigh : RailSignal.FaceLow | RailSignal.FaceHigh;
        return faces >= last ? (SignalKind.None, 0) : (Signal, faces + 1);
    }

    /// <summary>The entrance of a depot on the tile: towards a neighbouring track end, else east.</summary>
    public static int DepotDirection(ConstructionState state, (int X, int Z) tile)
    {
        ArgumentNullException.ThrowIfNull(state);
        for (var d = 0; d < 8; d += 2)
        {
            var x = tile.X + Dir8.OffsetX(d);
            var z = tile.Z + Dir8.OffsetZ(d);
            if (state.Map.Contains(x, z) && state.Rails.HasRail(state.Map.Index(x, z)) && Dir8.Count(state.Rails.LinksAt(state.Map.Index(x, z))) <= 1)
            {
                return d;
            }
        }

        for (var d = 0; d < 8; d += 2)
        {
            var x = tile.X + Dir8.OffsetX(d);
            var z = tile.Z + Dir8.OffsetZ(d);
            if (state.Map.Contains(x, z) && state.Rails.HasRail(state.Map.Index(x, z)))
            {
                return d;
            }
        }

        return Dir8.E;
    }

    /// <summary>The depot id on a tile, or −1.</summary>
    public static int DepotAt(ConstructionState state, (int X, int Z) tile)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!state.Map.Contains(tile.X, tile.Z))
        {
            return -1;
        }

        var index = state.RailDepots.IndexAtTile(state.Map.Index(tile.X, tile.Z));
        return index < 0 ? -1 : state.RailDepots.IdAt(index);
    }

    /// <summary>Tests: back to the defaults of a new game.</summary>
    internal static void Reset()
    {
        _platforms = DefaultPlatforms;
        _length = DefaultLength;
        TypeId = "normal";
        Signal = SignalKind.Block;
        Axis = 0;
        Version++;
    }
}
