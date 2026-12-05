using Talt.Core.Construction;
using Talt.Core.Maps;
using Talt.Core.Roads;

namespace Talt.Core.Rails;

/// <summary>
/// The track tool: path proposal over (tile, heading) states with turns of at most 45° per tile (research R3), or 90° on a
/// sharp corner when the rail rules allow corners; a corner costs more than a gentle curve, so it is used only when needed.
/// </summary>
public sealed partial class RailPlanner
{
    private readonly TileSet _search = new(4096);
    private readonly SearchHeap _heap = new();
    private long[] _g = new long[4096 * StatesPerTile];
    private int[] _from = new int[4096 * StatesPerTile];
    private int[] _stampOf = new int[4096 * StatesPerTile];
    private int _stamp;
    private int[] _pathTiles = new int[256];
    private int _pathCount;
    private int _maxTurn = 1;
    private long _cornerPenalty = CornerPenalty;
    private int _diagonalStep = DiagonalStep;
    private int _fixedStep = -1;

    /// <summary>States expanded by the last path search (benchmarks).</summary>
    public int LastExpandedStates { get; private set; }

    /// <summary>
    /// Plans track of type <paramref name="type"/> from tile <paramref name="a"/> to tile <paramref name="b"/> (<c>buildRail</c>).
    /// A fixed direction in <paramref name="options"/> allows only the straight run along it (refused at the first
    /// obstacle); free turns make corners cheap and a diagonal dearer than the two grid steps it replaces, so the route runs
    /// in L shapes.
    /// </summary>
    public void PlanTrack(ConstructionState state, int companyId, int type, (int X, int Z) a, (int X, int Z) b, ConstructionPlan plan,
        PathOptions options = default)
    {
        Begin(state, companyId, plan);
        _maxTurn = _rules.SharpCornersAllowed ? 2 : 1;
        _cornerPenalty = options.FreeTurns ? Turn45 : CornerPenalty;
        _diagonalStep = options.FreeTurns && _maxTurn == 2 ? (2 * StraightStep) + Turn45 : DiagonalStep;
        _fixedStep = options.FixedStep(a, b);
        if (!CheckType(type))
        {
            return;
        }

        if (!_map.Contains(a.X, a.Z) || !_map.Contains(b.X, b.Z))
        {
            plan.Reason = ConstructionReasons.NothingToDo;
            return;
        }

        var start = _map.Index(a.X, a.Z);
        var goal = _map.Index(b.X, b.Z);
        plan.Area = new TileRect(a.X, a.Z, b.X, b.Z);
        plan.HasArea = true;
        if (start == goal)
        {
            var blocker = EnterBlocker(start, -1, true);
            var piece = Piece(start);
            if (blocker is null && piece.HasRail && piece.TypeIndex == type && OwnerAt(start).IsCompany(_companyId)
                && KindAt(start) == TileObjectKind.Rail)
            {
                return; // A click on the company's own track of the same type changes nothing and is accepted.
            }

            if (blocker is not null || KindAt(start) != TileObjectKind.None)
            {
                Refuse(start, blocker ?? ConstructionReasons.NothingToDo);
                return;
            }

            NewTrack(Track(start), type);
            Emit();
            return;
        }

        if (_fixedStep == PathOptions.OffTheLine)
        {
            Refuse(goal, ConstructionReasons.NoPath);
            return;
        }

        if (!FindPath(start, goal))
        {
            if (_fixedStep >= 0)
            {
                ExplainStraight(start, goal, _fixedStep);
            }
            else
            {
                ExplainFailure(start, goal);
            }

            Refuse(goal, ConstructionReasons.NoPath);
            return;
        }

        if (_pathCount > state.RoadRules.MaxPathTiles)
        {
            plan.Reason = ConstructionReasons.TooLarge;
            return;
        }

        if (TotalTurn() >= MaxTurnSteps)
        {
            // Joining track at an angle it cannot take would need a loop (hand test 2026-11-26): refuse and say why.
            Refuse(goal, ConstructionReasons.TrackLoop);
            return;
        }

        ApplyPath(type);
        VerifyView();
        Emit();
        AcceptReusedTrack(type);
    }

    /// <summary>
    /// A drag that only reuses the company's existing track of the requested type changes nothing and costs nothing,
    /// but it is a valid way to join the previous track (playtest 2026-12-05): clear the "nothing to do" refusal.
    /// Only the same type qualifies; laying another type over the track is not silently accepted.
    /// </summary>
    private void AcceptReusedTrack(int type)
    {
        if (_plan.Reason != ConstructionReasons.NothingToDo || _view.Count == 0)
        {
            return;
        }

        for (var slot = 0; slot < _view.Count; slot++)
        {
            var piece = _rails.PieceAt(_view[slot]);
            if (!piece.HasRail || piece.TypeIndex != type)
            {
                return;
            }
        }

        _plan.Reason = null;
    }

    /// <summary>
    /// Builds and links the tiles of the last found path (the track tool's search, or the depot access connector):
    /// new tiles are charged, reused ones only take the new link, and a straight link that changes height pays the
    /// slope. The first tile may already hold a piece (a depot being joined).
    /// </summary>
    private void ApplyPath(int type)
    {
        for (var i = 0; i < _pathCount; i++)
        {
            var tile = _pathTiles[i];
            var slot = Track(tile);
            if (!_piece[slot].HasRail)
            {
                NewTrack(slot, type);
            }

            if (i + 1 < _pathCount)
            {
                var next = _pathTiles[i + 1];
                var d = Dir8.FromOffset((next % Width) - (tile % Width), (next / Width) - (tile / Width));
                if (!Piece(tile).HasLink(d))
                {
                    Link(tile, d, next);
                    if (Dir8.IsStraight(d) && Height(next) != Height(tile))
                    {
                        _plan.Cost += _rules.SlopeCost;
                    }
                }
            }
        }
    }

    private bool FindPath(int start, int goal)
    {
        _search.Clear();
        _heap.Clear();
        if (++_stamp == int.MaxValue)
        {
            Array.Clear(_stampOf);
            _stamp = 1;
        }

        var goalX = goal % Width;
        var goalZ = goal / Width;
        var margin = _state.RoadRules.SearchMargin;
        var minX = Math.Max(0, Math.Min(start % Width, goalX) - margin);
        var maxX = Math.Min(Width - 1, Math.Max(start % Width, goalX) + margin);
        var minZ = Math.Max(0, Math.Min(start / Width, goalZ) - margin);
        var maxZ = Math.Min(_map.Depth - 1, Math.Max(start / Width, goalZ) + margin);
        var startState = (SearchSlot(start) * StatesPerTile) + StartState;
        Reach(startState, 0, -1);
        _heap.Push(Heuristic(start, goalX, goalZ), 0, startState);
        var expanded = 0;
        var limit = _state.RoadRules.MaxSearchNodes;
        while (_heap.Count > 0)
        {
            var (g, state) = _heap.Pop();
            if (g > _g[state])
            {
                continue;
            }

            var slot = state / StatesPerTile;
            var heading = state % StatesPerTile;
            var tile = _search[slot];
            if (tile == goal)
            {
                LastExpandedStates = expanded;
                Reconstruct(state);
                return true;
            }

            if (++expanded > limit)
            {
                break;
            }

            var straightOnly = heading != StartState && tile != start && MustGoStraight(tile);
            var here = Piece(tile);
            var incoming = heading == StartState ? (byte)0 : Dir8.Bit(Dir8.Opposite(heading));
            for (var d = 0; d < 8; d++)
            {
                var turn = heading == StartState ? 0 : RailGeometry.Turn(heading, d);
                if (turn > _maxTurn || (straightOnly && d != heading) || (_fixedStep >= 0 && d != _fixedStep))
                {
                    continue;
                }

                if (turn == 2 && ((here.Links & ~(incoming | Dir8.Bit(d))) != 0 || !CornerFits(tile, Dir8.Opposite(heading), d)))
                {
                    continue; // A sharp corner is a plain two-link piece, never a switch, and level on both sides.
                }

                if (!TerrainAllows(tile, d, out var next))
                {
                    continue;
                }

                var nx = next % Width;
                var nz = next / Width;
                if (nx < minX || nx > maxX || nz < minZ || nz > maxZ)
                {
                    continue;
                }

                if (tile == start && KindAt(start) is TileObjectKind.Station or TileObjectKind.Road
                    && !(Piece(start).HasLink(d) || Piece(start).HasLink(Dir8.Opposite(d))))
                {
                    continue; // Leaving a platform or crossing only along its track.
                }

                if (tile == start && KindAt(start) == TileObjectKind.RailDepot && _state.RailDepots.DirectionAtTile(start) != d)
                {
                    continue; // Leaving a depot only through its entrance.
                }

                if (EnterBlocker(next, d, next == goal) is not null)
                {
                    continue;
                }

                // Joining existing track must not make a kink at either tile (a sharp corner only where allowed).
                var there = Piece(next);
                var hereLinks = (byte)(here.Links | incoming | Dir8.Bit(d));
                var thereLinks = (byte)(there.Links | Dir8.Bit(Dir8.Opposite(d)));
                if ((here.HasRail && (!RailGeometry.IsValidShape((byte)(here.Links | Dir8.Bit(d))) || !ShapeFits(tile, hereLinks)))
                    || (there.HasRail && !ShapeFits(next, thereLinks)))
                {
                    continue;
                }

                var existing = Piece(tile).HasLink(d);
                long cost = Dir8.IsStraight(d) ? (existing ? ReuseStraight : StraightStep) : (existing ? ReuseDiagonal : _diagonalStep);
                if (turn == 1)
                {
                    cost += Turn45;
                }
                else if (turn == 2 || (tile == start && here.HasRail && RailGeometry.IsCorner(hereLinks)))
                {
                    cost += _cornerPenalty;
                }

                if (next == goal && there.HasRail && RailGeometry.IsCorner(thereLinks))
                {
                    cost += _cornerPenalty; // Joining a track end at a right angle.
                }

                if (Height(next) != Height(tile))
                {
                    cost += RampPenalty;
                }

                if (Scenery.Kind(_map.SceneryData[next]) != 0)
                {
                    cost += TreePenalty;
                }

                if (KindAt(next) == TileObjectKind.Road)
                {
                    cost += CrossingPenalty;
                }

                var nextState = (SearchSlot(next) * StatesPerTile) + d;
                var ng = g + cost;
                if (_stampOf[nextState] == _stamp && _g[nextState] <= ng)
                {
                    continue;
                }

                Reach(nextState, ng, state);
                _heap.Push(ng + Heuristic(next, goalX, goalZ), ng, nextState);
            }
        }

        LastExpandedStates = expanded;
        return false;
    }

    /// <summary>
    /// Names the first obstacle of a fixed-direction run that could not be built (the tile it stops at and why).
    /// </summary>
    private void ExplainStraight(int start, int goal, int step)
    {
        var tile = start;
        while (tile != goal)
        {
            if (!TerrainAllows(tile, step, out var next))
            {
                Refuse(next >= 0 ? next : tile, next >= 0 && IsWater(next) ? WaterReason(next) : ConstructionReasons.TooSteep);
                return;
            }

            if (EnterBlocker(next, step, next == goal) is { } blocker)
            {
                Refuse(next, blocker);
                return;
            }

            tile = next;
        }
    }

    /// <summary>
    /// When no free path exists, names the first obstacle on the straight line between the ends (a river, water,
    /// a hill, an industry, someone else's track...), so the player knows what to fix; "no path" otherwise.
    /// </summary>
    private void ExplainFailure(int start, int goal)
    {
        var width = Width;
        var tile = start;
        var guard = width + _map.Depth;
        while (tile != goal && guard-- > 0)
        {
            var d = Dir8.Octant((goal % width) - (tile % width), (goal / width) - (tile / width));
            var next = Neighbour(tile, d);
            if (next < 0)
            {
                Refuse(tile, ConstructionReasons.NoPath);
                return;
            }

            if (!TerrainAllows(tile, d, out _))
            {
                Refuse(next, IsWater(next) ? WaterReason(next) : ConstructionReasons.TooSteep);
                return;
            }

            if (EnterBlocker(next, d, next == goal) is { } blocker)
            {
                Refuse(next, blocker);
                return;
            }

            tile = next;
        }
    }

    /// <summary>
    /// True when an existing piece may take the links <paramref name="links"/>: a valid shape, a sharp corner only when
    /// corners are allowed, and a new corner only level on both sides.
    /// </summary>
    private bool ShapeFits(int tile, byte links)
    {
        if (!RailGeometry.IsValidShape(links))
        {
            return false;
        }

        if (!RailGeometry.IsCorner(links))
        {
            return true;
        }

        if (_maxTurn < 2)
        {
            return false;
        }

        var a = System.Numerics.BitOperations.TrailingZeroCount(links);
        var b = 31 - System.Numerics.BitOperations.LeadingZeroCount(links);
        return CornerFits(tile, a, b);
    }

    /// <summary>A sharp corner with links <paramref name="a"/> and <paramref name="b"/> fits its tile: no ramp on either link.</summary>
    private bool CornerFits(int tile, int a, int b)
    {
        var h = Height(tile);
        foreach (var d in (ReadOnlySpan<int>)[a, b])
        {
            var n = Neighbour(tile, d);
            if (Dir8.IsStraight(d) && n >= 0 && Height(n) > h)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>A drag may turn its heading by less than this many 45° steps (180°): a U-turn or more is a loop.</summary>
    private const int MaxTurnSteps = 4;

    /// <summary>
    /// The largest net change of heading along the proposed path, in 45° steps: S-curves cancel out, so only paths that
    /// turn back on themselves reach <see cref="MaxTurnSteps"/>.
    /// </summary>
    private int TotalTurn()
    {
        var net = 0;
        var most = 0;
        var previous = -1;
        for (var i = 0; i + 1 < _pathCount; i++)
        {
            var a = _pathTiles[i];
            var b = _pathTiles[i + 1];
            var d = Dir8.FromOffset((b % Width) - (a % Width), (b / Width) - (a / Width));
            if (previous >= 0)
            {
                var turn = ((d - previous + 12) & 7) - 4; // −4..3: signed 45° steps.
                net += turn;
                most = Math.Max(most, Math.Abs(net));
            }

            previous = d;
        }

        return most;
    }

    private void Reach(int state, long g, int from)
    {
        _stampOf[state] = _stamp;
        _g[state] = g;
        _from[state] = from;
    }

    private int SearchSlot(int tile)
    {
        var slot = _search.Add(tile, out var added);
        if (added && (slot + 1) * StatesPerTile > _g.Length)
        {
            var size = _g.Length * 2;
            Array.Resize(ref _g, size);
            Array.Resize(ref _from, size);
            var stamps = new int[size];
            _stampOf.AsSpan().CopyTo(stamps);
            _stampOf = stamps;
        }

        if (added)
        {
            _stampOf.AsSpan(slot * StatesPerTile, StatesPerTile).Clear();
        }

        return slot;
    }

    private long Heuristic(int tile, int goalX, int goalZ)
    {
        var dx = Math.Abs((tile % Width) - goalX);
        var dz = Math.Abs((tile / Width) - goalZ);
        if (_diagonalStep > 2 * StraightStep)
        {
            // Free turns: the plain grid distance (not weighted), so straight steps towards the goal all look alike, a
            // diagonal looks dearer and turns decide: an L, not a staircase.
            return (dx + dz) * (long)StraightStep;
        }

        var low = Math.Min(dx, dz);
        var high = Math.Max(dx, dz);
        return ((high * (long)StraightStep) + (low * (long)(DiagonalStep - StraightStep))) * 3 / 2;
    }

    private void Reconstruct(int goalState)
    {
        _pathCount = 0;
        for (var state = goalState; state >= 0; state = _from[state])
        {
            if (_pathCount == _pathTiles.Length)
            {
                Array.Resize(ref _pathTiles, _pathCount * 2);
            }

            _pathTiles[_pathCount++] = _search[state / StatesPerTile];
        }

        Array.Reverse(_pathTiles, 0, _pathCount);
    }
}
