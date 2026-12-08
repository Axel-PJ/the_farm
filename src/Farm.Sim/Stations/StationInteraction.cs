using Farm.Sim.Content;

namespace Farm.Sim.Stations;

public enum StationStatus
{
    Ok,
    NotAStation,
    UnknownRecipe,
    RecipeNotAtStation,
    Busy,
    NoActiveRun,
    MissingInputs,
    OutputFull,
    NoPower,
    NotAccepted,
    BufferFull,
    NothingToMove,
    NotAWell,
    InventoryFull,
    InvalidAmount,
}

public readonly record struct StationResult(StationStatus Status, int Amount = 0)
{
    public bool Ok => Status == StationStatus.Ok;
}

/// <summary>
/// Station-interaction logic shared by hands-on players and (Step 7) workers (Pillar 1): the same
/// load → start → work → collect pipeline, differing only in who supplies work units.
/// </summary>
public sealed class StationInteraction(ContentDatabase db)
{
    /// <summary>Work units an in-game hour represents at work_speed 1.0 (10 wu/real sec × 50 real sec/hour); converts <c>burn_per_hour</c>.</summary>
    public const double WorkUnitsPerHour = 500;

    /// <summary>Item id a Well dispenses and tending consumes.</summary>
    public const string WaterItem = "water";

    private bool TryStation(Entity e, out WorkstationDef def)
    {
        def = null!;
        return Workstations.IsStation(e) && db.Workstations.TryGetValue(e.Def!, out def!);
    }

    /// <summary>Moves up to <paramref name="n"/> of an item from the player into the station's input buffer (only items some station recipe consumes).</summary>
    public StationResult LoadInput(Entity station, Inventory source, string item, int n)
    {
        if (!TryStation(station, out var def)) return new(StationStatus.NotAStation);
        if (n < 1) return new(StationStatus.InvalidAmount);
        if (!def.Recipes.Any(r => db.Recipes[r].Inputs.Any(i => i.Item == item))) return new(StationStatus.NotAccepted);
        var st = Workstations.GetState(station);
        var moved = Math.Min(Math.Min(n, source.Count(item)), def.InputBuffer - st.Input.Total);
        if (moved <= 0) return new(source.Count(item) == 0 ? StationStatus.NothingToMove : StationStatus.BufferFull);
        source.Remove(item, moved);
        st.Input.Add(db, item, moved);
        Workstations.SetState(station, st);
        return new(StationStatus.Ok, moved);
    }

    /// <summary>Starts a run: consumes the recipe inputs and reserves output space. One run at a time.</summary>
    public StationResult StartRecipe(Entity station, string recipeId, EntityId starter = default)
    {
        if (!TryStation(station, out var def)) return new(StationStatus.NotAStation);
        if (!db.Recipes.TryGetValue(recipeId, out var recipe)) return new(StationStatus.UnknownRecipe);
        if (!def.Recipes.Contains(recipeId)) return new(StationStatus.RecipeNotAtStation);
        var st = Workstations.GetState(station);
        if (st.Run is not null) return new(StationStatus.Busy);
        if (def.Power is not null && st.Fuel <= 0) return new(StationStatus.NoPower);
        if (!st.Input.Has(recipe.Inputs)) return new(StationStatus.MissingInputs);
        if (st.Output.Total + recipe.Outputs.Sum(o => o.N) > def.OutputBuffer) return new(StationStatus.OutputFull);
        foreach (var i in recipe.Inputs) st.Input.Remove(i.Item, i.N);
        st.Run = new ActiveRun { Recipe = recipeId, Starter = starter };
        Workstations.SetState(station, st);
        return new(StationStatus.Ok);
    }

    /// <summary>
    /// Applies <paramref name="workUnits"/> (already scaled by the worker's speed) to the active run.
    /// On completion outputs move to the output buffer (optionally tagged with <paramref name="outputQuality"/>);
    /// <see cref="StationResult.Amount"/> is 1 if the run finished. Powered stations burn fuel per work unit and stall at empty.
    /// </summary>
    public StationResult Work(Entity station, double workUnits, string? outputQuality = null)
    {
        if (!TryStation(station, out var def)) return new(StationStatus.NotAStation);
        if (!(workUnits > 0)) return new(StationStatus.InvalidAmount);
        var st = Workstations.GetState(station);
        if (st.Run is null) return new(StationStatus.NoActiveRun);
        var recipe = db.Recipes[st.Run.Recipe];
        if (def.Power is { } pw)
        {
            if (st.Fuel <= 0) return new(StationStatus.NoPower);
            var burnPerUnit = pw.BurnPerHour / WorkUnitsPerHour;
            if (burnPerUnit > 0) workUnits = Math.Min(workUnits, st.Fuel / burnPerUnit); // can't work past an empty tank
            st.Fuel = Math.Max(0, st.Fuel - workUnits * burnPerUnit);
        }
        st.Run.Progress += workUnits;
        var done = st.Run.Progress >= recipe.WorkUnits;
        if (done)
        {
            // Space was reserved at StartRecipe; buffers only shrink between start and finish.
            foreach (var o in recipe.Outputs) st.Output.Add(db, o.Item, o.N, outputQuality);
            st.Run = null;
        }
        Workstations.SetState(station, st);
        return new(StationStatus.Ok, done ? 1 : 0);
    }

    /// <summary>Moves the whole output buffer (as far as the destination has room) into <paramref name="dest"/>.</summary>
    public StationResult CollectOutput(Entity station, Inventory dest)
    {
        if (!TryStation(station, out _)) return new(StationStatus.NotAStation);
        var st = Workstations.GetState(station);
        if (st.Output.Total == 0) return new(StationStatus.NothingToMove);
        var moved = 0;
        foreach (var s in st.Output.Stacks.ToList())
        {
            var put = dest.Add(db, s.Item, s.N, s.Quality);
            st.Output.RemoveQuality(s.Item, put, s.Quality);
            moved += put;
        }
        Workstations.SetState(station, st);
        return moved == 0 ? new(StationStatus.InventoryFull) : new(StationStatus.Ok, moved);
    }

    /// <summary>Burns fuel items from the player into a powered station's tank (1 item = 1 fuel unit).</summary>
    public StationResult Refuel(Entity station, Inventory source)
    {
        if (!TryStation(station, out var def)) return new(StationStatus.NotAStation);
        if (def.Power?.Item is not { } item || def.Power.Tank <= 0) return new(StationStatus.NotAccepted);
        var st = Workstations.GetState(station);
        var n = (int)Math.Min(source.Count(item), Math.Floor(def.Power.Tank - st.Fuel));
        if (n <= 0) return new(source.Count(item) == 0 ? StationStatus.NothingToMove : StationStatus.BufferFull);
        source.Remove(item, n);
        st.Fuel += n;
        Workstations.SetState(station, st);
        return new(StationStatus.Ok, n);
    }

    /// <summary>
    /// Atomic hands-on start: tops up the station's input buffer from <paramref name="source"/> with exactly the
    /// recipe inputs it is missing, then starts the run. If anything fails, both inventories are left untouched.
    /// </summary>
    public StationResult StartFromInventory(Entity station, Inventory source, string recipeId)
    {
        if (!TryStation(station, out var def)) return new(StationStatus.NotAStation);
        if (!db.Recipes.TryGetValue(recipeId, out var recipe)) return new(StationStatus.UnknownRecipe);
        if (!def.Recipes.Contains(recipeId)) return new(StationStatus.RecipeNotAtStation);
        var st = Workstations.GetState(station);
        var srcBefore = source.Stacks.ToList();
        var inBefore = st.Input.Stacks.ToList();
        foreach (var g in recipe.Inputs.GroupBy(i => i.Item))
        {
            var missing = Math.Max(0, g.Sum(i => i.N) - st.Input.Count(g.Key));
            if (missing == 0) continue;
            if (source.Count(g.Key) < missing) return Rollback(StationStatus.MissingInputs);
            if (st.Input.Total + missing > def.InputBuffer) return Rollback(StationStatus.BufferFull);
            source.Remove(g.Key, missing);
            st.Input.Add(db, g.Key, missing);
        }
        Workstations.SetState(station, st);
        var r = StartRecipe(station, recipeId);
        return r.Ok ? r : Rollback(r.Status);

        StationResult Rollback(StationStatus status)
        {
            source.Stacks = srcBefore;
            var cur = Workstations.GetState(station);
            cur.Input.Stacks = inBefore;
            Workstations.SetState(station, cur);
            return new(status);
        }
    }

    /// <summary>Smallest per-swing progress still counted as forward motion in <see cref="Craft"/>.</summary>
    private const double MinProgress = 1e-9;

    /// <summary>Hard cap on swings per <see cref="Craft"/> call.</summary>
    private const int MaxSwings = 10_000;

    /// <summary>
    /// TEST / HANDS-ON HELPER ONLY: starts a recipe and runs it to completion instantly in a single call.
    /// The server must NOT use this; it drives <see cref="StartRecipe"/> and <see cref="Work"/> once per tick
    /// so crafting takes real sim time. Guarded against stalls: returns <see cref="StationStatus.NoPower"/>
    /// (run left active) if a swing makes no meaningful progress, e.g. a floating-point fuel remainder.
    /// </summary>
    public StationResult Craft(Entity station, string recipeId, double workSpeed = 1.0)
    {
        var start = StartRecipe(station, recipeId);
        if (!start.Ok) return start;
        var last = 0.0;
        for (var i = 0; i < MaxSwings; i++)
        {
            var r = Work(station, workSpeed * 10); // 10 work units per real second at speed 1.0 (GDD §5.4)
            if (!r.Ok || r.Amount == 1) return r;
            var progress = Workstations.GetState(station).Run!.Progress;
            if (progress - last < MinProgress) return new(StationStatus.NoPower);
            last = progress;
        }
        return new(StationStatus.NoPower);
    }

    /// <summary>Well: fills <paramref name="dest"/> with up to one stack of water.</summary>
    public StationResult FetchWater(Entity well, Inventory dest)
    {
        if (!TryStation(well, out var def)) return new(StationStatus.NotAStation);
        if (def.WorkType != "tend" || !db.Items.ContainsKey(WaterItem)) return new(StationStatus.NotAWell);
        var want = db.Items[WaterItem].Stack - dest.Count(WaterItem);
        if (want <= 0) return new(StationStatus.InventoryFull);
        var added = dest.Add(db, WaterItem, want);
        return added == 0 ? new(StationStatus.InventoryFull) : new(StationStatus.Ok, added);
    }

    /// <summary>Spends one water for a tend job (watering a tile).</summary>
    public static bool ConsumeWater(Inventory inv) => inv.Remove(WaterItem, 1);
}
