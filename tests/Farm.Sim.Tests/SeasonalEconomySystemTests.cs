using Farm.Sim;
using Farm.Sim.Economy;
using Farm.Sim.Farming;

namespace Farm.Sim.Tests;

/// <summary>M2 Step 7 (#40): the Season Turned Ledger card and the seasonal contract-pool reset.</summary>
public sealed class SeasonalEconomySystemTests
{
    private const int Dps = WorldClock.DefaultDaysPerSeason;
    private const int Day = WorldClock.TicksPerDay;
    private const int AutumnLastDay = 3 * Dps; // day 84; the next day is the first of winter

    /// <summary>Last autumn day, 06:00, with one immature wheat and one immature sunberry: both wither at the turn.</summary>
    private static Town_ AutumnEve()
    {
        var w = new World();
        w.Clock.Restore(AutumnLastDay, WorldClock.DayBandStartTick, 0);
        var t = new Town_(w);
        foreach (var (x, y) in new[] { (11, 10), (13, 10) }) w.SetTile(x, y, new Tile(1, Tile.TilledFlag));
        w.SetCrop(11, 10, new CropState("wheat", 1_000, 0));
        w.SetCrop(13, 10, new CropState("sunberry", 100, 0));
        return t;
    }

    /// <summary>A bare clock at the last autumn day, advanced one day so the season has just turned to winter.</summary>
    private static World TurnedToWinter()
    {
        var w = new World();
        w.Clock.Restore(AutumnLastDay, WorldClock.DayBandStartTick, 0);
        w.Clock.Advance(Day);
        return w;
    }

    private static void Update(World w, TimeFlags flags = TimeFlags.All) =>
        new SeasonalEconomySystem(Town_.Db).Update(w, new TickContext(1, flags));

    private static LedgerEntry Card(World w) => w.Ledger.Single(l => l.Kind == LedgerKinds.SeasonTurned);

    /// <summary>The "In season" line, derived from the content: crops in season at <paramref name="to"/> but not at <paramref name="from"/>.</summary>
    private static string NewlyInSeasonLine(Season from, Season to)
    {
        var ids = Town_.Db.Crops.Values
            .Where(c => FarmingSystem.InSeason(c, to) && !FarmingSystem.InSeason(c, from))
            .Select(c => c.Id)
            .Order(StringComparer.Ordinal)
            .ToList();
        return ids.Count == 0 ? "In season: none" : $"In season: {string.Join(", ", ids)}";
    }

    [Fact]
    public void SeasonTurningStep_WritesExactlyOneSeasonTurnedCard()
    {
        var t = AutumnEve();
        t.Loop.Step(Day);

        var card = Assert.Single(t.World.Ledger, l => l.Kind == LedgerKinds.SeasonTurned);
        var expected = string.Join("\n",
            "Season Turned: Autumn -> Winter (Year 1)",
            "Withered: 2",
            NewlyInSeasonLine(Season.Autumn, Season.Winter),
            "Ready to evolve: 0");
        Assert.Equal(expected, card.Message);
        Assert.Equal(t.World.Clock.TickCount, card.Tick);
        Assert.Equal("winter", card.Subject);
        Assert.Equal(1, card.Amount);
    }

    [Fact]
    public void NonTurningStep_WritesNoCard()
    {
        var t = new Town_();
        t.Loop.Step(Day); // day 1 -> day 2, still spring

        Assert.Equal(Season.Spring, t.World.Clock.Season);
        Assert.DoesNotContain(t.World.Ledger, l => l.Kind == LedgerKinds.SeasonTurned);
    }

    [Fact]
    public void TimeOfDayOnlyStep_NeverWritesACard()
    {
        var t = AutumnEve();
        t.Loop.Step(Day, TimeFlags.TimeOfDay); // offline: the calendar does not advance

        Assert.Equal(Season.Autumn, t.World.Clock.Season);
        Assert.DoesNotContain(t.World.Ledger, l => l.Kind == LedgerKinds.SeasonTurned);
    }

    [Fact]
    public void Withered_CountsOnlyEntriesFromThisTick()
    {
        var w = TurnedToWinter();
        var tick = w.Clock.TickCount;
        w.Ledger.Add(new LedgerEntry(tick - 3, LedgerKinds.Withered, "earlier wheat withered", "wheat", 1));
        w.Ledger.Add(new LedgerEntry(tick, LedgerKinds.Withered, "wheat withered", "wheat", 1));
        w.Ledger.Add(new LedgerEntry(tick, LedgerKinds.Withered, "sunberry withered", "sunberry", 1));

        Update(w);

        Assert.Equal("Withered: 2", Card(w).Message.Split('\n')[1]);
    }

    [Fact]
    public void TurnToWinter_ResetsOnlyTheWinterPoolCompletions()
    {
        var w = TurnedToWinter();
        w.Contracts.Completed.Add("contract_hearth_feast");      // winter pool: reset
        w.Contracts.Completed.Add("contract_spring_sprouts");    // spring pool: untouched
        w.Contracts.Completed.Add("contract_autumn_harvest");    // autumn pool: untouched
        w.Contracts.Completed.Add("contract_unpooled_standing"); // not in any pool: untouched

        Update(w);

        Assert.DoesNotContain("contract_hearth_feast", w.Contracts.Completed);
        Assert.Contains("contract_spring_sprouts", w.Contracts.Completed);
        Assert.Contains("contract_autumn_harvest", w.Contracts.Completed);
        Assert.Contains("contract_unpooled_standing", w.Contracts.Completed);
    }

    [Fact]
    public void EvolutionReadyEntriesFromThisTick_AreListedUnderTheCard()
    {
        var w = TurnedToWinter();
        var tick = w.Clock.TickCount;
        w.Ledger.Add(new LedgerEntry(tick - 1, LedgerKinds.EvolutionReady, "Old is ready to evolve into Ash.", "ash", 1));
        w.Ledger.Add(new LedgerEntry(tick, LedgerKinds.EvolutionReady, "Mote is ready to evolve into Ember.", "ember", 2));
        w.Ledger.Add(new LedgerEntry(tick, LedgerKinds.EvolutionReady, "Pip is growing toward Fern.", "fern", 3));

        Update(w);

        var lines = Card(w).Message.Split('\n');
        Assert.Equal("Ready to evolve: 2", lines[3]);
        Assert.Equal(new[] { "  Mote is ready to evolve into Ember.", "  Pip is growing toward Fern." }, lines[4..]);
    }
}
