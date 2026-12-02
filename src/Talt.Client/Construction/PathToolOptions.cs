using Talt.Core.Construction;

namespace Talt.Client.Construction;

/// <summary>
/// The path drag's options for the track, road and motorway tools (playtest 2026-11-30): automatic routing or a fixed
/// direction, and free 90° turns. Interface state, not simulation state: the end of a fixed drag is snapped onto its line
/// here, and the options travel in each <c>buildRail</c> / <c>buildRoad</c> command (<see cref="PathOptions"/>).
/// </summary>
internal static class PathToolOptions
{
    /// <summary>The directions in the order the cycle key and the window show them.</summary>
    public static readonly PathDirection[] Directions =
    [
        PathDirection.Automatic, PathDirection.NorthSouth, PathDirection.EastWest,
        PathDirection.NorthEastSouthWest, PathDirection.NorthWestSouthEast,
    ];

    /// <summary>Incremented when a choice changes (previews are planned again).</summary>
    public static int Version { get; private set; }

    public static PathDirection Direction { get; private set; }

    public static bool FreeTurns { get; private set; }

    /// <summary>What the next command carries.</summary>
    public static PathOptions Options => new(Direction, FreeTurns);

    public static void SetDirection(PathDirection direction)
    {
        if (direction != Direction)
        {
            Direction = direction;
            Version++;
        }
    }

    /// <summary>The next direction (the cycle key): automatic, N–S, E–W, NE–SW, NW–SE, automatic…</summary>
    public static void CycleDirection() =>
        SetDirection(Directions[(Array.IndexOf(Directions, Direction) + 1) % Directions.Length]);

    public static void SetFreeTurns(bool free)
    {
        if (free != FreeTurns)
        {
            FreeTurns = free;
            Version++;
        }
    }

    public static void ToggleFreeTurns() => SetFreeTurns(!FreeTurns);

    /// <summary>The end tile a drag from <paramref name="start"/> to <paramref name="current"/> uses (snapped when fixed).</summary>
    public static (int X, int Z) EndFor((int X, int Z) start, (int X, int Z) current, int width, int depth) =>
        PathOptions.Snap(Direction, start, current, width, depth);

    /// <summary>The localization key of a direction's name.</summary>
    public static string NameKey(PathDirection direction) => direction switch
    {
        PathDirection.NorthSouth => "pathOptions.direction.northSouth",
        PathDirection.EastWest => "pathOptions.direction.eastWest",
        PathDirection.NorthEastSouthWest => "pathOptions.direction.northEastSouthWest",
        PathDirection.NorthWestSouthEast => "pathOptions.direction.northWestSouthEast",
        _ => "pathOptions.direction.automatic",
    };

    /// <summary>Tests: back to the defaults of a new game.</summary>
    internal static void Reset()
    {
        Direction = PathDirection.Automatic;
        FreeTurns = false;
        Version++;
    }
}
