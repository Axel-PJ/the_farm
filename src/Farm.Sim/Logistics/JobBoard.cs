using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Masteries;
using Farm.Sim.Stations;

namespace Farm.Sim.Logistics;

/// <summary>A claimable unit of work: a job template plus the reservations it needs and the data used to rank/filter it.</summary>
internal sealed class Offer
{
    public required JobState Job { get; init; }
    public required string WorkType { get; init; }
    public required List<(string Key, int N, int Cap)> Wants { get; init; }
    public required string[] Envs { get; init; }
    public required int Dist { get; init; }
    public int BillPriority { get; init; }
    public EntityId Station { get; init; }
    public EntityId Route { get; init; }
}

/// <summary>
/// Pull-based job board (ADR-003/004): work sources post offers, each idle worker filters by hard eligibility, ranks by
/// <c>priority × distance</c> (pinned station first) and atomically claims the winner's reservations.
/// </summary>
internal static partial class JobBoard
{
    public const int WaterUnits = 5;
    public const int HarvestUnits = 10;

    public static bool OnShift(SpeciesDef sp, TimeBand band) => sp.Schedule switch
    {
        "day" => band == TimeBand.Day,
        "night" => band == TimeBand.Night,
        _ => true,
    };

    public static string EnvAt(World world, int x, int y) => world.GetTile(x, y).Environment;

    /// <summary>Hard eligibility (ADR-003/004): capability, priority, schedule, environment, powered. Checked only when picking.</summary>
    public static bool Eligible(Snapshot snap, WorkerInfo w, Offer o)
    {
        if (!w.Species.Capabilities.ContainsKey(o.WorkType)) return false;
        if (w.State.Priorities.GetValueOrDefault(o.WorkType, Workers.DefaultPriority) <= 0) return false;
        if (!OnShift(w.Species, snap.Band)) return false;
        if (w.State.Activity == Activities.Arriving) return false;
        if (w.Species.Upkeep.Power is not null && !(w.State.Fuel > 0)) return false;
        foreach (var env in o.Envs) if (!w.Species.Environments.Contains(env)) return false;
        if (o.Job.Kind != JobKind.TendLight && !StopsLit(snap, w, o.Job)) return false;
        return true;
    }

    /// <summary>Chooses and claims the best job for an idle worker, or null.</summary>
    public static JobState? Pick(Snapshot snap, WorkerInfo w, Reservations res, IReadOnlyDictionary<string, long> failUntil, long tick)
    {
        var offers = Generate(snap, w)
            .Where(o => Eligible(snap, w, o) && failUntil.GetValueOrDefault(o.Job.Key) <= tick)
            .ToList();
        if (offers.Count == 0) return null;

        // Pinned workers consider their route (then their station) first (hybrid job model).
        if (w.State.PinnedRoute.IsValid && offers.Any(o => o.Route == w.State.PinnedRoute))
            offers = offers.Where(o => o.Route == w.State.PinnedRoute).ToList();
        else if (w.State.PinnedStation.IsValid && offers.Any(o => o.Station == w.State.PinnedStation))
            offers = offers.Where(o => o.Station == w.State.PinnedStation).ToList();

        foreach (var o in offers
            .OrderByDescending(o => w.State.Priorities.GetValueOrDefault(o.WorkType, Workers.DefaultPriority))
            .ThenByDescending(o => o.BillPriority)
            .ThenBy(o => o.Dist)
            .ThenBy(o => o.Job.Key, StringComparer.Ordinal))
        {
            if (res.TryClaim(o.Job, o.Wants)) return o.Job;
        }
        return null;
    }

    // ---------------- offer generation ----------------

    private static IEnumerable<Offer> Generate(Snapshot snap, WorkerInfo w)
    {
        var carry = w.Species.Stats.Carry;
        var (wx, wy) = (w.Entity.X, w.Entity.Y);
        foreach (var o in RouteOffers(snap, w)) yield return o;
        foreach (var s in snap.Stations)
        {
            foreach (var o in StationOffers(snap, w, s, carry)) yield return o;
        }
        foreach (var o in RebalanceOffers(snap, w, carry)) yield return o;
        foreach (var o in SiteOffers(snap, w, carry)) yield return o;
        foreach (var o in CropOffers(snap, w, wx, wy)) yield return o;
        foreach (var o in RefuelOffers(snap, w, carry)) yield return o;
        foreach (var o in LightOffers(snap, w)) yield return o;
        foreach (var o in LivestockOffers(snap, w)) yield return o;
    }

    private static IEnumerable<Offer> StationOffers(Snapshot snap, WorkerInfo w, StationInfo s, int carry)
    {
        var db = snap.Db;
        var res = snap.Res;
        var st = s.State;

        // 1. Output buffer -> best stockpile (one item type and quality per trip; a full quality never blocks another).
        foreach (var (item, quality) in DistinctItemQualities(st.Output))
        {
            var availItem = st.Output.Count(item) - res.Get(Keys.Src(s.Entity.Id, item));
            var avail = Math.Min(availItem, st.Output.Count(item, quality));
            if (avail <= 0) continue;
            var dst = BestStockpile(snap, item, s.Entity.X, s.Entity.Y, quality: quality);
            if (dst is null) continue;
            var unreservedRoom = dst.Value.Room - res.Get(Keys.Room(dst.Value.Zone.Entity.Id));
            var o = HaulOffer(snap, w, s.Entity, dst.Value.Zone.Entity, item, Math.Min(avail, Math.Min(carry, unreservedRoom)),
                st.Output.Count(item), dst.Value.Room, s.Entity.Id);
            if (o is not null) yield return o;
        }

        // 2. Bills: continue an interrupted run, start a run, or feed the input buffer. Only the best runnable bill acts.
        Bill? active = null;
        foreach (var bill in st.Bills.OrderByDescending(b => b.Priority).ThenBy(b => b.Id.Value))
        {
            var reason = BillRules.Evaluate(snap, s, bill);
            if (reason == BlockReason.InProgress)
            {
                if (res.Get(Keys.Station(s.Entity.Id)) == 0) yield return CraftOffer(snap, w, s, bill, st.Run!.Recipe);
                continue;
            }
            if (active is null && reason == BlockReason.None) active = bill;
        }
        if (active is null || st.Run is not null) yield break;

        var recipe = db.Recipes[active.Recipe];
        if (st.Input.Has(recipe.Inputs))
        {
            yield return CraftOffer(snap, w, s, active, recipe.Id);
            yield break;
        }
        var runs = Math.Min(2, BillRules.RemainingRuns(snap, active, recipe));
        foreach (var inp in recipe.Inputs)
        {
            var have = st.Input.Count(inp.Item) + res.Get(Keys.In(s.Entity.Id, inp.Item));
            var want = runs * inp.N - have;
            if (want <= 0) continue;
            var roomIn = s.Def.InputBuffer - st.Input.Total - res.Get(Keys.InTotal(s.Entity.Id));
            var src = snap.Zones
                .Where(z => z.State.Items.Count(inp.Item) - res.Get(Keys.Src(z.Entity.Id, inp.Item)) > 0)
                .OrderBy(z => Snapshot.Manhattan(z.Entity.X, z.Entity.Y, s.Entity.X, s.Entity.Y)).ThenBy(z => z.Entity.Id.Value)
                .FirstOrDefault();
            if (src is null) continue;
            var unreserved = src.State.Items.Count(inp.Item) - res.Get(Keys.Src(src.Entity.Id, inp.Item));
            var n = Math.Min(Math.Min(want, carry), Math.Min(unreserved, roomIn));
            if (n <= 0) continue;
            var job = HaulJob(src.Entity, s.Entity, inp.Item, n, active.Id);
            job.Station = s.Entity.Id;
            yield return new Offer
            {
                Job = job, WorkType = "haul", BillPriority = active.Priority, Station = s.Entity.Id,
                Envs = [JobBoard.EnvAt(snap.World, src.Entity.X, src.Entity.Y), EnvAt(snap.World, s.Entity.X, s.Entity.Y)],
                Dist = Snapshot.Manhattan(w.Entity.X, w.Entity.Y, src.Entity.X, src.Entity.Y),
                Wants =
                [
                    (Keys.Src(src.Entity.Id, inp.Item), n, src.State.Items.Count(inp.Item)),
                    (Keys.In(s.Entity.Id, inp.Item), n, int.MaxValue),
                    (Keys.InTotal(s.Entity.Id), n, Math.Max(0, s.Def.InputBuffer - st.Input.Total)),
                ],
            };
        }
    }

    private static Offer CraftOffer(Snapshot snap, WorkerInfo w, StationInfo s, Bill bill, string recipeId)
    {
        var recipe = snap.Db.Recipes[recipeId];
        var job = new JobState
        {
            Kind = JobKind.Craft, Station = s.Entity.Id, Bill = bill.Id, WorkType = recipe.WorkType,
            Key = $"craft:{s.Entity.Id}:{recipeId}",
            Stops = [new Stop { Action = StopAction.Craft, Entity = s.Entity.Id, Item = recipeId }],
        };
        return new Offer
        {
            Job = job, WorkType = recipe.WorkType, BillPriority = bill.Priority, Station = s.Entity.Id,
            Envs = [EnvAt(snap.World, s.Entity.X, s.Entity.Y)],
            Dist = Snapshot.Manhattan(w.Entity.X, w.Entity.Y, s.Entity.X, s.Entity.Y),
            Wants = [(Keys.Station(s.Entity.Id), 1, Math.Max(1, s.Def.WorkerSlots))],
        };
    }

    private static JobState HaulJob(Entity src, Entity dst, string item, int n, EntityId bill = default) => new()
    {
        Kind = JobKind.Haul, WorkType = "haul", Bill = bill, Key = $"haul:{src.Id}:{dst.Id}:{item}",
        Stops =
        [
            new Stop { Action = StopAction.PickUp, Entity = src.Id, Item = item, N = n },
            new Stop { Action = StopAction.DropOff, Entity = dst.Id, Item = item, N = n },
        ],
    };

    private static Offer? HaulOffer(Snapshot snap, WorkerInfo w, Entity src, Entity dst, string item, int n, int srcCount, int dstRoom, EntityId station = default)
    {
        if (n <= 0) return null;
        return new Offer
        {
            Job = HaulJob(src, dst, item, n), WorkType = "haul", Station = station,
            Envs = [EnvAt(snap.World, src.X, src.Y), EnvAt(snap.World, dst.X, dst.Y)],
            Dist = Snapshot.Manhattan(w.Entity.X, w.Entity.Y, src.X, src.Y),
            Wants = [(Keys.Src(src.Id, item), n, srcCount), (Keys.Room(dst.Id), n, dstRoom), (Keys.In(dst.Id, item), n, int.MaxValue)],
        };
    }

    /// <summary>Stockpile -> stockpile hauls: items a zone no longer accepts, or items sitting below a higher-priority zone with room.</summary>
    private static IEnumerable<Offer> RebalanceOffers(Snapshot snap, WorkerInfo w, int carry)
    {
        foreach (var z in snap.Zones)
        {
            foreach (var (item, quality) in DistinctItemQualities(z.State.Items))
            {
                var availItem = z.State.Items.Count(item) - snap.Res.Get(Keys.Src(z.Entity.Id, item));
                var avail = Math.Min(availItem, z.State.Items.Count(item, quality));
                if (avail <= 0) continue;
                var accepted = Stockpiles.Accepts(snap.Db, z.State, item);
                if (accepted && HeldByRoute(snap, z.Entity.Id, item)) continue;
                var dst = BestStockpile(snap, item, z.Entity.X, z.Entity.Y, exclude: z.Entity.Id, minPriority: accepted ? z.State.Priority + 1 : int.MinValue, quality: quality);
                if (dst is null) continue;
                var unreservedRoom = dst.Value.Room - snap.Res.Get(Keys.Room(dst.Value.Zone.Entity.Id));
                var o = HaulOffer(snap, w, z.Entity, dst.Value.Zone.Entity, item, Math.Min(avail, Math.Min(carry, unreservedRoom)),
                    z.State.Items.Count(item), dst.Value.Room);
                if (o is not null) yield return o;
            }
        }
    }

    private static IEnumerable<(string Item, string? Quality)> DistinctItemQualities(Inventory inv) =>
        inv.Stacks.Select(x => (x.Item, Quality: CookingQualities.NormalizeTag(x.Quality))).Distinct();

    /// <summary>Nearest ripe crop to harvest and nearest dry crop to water (one offer each keeps the board small).</summary>
    private static IEnumerable<Offer> CropOffers(Snapshot snap, WorkerInfo w, int wx, int wy)
    {
        var res = snap.Res;
        var db = snap.Db;
        (int X, int Y, CropState Crop, CropDef Def)? ripe = null, dry = null;
        var ripeD = int.MaxValue; var dryD = int.MaxValue;
        foreach (var c in snap.Crops)
        {
            if (res.Get(Keys.Tile(c.X, c.Y)) > 0) continue;
            var d = Snapshot.Manhattan(wx, wy, c.X, c.Y);
            if (FarmingSystem.IsRipe(c.Def, c.Crop, snap.World.GetTile(c.X, c.Y).Fertilized))
            {
                if (d < ripeD && TimeBands.Matches(TimeBands.Parse(c.Def.HarvestBand), snap.Band)) { ripe = c; ripeD = d; }
            }
            else if (FarmingSystem.NeedsWater(c.Crop) && d < dryD) { dry = c; dryD = d; }
        }
        if (ripe is { } r)
        {
            var dst = BestStockpile(snap, r.Def.Yield.Item, r.X, r.Y, minRoom: r.Def.Yield.Max);
            if (dst is not null)
                yield return new Offer
                {
                    WorkType = "farm", Dist = ripeD, Envs = [EnvAt(snap.World, r.X, r.Y)],
                    Job = new JobState
                    {
                        Kind = JobKind.Harvest, WorkType = "farm", Key = $"harvest:{r.X},{r.Y}",
                        Stops =
                        [
                            new Stop { Action = StopAction.Harvest, X = r.X, Y = r.Y, Units = HarvestUnits },
                            new Stop { Action = StopAction.DropOff, Entity = dst.Value.Zone.Entity.Id, Item = r.Def.Yield.Item, N = r.Def.Yield.Max },
                        ],
                    },
                    Wants =
                    [
                        (Keys.Tile(r.X, r.Y), 1, 1),
                        (Keys.Room(dst.Value.Zone.Entity.Id), r.Def.Yield.Max, dst.Value.Room),
                        (Keys.In(dst.Value.Zone.Entity.Id, r.Def.Yield.Item), r.Def.Yield.Max, int.MaxValue),
                    ],
                };
        }
        if (dry is { } t)
        {
            var well = snap.Stations.Where(s => s.Def.WorkType == "tend" && s.Def.Recipes.Count == 0)
                .OrderBy(s => Snapshot.Manhattan(t.X, t.Y, s.Entity.X, s.Entity.Y)).ThenBy(s => s.Entity.Id.Value).FirstOrDefault();
            if (well is not null)
                yield return new Offer
                {
                    WorkType = "tend", Dist = dryD, Envs = [EnvAt(snap.World, t.X, t.Y), EnvAt(snap.World, well.Entity.X, well.Entity.Y)],
                    Job = new JobState
                    {
                        Kind = JobKind.Tend, WorkType = "tend", Key = $"tend:{t.X},{t.Y}",
                        Stops =
                        [
                            new Stop { Action = StopAction.FetchWater, Entity = well.Entity.Id, Units = WaterUnits },
                            new Stop { Action = StopAction.Water, X = t.X, Y = t.Y, Units = WaterUnits },
                        ],
                    },
                    Wants = [(Keys.Tile(t.X, t.Y), 1, 1)],
                };
        }
    }

    /// <summary>Refuel-capable workers carry fuel to unpowered workers (a constructs can't walk to the stockpile itself at 0%).</summary>
    private static IEnumerable<Offer> RefuelOffers(Snapshot snap, WorkerInfo w, int carry)
    {
        if (!w.Species.Capabilities.ContainsKey("refuel")) yield break;
        foreach (var t in snap.Crew)
        {
            if (t.Entity.Id == w.Entity.Id || t.State.Activity != Activities.IdleUnpowered || snap.Res.Get(Keys.Worker(t.Entity.Id)) > 0) continue;
            if (t.Species.Upkeep.Power is not { Item: { } fuelItem } pw) continue;
            var need = (int)Math.Floor(pw.Tank - (t.State.Fuel ?? 0));
            var src = snap.Zones
                .Where(z => z.State.Items.Count(fuelItem) - snap.Res.Get(Keys.Src(z.Entity.Id, fuelItem)) > 0)
                .OrderBy(z => Snapshot.Manhattan(z.Entity.X, z.Entity.Y, w.Entity.X, w.Entity.Y)).ThenBy(z => z.Entity.Id.Value)
                .FirstOrDefault();
            if (src is null || need <= 0) continue;
            var n = Math.Min(Math.Min(need, carry), src.State.Items.Count(fuelItem) - snap.Res.Get(Keys.Src(src.Entity.Id, fuelItem)));
            if (n <= 0) continue;
            yield return new Offer
            {
                WorkType = "refuel", Dist = Snapshot.Manhattan(w.Entity.X, w.Entity.Y, src.Entity.X, src.Entity.Y),
                Envs = [EnvAt(snap.World, src.Entity.X, src.Entity.Y), EnvAt(snap.World, t.Entity.X, t.Entity.Y)],
                Job = new JobState
                {
                    Kind = JobKind.Refuel, WorkType = "refuel", Key = $"refuel:{t.Entity.Id}",
                    Stops =
                    [
                        new Stop { Action = StopAction.PickUp, Entity = src.Entity.Id, Item = fuelItem, N = n },
                        new Stop { Action = StopAction.DropOff, Entity = t.Entity.Id, Item = fuelItem, N = n },
                    ],
                },
                Wants =
                [
                    (Keys.Worker(t.Entity.Id), 1, 1),
                    (Keys.Src(src.Entity.Id, fuelItem), n, src.State.Items.Count(fuelItem)),
                ],
            };
        }
    }

    /// <summary>Best stockpile for an item (and optional culinary quality): highest priority, then nearest, with unreserved room. <paramref name="minPriority"/> filters strictly-better homes.</summary>
    public static (StockInfo Zone, int Room)? BestStockpile(Snapshot snap, string item, int fromX, int fromY,
        EntityId exclude = default, int minPriority = int.MinValue, int minRoom = 1, string? quality = null)
    {
        (StockInfo Zone, int Room)? best = null;
        foreach (var z in snap.Zones)
        {
            if (z.Entity.Id == exclude || z.State.Priority < minPriority) continue;
            var room = Stockpiles.Room(snap.Db, z.State, item, quality);
            if (room - snap.Res.Get(Keys.Room(z.Entity.Id)) < minRoom) continue;
            if (best is null || Better(z, best.Value.Zone, fromX, fromY)) best = (z, room);
        }
        return best;
    }

    private static bool Better(StockInfo a, StockInfo b, int x, int y)
    {
        if (a.State.Priority != b.State.Priority) return a.State.Priority > b.State.Priority;
        var da = Snapshot.Manhattan(a.Entity.X, a.Entity.Y, x, y);
        var db = Snapshot.Manhattan(b.Entity.X, b.Entity.Y, x, y);
        return da != db ? da < db : a.Entity.Id.Value < b.Entity.Id.Value;
    }
}
