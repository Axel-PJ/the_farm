using Farm.Protocol.Client;
using Farm.Sim;
using Farm.Sim.Content;
using Farm.Sim.Economy;

namespace Farm.Sim.Tests;

/// <summary>Part of #89: the one-line Merchant next-visit HUD text.</summary>
public sealed class MerchantIndicatorTests
{
    private static readonly MerchantDef Merchant3 = new() { VisitEveryDays = 3, VisitHours = [6, 20] };

    private static SortedSet<string> NoTech() => new(StringComparer.Ordinal);

    private static SortedSet<string> MarketTech() => new(StringComparer.Ordinal) { Tech.MarketBuilt };

    [Theory]
    [InlineData(1, 6_000, false, "Merchant: here until 20:00")]
    [InlineData(1, 19_999, false, "Merchant: here until 20:00")]
    [InlineData(1, 20_000, false, "Merchant: day 4 at 06:00 (in 3 days)")]
    [InlineData(2, 12_000, false, "Merchant: day 4 at 06:00 (in 2 days)")]
    [InlineData(3, 12_000, false, "Merchant: tomorrow at 06:00 (day 4)")]
    [InlineData(4, 5_000, false, "Merchant: today at 06:00")]
    [InlineData(2, 12_000, true, "Merchant: at the Market")]
    public void Text_MatchesWorkedExamples(int day, int tickOfDay, bool marketTech, string expected)
    {
        var tech = marketTech ? MarketTech() : NoTech();
        Assert.Equal(expected, MerchantIndicator.Text(day, tickOfDay, tech, Merchant3));
    }
}
