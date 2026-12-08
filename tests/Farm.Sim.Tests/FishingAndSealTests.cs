using Farm.Sim.Content;
using Farm.Sim.Fishing;
using Farm.Sim.Masteries;
using Farm.Sim.Stations;

namespace Farm.Sim.Tests;

public sealed class FishingAndSealTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);

    [Fact]
    public void FishingGauge_IsPureDeterministic_AndRejectsEmptyOrOverlongInputs()
    {
        Assert.Equal(new FishingGaugeResult(false, 0, 0), FishingGauge.Evaluate(12345UL, 30, []));
        var overlong = new bool[FishingGaugeState.MaxSteps + 1];
        Assert.Equal(new FishingGaugeResult(false, 0, FishingGaugeState.MaxSteps + 1), FishingGauge.Evaluate(12345UL, 30, overlong));

        foreach (var diff in new[] { 15, 30, 50, 65, 90 })
        {
            var seed = 0xCAFE_0000UL + (ulong)diff;
            var optimal = FishingGauge.GenerateOptimalInputs(seed, diff);
            var r1 = FishingGauge.Evaluate(seed, diff, optimal);
            var r2 = FishingGauge.Evaluate(seed, diff, optimal);
            Assert.Equal(r1, r2);
            Assert.True(r1.Success, $"Optimal inputs failed at difficulty {diff}");
            Assert.True(r1.FinalProgress >= FishingGaugeState.ProgressMax);
        }

        var allFalse = new bool[FishingGaugeState.MaxSteps];
        var fail = FishingGauge.Evaluate(999UL, 50, allFalse);
        Assert.False(fail.Success);
    }

    [Fact]
    public void FishingSystem_CastAndResolve_EnforceInvariants_ConsumeBaitNotLure_AndAwardXp()
    {
        var world = new World { Seed = 777UL };
        world.Clock.Restore(1, WorldClock.DayBandStartTick, 100);
        world.SetTile(128, 180, new Tile(TerrainKinds.Water, 0)); // port zone (y >= 176)
        world.SetTile(128, 179, new Tile(TerrainKinds.Grass, 0));

        var player = world.Spawn("player", null, 128, 179);
        var inv = new Inventory();

        // Rejects non-water, out-of-bounds, too far, missing rod
        Assert.False(FishingSystem.Cast(world, Db, player, inv, 128, 179, 128, 179, "fishing_rod_wood").Ok);
        Assert.False(FishingSystem.Cast(world, Db, player, inv, 128, 179, -1, 180, "fishing_rod_wood").Ok);
        Assert.False(FishingSystem.Cast(world, Db, player, inv, 128, 175, 128, 180, "fishing_rod_wood").Ok); // distance 5 > 3
        Assert.False(FishingSystem.Cast(world, Db, player, inv, 128, 179, 128, 180, "fishing_rod_wood").Ok); // no rod

        // Add wood rod (0 bait slots) and bait -> bait rejected on wood rod
        inv.Add(Db, "fishing_rod_wood", 1);
        inv.Add(Db, "bait_worm", 2);
        var woodWithBait = FishingSystem.Cast(world, Db, player, inv, 128, 179, 128, 180, "fishing_rod_wood", "bait_worm");
        Assert.False(woodWithBait.Ok);
        Assert.Equal(2, inv.Count("bait_worm"));

        // Copper rod + bait_worm -> bait consumed on cast
        inv.Add(Db, "fishing_rod_copper", 1);
        var castBait = FishingSystem.Cast(world, Db, player, inv, 128, 179, 128, 180, "fishing_rod_copper", "bait_worm");
        Assert.True(castBait.Ok);
        Assert.NotNull(castBait.Session);
        Assert.Equal(1, inv.Count("bait_worm")); // 1 consumed

        // Copper rod + lure_spinner -> lure kept on cast
        inv.Add(Db, "lure_spinner", 1);
        var castLure = FishingSystem.Cast(world, Db, player, inv, 128, 179, 128, 180, "fishing_rod_copper", "lure_spinner");
        Assert.True(castLure.Ok);
        Assert.NotNull(castLure.Session);
        Assert.Equal(1, inv.Count("lure_spinner")); // reusable lure kept

        var session = castLure.Session!;
        var optimal = FishingGauge.GenerateOptimalInputs(session.GaugeSeed, session.Difficulty, session.CaptureWindowBonus);

        // Reject resolve before BiteTick
        Assert.False(FishingSystem.Resolve(world, Db, player, inv, session, 128, 179, optimal).Ok);

        // Advance to BiteTick (still < BiteTick + inputs.Length) -> rejected
        world.Clock.Restore(1, WorldClock.DayBandStartTick + (int)(session.BiteTick - 100), session.BiteTick);
        Assert.False(FishingSystem.Resolve(world, Db, player, inv, session, 128, 179, optimal).Ok);

        // Wrong player rejected
        var other = world.Spawn("player", null, 128, 179);
        world.Clock.Restore(1, WorldClock.DayBandStartTick + (int)(session.BiteTick + optimal.Length - 100), session.BiteTick + optimal.Length);
        Assert.False(FishingSystem.Resolve(world, Db, other, inv, session, 128, 179, optimal).Ok);

        // Valid resolve awards fish & fishing mastery XP
        var reel = FishingSystem.Resolve(world, Db, player, inv, session, 128, 179, optimal);
        Assert.True(reel.Ok);
        Assert.True(reel.Caught);
        Assert.Equal(session.FishId, reel.FishId);
        Assert.Equal(1, inv.Count(session.FishId));
        Assert.Equal(Db.Masteries[MasteryIds.Fishing].XpActions["catch_fish"], PlayerMasteries.GetXp(player, MasteryIds.Fishing));
    }

    [Fact]
    public void FishingSystem_ResolveZone_DetectsAllFourAquaticZones()
    {
        var world = new World();
        world.SetTile(50, 50, new Tile(TerrainKinds.Water, 0));
        world.SetTile(50, 180, new Tile(TerrainKinds.Water, 0));
        world.SetTile(60, 60, new Tile(TerrainKinds.River, 0));
        world.SetTile(70, 70, new Tile(TerrainKinds.Waterfall, 0));

        Assert.Equal("pond", FishingSystem.ResolveZone(world, 50, 50));
        Assert.Equal("port", FishingSystem.ResolveZone(world, 50, 180));
        Assert.Equal("river", FishingSystem.ResolveZone(world, 60, 60));
        Assert.Equal("waterfall", FishingSystem.ResolveZone(world, 70, 70));
    }

    [Fact]
    public void SpinningSeal_SharesCounterAcrossPlayers_AndClaimsMilestonesStrictlyOnce()
    {
        var world = new World();
        var inv1 = new Inventory();
        var inv2 = new Inventory();

        // Reject invalid count or missing sardines
        Assert.False(SpinningSeal.Feed(world, Db, inv1, 0).Ok);
        Assert.False(SpinningSeal.Feed(world, Db, inv1, 1).Ok);

        inv1.Add(Db, "sardine", 60);
        inv2.Add(Db, "sardine", 250);

        // P1 feeds 5 -> milestone 5 (bait_rare x5)
        var r1 = SpinningSeal.Feed(world, Db, inv1, 5);
        Assert.True(r1.Ok);
        Assert.Equal(5, r1.TotalSardines);
        Assert.Equal([5], r1.NewlyClaimedMilestones);
        Assert.Equal(5, inv1.Count("bait_rare"));

        // P2 feeds 5 -> shared total 10 -> milestone 10 (seal_hat x1)
        var r2 = SpinningSeal.Feed(world, Db, inv2, 5);
        Assert.True(r2.Ok);
        Assert.Equal(10, r2.TotalSardines);
        Assert.Equal([10], r2.NewlyClaimedMilestones);
        Assert.Equal(1, inv2.Count("seal_hat"));

        // P1 feeds 40 -> total 50 -> milestone 50 (plan_smoker)
        var r3 = SpinningSeal.Feed(world, Db, inv1, 40);
        Assert.True(r3.Ok);
        Assert.Equal(50, r3.TotalSardines);
        Assert.Equal([50], r3.NewlyClaimedMilestones);
        Assert.Contains("plan_smoker", world.Tech);

        // P2 feeds 50 -> total 100 -> milestone 100 (plan_fish_pond)
        var r4 = SpinningSeal.Feed(world, Db, inv2, 50);
        Assert.True(r4.Ok);
        Assert.Equal(100, r4.TotalSardines);
        Assert.Equal([100], r4.NewlyClaimedMilestones);
        Assert.Contains("plan_fish_pond", world.Tech);

        // P2 feeds 150 -> total 250 -> milestone 250 (marine_relic x1)
        var r5 = SpinningSeal.Feed(world, Db, inv2, 150);
        Assert.True(r5.Ok);
        Assert.Equal(250, r5.TotalSardines);
        Assert.Equal([250], r5.NewlyClaimedMilestones);
        Assert.Equal(1, inv2.Count("marine_relic"));

        // Feeding more sardines after all milestones never re-grants any reward
        var r6 = SpinningSeal.Feed(world, Db, inv1, 10);
        Assert.True(r6.Ok);
        Assert.Equal(260, world.Seal.SardinesGiven);
        Assert.Empty(r6.NewlyClaimedMilestones);
        Assert.Equal(5, inv1.Count("bait_rare"));
        Assert.Equal(1, inv2.Count("seal_hat"));
        Assert.Equal(1, inv2.Count("marine_relic"));
        Assert.Equal([5, 10, 50, 100, 250], world.Seal.ClaimedMilestones.ToArray());
    }
}
