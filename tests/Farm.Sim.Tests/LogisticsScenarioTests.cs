using Farm.Sim;
using Farm.Sim.Logistics;
using Farm.Sim.Stations;

namespace Farm.Sim.Tests;

public class LogisticsScenarioTests
{
    private const int Day = WorldClock.TicksPerDay;

    /// <summary>Wheat → Flour → Sunberry Tart over two days with a merchant golem and a lured nocturnal Lantern-Moth.</summary>
    private static Town_ BuildTartTown()
    {
        var t = new Town_();
        t.World.Treasury = 500;
        t.Stock(2, 2);
        t.Store("wheat", 10);
        t.Store("sunberry", 10);
        t.Store("mana_fuel", 6);

        var mill = t.Station("mill", 8, 2);
        var press = t.Station("press", 8, 6);
        var hearth = t.Station("hearth", 8, 10);
        t.Habitat("lantern_roost", 14, 12);

        Assert.NotNull(Bills.Add(t.World, Town_.Db, mill, "flour_from_wheat", BillModes.DoN, 4));
        Assert.NotNull(Bills.Add(t.World, Town_.Db, press, "jam_from_sunberry", BillModes.DoN, 5));
        Assert.NotNull(Bills.Add(t.World, Town_.Db, hearth, "tart_from_flour_jam", BillModes.UntilStock, 4));

        Assert.NotNull(Workers.Purchase(t.World, Town_.Db, "cobble_golem", 5, 5));
        return t;
    }

    [Fact]
    public void NewWorld_StartsDayOneWithNoWorkers()
    {
        var t = new Town_();
        Assert.Empty(Workers.All(t.World));
        Assert.Equal(1, t.World.Clock.Day);
    }

    [Fact]
    public void WheatToFlourToTart_CompletesWithinTwoDays_WithoutDeadlocks()
    {
        var t = BuildTartTown();
        t.Run(2 * Day);

        // Every bill ran to completion (the moth, whose upkeep includes tarts, eats a couple along the way).
        var done = Workstations.All(t.World).ToDictionary(s => s.Def!, s => Workstations.GetState(s).Bills[0].Done);
        Assert.Equal(4, done["mill"]);
        Assert.Equal(5, done["press"]);
        Assert.Equal(4, done["hearth"]);
        Assert.True(t.Count("sunberry_tart") >= 2, $"tarts={t.Count("sunberry_tart")}");
        var workers = Workers.All(t.World).Select(e => e.Def).OrderBy(x => x).ToList();
        Assert.Equal(["cobble_golem", "lantern_moth"], workers); // the moth was lured by the roost + jam at night
        Assert.Empty(t.Engine.CheckInvariants(t.World));
    }

    [Fact]
    public void TartScenario_IsDeterministic()
    {
        var a = BuildTartTown(); a.Run(2 * Day);
        var b = BuildTartTown(); b.Run(2 * Day);
        Assert.Equal(a.Fingerprint(), b.Fingerprint());
    }
}
