using Farm.Sim;
using Farm.Sim.Content;

namespace Farm.Protocol.Client;

/// <summary>A tile rectangle (top-left anchor).</summary>
public readonly record struct Footprint(int X, int Y, int W, int H)
{
    public bool Contains(int tx, int ty) => tx >= X && ty >= Y && tx < X + W && ty < Y + H;

    /// <summary>Chebyshev distance from a tile to the rectangle (0 inside), matching the server's range check.</summary>
    public int Distance(int tx, int ty) =>
        Math.Max(Math.Max(Math.Max(X - tx, tx - (X + W - 1)), 0), Math.Max(Math.Max(Y - ty, ty - (Y + H - 1)), 0));

    public bool Overlaps(Footprint o) => X < o.X + o.W && o.X < X + W && Y < o.Y + o.H && o.Y < Y + H;
}

/// <summary>Something under a roof: a finished building, or a pre-built shell still being restored (the run-down Farmhouse).</summary>
public readonly record struct RoofedStructure(ulong Id, string Def, Footprint Area, bool RunDown);

/// <summary>Roof lift/fade: <c>openness</c> runs 0 (roof on) to 1 (roof lifted) while the local player is in the footprint.</summary>
public static class RoofFade
{
    /// <summary>Openness change per second (a full lift takes a quarter second).</summary>
    public const float Speed = 4f;
    /// <summary>Roof opacity when fully lifted: faint, so the building's shape still reads.</summary>
    public const float OpenAlpha = 0.12f;
    public const float LiftPx = 8f;

    public static float Step(float openness, bool inside, double dt)
    {
        var d = (float)Math.Max(0, dt) * Speed;
        return Math.Clamp(openness + (inside ? d : -d), 0f, 1f);
    }

    private static float Ease(float t) => t * t * (3f - 2f * t);
    public static float Alpha(float openness) => 1f - (1f - OpenAlpha) * Ease(openness);
    public static float Lift(float openness) => LiftPx * Ease(openness);
}

/// <summary>Client-side read model of construction, beds and interaction reach. Display and previews only: the server decides.</summary>
public static class ConstructionView
{
    /// <summary>Matches <c>ServerOptions.InteractRange</c>'s default.</summary>
    public const int InteractRange = 3;

    public static Footprint Area(SiteSnapshot s) => new(s.X, s.Y, s.W, s.H);

    public static Footprint? Area(BuildingSnapshot b, ContentDatabase db) =>
        db.Buildings.TryGetValue(b.Def, out var d) ? new Footprint(b.X, b.Y, d.Footprint[0], d.Footprint[1]) : null;

    /// <summary>
    /// True when a site is an already standing structure (its interior tiles are indoor floor before completion, as the
    /// pre-placed run-down Farmhouse is), as opposed to a bare blueprint or ruin. False while the chunk is not loaded.
    /// </summary>
    public static bool IsStandingShell(SiteSnapshot s, ContentDatabase db, IReadOnlyDictionary<ChunkCoord, ReplicatedChunk> chunks)
    {
        if (!db.Buildings.TryGetValue(s.Def, out var d) || d.Interior.Length != 4) return false;
        return IsIndoor(chunks, s.X + d.Interior[0], s.Y + d.Interior[1]);
    }

    private static bool IsIndoor(IReadOnlyDictionary<ChunkCoord, ReplicatedChunk> chunks, int x, int y)
    {
        if (!World.InBounds(x, y) || !chunks.TryGetValue(ChunkCoord.FromTile(x, y), out var c)) return false;
        return c.Cells[y % WorldConstants.ChunkSize * WorldConstants.ChunkSize + x % WorldConstants.ChunkSize].Indoor;
    }

    /// <summary>Every structure that gets a roof: finished buildings with an interior, plus standing shells.</summary>
    public static IEnumerable<RoofedStructure> Roofed(GameClient c, ContentDatabase db)
    {
        foreach (var b in c.Buildings)
            if (db.Buildings.TryGetValue(b.Def, out var d) && d.Interior.Length == 4)
                yield return new(b.Id, b.Def, new(b.X, b.Y, d.Footprint[0], d.Footprint[1]), false);
        foreach (var s in c.Sites)
            if (IsStandingShell(s, db, c.Chunks))
                yield return new(s.Id, s.Def, Area(s), true);
    }

    /// <summary>Progress bar fractions (0..1): materials delivered against the bill, and build work done.</summary>
    public static (float Materials, float Work) Progress(SiteSnapshot s, ContentDatabase db)
    {
        var work = Math.Clamp(s.ProgressPercent / 100f, 0f, 1f);
        if (!db.Buildings.TryGetValue(s.Def, out var d)) return (0f, work);
        var total = d.Materials.Values.Sum();
        if (total <= 0) return (1f, work);
        return (Math.Clamp(1f - s.Missing.Sum(m => m.N) / (float)total, 0f, 1f), work);
    }

    /// <summary>
    /// Why a blueprint cannot go at (x, y), or null when it looks placeable. Mirrors the server rules using only what this
    /// client can see, to colour the placement ghost.
    /// </summary>
    public static string? BlueprintProblem(GameClient c, ContentDatabase db, string buildingId, int x, int y)
    {
        if (!db.Buildings.TryGetValue(buildingId, out var d) || d.IsLandmark) return "Unknown building.";
        if (d.Unlock is not null && !c.HasTech(d.Unlock)) return $"Locked: needs {d.Unlock}.";
        if (c.Sites.Any(s => s.Def == buildingId) || c.Buildings.Any(b => b.Def == buildingId)) return "Already built or in progress.";
        var area = new Footprint(x, y, d.Footprint[0], d.Footprint[1]);
        if (!World.InBounds(x, y) || !World.InBounds(x + area.W - 1, y + area.H - 1)) return "Out of bounds.";
        if (area.Distance(c.TileX, c.TileY) > InteractRange) return "Too far away.";
        var taken = c.Sites.Select(Area)
            .Concat(c.Buildings.Select(b => Area(b, db)).OfType<Footprint>())
            .Concat(c.Stations.Select(s => db.Workstations.TryGetValue(s.Def, out var w) ? new Footprint(s.X, s.Y, w.Size[0], w.Size[1]) : new Footprint(s.X, s.Y, 1, 1)))
            .Concat(c.Stockpiles.Select(z => new Footprint(z.X, z.Y, z.W, z.H)));
        return taken.Any(area.Overlaps) ? "Blocked." : null;
    }
}

public enum TargetKind { Station, Stockpile, Bed, Site }

public readonly record struct InteractTarget(TargetKind Kind, ulong Id);

/// <summary>What the "use nearby" key can open, in order.</summary>
public static class Interaction
{
    /// <summary>
    /// Targets within reach of the local player. Furniture (stations, stockpiles, beds) comes first, nearest first;
    /// construction sites follow, because standing inside a large footprint would otherwise hide the bed in it.
    /// </summary>
    public static List<InteractTarget> Reachable(GameClient c, ContentDatabase db, int range = ConstructionView.InteractRange)
    {
        var found = new List<(int Rank, int Dist, InteractTarget T)>();
        void Add(int rank, TargetKind kind, ulong id, Footprint area)
        {
            var d = area.Distance(c.TileX, c.TileY);
            if (d <= range) found.Add((rank, d, new(kind, id)));
        }
        foreach (var s in c.Stations) Add(0, TargetKind.Station, s.Id, db.Workstations.TryGetValue(s.Def, out var w) ? new(s.X, s.Y, w.Size[0], w.Size[1]) : new(s.X, s.Y, 1, 1));
        foreach (var z in c.Stockpiles) Add(0, TargetKind.Stockpile, z.Id, new(z.X, z.Y, z.W, z.H));
        foreach (var b in c.Beds) Add(0, TargetKind.Bed, b.Id, new(b.X, b.Y, 1, 1));
        foreach (var s in c.Sites) Add(1, TargetKind.Site, s.Id, ConstructionView.Area(s));
        return found.OrderBy(f => f.Rank).ThenBy(f => f.Dist).ThenBy(f => f.T.Id).Select(f => f.T).ToList();
    }

    /// <summary>The target after <paramref name="current"/> (wrapping), or the first one; null when nothing is in reach.</summary>
    public static InteractTarget? Next(IReadOnlyList<InteractTarget> targets, InteractTarget? current)
    {
        if (targets.Count == 0) return null;
        for (var i = 0; i < targets.Count; i++)
            if (targets[i] == current) return targets[(i + 1) % targets.Count];
        return targets[0];
    }

    /// <summary>The target covering a clicked tile (furniture before the site it stands in).</summary>
    public static InteractTarget? At(GameClient c, ContentDatabase db, int x, int y) =>
        Reachable(c, db, int.MaxValue).Where(t => Covers(c, db, t, x, y)).Select(t => (InteractTarget?)t).FirstOrDefault();

    private static bool Covers(GameClient c, ContentDatabase db, InteractTarget t, int x, int y) => t.Kind switch
    {
        TargetKind.Station => c.Stations.Any(s => s.Id == t.Id && db.Workstations.TryGetValue(s.Def, out var w) && new Footprint(s.X, s.Y, w.Size[0], w.Size[1]).Contains(x, y)),
        TargetKind.Stockpile => c.Stockpiles.Any(z => z.Id == t.Id && new Footprint(z.X, z.Y, z.W, z.H).Contains(x, y)),
        TargetKind.Bed => c.Beds.Any(b => b.Id == t.Id && b.X == x && b.Y == y),
        _ => c.Sites.Any(s => s.Id == t.Id && ConstructionView.Area(s).Contains(x, y)),
    };
}

/// <summary>
/// Whether the local player is in bed. The server does not replicate this per player, so it is derived from our own
/// acked intents and cleared when a night skip ends (the server wakes everyone then).
/// </summary>
public sealed class SleepTracker
{
    private readonly Dictionary<uint, bool> _pending = [];
    private bool _wasSkipping;

    public bool Sleeping { get; private set; }
    /// <summary>True while a sleep or wake intent is awaiting its ack.</summary>
    public bool Pending => _pending.Count > 0;

    public void Sent(uint seq, bool sleeping) => _pending[seq] = sleeping;

    public void OnAck(CommandAck ack)
    {
        if (_pending.Remove(ack.ClientSeq, out var wanted) && ack.Status == CommandStatus.Ok) Sleeping = wanted;
    }

    public void Observe(bool skipping)
    {
        if (_wasSkipping && !skipping) Sleeping = false;
        _wasSkipping = skipping;
    }
}
