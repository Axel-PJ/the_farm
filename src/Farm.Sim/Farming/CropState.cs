namespace Farm.Sim.Farming;

/// <summary>
/// A planted crop on one tile. <see cref="Progress"/> counts growth ticks accrued (only while watered and inside the
/// crop's grow band); <see cref="Moisture"/> is the ticks of water left (decays every tick, refilled by watering).
/// Stage and ripeness are derived from content, so the persisted shape stays content-agnostic.
/// </summary>
public readonly record struct CropState(string CropId, int Progress, int Moisture);

public enum WaterNeed { Low, Normal, High }

public static class WaterNeeds
{
    public static WaterNeed Parse(string s) => s switch
    {
        "low" => WaterNeed.Low,
        "normal" => WaterNeed.Normal,
        "high" => WaterNeed.High,
        _ => throw new FormatException($"Unknown water_need '{s}'."),
    };

    /// <summary>
    /// How long one watering lasts. Low = 2 days (hardy), normal = 1 day, high = half a day (water-hungry: a day-only crop
    /// needs a second watering to finish the 14,000-tick day band).
    /// </summary>
    public static int MoistureTicks(WaterNeed need) => need switch
    {
        WaterNeed.Low => 2 * WorldClock.TicksPerDay,
        WaterNeed.Normal => WorldClock.TicksPerDay,
        WaterNeed.High => WorldClock.TicksPerDay / 2,
        _ => throw new ArgumentOutOfRangeException(nameof(need)),
    };
}

public enum FarmError
{
    None,
    OutOfBounds,
    Indoor,
    AlreadyTilled,
    NotTilled,
    Occupied,
    UnknownCrop,
    NoCrop,
    NotRipe,
    WrongBand,
    OutOfSeason,
    WrongEnvironment,
    AlreadyFertilized,
    NoCompost,
    BadTerrain,
}

/// <summary>Items a harvest produced; the caller (inventory, #7) just adds it.</summary>
public readonly record struct HarvestYield(string ItemId, int Count);

/// <summary>Outcome of a farming command. <see cref="SeedItem"/> is set on a successful plant (the seed the caller should consume).</summary>
public readonly record struct FarmResult(FarmError Error, HarvestYield? Yield = null, string? SeedItem = null)
{
    public bool Ok => Error == FarmError.None;
}
