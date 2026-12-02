using Farm.Sim.Content;
using Farm.Sim.Stations;

namespace Farm.Sim.Logistics;

public static class BillModes
{
    public const string DoN = "do_n";
    public const string UntilStock = "until_stock";
    public const string Forever = "forever";
    public static bool IsValid(string m) => m is DoN or UntilStock or Forever;
}

/// <summary>Why a bill is not runnable right now (recorded for the Morning Town Ledger).</summary>
public enum BlockReason
{
    None,
    InProgress,
    Paused,
    TargetMet,
    StationBusy,
    NoPower,
    NoInputs,
    OutputFull,
    /// <summary>The recipe is <c>hands_on_only</c>: never runnable as a bill (appended last to keep persisted values stable).</summary>
    HandsOnOnly,
}

/// <summary>A standing order on a workstation (ADR-003 "Bill"). <see cref="Done"/> counts completed runs (used by <c>do_n</c>).</summary>
public sealed class Bill
{
    public EntityId Id { get; set; }
    public string Recipe { get; set; } = "";
    public string Mode { get; set; } = BillModes.DoN;
    public int Target { get; set; }
    public string CountIn { get; set; } = "stockpile:any";
    public int Priority { get; set; } = 3;
    public bool Paused { get; set; }
    public int Done { get; set; }
    public BlockReason Block { get; set; }
}

public static class Bills
{
    /// <summary>Adds a bill to a station; null when the recipe isn't made there or the mode / count_in is invalid.</summary>
    public static Bill? Add(World world, ContentDatabase db, Entity station, string recipe, string mode, int target = 0,
        string countIn = "stockpile:any", int priority = 3)
    {
        if (!Workstations.IsStation(station) || !db.Workstations[station.Def!].Recipes.Contains(recipe)) return null;
        if (db.Recipes.TryGetValue(recipe, out var def) && def.HandsOnOnly) return null;
        if (!BillModes.IsValid(mode) || !Town.IsValidCountIn(countIn) || target < 0) return null;
        var st = Workstations.GetState(station);
        var bill = new Bill { Id = world.Ids.Allocate(), Recipe = recipe, Mode = mode, Target = target, CountIn = countIn, Priority = priority };
        st.Bills.Add(bill);
        Workstations.SetState(station, st);
        return bill;
    }

    public static bool Remove(Entity station, EntityId bill)
    {
        var st = Workstations.GetState(station);
        if (st.Bills.RemoveAll(b => b.Id == bill) == 0) return false;
        Workstations.SetState(station, st);
        return true;
    }

    public static bool SetPaused(Entity station, EntityId bill, bool paused)
    {
        var st = Workstations.GetState(station);
        var b = st.Bills.FirstOrDefault(x => x.Id == bill);
        if (b is null) return false;
        b.Paused = paused;
        Workstations.SetState(station, st);
        return true;
    }

    /// <summary>Block reasons for every bill on a station (read-only view for the Ledger / UI).</summary>
    public static IReadOnlyList<(Bill Bill, BlockReason Reason)> Report(World world, ContentDatabase db, Entity station)
    {
        var ctx = new Snapshot(world, db, new Reservations());
        var info = ctx.Stations.First(s => s.Entity.Id == station.Id);
        return info.State.Bills.Select(b => (b, BillRules.Evaluate(ctx, info, b))).ToList();
    }
}

/// <summary>Bill runnable checks (ADR-003): inputs ∧ station free ∧ mode ∧ output space, with a recorded block reason.</summary>
internal static class BillRules
{
    /// <summary>
    /// Stock counted by <c>until_stock</c>: stockpile contents in scope + items in transit (carried by a hauling/harvesting worker)
    /// + every station's buffers + the pending outputs of runs already started, so a bill never overproduces.
    /// </summary>
    public static int StockFor(Snapshot snap, Bill bill, RecipeDef recipe)
    {
        var item = recipe.Outputs[0].Item;
        var total = 0;
        foreach (var z in Town.Zones(snap.World, bill.CountIn)) total += snap.Stockpile(z.Id)?.State.Items.Count(item) ?? 0;
        foreach (var s in snap.Stations)
        {
            total += s.State.Input.Count(item) + s.State.Output.Count(item);
            if (s.State.Run is { } run)
                total += snap.Db.Recipes[run.Recipe].Outputs.Where(o => o.Item == item).Sum(o => o.N);
        }
        foreach (var w in snap.Crew)
            if (w.State.Carry is { } c && c.Item == item && w.State.Job is { Kind: JobKind.Haul or JobKind.Harvest }) total += c.N;
        return total;
    }

    public static BlockReason Evaluate(Snapshot snap, StationInfo station, Bill bill)
    {
        var db = snap.Db;
        if (!db.Recipes.TryGetValue(bill.Recipe, out var recipe)) return BlockReason.NoInputs;
        if (recipe.HandsOnOnly) return BlockReason.HandsOnOnly; // e.g. a bill that predates the flag, loaded from a save
        var run = station.State.Run;
        if (run is not null) return run.Bill == bill.Id ? BlockReason.InProgress : BlockReason.StationBusy;
        if (bill.Paused) return BlockReason.Paused;
        switch (bill.Mode)
        {
            case BillModes.DoN when bill.Done >= bill.Target: return BlockReason.TargetMet;
            case BillModes.UntilStock when StockFor(snap, bill, recipe) >= bill.Target: return BlockReason.TargetMet;
        }
        if (station.Def.Power is not null && station.State.Fuel <= 0) return BlockReason.NoPower;
        var outN = recipe.Outputs.Sum(o => o.N);
        if (station.State.Output.Total + outN > station.Def.OutputBuffer) return BlockReason.OutputFull;
        foreach (var inp in recipe.Inputs)
            if (station.State.Input.Count(inp.Item) + snap.UnreservedStock(inp.Item) < inp.N) return BlockReason.NoInputs;
        return BlockReason.None;
    }

    /// <summary>How many more runs the bill still wants (int.MaxValue = unbounded).</summary>
    public static int RemainingRuns(Snapshot snap, Bill bill, RecipeDef recipe) => bill.Mode switch
    {
        BillModes.DoN => Math.Max(0, bill.Target - bill.Done),
        BillModes.UntilStock => (int)Math.Ceiling(Math.Max(0, bill.Target - StockFor(snap, bill, recipe)) / (double)recipe.Outputs.Sum(o => o.N)),
        _ => int.MaxValue,
    };
}
