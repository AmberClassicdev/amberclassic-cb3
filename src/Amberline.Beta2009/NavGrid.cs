using System.Buffers.Binary;
using System.Numerics;

namespace Amberline.Beta2009;

/// <summary>The walking grid shipped with the map (AIPath.aimesh_ngrid, version 2). Positions are world x and z.</summary>
internal sealed class NavGrid
{
    private const int HeaderSize = 29, CellSize = 56, FlagsOffset = 49, Grass = 1, Blocked = 2, SeeOver = 0x40;

    private readonly Vector2 _min;
    private readonly float _cell;
    private readonly int _width, _height;
    private readonly byte[] _flags;
    private readonly float[] _heights;
    /// <summary>Cells under units, only while a way around them is looked for: those that carry the number of this search.</summary>
    private readonly int[] _taken;
    private int _takenNow;
    private bool _isAnyTaken;

    public float CellWidth => _cell;

    public NavGrid(byte[] file)
    {
        if (file[0] != 2) throw new InvalidDataException($"navigation grid version {file[0]}, expected 2");
        float At(int offset) => BinaryPrimitives.ReadSingleLittleEndian(file.AsSpan(offset));
        _min = new(At(1), At(9));
        _cell = At(25);
        _width = (int)((At(13) - _min.X) / _cell) + 1;
        _height = (int)((At(21) - _min.Y) / _cell) + 1;
        _flags = new byte[_width * _height];
        for (var i = 0; i < _flags.Length; i++) _flags[i] = file[HeaderSize + CellSize * i + FlagsOffset];
        _heights = new float[_width * _height];
        for (var i = 0; i < _heights.Length; i++) _heights[i] = At(HeaderSize + CellSize * i);
        (_cost, _previous, _reached, _closed, _taken) = (new float[_flags.Length], new int[_flags.Length], new int[_flags.Length], new int[_flags.Length], new int[_flags.Length]);
    }

    private (int X, int Y) CellOf(Vector2 p) =>
        (Math.Clamp((int)MathF.Floor((p.X - _min.X) / _cell), 0, _width - 1), Math.Clamp((int)MathF.Floor((p.Y - _min.Y) / _cell), 0, _height - 1));
    private Vector2 CenterOf(int x, int y) => _min + new Vector2(x + .5f, y + .5f) * _cell;
    private bool IsOpen(int x, int y) => x >= 0 && y >= 0 && x < _width && y < _height && IsOpen(y * _width + x);
    private bool IsOpen(int cell) => (_flags[cell] & Blocked) == 0 && !(_isAnyTaken && _taken[cell] == _takenNow);
    private bool Contains(Vector2 p) => p.X >= _min.X && p.Y >= _min.Y && p.X < _min.X + _width * _cell && p.Y < _min.Y + _height * _cell;

    /// <summary>Height of the ground.</summary>
    public float HeightAt(Vector2 p) { var (x, y) = CellOf(p); return _heights[y * _width + x]; }

    public bool IsOpen(Vector2 p) { var (x, y) = CellOf(p); return Contains(p) && IsOpen(x, y); }

    /// <summary>The middle of the closest cell of grass that can be walked on, or null when there is none within that distance.</summary>
    public Vector2? GrassNear(Vector2 p, float within)
    {
        var (cx, cy) = CellOf(p);
        var reach = (int)(within / _cell);
        Vector2? best = null;
        for (var y = Math.Max(0, cy - reach); y <= Math.Min(_height - 1, cy + reach); y++)
            for (var x = Math.Max(0, cx - reach); x <= Math.Min(_width - 1, cx + reach); x++)
                if ((_flags[y * _width + x] & (Grass | Blocked)) == Grass && Vector2.Distance(CenterOf(x, y), p) is var d && d <= within) (best, within) = (CenterOf(x, y), d);
        return best;
    }

    /// <summary>Marks the place of a building, as the client does (TestNavGrid::SetFlagInRadius): no way through it, but it does not block the view.</summary>
    public void PutBuilding(Vector2 place, float radius) => SetFlags(place, radius, Blocked | SeeOver);
    /// <summary>A fallen turret leaves open ground, also in the client.</summary>
    public void RemoveBuilding(Vector2 place, float radius) => SetFlags(place, radius, 0);

    private void SetFlags(Vector2 place, float radius, byte flags)
    {
        var (left, bottom) = CellOf(place - new Vector2(radius));
        var (right, top) = CellOf(place + new Vector2(radius));
        for (var y = bottom; y <= top; y++)
            for (var x = left; x <= right; x++)
                if (Vector2.Distance(CenterOf(x, y), place) <= radius) _flags[y * _width + x] = flags;
    }

    /// <summary>
    /// Line of sight, by the rule of the 2009 client (TestNavGrid::LineOfSightTest): in steps of half a cell, stopped by walls and by grass that is entered
    /// from outside. A viewer in the grass sees out of it. The first <paramref name="skip"/> units are not tested: a turret stands in its own wall.
    /// </summary>
    public bool CanSee(Vector2 from, Vector2 to, float skip = 0)
    {
        var way = to - from;
        var length = way.Length();
        if (length < 1) return true;
        way /= length;
        byte Flags(Vector2 p) { var (x, y) = CellOf(p); return _flags[y * _width + x]; }
        var inGrass = (Flags(from) & Grass) != 0;
        for (var d = skip; d <= length; d += _cell / 2)
        {
            var flags = Flags(from + way * d);
            if ((flags & Blocked) != 0 && (flags & SeeOver) == 0) return false;
            if ((flags & Grass) == 0) inGrass = false;
            else if (!inGrass) return false;
        }
        return true;
    }

    /// <summary>Like <see cref="Nearest"/>, but only among the cells that a walk of at most <paramref name="reach"/> leads to: never on the other side of a wall.</summary>
    public Vector2 NearestFrom(Vector2 start, Vector2 p, float reach)
    {
        var first = CellOf(start);
        var walked = new Dictionary<(int X, int Y), float> { [first] = 0 };
        var next = new PriorityQueue<(int X, int Y), float>([(first, 0)]);
        var (best, bestDistance) = (start, Vector2.DistanceSquared(start, p));
        while (next.TryDequeue(out var cell, out var way))
        {
            if (way > walked[cell]) continue;
            if (cell == CellOf(p)) return p;
            if (Vector2.DistanceSquared(CenterOf(cell.X, cell.Y), p) is var d && d < bestDistance) (best, bestDistance) = (CenterOf(cell.X, cell.Y), d);
            foreach (var (x, y) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                var beside = (cell.X + x, cell.Y + y);
                if (way + _cell > reach || walked.ContainsKey(beside) || !IsOpen(beside.Item1, beside.Item2)) continue;
                walked[beside] = way + _cell;
                next.Enqueue(beside, way + _cell);
            }
        }
        return best;
    }

    /// <summary>The position itself when it can be walked on, else the middle of the closest open cell.</summary>
    public Vector2 Nearest(Vector2 p)
    {
        if (IsOpen(p)) return p;
        var (cx, cy) = CellOf(p);
        var best = p;
        var bestDistance = float.MaxValue;
        for (var radius = 1; radius < Math.Max(_width, _height); radius++)
        {
            for (var y = cy - radius; y <= cy + radius; y++)
                for (var x = cx - radius; x <= cx + radius; x += y == cy - radius || y == cy + radius ? 1 : 2 * radius)
                    if (IsOpen(x, y) && Vector2.DistanceSquared(CenterOf(x, y), p) is var d && d < bestDistance) (best, bestDistance) = (CenterOf(x, y), d);
            if (bestDistance <= radius * _cell * radius * _cell) break;
        }
        return best;
    }

    /// <summary>True when the straight line stays on open cells.</summary>
    public bool CanWalkStraight(Vector2 from, Vector2 to)
    {
        var steps = (int)MathF.Ceiling(Vector2.Distance(from, to) / (_cell / 4));
        for (var i = 0; i <= steps; i++)
            if (!IsOpen(steps == 0 ? from : Vector2.Lerp(from, to, (float)i / steps))) return false;
        return true;
    }

    /// <summary>The same, but not through these places.</summary>
    public List<Vector2> FindPath(Vector2 from, Vector2 to, IEnumerable<(Vector2 Place, float Radius)> taken)
    {
        var start = CellOf(from);
        var middle = CenterOf(start.X, start.Y);
        _takenNow++;
        foreach (var (place, radius) in taken)
        {
            var (left, bottom) = CellOf(place - new Vector2(radius));
            var (right, top) = CellOf(place + new Vector2(radius));
            for (var y = bottom; y <= top; y++)
                for (var x = left; x <= right; x++)
                    if ((x, y) != start && CenterOf(x, y) is var cell && Vector2.Distance(cell, place) < radius && Vector2.Dot(cell - middle, place - middle) > 0) (_taken[y * _width + x], _isAnyTaken) = (_takenNow, true);
        }
        try { return FindPath(from, to); }
        finally { _isAnyTaken = false; }
    }

    /// <summary>A way around units that stand is a short one. When they close it, the search ends here and not at the other end of the map.</summary>
    private const int MostCellsAround = 6000;
    private readonly float[] _cost;
    private readonly int[] _previous;
    /// <summary>The number of the last search that came to a cell, and of the last that was done with it: nothing has to be cleared between two searches.</summary>
    private readonly int[] _reached, _closed;
    private int _search;
    private readonly PriorityQueue<int, float> _queue = new();

    /// <summary>Points to walk through, the start included. The end is the reachable place closest to the target.</summary>
    public List<Vector2> FindPath(Vector2 from, Vector2 to)
    {
        var target = Nearest(to);
        if (CanWalkStraight(from, target)) return [from, target];

        var start = CellOf(Nearest(from));
        var goal = CellOf(target);
        // Kept from one search to the next: they are large, and thrown away each time they made the program stop to collect them.
        var (cost, previous, reached, closed, queue) = (_cost, _previous, _reached, _closed, _queue);
        var search = ++_search;
        queue.Clear();
        var left = _isAnyTaken ? MostCellsAround : int.MaxValue;
        int Index(int x, int y) => y * _width + x;
        float Estimate(int x, int y)
        {
            int dx = Math.Abs(x - goal.X), dy = Math.Abs(y - goal.Y);
            return Math.Max(dx, dy) + .41421356f * Math.Min(dx, dy);
        }

        var first = Index(start.X, start.Y);
        var best = first;
        var bestEstimate = Estimate(start.X, start.Y);
        cost[first] = 0;
        reached[first] = search;
        previous[first] = -1;
        queue.Enqueue(first, Estimate(start.X, start.Y));
        while (queue.TryDequeue(out var index, out _))
        {
            if (closed[index] == search) continue;
            closed[index] = search;
            var (y, x) = Math.DivRem(index, _width);
            if (Estimate(x, y) is var estimate && estimate < bestEstimate) (best, bestEstimate) = (index, estimate);
            if ((x, y) == goal || --left <= 0) break;
            for (var dy = -1; dy <= 1; dy++)
                for (var dx = -1; dx <= 1; dx++)
                {
                    // No cutting of corners: a diagonal step needs both cells beside it.
                    if ((dx | dy) == 0) continue;
                    var next = Index(x + dx, y + dy);
                    if ((uint)(x + dx) >= (uint)_width || (uint)(y + dy) >= (uint)_height || closed[next] == search) continue;
                    var total = cost[index] + (dx != 0 && dy != 0 ? 1.41421356f : 1);
                    if (reached[next] == search && total >= cost[next]) continue;
                    if (!IsOpen(next) || dx != 0 && dy != 0 && (!IsOpen(index + dx) || !IsOpen(index + dy * _width))) continue;
                    cost[next] = total;
                    reached[next] = search;
                    previous[next] = index;
                    queue.Enqueue(next, total + Estimate(x + dx, y + dy));
                }
        }

        var cells = new List<Vector2>();
        for (var index = best; index >= 0; index = previous[index]) cells.Add(CenterOf(index % _width, index / _width));
        cells.Reverse();
        if ((best % _width, best / _width) == goal) cells.Add(target);

        // Keep only the points where the walk has to turn.
        var path = new List<Vector2> { from };
        for (var i = 0; i < cells.Count;)
        {
            var next = i;
            while (next + 1 < cells.Count && CanWalkStraight(path[^1], cells[next + 1])) next++;
            path.Add(cells[next]);
            i = next + 1;
        }
        return path;
    }
}
