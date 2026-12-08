using System.Runtime.CompilerServices;
using Farm.Sim.Content;
using Farm.Sim.Economy;

[assembly: InternalsVisibleTo("Farm.Sim.Tests")]

namespace Farm.Sim.Logistics;

/// <summary>Species keepsakes (M2.5): the favourite item a creature may hold for a small stat bonus.</summary>
public static class Keepsakes
{
    /// <summary>
    /// The carry a keepsake grants: <c>carry * mult</c>, rounded down. The epsilon guards against float error
    /// (e.g. 50 * 1.14 = 56.99999999999999 in double must still give 57).
    /// </summary>
    public static int RoundedCarry(int carry, double mult) => (int)Math.Floor(carry * mult + 1e-9);

    /// <summary>L'objet satisfait le keepsake actuel de l'espèce. Faux si null, vide ou inconnu.</summary>
    public static bool Matches(ContentDatabase db, SpeciesDef species, string? item)
    {
        if (string.IsNullOrEmpty(item)) return false;
        if (species.Keepsake is not { } k) return false;
        if (!db.Items.TryGetValue(item, out var def)) return false;
        return k.Item is not null ? k.Item == item : def.Tags.Contains(k.Tag ?? "");
    }

    /// <summary>
    /// Quantity of <paramref name="item"/> the town still needs, which a keepsake taker must leave alone (M2.5 rules, ADR-007 §5):
    /// station bills, construction sites, open contracts and open favors. The player's inventory is ignored.
    /// </summary>
    internal static int Demand(Snapshot snap, string item) =>
        BillDemand(snap, item) + SiteDemand(snap, item) + ContractDemand(snap, item) + FavorDemand(snap, item);

    /// <summary>
    /// True when a creature may take one <paramref name="item"/> from <paramref name="zone"/>: it never takes the last unit of the
    /// zone (<c>libre(zone) &gt;= 2</c>) and leaves the town's demand covered (<c>libre(town) &gt;= 2 + Demand</c>).
    /// <paramref name="ownClaim"/> is 1 when the creature is taking its own reservation, 0 otherwise.
    /// </summary>
    internal static bool CanTake(Snapshot snap, StockInfo zone, string item, int ownClaim)
    {
        int Free(StockInfo z) =>
            z.State.Items.Count(item) - snap.Res.Get(Keys.Src(z.Entity.Id, item)) + (z.Entity.Id == zone.Entity.Id ? ownClaim : 0);

        var libreZone = Free(zone);
        var libreTown = snap.Zones.Sum(z => Math.Max(0, Free(z)));
        return libreZone >= 2 && libreTown >= 2 + Demand(snap, item);
    }

    /// <summary>
    /// Per station: each runnable bill wants at most 2 runs of <c>N</c> units now; the station's buffer and its claimed inbound
    /// units are subtracted once for the whole station. Paused bills, unknown recipes and hands-on-only recipes are ignored.
    /// </summary>
    private static int BillDemand(Snapshot snap, string item)
    {
        var sum = 0;
        foreach (var station in snap.Stations)
        {
            var wanted = 0;
            foreach (var bill in station.State.Bills)
            {
                if (bill.Paused) continue;
                if (!snap.Db.Recipes.TryGetValue(bill.Recipe, out var recipe) || recipe.HandsOnOnly) continue;
                var n = recipe.Inputs.Where(i => i.Item == item).Sum(i => i.N);
                if (n == 0) continue;
                wanted += Math.Min(2, BillRules.RemainingRuns(snap, bill, recipe)) * n;
            }
            if (wanted == 0) continue;
            var held = station.State.Input.Count(item) + snap.Res.Get(Keys.In(station.Entity.Id, item));
            sum += Math.Max(0, wanted - held);
        }
        return sum;
    }

    /// <summary>Materials still missing on started construction sites, net of what is already claimed for them.</summary>
    private static int SiteDemand(Snapshot snap, string item)
    {
        var sum = 0;
        foreach (var site in snap.Sites)
        {
            if (!site.State.Started) continue;
            foreach (var m in Construction.Construction.Missing(site.Def, site.State))
                if (m.Item == item) sum += Math.Max(0, m.N - snap.Res.Get(Keys.Site(site.Entity.Id, item)));
        }
        return sum;
    }

    /// <summary>Wants of every active merchant contract.</summary>
    private static int ContractDemand(Snapshot snap, string item) =>
        Contracts.Active(snap.World, snap.Db).Sum(c => c.Wants.Where(w => w.Item == item).Sum(w => w.N));

    /// <summary>What every open favor still misses (delivered goods already subtracted).</summary>
    private static int FavorDemand(Snapshot snap, string item) =>
        Favors.Open(snap.World, snap.Db).Sum(f => Favors.Missing(snap.World, f).Where(m => m.Item == item).Sum(m => m.N));

    /// <summary>
    /// Builds a <c>TakeKeepsake</c> job for <paramref name="w"/> and reserves one unit of it, or returns null when nothing is allowed.
    /// Stockpiles in the species' environments are tried by Manhattan distance, then id; for each, the items are tried by id.
    /// The first pair that <see cref="CanTake"/> allows and whose reservation succeeds wins. Schedule, nap, fuel, haul capacity,
    /// priorities and <c>KeepsakeItem</c> are the engine's business, not checked here.
    /// </summary>
    internal static JobState? TryClaim(Snapshot snap, WorkerInfo w)
    {
        if (w.Species.Keepsake is not { } k) return null;

        var items = k.Item is { } item
            ? new List<string> { item }
            : snap.Db.Items.Where(kv => kv.Value.Tags.Contains(k.Tag ?? "")).Select(kv => kv.Key).Order(StringComparer.Ordinal).ToList();

        var zones = snap.Zones
            .Where(z => w.Species.Environments.Contains(JobBoard.EnvAt(snap.World, z.Entity.X, z.Entity.Y))
                && JobBoard.LightOk(snap, w, z.Entity.X, z.Entity.Y))
            .OrderBy(z => Snapshot.Manhattan(z.Entity.X, z.Entity.Y, w.Entity.X, w.Entity.Y))
            .ThenBy(z => z.Entity.Id.Value);

        foreach (var zone in zones)
            foreach (var itemId in items)
            {
                if (!CanTake(snap, zone, itemId, 0)) continue;
                var job = new JobState
                {
                    Kind = JobKind.TakeKeepsake, Key = $"keepsake:{w.Entity.Id}", WorkType = "",
                    Stops = [new Stop { Action = StopAction.TakeKeepsake, Entity = zone.Entity.Id, Item = itemId, N = 1 }],
                };
                var stock = zone.State.Items.Count(itemId);
                if (snap.Res.TryClaim(job, [(Keys.Src(zone.Entity.Id, itemId), 1, stock - 1)])) return job;
            }
        return null;
    }

    /// <summary>
    /// The only path that removes a creature (ADR-007 §6): its keepsake goes back to the nearest stockpile with room; if there is
    /// none (or the item is unknown) it is logged as lost. The creature is then removed. Never throws. Reservations are not
    /// released here and <c>state.Carry</c> is left alone; the caller's <c>EndJob</c> does that.
    /// </summary>
    public static void Despawn(World world, ContentDatabase db, Entity worker, WorkerState state)
    {
        if (state.KeepsakeItem is { } item)
        {
            if (Stockpiles.StoreNearest(world, db, worker.X, worker.Y, item, 1) == 0)
                world.Ledger.Add(new LedgerEntry(world.Clock.TickCount, LedgerKinds.ItemLost, $"1 {item} had nowhere to go.", item, 1));
        }
        state.KeepsakeItem = null;
        world.RemoveEntity(worker.Id);
    }
}
