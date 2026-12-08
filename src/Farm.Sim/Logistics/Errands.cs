using Farm.Sim.Content;
using Farm.Sim.Stations;
using Farm.Sim.WorldGen;

namespace Farm.Sim.Logistics;

public sealed class ErrandState
{
    public int DepartDay { get; set; }
    public bool NightSeen { get; set; }
}

public enum ErrandError
{
    None,
    UnknownWorker,
    AlreadyAway,
    NotInDaytime,
    Busy,
    NotHoused,
    Hungry,
    Unpowered,
    NoLoot,
}

/// <summary>Pure rules for overnight errands (ADR-008 §5): eligibility, dispatch, exit tile and deterministic loot roll.</summary>
public static class Errands
{
    public static ErrandError Check(World world, ContentDatabase db, Entity worker)
    {
        if (!Workers.IsWorker(worker)) return ErrandError.UnknownWorker;
        var s = Workers.GetState(worker);
        if (!db.Species.TryGetValue(s.Species, out var sp)) return ErrandError.UnknownWorker;
        if (s.Errand is not null) return ErrandError.AlreadyAway;
        if (world.Clock.Band != TimeBand.Day) return ErrandError.NotInDaytime;
        if (s.Activity == Activities.Arriving || s.Carry is not null || (s.Job is not null && s.Job.Kind != JobKind.GoHome))
            return ErrandError.Busy;

        if (sp.Kind == "organic")
        {
            if (!s.Need.HabitatOk) return ErrandError.NotHoused;
            if (s.Need.Food < db.Config.EatThreshold) return ErrandError.Hungry;
        }

        if (WorkerStatsCalc.EffectiveSpecies(db, s).Upkeep.Power is not null && !(s.Fuel > 0))
            return ErrandError.Unpowered;

        if (db.ErrandLoot.Count == 0) return ErrandError.NoLoot;
        return ErrandError.None;
    }

    public static ErrandError Send(World world, ContentDatabase db, Entity worker)
    {
        var err = Check(world, db, worker);
        if (err != ErrandError.None) return err;

        var s = Workers.GetState(worker);
        var (exitX, exitY) = ExitTile(world, db, worker);
        s.Errand = new ErrandState { DepartDay = world.Clock.Day, NightSeen = false };
        s.Napping = false;
        s.Job = new JobState
        {
            Kind = JobKind.Errand,
            Key = $"errand:{worker.Id}",
            Stops = [new Stop { Action = StopAction.Depart, X = exitX, Y = exitY }],
        };
        s.Activity = Activities.Working;
        Workers.SetState(worker, s);
        return ErrandError.None;
    }

    public static (int X, int Y) ExitTile(World world, ContentDatabase db, Entity worker)
    {
        var y = worker.Y;
        for (var x = 0; x < WorldConstants.WorldSizeTiles; x++)
        {
            if (db.IsWalkable(world.GetTile(x, y).Kind))
                return (x, y);
        }
        return (worker.X, worker.Y);
    }

    public static ItemStack? Roll(ContentDatabase db, ulong worldSeed, EntityId worker, int departDay, int daysPerSeason)
    {
        var season = (Season)((departDay - 1) / daysPerSeason % 4);
        var seasonName = season.ToString().ToLowerInvariant();

        var pool = db.ErrandLoot
            .Where(e => e.Seasons.Count == 0 || e.Seasons.Contains(seasonName))
            .OrderBy(e => e.Item, StringComparer.Ordinal)
            .ToList();
        if (pool.Count == 0) return null;

        ulong totalWeight = 0;
        foreach (var e in pool) totalWeight += (ulong)e.Weight;
        if (totalWeight == 0) return null;

        var r = SeedHash.Hash(worldSeed, worker.Value, (ulong)departDay) % totalWeight;
        var chosen = pool[^1];
        ulong acc = 0;
        foreach (var e in pool)
        {
            acc += (ulong)e.Weight;
            if (r < acc)
            {
                chosen = e;
                break;
            }
        }

        var n = SeedHash.Range(worldSeed, worker.Value, (ulong)(uint)departDay | (1UL << 32), chosen.Min, chosen.Max + 1);
        return new ItemStack(chosen.Item, n);
    }
}
