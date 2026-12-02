using Farm.Sim.Content;

namespace Farm.Sim.Farming;

/// <summary>
/// Till / plant / water / harvest plus the Crops-phase growth step (ADR-004). All crop numbers come from <c>content/crops.json</c>.
/// <para>
/// Growth: a crop needs <c>growth_days</c> full days of its <c>grow_band</c> (14,000 ticks/day for day, 10,000 for night,
/// 24,000 for any), accrued only while it has moisture. Dry crops pause, they do not die. Season windows are stored in
/// content but not enforced in M1 (fixed calendar; M2).
/// </para>
/// </summary>
public sealed class FarmingSystem(ContentDatabase content) : ISimSystem
{
    private const int DayBandTicks = WorldClock.NightBandStartTick - WorldClock.DayBandStartTick;

    public SimPhase Phase => SimPhase.Crops;

    // ---- commands ----

    public FarmResult Till(World world, int x, int y)
    {
        if (!World.InBounds(x, y)) return new(FarmError.OutOfBounds);
        var tile = world.GetTile(x, y);
        if (tile.Indoor) return new(FarmError.Indoor);
        if (tile.Tilled) return new(FarmError.AlreadyTilled);
        world.SetTile(x, y, tile.WithTilled(true));
        return new(FarmError.None);
    }

    /// <summary>Plants <paramref name="cropId"/> on a tilled, empty tile. The seed item to consume is returned in the result.</summary>
    public FarmResult Plant(World world, int x, int y, string cropId)
    {
        if (!World.InBounds(x, y)) return new(FarmError.OutOfBounds);
        if (!content.Crops.TryGetValue(cropId, out var def)) return new(FarmError.UnknownCrop);
        if (!world.GetTile(x, y).Tilled) return new(FarmError.NotTilled);
        if (world.TryGetCrop(x, y, out _)) return new(FarmError.Occupied);
        world.SetCrop(x, y, new CropState(cropId, 0, 0));
        return new(FarmError.None, SeedItem: def.Seed);
    }

    /// <summary>Fills the crop's moisture (does not stack). Watering an empty tile is an error.</summary>
    public FarmResult Water(World world, int x, int y)
    {
        if (!World.InBounds(x, y)) return new(FarmError.OutOfBounds);
        if (!world.TryGetCrop(x, y, out var crop)) return new(FarmError.NoCrop);
        if (!content.Crops.TryGetValue(crop.CropId, out var def)) return new(FarmError.UnknownCrop);
        world.SetCrop(x, y, crop with { Moisture = WaterNeeds.MoistureTicks(WaterNeeds.Parse(def.WaterNeed)) });
        return new(FarmError.None);
    }

    /// <summary>Harvests a ripe crop during its harvest band; the tile stays tilled and the crop is removed.</summary>
    public FarmResult Harvest(World world, int x, int y)
    {
        if (!World.InBounds(x, y)) return new(FarmError.OutOfBounds);
        if (!world.TryGetCrop(x, y, out var crop)) return new(FarmError.NoCrop);
        if (!content.Crops.TryGetValue(crop.CropId, out var def)) return new(FarmError.UnknownCrop);
        if (!IsRipe(def, crop)) return new(FarmError.NotRipe);
        if (!TimeBands.Matches(TimeBands.Parse(def.HarvestBand), world.Clock.Band)) return new(FarmError.WrongBand);
        world.RemoveCrop(x, y);
        return new(FarmError.None, new HarvestYield(def.Yield.Item, RollYield(def.Yield, world.Clock.TickCount, x, y)));
    }

    // ---- queries ----

    public static int RequiredGrowthTicks(CropDef def) => def.GrowthDays * BandTicksPerDay(TimeBands.Parse(def.GrowBand));
    public static bool IsRipe(CropDef def, CropState crop) => crop.Progress >= RequiredGrowthTicks(def);
    public static bool NeedsWater(CropState crop) => crop.Moisture <= 0;

    /// <summary>Display stage 0..stages-1; the last stage is reached only when ripe.</summary>
    public static int Stage(CropDef def, CropState crop)
    {
        if (IsRipe(def, crop)) return def.Stages - 1;
        return (int)((long)crop.Progress * (def.Stages - 1) / RequiredGrowthTicks(def));
    }

    public static int BandTicksPerDay(TimeBand band) => band switch
    {
        TimeBand.Day => DayBandTicks,
        TimeBand.Night => WorldClock.TicksPerDay - DayBandTicks,
        _ => WorldClock.TicksPerDay,
    };

    // ---- growth (Crops phase) ----

    public void Update(World world, in TickContext ctx)
    {
        if (!ctx.Flags.HasFlag(TimeFlags.TimeOfDay)) return; // no time-of-day movement, no growth
        // The Time phase already advanced the clock; this step covered [tickOfDay - steps, tickOfDay).
        var start = (int)(((world.Clock.TickOfDay - (long)ctx.Steps) % WorldClock.TicksPerDay + WorldClock.TicksPerDay) % WorldClock.TicksPerDay);
        Grow(world, start, ctx.Steps);
    }

    /// <summary>Grows every crop across <paramref name="ticks"/> ticks that began at <paramref name="startTickOfDay"/>.</summary>
    public void Grow(World world, int startTickOfDay, long ticks)
    {
        if (ticks <= 0) return;
        foreach (var (x, y, crop) in world.AllCrops().ToList())
        {
            if (!content.Crops.TryGetValue(crop.CropId, out var def)) continue;
            var required = RequiredGrowthTicks(def);
            var wet = (int)Math.Min(ticks, crop.Moisture); // water is available during the first `wet` ticks of the step
            var gained = crop.Progress >= required ? 0 : CountBandTicks(TimeBands.Parse(def.GrowBand), startTickOfDay, wet);
            var next = new CropState(crop.CropId, (int)Math.Min(required, (long)crop.Progress + gained), (int)Math.Max(0, crop.Moisture - ticks));
            if (next != crop) world.SetCrop(x, y, next);
        }
    }

    /// <summary>Ticks in [start, start + n) (day cycle wraps) whose time of day lies in <paramref name="band"/>.</summary>
    public static long CountBandTicks(TimeBand band, int start, long n)
    {
        if (n <= 0 || band == TimeBand.Any) return Math.Max(0, n);
        var day = n / WorldClock.TicksPerDay * DayBandTicks;
        var rem = (int)(n % WorldClock.TicksPerDay);
        var end = start + rem;
        day += end <= WorldClock.TicksPerDay
            ? DayOverlap(start, end)
            : DayOverlap(start, WorldClock.TicksPerDay) + DayOverlap(0, end - WorldClock.TicksPerDay);
        return band == TimeBand.Day ? day : n - day;
    }

    private static int DayOverlap(int lo, int hi) =>
        Math.Max(0, Math.Min(hi, WorldClock.NightBandStartTick) - Math.Max(lo, WorldClock.DayBandStartTick));

    // Deterministic yield roll (no RNG state to persist): a hash of when and where the harvest happened.
    private static int RollYield(YieldDef y, long tick, int x, int ty)
    {
        var h = unchecked((ulong)tick * 0x9E3779B97F4A7C15UL ^ (ulong)x * 0xC2B2AE3D27D4EB4FUL ^ (ulong)ty * 0x165667B19E3779F9UL);
        h ^= h >> 29; h *= 0xBF58476D1CE4E5B9UL; h ^= h >> 32;
        return y.Min + (int)(h % (ulong)(y.Max - y.Min + 1));
    }
}
