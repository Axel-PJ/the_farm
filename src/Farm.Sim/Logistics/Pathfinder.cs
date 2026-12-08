using Farm.Sim.Content;
using Farm.Sim.Stations;

namespace Farm.Sim.Logistics;

/// <summary>Target rectangle for a path: a worker "arrives" once within one tile (Manhattan) of it.</summary>
public readonly record struct GoalRect(int X, int Y, int W, int H)
{
    public int Distance(int x, int y)
    {
        var dx = Math.Max(Math.Max(X - x, 0), x - (X + W - 1));
        var dy = Math.Max(Math.Max(Y - y, 0), y - (Y + H - 1));
        return dx + dy;
    }

    public bool Reached(int x, int y) => Distance(x, y) <= 1;
}

/// <summary>
/// 4-connected A* on the tile grid (ADR-004 step 5). Blocking footprints are cached per 16×16 chunk and rebuilt only when the
/// entity set changes; terrain (ADR-008 §2) is read live from the world, so tile edits need no rebuild. The search is capped by an expansion budget so one request can't blow the tick.
/// </summary>
public sealed class Pathfinder
{
    private const int Side = WorldConstants.WorldSizeTiles;
    private const int Cs = WorldConstants.ChunkSize;
    private static readonly (int Dx, int Dy)[] Dirs = [(1, 0), (0, 1), (-1, 0), (0, -1)];

    private readonly Dictionary<ChunkCoord, bool[]> _blocked = [];
    private (ulong NextId, int Count) _stamp = (0, -1);
    private readonly int[] _g = new int[Side * Side];
    private readonly int[] _parent = new int[Side * Side];
    private readonly int[] _seen = new int[Side * Side];
    private readonly PriorityQueue<int, long> _open = new();
    private int _generation;
    private World? _world;
    private ContentDatabase? _db;

    /// <summary>Walkability cache rebuilds performed (tests assert it is not rebuilt every tick).</summary>
    public int CacheRebuilds { get; private set; }

    /// <summary>Nodes expanded by the most recent search.</summary>
    public int LastExpansions { get; private set; }

    /// <summary>Remembers the world and content for terrain tests, and re-reads blocking structures if the entity set changed.</summary>
    public void Sync(World world, ContentDatabase db)
    {
        _world = world;
        _db = db;
        var stamp = (world.Ids.Next, world.EntityCount);
        if (stamp == _stamp) return;
        _stamp = stamp;
        Rebuild(world, db);
    }

    /// <summary>Forces a rebuild of the blocking footprints on next <see cref="Sync"/>.</summary>
    public void Invalidate() => _stamp = (0, -1);

    private void Rebuild(World world, ContentDatabase db)
    {
        CacheRebuilds++;
        _blocked.Clear();
        foreach (var e in world.Entities)
        {
            if (Landmarks.IsLandmark(e)) { Block(e.X, e.Y); continue; }
            if (!Workstations.IsStation(e)) continue;
            var d = db.Workstations[e.Def!];
            for (var y = e.Y; y < e.Y + d.Size[1]; y++)
                for (var x = e.X; x < e.X + d.Size[0]; x++)
                {
                    var c = ChunkCoord.FromTile(x, y);
                    if (!_blocked.TryGetValue(c, out var arr)) _blocked[c] = arr = new bool[Cs * Cs];
                    arr[(y % Cs) * Cs + x % Cs] = true;
                }
        }
    }

    private void Block(int x, int y)
    {
        var c = ChunkCoord.FromTile(x, y);
        if (!_blocked.TryGetValue(c, out var arr)) _blocked[c] = arr = new bool[Cs * Cs];
        arr[(y % Cs) * Cs + x % Cs] = true;
    }

    public bool Walkable(int x, int y)
    {
        if (!World.InBounds(x, y)) return false;
        if (_blocked.TryGetValue(ChunkCoord.FromTile(x, y), out var arr) && arr[(y % Cs) * Cs + x % Cs]) return false;
        return _world is null || _db!.IsWalkable(_world.GetTile(x, y).Kind);
    }

    /// <summary>Path from (sx, sy) to any tile within reach of <paramref name="goal"/>; empty when already there, null when unreachable or over budget.</summary>
    public int[]? FindPath(int sx, int sy, GoalRect goal, int maxExpansions = 20_000)
    {
        LastExpansions = 0;
        if (goal.Reached(sx, sy)) return [];
        _generation++;
        _open.Clear();
        var start = sy * Side + sx;
        _seen[start] = _generation; _g[start] = 0; _parent[start] = -1;
        _open.Enqueue(start, Key(Heuristic(sx, sy, goal), Heuristic(sx, sy, goal)));
        while (_open.TryDequeue(out var cur, out _))
        {
            var (cx, cy) = (cur % Side, cur / Side);
            if (goal.Reached(cx, cy)) return Trace(cur);
            if (++LastExpansions > maxExpansions) return null;
            var g = _g[cur] + 1;
            foreach (var (dx, dy) in Dirs)
            {
                var (nx, ny) = (cx + dx, cy + dy);
                if (!Walkable(nx, ny)) continue;
                var n = ny * Side + nx;
                if (_seen[n] == _generation && _g[n] <= g) continue;
                _seen[n] = _generation; _g[n] = g; _parent[n] = cur;
                var h = Heuristic(nx, ny, goal);
                _open.Enqueue(n, Key(g + h, h));
            }
        }
        return null;
    }

    private static int Heuristic(int x, int y, GoalRect goal) => Math.Max(0, goal.Distance(x, y) - 1);
    private static long Key(int f, int h) => ((long)f << 20) | (uint)h;

    private int[] Trace(int end)
    {
        var path = new List<int>();
        for (var n = end; _parent[n] >= 0; n = _parent[n]) path.Add(n);
        path.Reverse();
        return [.. path];
    }
}
