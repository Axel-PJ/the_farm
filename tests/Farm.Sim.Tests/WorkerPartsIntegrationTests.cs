using Farm.Sim.Logistics;
using Farm.Sim.Save;
using Farm.Sim.Stations;

namespace Farm.Sim.Tests;

/// <summary>M2 Step 6 (#70): fitted golem parts change live logistics behaviour.</summary>
public sealed class WorkerPartsIntegrationTests : IDisposable
{
    private readonly string _dir = TestPaths.NewTempDir();
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { /* best effort */ } }

    private static void Fit(Town_ t, Entity w, params string[] parts)
    {
        var s = t.State(w);
        s.Parts = [parts.ElementAtOrDefault(0) ?? "", parts.ElementAtOrDefault(1) ?? ""];
        Workers.SetState(w, s);
    }

    /// <summary>Ticks for a lone golem to finish one flour bill (pinned, station adjacent to the stockpile).</summary>
    private static int MillTicks(int runs, params string[] parts)
    {
        var t = new Town_();
        t.Stock(2, 2);
        t.Store("wheat", 4 * runs);
        var mill = t.Station("mill", 5, 2);
        Bills.Add(t.World, Town_.Db, mill, "flour_from_wheat", BillModes.DoN, runs);
        var g = t.Worker("cobble_golem", 4, 4);
        Fit(t, g, parts);
        var n = t.RunUntil(() => t.Count("flour") >= runs, 20000);
        Assert.True(n >= 0, "job did not finish");
        return n;
    }

    [Fact]
    public void BrassCore_FinishesJobFaster()
    {
        // Many runs so the (unscaled) walking is amortised and the work-speed ratio dominates.
        var baseline = MillTicks(20);
        var fitted = MillTicks(20, "brass_core");
        Assert.True(fitted < baseline, $"{fitted} !< {baseline}");
        Assert.InRange((double)fitted / baseline, 0.7 / 0.85 * 0.93, 0.7 / 0.85 * 1.07); // work-speed ratio 0.7/0.85 within 7%
    }

    [Fact]
    public void MossTreads_CoversPathFaster()
    {
        static int Walk(params string[] parts)
        {
            var t = new Town_();
            t.Stock(2, 2);
            t.Store("wheat", 4);
            var mill = t.Station("mill", 40, 30);
            Bills.Add(t.World, Town_.Db, mill, "flour_from_wheat", BillModes.DoN, 1);
            var g = t.Worker("cobble_golem", 4, 4);
            Fit(t, g, parts);
            var n = t.RunUntil(() => t.Count("flour") >= 1, 6000);
            Assert.True(n >= 0);
            return n;
        }
        var baseline = Walk();
        var fitted = Walk("", "moss_treads");
        Assert.True(fitted < baseline, $"{fitted} !< {baseline}");
    }

    [Fact]
    public void RuneTank_SelfRefuelsToPartAwareTank()
    {
        var t = new Town_();
        t.Stock(2, 2);
        var g = t.Worker("cobble_golem", 4, 4);
        Fit(t, g, "rune_tank");
        var power = Town_.Db.Species["cobble_golem"].Upkeep.Power!;
        t.Store(power.Item!, 50);
        var s = t.State(g); s.Fuel = 1.0; Workers.SetState(g, s);
        Assert.True(t.RunUntil(() => t.State(g).Fuel >= 11.5, 1500) >= 0, $"fuel={t.State(g).Fuel}");
        Assert.True(t.State(g).Fuel > power.Tank);
        Assert.Equal(12, Math.Floor(t.State(g).Fuel!.Value + 0.5), 0);
    }

    [Fact]
    public void RuneTank_BurnsSlowerAndAcceptsMoreFuel()
    {
        var info = new Town_();
        var g = info.Worker("cobble_golem", 4, 4);
        Fit(info, g, "rune_tank");
        var sp = WorkerStatsCalc.EffectiveSpecies(Town_.Db, info.State(g));
        Assert.Equal(0.4, sp.Upkeep.Power!.BurnPerHour, 6);
        Assert.Equal(12, sp.Upkeep.Power.Tank, 6);
        Assert.Equal(0.5, Town_.Db.Species["cobble_golem"].Upkeep.Power!.BurnPerHour, 6); // base untouched

        var s = info.State(g); s.Fuel = 0; Workers.SetState(g, s);
        var inv = new Inventory();
        var power = Town_.Db.Species["cobble_golem"].Upkeep.Power!.Item!;
        inv.Add(Town_.Db, power, 50);
        Assert.Equal(12, Workers.HandRefuel(Town_.Db, g, inv));
        Assert.Equal(12, info.State(g).Fuel);
        Assert.Equal(0, Workers.HandRefuel(Town_.Db, g, inv)); // never over the part-aware tank
    }

    [Fact]
    public void NoParts_ReturnsSharedSpeciesInstance()
    {
        var t = new Town_();
        var treant = t.Worker("treant", 1, 1);
        var golem = t.Worker("cobble_golem", 2, 2);
        Assert.Same(Town_.Db.EffectiveSpecies("cobble_golem", t.State(golem).StageId), WorkerStatsCalc.EffectiveSpecies(Town_.Db, t.State(golem)));
        var s = t.State(treant); s.Parts = ["brass_core", ""];
        Assert.Same(Town_.Db.EffectiveSpecies("treant", s.StageId), WorkerStatsCalc.EffectiveSpecies(Town_.Db, s)); // organics ignore parts
    }

    [Fact]
    public void EmptyParts_BehavesIdenticallyToBaseline()
    {
        static string Run(bool explicitEmpty)
        {
            var t = new Town_();
            t.Stock(2, 2); t.Store("wheat", 4);
            var mill = t.Station("mill", 10, 2);
            Bills.Add(t.World, Town_.Db, mill, "flour_from_wheat", BillModes.DoN, 2);
            var g = t.Worker("cobble_golem", 4, 4);
            if (explicitEmpty) Fit(t, g, "", "");
            t.Run(800);
            return t.Fingerprint();
        }
        Assert.Equal(Run(false), Run(true));
    }

    [Fact]
    public void SaveLoad_KeepsParts()
    {
        var t = new Town_();
        var g = t.Worker("cobble_golem", 4, 4);
        Fit(t, g, "brass_core", "rune_tank");
        var store = new SaveStore(Path.Combine(_dir, "save"));
        store.Save(t.World, "h");
        var loaded = new SaveStore(Path.Combine(_dir, "save")).Load().World;
        var w = loaded.Entities.First(Workers.IsWorker);
        Assert.Equal(["brass_core", "rune_tank"], Workers.GetState(w).Parts);
    }
}
