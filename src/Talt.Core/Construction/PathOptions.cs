using System.Text.Json;
using Talt.Core.Roads;

namespace Talt.Core.Construction;

/// <summary>The direction a path drag (track or road) is held to (playtest 2026-11-30).</summary>
public enum PathDirection : byte
{
    /// <summary>The planner routes freely between the two ends (the original behaviour).</summary>
    Automatic = 0,

    /// <summary>A straight run along Z (north–south).</summary>
    NorthSouth = 1,

    /// <summary>A straight run along X (east–west).</summary>
    EastWest = 2,

    /// <summary>A 45° run from north-east to south-west.</summary>
    NorthEastSouthWest = 3,

    /// <summary>A 45° run from north-west to south-east.</summary>
    NorthWestSouthEast = 4,
}

/// <summary>
/// Options of the track and road tools' path drag (playtest 2026-11-30), carried by <c>buildRail</c> and <c>buildRoad</c>
/// as optional fields written only when they differ from the defaults, so older recorded sessions replay unchanged.
/// A fixed direction builds exactly the straight run from the first tile (the client snaps the drag's end onto it) and
/// refuses the plan at the first obstacle instead of routing round it. <see cref="FreeTurns"/> lets the route take 90°
/// turns as readily as gentle ones (L-shaped paths along the grid); rail corners then still slow trains.
/// </summary>
public readonly record struct PathOptions(PathDirection Direction, bool FreeTurns)
{
    /// <summary>Returned by <see cref="FixedStep"/> when the end is not on the fixed line.</summary>
    public const int OffTheLine = -2;

    public bool IsDefault => Direction == PathDirection.Automatic && !FreeTurns;

    /// <summary>
    /// The <see cref="Dir8"/> step of a fixed run from <paramref name="a"/> to <paramref name="b"/>: −1 for an automatic
    /// route or a single tile, <see cref="OffTheLine"/> when <paramref name="b"/> is not on the fixed line through
    /// <paramref name="a"/>.
    /// </summary>
    public int FixedStep((int X, int Z) a, (int X, int Z) b)
    {
        var dx = b.X - a.X;
        var dz = b.Z - a.Z;
        if (Direction == PathDirection.Automatic || (dx == 0 && dz == 0))
        {
            return -1;
        }

        var onLine = Direction switch
        {
            PathDirection.NorthSouth => dx == 0,
            PathDirection.EastWest => dz == 0,
            PathDirection.NorthEastSouthWest => dx == -dz,
            PathDirection.NorthWestSouthEast => dx == dz,
            _ => false,
        };
        return onLine ? Dir8.FromOffset(Math.Sign(dx), Math.Sign(dz)) : OffTheLine;
    }

    /// <summary>
    /// Moves a drag's end onto the fixed line through <paramref name="a"/> (the nearest tile of it), kept inside a map of
    /// <paramref name="width"/> × <paramref name="depth"/>; an automatic route keeps the end.
    /// </summary>
    public static (int X, int Z) Snap(PathDirection direction, (int X, int Z) a, (int X, int Z) b, int width, int depth)
    {
        var dx = b.X - a.X;
        var dz = b.Z - a.Z;
        switch (direction)
        {
            case PathDirection.NorthSouth:
                return (a.X, Math.Clamp(b.Z, 0, depth - 1));
            case PathDirection.EastWest:
                return (Math.Clamp(b.X, 0, width - 1), a.Z);
            case PathDirection.NorthEastSouthWest:
            {
                // Tiles (a.X + k, a.Z − k): the k closest to the cursor, then kept on the map.
                var k = RoundHalf(dx - dz);
                k = Math.Clamp(k, Math.Max(-a.X, a.Z - (depth - 1)), Math.Min(width - 1 - a.X, a.Z));
                return (a.X + k, a.Z - k);
            }

            case PathDirection.NorthWestSouthEast:
            {
                var k = RoundHalf(dx + dz);
                k = Math.Clamp(k, Math.Max(-a.X, -a.Z), Math.Min(width - 1 - a.X, depth - 1 - a.Z));
                return (a.X + k, a.Z + k);
            }

            default:
                return b;
        }
    }

    /// <summary>Half of <paramref name="twice"/>, rounded away from zero (a cursor between two tiles takes the farther one).</summary>
    private static int RoundHalf(int twice) => twice >= 0 ? (twice + 1) / 2 : -((-twice + 1) / 2);

    /// <summary>Writes the non-default fields of a path command.</summary>
    internal void WriteTo(Utf8JsonWriter writer)
    {
        if (Direction != PathDirection.Automatic)
        {
            writer.WriteString("direction", Name(Direction));
        }

        if (FreeTurns)
        {
            writer.WriteBoolean("freeTurns", true);
        }
    }

    /// <summary>Reads the optional fields of a path command (absent: the defaults).</summary>
    internal static PathOptions Read(JsonElement e)
    {
        var direction = PathDirection.Automatic;
        if (e.TryGetProperty("direction", out var d))
        {
            direction = d.GetString() switch
            {
                "northSouth" => PathDirection.NorthSouth,
                "eastWest" => PathDirection.EastWest,
                "northEastSouthWest" => PathDirection.NorthEastSouthWest,
                "northWestSouthEast" => PathDirection.NorthWestSouthEast,
                _ => PathDirection.Automatic,
            };
        }

        return new PathOptions(direction, e.TryGetProperty("freeTurns", out var f) && f.ValueKind == JsonValueKind.True);
    }

    private static string Name(PathDirection direction) => direction switch
    {
        PathDirection.NorthSouth => "northSouth",
        PathDirection.EastWest => "eastWest",
        PathDirection.NorthEastSouthWest => "northEastSouthWest",
        PathDirection.NorthWestSouthEast => "northWestSouthEast",
        _ => "automatic",
    };
}
