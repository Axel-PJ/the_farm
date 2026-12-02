using Farm.Sim.Content;
using Farm.Sim.Economy;

namespace Farm.Sim.Tests;

/// <summary>Part of #40: the Traveling Merchant's presence is derived from the clock, tech flags and content only.</summary>
public sealed class MerchantScheduleTests
{
    private const int Hour = WorldClock.TicksPerHour;

    private static readonly MerchantDef Merchant3 = new() { VisitEveryDays = 3, VisitHours = [6, 20] };

    private static SortedSet<string> NoTech() => new(StringComparer.Ordinal);

    private static SortedSet<string> MarketTech() => new(StringComparer.Ordinal) { Tech.MarketBuilt };

    private static WorldClock At(int day, int tickOfDay)
    {
        var clock = new WorldClock();
        clock.Restore(day, tickOfDay, 0);
        return clock;
    }

    [Theory]
    [InlineData(1, 6 * Hour, true)]     // Day 1 06:00: visit day, window opens
    [InlineData(1, 20 * Hour, false)]   // Day 1 20:00: window closed (end is exclusive)
    [InlineData(2, 12 * Hour, false)]   // Day 2: not a visit day
    [InlineData(4, 6 * Hour, true)]     // Day 4 06:00: next visit day
    [InlineData(4, 5_000, false)]       // Day 4 05:00: before the window
    [InlineData(7, 19_999, true)]       // Day 7 19:59: last tick inside the window
    public void IsPresent_MatchesWorkedExamples(int day, int tickOfDay, bool expected)
    {
        Assert.Equal(expected, MerchantSchedule.IsPresent(At(day, tickOfDay), NoTech(), Merchant3));
    }

    [Fact]
    public void IsPresent_WindowBoundary_IncludesStartAndExcludesEnd()
    {
        Assert.True(MerchantSchedule.IsPresent(At(1, 19_999), NoTech(), Merchant3));
        Assert.False(MerchantSchedule.IsPresent(At(1, 20_000), NoTech(), Merchant3));
    }

    [Fact]
    public void IsPresent_WithMarketBuilt_IsPermanentAtAnyTime()
    {
        Assert.True(MerchantSchedule.IsPresent(At(2, 3 * Hour), MarketTech(), Merchant3));
        Assert.True(MerchantSchedule.IsPresent(At(3, 23_000), MarketTech(), Merchant3));
    }

    [Fact]
    public void IsPresent_CustomEveryTwoDays_VisitsOddDays()
    {
        var merchant = new MerchantDef { VisitEveryDays = 2, VisitHours = [6, 20] };

        Assert.True(MerchantSchedule.IsPresent(At(1, 12 * Hour), NoTech(), merchant));
        Assert.False(MerchantSchedule.IsPresent(At(2, 12 * Hour), NoTech(), merchant));
        Assert.True(MerchantSchedule.IsPresent(At(3, 12 * Hour), NoTech(), merchant));
        Assert.False(MerchantSchedule.IsPresent(At(4, 12 * Hour), NoTech(), merchant));
    }

    [Theory]
    [InlineData(1, 6 * Hour, 1)]    // present now
    [InlineData(1, 20 * Hour, 4)]   // Day 1 after close: next visit 4
    [InlineData(2, 12 * Hour, 4)]   // Day 2: next visit 4
    [InlineData(4, 6 * Hour, 4)]    // present now on day 4
    [InlineData(4, 5_000, 4)]       // Day 4 before window: today still counts as arriving
    [InlineData(7, 19_999, 7)]      // present at last tick of window
    public void NextVisitDay_MatchesWorkedExamples(int day, int tickOfDay, int expected)
    {
        Assert.Equal(expected, MerchantSchedule.NextVisitDay(At(day, tickOfDay), NoTech(), Merchant3));
    }

    [Fact]
    public void NextVisitDay_CustomEveryTwoDays()
    {
        var merchant = new MerchantDef { VisitEveryDays = 2, VisitHours = [6, 20] };

        Assert.Equal(3, MerchantSchedule.NextVisitDay(At(2, 12 * Hour), NoTech(), merchant));
        Assert.Equal(3, MerchantSchedule.NextVisitDay(At(1, 20 * Hour), NoTech(), merchant));
        Assert.Equal(5, MerchantSchedule.NextVisitDay(At(4, 12 * Hour), NoTech(), merchant));
        Assert.Equal(3, MerchantSchedule.NextVisitDay(At(3, 5_000), NoTech(), merchant));
    }

    [Fact]
    public void NextVisitDay_WithMarketBuilt_IsAlwaysToday()
    {
        Assert.Equal(2, MerchantSchedule.NextVisitDay(At(2, 3 * Hour), MarketTech(), Merchant3));
    }

    [Fact]
    public void Equivalence_LiveAndSleepSkipAgreeAtEachHour()
    {
        const int threeDays = 3 * WorldClock.TicksPerDay;

        // Live play: one tick at a time, sampling every hour boundary.
        var live = new WorldClock();
        var liveByTick = new Dictionary<long, bool> { [0] = MerchantSchedule.IsPresent(live, NoTech(), Merchant3) };
        for (var i = 0; i < threeDays; i++)
        {
            live.Advance(1);
            if (live.TickCount % Hour == 0)
                liveByTick[live.TickCount] = MerchantSchedule.IsPresent(live, NoTech(), Merchant3);
        }

        // Sleep-skip: 24 coarse steps of 3,000 ticks (3 hours each).
        var skip = new WorldClock();
        var skipSamples = 0;
        for (var i = 0; i < 24; i++)
        {
            skip.Advance(3_000);
            Assert.Equal(liveByTick[skip.TickCount], MerchantSchedule.IsPresent(skip, NoTech(), Merchant3));
            skipSamples++;
        }

        Assert.Equal(24, skipSamples);
        Assert.Equal(threeDays, live.TickCount);
        Assert.Equal(threeDays, skip.TickCount);
    }

    [Fact]
    public void Offline_TimeOfDayOnly_FreezesDayAndPresenceChangesOnlyByHour()
    {
        var offline = new WorldClock();
        var live = new WorldClock();

        for (var h = 0; h < 14; h++)
        {
            // Offline sim advances time of day only (ADR-004), so Day must stay 1 throughout.
            offline.Advance(Hour, TimeFlags.TimeOfDay);
            live.Advance(Hour);

            Assert.Equal(1, offline.Day);
            Assert.Equal(live.TickOfDay, offline.TickOfDay);
            Assert.Equal(
                MerchantSchedule.IsPresent(live, NoTech(), Merchant3),
                MerchantSchedule.IsPresent(offline, NoTech(), Merchant3));
        }

        // Ends at 20:00 on Day 1: absent (window closed).
        Assert.Equal(20 * Hour, offline.TickOfDay);
        Assert.False(MerchantSchedule.IsPresent(offline, NoTech(), Merchant3));
    }
}
