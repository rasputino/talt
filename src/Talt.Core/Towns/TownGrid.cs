namespace Talt.Core.Towns;

/// <summary>
/// The street lattice of one town (playtest review: towns grow in regular blocks). Streets run along two
/// families of lines with a fixed period on each axis: a vertical line (a street along Z) at
/// <c>x = OriginX + column * BlockX</c> and a horizontal line (a street along X) at
/// <c>z = OriginZ + row * BlockZ</c>. The block with column and row (c, r) is the land between the four
/// lines around it, so every block inside the town has the same size.
/// </summary>
/// <remarks>
/// <see cref="OriginX"/> and <see cref="OriginZ"/> are the lattice phases, always in <c>[0, BlockX)</c> and
/// <c>[0, BlockZ)</c>: the phase is what makes every town start its grid at its own place. Blocks are at
/// least four tiles across, so two streets are never adjacent and a block always has a 3 × 3 interior or
/// larger for buildings. <see cref="BlockX"/> and <see cref="BlockZ"/> differ in organic towns, which is
/// their orientation: blocks longer along one axis.
/// </remarks>
internal readonly record struct TownGrid(int OriginX, int OriginZ, int BlockX, int BlockZ)
{
    /// <summary>X of the vertical street line at a block column.</summary>
    public int LineX(int column) => OriginX + (column * BlockX);

    /// <summary>Z of the horizontal street line at a block row.</summary>
    public int LineZ(int row) => OriginZ + (row * BlockZ);

    /// <summary>Column of the block that contains a tile column.</summary>
    public int ColumnOf(int x) => FloorDiv(x - OriginX, BlockX);

    /// <summary>Row of the block that contains a tile row.</summary>
    public int RowOf(int z) => FloorDiv(z - OriginZ, BlockZ);

    /// <summary>True when a tile column holds a vertical street line (a crossing in X).</summary>
    public bool IsVerticalLine(int x) => Mod(x - OriginX, BlockX) == 0;

    /// <summary>True when a tile row holds a horizontal street line (a crossing in Z).</summary>
    public bool IsHorizontalLine(int z) => Mod(z - OriginZ, BlockZ) == 0;

    /// <summary>True when a tile sits on both a vertical and a horizontal line: a crossing.</summary>
    public bool IsCrossing(int x, int z) => IsVerticalLine(x) && IsHorizontalLine(z);

    /// <summary>True when the whole block lies inside a map of this width and depth.</summary>
    public bool ContainsBlock(int column, int row, int width, int depth) =>
        LineX(column) >= 0 && LineX(column + 1) < width && LineZ(row) >= 0 && LineZ(row + 1) < depth;

    /// <summary>Tiles from a tile column to the next vertical line to the east.</summary>
    public int DistanceEast(int x) => LineX(ColumnOf(x) + 1) - x;

    /// <summary>Tiles from a tile column to the next vertical line to the west.</summary>
    public int DistanceWest(int x) => x - LineX(ColumnOf(x) - (IsVerticalLine(x) ? 1 : 0));

    /// <summary>Tiles from a tile row to the next horizontal line to the south.</summary>
    public int DistanceSouth(int z) => LineZ(RowOf(z) + 1) - z;

    /// <summary>Tiles from a tile row to the next horizontal line to the north.</summary>
    public int DistanceNorth(int z) => z - LineZ(RowOf(z) - (IsHorizontalLine(z) ? 1 : 0));

    /// <summary>Integer division that rounds towards negative infinity (lattice columns run negative).</summary>
    public static int FloorDiv(int value, int divisor) =>
        value >= 0 ? value / divisor : -((divisor - 1 - value) / divisor);

    /// <summary>The non-negative remainder of <see cref="FloorDiv"/>, always in <c>[0, divisor)</c>.</summary>
    public static int Mod(int value, int divisor) => value - (FloorDiv(value, divisor) * divisor);
}
