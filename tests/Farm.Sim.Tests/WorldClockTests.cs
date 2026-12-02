using Farm.Sim;

namespace Farm.Sim.Tests;

public class WorldClockTests
{
    [Fact]
    public void NewClock_StartsDay1_At0600_InDayBand()
    {
        var c = new WorldClock();
        Assert.Equal(1, c.Day);
        Assert.Equal(6 * 60, c.Minute);
        Assert.Equal(TimeBand.Day, c.Band);
        Assert.Equal(Season.Spring, c.Season);
        Assert.Equal(0, c.TickCount);
    }

    [Fact]
    public void Constants_MatchAdr003()
    {
        Assert.Equal(24_000, WorldClock.TicksPerDay);
        Assert.Equal(1_000, WorldClock.TicksPerHour);
        Assert.Equal(20 * 60 * SimClock.DefaultTickRateHz, WorldClock.TicksPerDay); // 20 real minutes at 20 Hz
    }

    [Theory]
    [InlineData(5_999, TimeBand.Night)]
    [InlineData(6_000, TimeBand.Day)]
    [InlineData(19_999, TimeBand.Day)]
    [InlineData(20_000, TimeBand.Night)]
    [InlineData(0, TimeBand.Night)]
    [InlineData(23_999, TimeBand.Night)]
    public void BandBoundaries(int tickOfDay, TimeBand expected) => Assert.Equal(expected, WorldClock.BandAt(tickOfDay));

    [Fact]
    public void DayLength_IsFourteenHours_NightTen()
    {
        var day = Enumerable.Range(0, WorldClock.TicksPerDay).Count(t => WorldClock.BandAt(t) == TimeBand.Day);
        Assert.Equal(14_000, day);
    }

    [Fact]
    public void Advance_TransitionsBandsAndRollsDay()
    {
        var c = new WorldClock(); // 06:00
        c.Advance(14_000);        // -> 20:00
        Assert.Equal(TimeBand.Night, c.Band);
        Assert.Equal(20 * 60, c.Minute);
        Assert.Equal(1, c.Day);
        c.Advance(4_000);         // -> 00:00 next day
        Assert.Equal(2, c.Day);
        Assert.Equal(0, c.Minute);
        c.Advance(6_000);         // -> 06:00
        Assert.Equal(TimeBand.Day, c.Band);
        Assert.Equal(14_000 + 4_000 + 6_000, c.TickCount);
    }

    [Fact]
    public void CoarseStep_EqualsManySingleSteps()
    {
        var fine = new WorldClock();
        var coarse = new WorldClock();
        for (var i = 0; i < 70_000; i++) fine.Advance(1);
        coarse.Advance(70_000);
        Assert.Equal((fine.Day, fine.TickOfDay, fine.TickCount), (coarse.Day, coarse.TickOfDay, coarse.TickCount));
    }

    [Fact]
    public void FrozenCalendar_AdvancesTimeOfDay_ButNotDay()
    {
        var c = new WorldClock();
        c.Advance(30_000, TimeFlags.TimeOfDay);
        Assert.Equal(1, c.Day);
        Assert.Equal((6_000 + 30_000) % 24_000, c.TickOfDay);
        Assert.Equal(30_000, c.TickCount);
    }

    [Fact]
    public void NoTimeOfDayFlag_OnlyCountsTicks()
    {
        var c = new WorldClock();
        c.Advance(5_000, TimeFlags.None);
        Assert.Equal(6_000, c.TickOfDay);
        Assert.Equal(5_000, c.TickCount);
    }

    [Fact]
    public void Seasons_FollowConfiguredLength()
    {
        var c = new WorldClock(daysPerSeason: 5);
        c.Advance(4L * WorldClock.TicksPerDay);
        Assert.Equal((5, Season.Spring), (c.Day, c.Season));
        c.Advance(WorldClock.TicksPerDay);
        Assert.Equal(Season.Summer, c.Season);
        Assert.Throws<ArgumentOutOfRangeException>(() => new WorldClock(0));
    }

    [Fact]
    public void Seasons_RotateEvery28Days()
    {
        var c = new WorldClock();
        c.Advance(WorldClock.TicksPerDay * 27L);
        Assert.Equal((28, Season.Spring), (c.Day, c.Season));
        c.Advance(WorldClock.TicksPerDay);
        Assert.Equal((29, Season.Summer), (c.Day, c.Season));
        c.Advance(WorldClock.TicksPerDay * 28L * 3);
        Assert.Equal(Season.Spring, c.Season); // wraps after a year
    }

    [Fact]
    public void Minute_IsDerivedWithinRange()
    {
        var c = new WorldClock();
        for (var i = 0; i < WorldClock.TicksPerDay; i++, c.Advance(1))
            Assert.InRange(c.Minute, 0, WorldClock.MinutesPerDay - 1);
    }

    [Fact]
    public void Restore_ValidatesRanges()
    {
        var c = new WorldClock();
        Assert.Throws<ArgumentOutOfRangeException>(() => c.Restore(0, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => c.Restore(1, 24_000, 0));
        c.Restore(9, 123, 456);
        Assert.Equal((9, 123, 456L), (c.Day, c.TickOfDay, c.TickCount));
    }

    [Theory]
    [InlineData(TimeBand.Any, TimeBand.Day, true)]
    [InlineData(TimeBand.Any, TimeBand.Night, true)]
    [InlineData(TimeBand.Day, TimeBand.Day, true)]
    [InlineData(TimeBand.Day, TimeBand.Night, false)]
    [InlineData(TimeBand.Night, TimeBand.Day, false)]
    public void TimeBandMatching(TimeBand rule, TimeBand current, bool expected) => Assert.Equal(expected, TimeBands.Matches(rule, current));

    [Fact]
    public void TimeBandParsing()
    {
        Assert.Equal(TimeBand.Any, TimeBands.Parse("any"));
        Assert.Equal(TimeBand.Day, TimeBands.Parse("day"));
        Assert.Equal(TimeBand.Night, TimeBands.Parse("night"));
        Assert.Throws<FormatException>(() => TimeBands.Parse("dusk"));
    }
}
