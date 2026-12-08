using Farm.Sim.Content;
using Farm.Sim.Stations;

namespace Farm.Sim.Logistics;

public enum JobKind { Craft, Haul, Harvest, Tend, Refuel, Eat, SelfRefuel, GoHome, Arrive, Build, TakeKeepsake, TendLight, Errand, ErrandReturn, FeedLivestock, CollectLivestock }

/// <summary>One leg of a job: walk next to the target, then (optionally work <see cref="Units"/> and) act.</summary>
public enum StopAction { PickUp, DropOff, Craft, Harvest, FetchWater, Water, Eat, Fill, Rest, Claim, Build, TakeKeepsake, TendLight, Depart, FeedLivestock, CollectLivestock }

public sealed class Stop
{
    public StopAction Action { get; set; }
    /// <summary>Target entity; <see cref="EntityId.None"/> means the tile (<see cref="X"/>, <see cref="Y"/>).</summary>
    public EntityId Entity { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public string? Item { get; set; }
    public int N { get; set; }
    /// <summary>Work units (before speed scaling) spent at the stop before the action fires; 0 = instant.</summary>
    public double Units { get; set; }
}

public sealed class Claim
{
    public string Key { get; set; } = "";
    public int N { get; set; }
}

/// <summary>A worker's current job: an ordered list of stops plus the reservations it holds. Persisted in the save.</summary>
public sealed class JobState
{
    public JobKind Kind { get; set; }
    public List<Stop> Stops { get; set; } = [];
    public int Index { get; set; }
    public double Progress { get; set; }
    public EntityId Station { get; set; }
    public EntityId Bill { get; set; }
    public EntityId Route { get; set; }
    public string WorkType { get; set; } = "";
    /// <summary>Stable offer identity, used to back off from offers that failed (e.g. unreachable).</summary>
    public string Key { get; set; } = "";
    public List<Claim> Claims { get; set; } = [];
}

public sealed class NeedState
{
    public double Food { get; set; } = 1.0;
    public bool HabitatOk { get; set; }
}

public static class Activities
{
    public const string Idle = "idle";
    public const string Working = "working";
    public const string Napping = "napping";
    public const string IdleUnpowered = "idle_unpowered";
    public const string Resting = "resting";
    public const string Arriving = "arriving";
    public const string ErrandAway = "errand_away";
}

/// <summary>Runtime state of a worker (ADR-003 "Worker"). Position lives on the <see cref="Entity"/>.</summary>
public sealed class WorkerState
{
    public string Species { get; set; } = "";
    public string Name { get; set; } = "";
    public string BackstoryKey { get; set; } = "";
    public int AgeDays { get; set; }
    public int LastAgedDay { get; set; }
    public string StageId { get; set; } = "";
    public NeedState Need { get; set; } = new();
    public double? Fuel { get; set; }
    public EntityId PinnedStation { get; set; }
    public EntityId PinnedRoute { get; set; }
    public EntityId Home { get; set; }
    public Dictionary<string, int> Priorities { get; set; } = [];
    public string Activity { get; set; } = Activities.Idle;
    public ItemStack? Carry { get; set; }
    public JobState? Job { get; set; }
    public double MoveProgress { get; set; }
    /// <summary>Hungry with nothing to eat: works at reduced speed until a meal is available (organics never die).</summary>
    public bool Napping { get; set; }

    // ---- M2 evolution (ADR-006 Step 5): only advance while the calendar advances, so they freeze offline ----
    /// <summary>Full seasons lived on the farm.</summary>
    public int AgeSeasons { get; set; }
    /// <summary>Calendar day last folded into the season counters (0 = not yet tracked).</summary>
    public int EvoLastDay { get; set; }
    public int DaysTrackedThisSeason { get; set; }
    public int DaysFedThisSeason { get; set; }
    public int DaysHousedThisSeason { get; set; }
    /// <summary>Ticks spent per environment (<c>outdoor</c> / <c>indoor</c>) this season; drives Stage-3 branching.</summary>
    public Dictionary<string, int> EnvTicksThisSeason { get; set; } = [];
    /// <summary>Id of the evolution stage the creature may be taken to the Grove Shrine for ("" = not eligible).</summary>
    public string EligibleStage { get; set; } = "";
    /// <summary>Branch the creature is currently growing toward ("" = the next stage does not branch).</summary>
    public string LeadingBranch { get; set; } = "";

    /// <summary>Part item ids fitted in the 2 part slots ("" = empty slot). Constructs only.</summary>
    public string[] Parts { get; set; } = ["", ""];
    /// <summary>Keepsake item the creature holds (M2.5), or null. Kept through evolution; gives no bonus once the species' keepsake no longer matches.</summary>
    public string? KeepsakeItem { get; set; }
    /// <summary>Active overnight errand state (M3a), or null when not on an errand.</summary>
    public ErrandState? Errand { get; set; }
}

/// <summary>Spawning, reading and hand-interacting with workers.</summary>
public static class Workers
{
    public const string EntityKind = "worker";
    public const int DefaultPriority = 2;

    private static readonly string[] Names =
        ["Moss", "Fern", "Pebble", "Bramble", "Clover", "Flint", "Sprout", "Ember", "Willow", "Cobble", "Thistle", "Dusk"];

    public static bool IsWorker(Entity e) => e.Kind == EntityKind && e.Def is not null;
    public static WorkerState GetState(Entity e) => LogisticsJson.Read<WorkerState>(e);
    public static void SetState(Entity e, WorkerState s) => LogisticsJson.Write(e, s);
    public static IEnumerable<Entity> All(World world) => world.Entities.Where(IsWorker);

    /// <summary>Spawns a worker. Constructs start with a full tank; every worker starts fed, young and unhoused.</summary>
    public static Entity Spawn(World world, ContentDatabase db, string speciesId, int x, int y, string? name = null)
    {
        var sp = db.Species[speciesId];
        var e = world.Spawn(EntityKind, speciesId, x, y);
        name ??= Names[(int)((e.Id.Value - 1) % (ulong)Names.Length)];
        SetState(e, new WorkerState
        {
            Species = speciesId,
            Name = name,
            BackstoryKey = $"{speciesId}_{name.ToLowerInvariant()}_01",
            AgeDays = 0,
            LastAgedDay = world.Clock.Day,
            EvoLastDay = world.Clock.Day,
            StageId = StageFor(sp, 0, true, false),
            Fuel = sp.Upkeep.Power?.Tank,
        });
        return e;
    }

    /// <summary>Highest stage whose <c>min_age_days</c> is reached and whose <c>requires</c> (fed / habitat_ok) hold. Stage 0 always applies.</summary>
    public static string StageFor(SpeciesDef sp, int ageDays, bool fed, bool habitatOk)
    {
        var id = sp.Stages[0].Id;
        foreach (var st in sp.Stages)
        {
            if (st.IsEvolution) break; // evolution stages are entered via the Grove Shrine, never by age alone
            if (st.MinAgeDays > ageDays) break;
            if (st.Requires.All(r => r == "fed" ? fed : r != "habitat_ok" || habitatOk)) id = st.Id;
        }
        return id;
    }

    /// <summary>Buys a species from the merchant (spawns a worker instead of a lure). Null when not sold or unaffordable.</summary>
    public static Entity? Purchase(World world, ContentDatabase db, string speciesId, int x, int y)
    {
        var sale = db.Merchant.Sells.FirstOrDefault(s => s.Species == speciesId);
        if (sale is null || world.Treasury < sale.Price || !World.InBounds(x, y)) return null;
        world.Treasury -= sale.Price;
        return Spawn(world, db, speciesId, x, y);
    }

    /// <summary>Hand-feeds a worker (anytime): consumes one accepted food item from <paramref name="source"/>.</summary>
    public static bool HandFeed(ContentDatabase db, Entity worker, Inventory source)
    {
        var s = GetState(worker);
        var food = db.Species[s.Species].Upkeep.Food.FirstOrDefault(f => source.Count(f) > 0);
        if (food is null) return false;
        source.Remove(food, 1);
        s.Need.Food = 1.0;
        if (s.Activity == Activities.Napping) s.Activity = Activities.Idle;
        SetState(worker, s);
        return true;
    }

    /// <summary>Hand-refuels a construct from the player's inventory (the only way out of idle_unpowered besides a refuel worker).</summary>
    public static int HandRefuel(ContentDatabase db, Entity worker, Inventory source)
    {
        var s = GetState(worker);
        var pw = WorkerStatsCalc.EffectiveSpecies(db, s).Upkeep.Power;
        if (pw?.Item is null || s.Fuel is not { } fuel) return 0;
        var n = (int)Math.Min(source.Count(pw.Item), Math.Floor(pw.Tank - fuel));
        if (n <= 0) return 0;
        source.Remove(pw.Item, n);
        s.Fuel = fuel + n;
        if (s.Activity == Activities.IdleUnpowered) s.Activity = Activities.Idle;
        SetState(worker, s);
        return n;
    }

    public static void SetPinned(Entity worker, EntityId station)
    {
        var s = GetState(worker);
        s.PinnedStation = station;
        SetState(worker, s);
    }

    public static void SetPinnedRoute(Entity worker, EntityId route)
    {
        var s = GetState(worker);
        s.PinnedRoute = route;
        SetState(worker, s);
    }

    public static void SetPriority(Entity worker, string workType, int priority)
    {
        var s = GetState(worker);
        s.Priorities[workType] = Math.Clamp(priority, 0, 4);
        SetState(worker, s);
    }
}
