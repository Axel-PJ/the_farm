using Farm.Sim;
using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Save;
using Farm.Sim.Stations;

namespace Farm.Sim.Tests;

public sealed class SprinklerMorningTests : IDisposable
{
    private static readonly ContentDatabase Content = ContentLoader.LoadDirectory(TestPaths.ContentDir);
    private readonly string _dir = TestPaths.NewTempDir();

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* best effort */ }
    }

    [Theory]
    [InlineData(5999, 1)]
    [InlineData(6000, 24000)]
    [InlineData(0, 6000)]
    [InlineData(23999, 6001)]
    public void TicksToNextMorning_ReturnsExpectedTicks(int startTickOfDay, long expected)
    {
        Assert.Equal(expected, FarmingSystem.TicksToNextMorning(startTickOfDay));
    }

    [Fact]
    public void DryWheatNextToSprinkler_At5999_WatersAtMorningThenGrows()
    {
        var w = new World();
        w.Clock.Restore(1, 5999, 0);
        var farm = new FarmingSystem(Content);
        var loop = new TickLoop(w);
        loop.AddSystem(farm);

        var inv = new Inventory();
        inv.Add(Content, "copper_bar", 2);
        Assert.True(FarmObjects.Place(w, Content, inv, "sprinkler_basic", 10, 10).Ok);

        Assert.True(farm.Till(w, 11, 10).Ok);
        Assert.True(farm.Plant(w, 11, 10, "wheat").Ok);

        // 1 tick crosses 06:00: growth ran before morning (was dry), then morning waters wheat
        loop.Step(1);
        Assert.True(w.TryGetCrop(11, 10, out var afterMorning));
        Assert.Equal(48_000, afterMorning.Moisture);
        Assert.Equal(0, afterMorning.Progress);

        // 100 more ticks: wheat grows with moisture
        loop.Step(100);
        Assert.True(w.TryGetCrop(11, 10, out var afterGrow));
        Assert.Equal(47_900, afterGrow.Moisture);
        Assert.Equal(100, afterGrow.Progress);
    }

    private static (World World, Entity Hive) SetupDeterminismWorld(FarmingSystem farm)
    {
        var w = new World();
        var inv = new Inventory();
        inv.Add(Content, "copper_bar", 2);
        inv.Add(Content, "wood", 10);
        inv.Add(Content, "clover_herb", 3);

        Assert.True(FarmObjects.Place(w, Content, inv, "sprinkler_basic", 10, 10).Ok);
        var hive = FarmObjects.Place(w, Content, inv, "beehive", 20, 20).Entity!;

        Assert.True(farm.Till(w, 11, 10).Ok);
        Assert.True(farm.Plant(w, 11, 10, "wheat").Ok);

        Assert.True(farm.Till(w, 10, 11).Ok);
        Assert.True(farm.Plant(w, 10, 11, "sunberry").Ok);

        return (w, hive);
    }

    [Fact]
    public void Determinism_StepBy1_Matches_StepBy500_OverThreeDays()
    {
        var farmA = new FarmingSystem(Content);
        var (wA, hiveA) = SetupDeterminismWorld(farmA);
        var loopA = new TickLoop(wA);
        loopA.AddSystem(farmA);

        var farmB = new FarmingSystem(Content);
        var (wB, hiveB) = SetupDeterminismWorld(farmB);
        var loopB = new TickLoop(wB);
        loopB.AddSystem(farmB);

        const int totalTicks = 72_000;
        for (var i = 0; i < totalTicks; i++)
            loopA.Step(1);

        for (var i = 0; i < totalTicks; i += 500)
            loopB.Step(500);

        Assert.Equal(wA.AllCrops(), wB.AllCrops());

        var stA = Workstations.GetState(hiveA);
        var stB = Workstations.GetState(hiveB);
        Assert.Equal(3, stA.Output.Count("honey"));
        Assert.Equal(3, stA.Output.Count("beeswax"));
        Assert.Equal(stA.Output.Stacks, stB.Output.Stacks);
    }

    [Fact]
    public void SaveAndReloadMidRun_MatchesContinuousRun()
    {
        var farmA = new FarmingSystem(Content);
        var (wA, hiveA) = SetupDeterminismWorld(farmA);
        var loopA = new TickLoop(wA);
        loopA.AddSystem(farmA);

        var farmB = new FarmingSystem(Content);
        var (wB, hiveB) = SetupDeterminismWorld(farmB);
        var loopB = new TickLoop(wB);
        loopB.AddSystem(farmB);

        // Continuous run: 72,000 ticks
        for (var i = 0; i < 72_000; i += 500)
            loopA.Step(500);

        // Mid-run save at 30,000 ticks, reload, then run remaining 42,000 ticks
        for (var i = 0; i < 30_000; i += 500)
            loopB.Step(500);

        var saveDir = Path.Combine(_dir, "save");
        var store = new SaveStore(saveDir);
        store.Save(wB, Content.Hash);
        var reloaded = store.Load().World;

        var farmReloaded = new FarmingSystem(Content);
        var loopReloaded = new TickLoop(reloaded);
        loopReloaded.AddSystem(farmReloaded);

        for (var i = 0; i < 42_000; i += 500)
            loopReloaded.Step(500);

        Assert.Equal(wA.AllCrops(), reloaded.AllCrops());

        var stA = Workstations.GetState(hiveA);
        var reloadedHive = reloaded.Entities.Single(e => e.Id == hiveB.Id);
        var stReloaded = Workstations.GetState(reloadedHive);
        Assert.Equal(stA.Output.Stacks, stReloaded.Output.Stacks);
    }
}
