using Farm.Sim;
using Farm.Sim.Economy;
using Farm.Sim.Content;

namespace Farm.Protocol.Client;

/// <summary>
/// Builds the one-line "Merchant: ..." HUD text for the client (ADR-006: the client shows the next visit day).
/// Pure function over the clock, tech flags and merchant content; no Godot, no schedule logic is re-implemented here.
/// </summary>
public static class MerchantIndicator
{
    public static string Text(int day, int tickOfDay, IReadOnlySet<string> tech, MerchantDef merchant)
    {
        ArgumentNullException.ThrowIfNull(tech);
        ArgumentNullException.ThrowIfNull(merchant);

        var clock = new WorldClock();
        clock.Restore(day, tickOfDay, 0);

        var start = merchant.VisitHours[0];
        var end = merchant.VisitHours[1];

        if (tech.Contains(Tech.MarketBuilt))
            return "Merchant: at the Market";

        if (MerchantSchedule.IsPresent(clock, tech, merchant))
            return $"Merchant: here until {end:00}:00";

        var next = MerchantSchedule.NextVisitDay(clock, tech, merchant);

        if (next == day)
            return $"Merchant: today at {start:00}:00";
        if (next == day + 1)
            return $"Merchant: tomorrow at {start:00}:00 (day {next})";
        return $"Merchant: day {next} at {start:00}:00 (in {next - day} days)";
    }
}
