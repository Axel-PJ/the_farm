using Farm.Sim.Content;

namespace Farm.Sim.Economy;

/// <summary>
/// Derives whether the Traveling Merchant is on the farm, purely from the <see cref="WorldClock"/>, the tech flags and
/// merchant content. Nothing is stored, so live play, sleep-skip (coarse steps) and offline sim always agree.
/// </summary>
public static class MerchantSchedule
{
    /// <summary>True when the merchant is present at the clock's current time.</summary>
    public static bool IsPresent(WorldClock clock, IReadOnlySet<string> tech, MerchantDef merchant)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(tech);
        ArgumentNullException.ThrowIfNull(merchant);

        // Once the market is built the merchant is permanently on site, at any time of day.
        if (tech.Contains(Tech.MarketBuilt)) return true;
        return IsVisitDay(clock.Day, merchant.VisitEveryDays) && InVisitWindow(clock.TickOfDay, merchant);
    }

    /// <summary>
    /// Day number (1-based) of the next day the merchant is, or will be, present. Returns <c>clock.Day</c> when present now
    /// or when today is a visit day and the visit window has not yet started.
    /// </summary>
    public static int NextVisitDay(WorldClock clock, IReadOnlySet<string> tech, MerchantDef merchant)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(tech);
        ArgumentNullException.ThrowIfNull(merchant);

        if (IsPresent(clock, tech, merchant)) return clock.Day;

        var n = merchant.VisitEveryDays;
        if (IsVisitDay(clock.Day, n) && clock.TickOfDay < VisitStartTick(merchant)) return clock.Day;

        return ((clock.Day - 1) / n + 1) * n + 1;
    }

    private static bool IsVisitDay(int day, int everyDays) => (day - 1) % everyDays == 0;

    private static bool InVisitWindow(int tickOfDay, MerchantDef merchant) =>
        tickOfDay >= VisitStartTick(merchant) && tickOfDay < VisitEndTick(merchant);

    private static int VisitStartTick(MerchantDef merchant) => merchant.VisitHours[0] * WorldClock.TicksPerHour;

    private static int VisitEndTick(MerchantDef merchant) => merchant.VisitHours[1] * WorldClock.TicksPerHour;
}
