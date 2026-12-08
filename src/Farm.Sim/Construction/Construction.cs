using System.Text.Json.Serialization;
using Farm.Sim.Content;
using Farm.Sim.Economy;
using Farm.Sim.Logistics;
using Farm.Sim.Stations;

namespace Farm.Sim.Construction;

/// <summary>Raised on <see cref="World.NpcSettled"/> when a landmark is finished and its NPC moves in.</summary>
public readonly record struct NpcSettled(string Npc, string Landmark, long Tick);

/// <summary>Runtime state of a construction site: the stockpile-sink contents plus accrued build work (stored in <see cref="Entity.Data"/>).</summary>
public sealed class SiteState
{
    /// <summary>Materials delivered so far (only items of the building's bill are accepted, never more than required).</summary>
    public Inventory Delivered { get; set; } = new();
    public double Progress { get; set; }
    /// <summary>False for an unpaid landmark ruin: nothing may be delivered or built until the charter fee is paid.</summary>
    public bool Started { get; set; }
    /// <summary>Charter fee currently paid into the site (refunded on cancel).</summary>
    public long FeePaid { get; set; }
    /// <summary>Footprint copied from the building def at placement so placement checks need no content lookup.</summary>
    public int W { get; set; } = 1;
    public int H { get; set; } = 1;
}

public enum ConstructionStatus
{
    Ok,
    UnknownBuilding,
    NotASite,
    Blocked,
    Locked,
    AlreadyExists,
    NotStarted,
    AlreadyStarted,
    InsufficientFunds,
    NothingToDeliver,
    MaterialsMissing,
    NoRoomForRefund,
    InvalidAmount,
}

public readonly record struct ConstructionResult(ConstructionStatus Status, int Amount = 0, bool Completed = false, Entity? Entity = null)
{
    public bool Ok => Status == ConstructionStatus.Ok;
}

/// <summary>
/// Construction sites (ADR-006 Step 3): a site is a stockpile sink with a fixed material bill, filled by the existing haul jobs
/// (or by hand), then built by <c>build</c> work that accrues work units (workers or hands-on, same code path).
/// Every mutating call is all-or-nothing. Completed buildings leave a <see cref="BuildingKind"/> entity and flip tech flags.
/// </summary>
public static class Construction
{
    public const string SiteKind = "construction_site";
    public const string BuildingKind = "building";
    public const string StorageSpawn = "stockpile";
    public const string BedSpawn = "bed";
    /// <summary>Workers that may build one site at the same time.</summary>
    public const int BuildSlots = 2;
    /// <summary>Base work units a worker spends per build stop (the site is credited on completion of the stop).</summary>
    public const double BuildChunkUnits = 10;

    public static bool IsSite(Entity e) => e.Kind == SiteKind && e.Def is not null;
    public static bool IsBuilding(Entity e) => e.Kind == BuildingKind && e.Def is not null;
    public static SiteState GetState(Entity e) => LogisticsJson.Read<SiteState>(e);
    public static void SetState(Entity e, SiteState s) => LogisticsJson.Write(e, s);
    public static IEnumerable<Entity> Sites(World world) => world.Entities.Where(IsSite);

    public static (int W, int H) Size(BuildingDef def) => (def.Footprint[0], def.Footprint[1]);

    /// <summary>True when a construction site covers any tile of the rect (stations/stockpiles may not be placed on a ruin).</summary>
    public static bool BlocksFootprint(World world, int x, int y, int w, int h)
    {
        foreach (var e in world.Entities)
        {
            if (!IsSite(e)) continue;
            var st = GetState(e);
            if (Stockpiles.Overlaps(x, y, w, h, e.X, e.Y, st.W, st.H)) return true;
        }
        return false;
    }

    /// <summary>Remaining materials (item, amount) the site still needs, in deterministic order.</summary>
    public static List<ItemStackDef> Missing(BuildingDef def, SiteState st) =>
        def.Materials.OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => new ItemStackDef { Item = kv.Key, N = Math.Max(0, kv.Value - st.Delivered.Count(kv.Key)) })
            .Where(m => m.N > 0).ToList();

    public static bool FullyStocked(BuildingDef def, SiteState st) => Missing(def, st).Count == 0;
    public static double RemainingWork(BuildingDef def, SiteState st) => Math.Max(0, def.BuildWorkUnits - st.Progress);

    // ---------------------------------------------------------------- placing

    /// <summary>
    /// Places a blueprint site at the top-left anchor. Landmarks are created unstarted (charter fee unpaid); everything else starts at once.
    /// Fails when blocked (bounds/overlap), when the prerequisite tech is missing, or when that building already exists / is in progress.
    /// </summary>
    public static ConstructionResult Place(World world, ContentDatabase db, string buildingId, int x, int y, bool ignoreUnlock = false)
    {
        if (!db.Buildings.TryGetValue(buildingId, out var def)) return new(ConstructionStatus.UnknownBuilding);
        if (!ignoreUnlock && def.Unlock is not null && !world.Tech.Contains(def.Unlock)) return new(ConstructionStatus.Locked);
        if (world.Entities.Any(e => (IsSite(e) || IsBuilding(e)) && e.Def == buildingId)) return new(ConstructionStatus.AlreadyExists);
        var (w, h) = Size(def);
        if (!World.InBounds(x, y) || !World.InBounds(x + w - 1, y + h - 1)) return new(ConstructionStatus.Blocked);
        if (!db.CanBuildOn(world, x, y, w, h)) return new(ConstructionStatus.Blocked);
        if (Farming.FarmObjects.Blocks(world, x, y, w, h)) return new(ConstructionStatus.Blocked);
        if (Rails.Blocks(world, x, y, w, h)) return new(ConstructionStatus.Blocked);
        foreach (var o in world.Entities)
        {
            var (ow, oh) = FootprintOf(db, o);
            if (ow > 0 && Stockpiles.Overlaps(x, y, w, h, o.X, o.Y, ow, oh)) return new(ConstructionStatus.Blocked);
        }
        var site = world.Spawn(SiteKind, buildingId, x, y);
        SetState(site, new SiteState { Started = !def.IsLandmark, W = w, H = h });
        return new(ConstructionStatus.Ok, Entity: site);
    }

    private static (int W, int H) FootprintOf(ContentDatabase db, Entity o)
    {
        if (IsSite(o)) { var st = GetState(o); return (st.W, st.H); }
        if (IsBuilding(o)) return db.Buildings.TryGetValue(o.Def!, out var b) ? Size(b) : (0, 0); // a new blueprint may not overlap a standing building
        if (Workstations.IsStation(o)) return (db.Workstations[o.Def!].Size[0], db.Workstations[o.Def!].Size[1]);
        if (Stockpiles.IsStockpile(o)) { var s = Stockpiles.GetState(o); return (s.W, s.H); }
        return (0, 0);
    }

    // ---------------------------------------------------------------- landmark charter

    /// <summary>Pays a landmark's charter fee from the treasury and opens the site. All or nothing.</summary>
    public static ConstructionResult Start(World world, ContentDatabase db, Entity site)
    {
        if (!TryDef(db, site, out var def)) return new(ConstructionStatus.NotASite);
        var st = GetState(site);
        if (st.Started) return new(ConstructionStatus.AlreadyStarted);
        if (world.Treasury < def.CharterFee) return new(ConstructionStatus.InsufficientFunds);
        world.Treasury -= def.CharterFee;
        st.Started = true;
        st.FeePaid = def.CharterFee;
        SetState(site, st);
        world.Ledger.Add(new LedgerEntry(world.Clock.TickCount, "construction", $"Charter paid for {def.Name}: {def.CharterFee} gold.", def.Id, def.CharterFee));
        return new(ConstructionStatus.Ok, (int)def.CharterFee);
    }

    // ---------------------------------------------------------------- materials

    /// <summary>Hands-on delivery: moves every needed material the player carries into the site (never more than the bill needs).</summary>
    public static ConstructionResult Deliver(ContentDatabase db, Entity site, Inventory source)
    {
        if (!TryDef(db, site, out var def)) return new(ConstructionStatus.NotASite);
        var st = GetState(site);
        if (!st.Started) return new(ConstructionStatus.NotStarted);
        var moved = 0;
        foreach (var m in Missing(def, st))
        {
            var n = Math.Min(m.N, source.Count(m.Item));
            if (n <= 0 || !source.Remove(m.Item, n)) continue;
            st.Delivered.Add(db, m.Item, n);
            moved += n;
        }
        if (moved == 0) return new(ConstructionStatus.NothingToDeliver);
        SetState(site, st);
        return new(ConstructionStatus.Ok, moved);
    }

    /// <summary>Worker delivery: accepts up to <paramref name="n"/> of an item the bill still needs; returns how many were taken (0 = refused).</summary>
    public static int Accept(ContentDatabase db, Entity site, string item, int n)
    {
        if (!TryDef(db, site, out var def) || n <= 0) return 0;
        var st = GetState(site);
        if (!st.Started) return 0;
        var take = Math.Min(n, Missing(def, st).FirstOrDefault(m => m.Item == item)?.N ?? 0);
        if (take <= 0) return 0;
        st.Delivered.Add(db, item, take);
        SetState(site, st);
        return take;
    }

    // ---------------------------------------------------------------- building

    /// <summary>
    /// Applies build work (workers and hands-on share this). Needs the full bill delivered. Finishing the last unit completes the
    /// building in the same call: interior tiles flip to indoor, tech flags are granted, landmarks fire <see cref="NpcSettled"/>.
    /// </summary>
    public static ConstructionResult AddWork(World world, ContentDatabase db, Entity site, double workUnits)
    {
        if (!TryDef(db, site, out var def)) return new(ConstructionStatus.NotASite);
        if (!(workUnits > 0)) return new(ConstructionStatus.InvalidAmount);
        var st = GetState(site);
        if (!st.Started) return new(ConstructionStatus.NotStarted);
        if (!FullyStocked(def, st)) return new(ConstructionStatus.MaterialsMissing);
        st.Progress = Math.Min(def.BuildWorkUnits, st.Progress + workUnits);
        if (st.Progress < def.BuildWorkUnits)
        {
            SetState(site, st);
            return new(ConstructionStatus.Ok);
        }
        Complete(world, db, site, def);
        return new(ConstructionStatus.Ok, Completed: true);
    }

    private static void Complete(World world, ContentDatabase db, Entity site, BuildingDef def)
    {
        var (x, y) = (site.X, site.Y);
        world.RemoveEntity(site.Id);
        StampInterior(world, def, x, y);
        world.Spawn(BuildingKind, def.Id, x, y);
        foreach (var sp in def.Spawns)
        {
            switch (sp.Kind)
            {
                case StorageSpawn: Stockpiles.Create(world, db, x + sp.X, y + sp.Y, sp.W, sp.H, priority: 3); break;
                case BedSpawn: if (!Beds.All(world).Any(b => b.X == x + sp.X && b.Y == y + sp.Y)) world.Spawn(Beds.EntityKind, Beds.EntityKind, x + sp.X, y + sp.Y); break;
            }
        }
        foreach (var t in def.GrantsTech)
            if (world.Tech.Add(t)) world.Ledger.Add(new LedgerEntry(world.Clock.TickCount, "tech", $"Unlocked {t}."));
        world.Ledger.Add(new LedgerEntry(world.Clock.TickCount, "construction", $"{def.Name} is finished.", def.Id));
        if (def.Npc is { } npc)
        {
            world.Ledger.Add(new LedgerEntry(world.Clock.TickCount, LedgerKinds.NpcSettled, NpcText.ArrivalLine(def), npc));
            world.RaiseNpcSettled(new NpcSettled(npc, def.Id, world.Clock.TickCount));
        }
    }

    /// <summary>Marks the building's interior tiles <c>indoor</c> (roof-off interiors, ADR-006). Idempotent.</summary>
    public static void StampInterior(World world, BuildingDef def, int x, int y)
    {
        if (def.Interior.Length != 4) return;
        for (var ty = y + def.Interior[1]; ty < y + def.Interior[1] + def.Interior[3]; ty++)
            for (var tx = x + def.Interior[0]; tx < x + def.Interior[0] + def.Interior[2]; tx++)
                if (World.InBounds(tx, ty)) world.SetTile(tx, ty, world.GetTile(tx, ty).WithIndoor(true));
    }

    // ---------------------------------------------------------------- cancel

    /// <summary>
    /// Cancels a site with a 100% refund, atomically: the delivered materials go to <paramref name="into"/> (the player) and any
    /// overflow into stockpiles; if they don't all fit, nothing at all changes. A landmark returns to its unstarted ruin and its
    /// charter fee is refunded to the treasury; any other site is removed.
    /// </summary>
    public static ConstructionResult Cancel(World world, ContentDatabase db, Entity site, Inventory? into)
    {
        if (!TryDef(db, site, out var def)) return new(ConstructionStatus.NotASite);
        var st = GetState(site);
        var intoBefore = into?.Stacks.ToList();
        var zones = Stockpiles.All(world).Select(z => (Zone: z, Data: z.Data?.DeepClone())).ToList();
        var refunded = 0;
        foreach (var s in st.Delivered.Stacks.ToList())
        {
            var left = s.N;
            if (into is not null) left -= into.Add(db, s.Item, left);
            if (left > 0) left -= Town.Store(world, db, s.Item, left);
            if (left > 0)
            {
                if (into is not null) into.Stacks = intoBefore!;
                foreach (var (z, data) in zones) z.Data = (System.Text.Json.Nodes.JsonObject?)data;
                return new(ConstructionStatus.NoRoomForRefund);
            }
            refunded += s.N;
        }
        world.Treasury += st.FeePaid;
        if (def.IsLandmark) SetState(site, new SiteState { W = st.W, H = st.H });
        else world.RemoveEntity(site.Id);
        return new(ConstructionStatus.Ok, refunded);
    }

    private static bool TryDef(ContentDatabase db, Entity e, out BuildingDef def)
    {
        def = null!;
        return IsSite(e) && db.Buildings.TryGetValue(e.Def!, out def!);
    }

    public static bool TryGetDef(ContentDatabase db, Entity e, out BuildingDef def) => TryDef(db, e, out def);
}

/// <summary>Bed structures (Farmhouse bed, ADR-006): feed the co-op sleep quorum and mark the respawn point.</summary>
public static class Beds
{
    public const string EntityKind = "bed";

    public static bool IsBed(Entity e) => e.Kind == EntityKind;
    public static IEnumerable<Entity> All(World world) => world.Entities.Where(IsBed);

    /// <summary>The bed nearest to (x, y) (Chebyshev), lowest id on ties; null when there is none.</summary>
    public static Entity? Nearest(World world, int x, int y) =>
        All(world).OrderBy(b => Math.Max(Math.Abs(b.X - x), Math.Abs(b.Y - y))).ThenBy(b => b.Id.Value).FirstOrDefault();

    public static bool InRange(Entity bed, int x, int y, int range) => Math.Max(Math.Abs(bed.X - x), Math.Abs(bed.Y - y)) <= range;

    /// <summary>Tile a player wakes/respawns on: the bed's own tile (beds are walk-over furniture).</summary>
    public static (int X, int Y) RespawnTile(Entity bed) => (bed.X, bed.Y);
}
