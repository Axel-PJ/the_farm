using Farm.Sim.Content;
using Farm.Sim.Museum;
using Farm.Sim.Stations;

namespace Farm.Sim.Tests;

public sealed class MuseumAndInsectTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);

    [Fact]
    public void MuseumSystem_Donate_RequiresBuiltTech_RejectsInvalidAndDuplicates_AndGrantsMilestonesOnce()
    {
        var world = new World();
        var inv = new Inventory();
        inv.Add(Db, "ammonite_fossil", 2);
        inv.Add(Db, "trilobite_fossil", 1);
        inv.Add(Db, "fern_fossil", 1);
        inv.Add(Db, "amber_fossil", 1);
        inv.Add(Db, "wheat", 5);

        // Requires museum_built tech
        var unbuilt = MuseumSystem.Donate(world, Db, inv, "ammonite_fossil");
        Assert.False(unbuilt.Ok);
        Assert.Equal(2, inv.Count("ammonite_fossil"));

        world.Tech.Add(MuseumSystem.BuiltTechFlag);

        // Rejects empty, unknown, non-museum item, missing item
        Assert.False(MuseumSystem.Donate(world, Db, inv, "").Ok);
        Assert.False(MuseumSystem.Donate(world, Db, inv, "no_such_item").Ok);
        Assert.False(MuseumSystem.Donate(world, Db, inv, "wheat").Ok);
        Assert.False(MuseumSystem.Donate(world, Db, inv, "sardine").Ok); // not in inventory

        // 1st fossil (1/4 = 25%) -> claims 10% & 25% milestones
        var d1 = MuseumSystem.Donate(world, Db, inv, "ammonite_fossil");
        Assert.True(d1.Ok);
        Assert.Equal("fossils", d1.WingId);
        Assert.Equal(25, d1.WingPercent);
        Assert.Equal(1, inv.Count("ammonite_fossil")); // 1 removed
        Assert.Equal(["fossils:10", "fossils:25"], d1.NewlyClaimedRewards);
        Assert.Equal(5, inv.Count("compost"));
        Assert.Equal(2, inv.Count("rich_mulch"));
        Assert.Contains("fossil_plaque_10", world.Tech);
        Assert.Contains("fossil_plaque_25", world.Tech);

        // Duplicate donation is rejected and does not consume item or re-grant milestones
        var dup = MuseumSystem.Donate(world, Db, inv, "ammonite_fossil");
        Assert.False(dup.Ok);
        Assert.Equal(1, inv.Count("ammonite_fossil"));
        Assert.Equal(5, inv.Count("compost"));

        // Derive vitrines & wing progress cleanly from DonatedIds
        var wings = MuseumSystem.DeriveWings(Db, world.Museum);
        Assert.Equal(4, wings.Count);
        var fossilsWing = wings.Single(w => w.WingId == "fossils");
        Assert.Equal(1, fossilsWing.DonatedCount);
        Assert.Equal(4, fossilsWing.TotalCount);
        Assert.Equal(25, fossilsWing.Percent);
        Assert.Equal([10, 25], fossilsWing.ClaimedMilestones);
        Assert.True(fossilsWing.Vitrines.Single(v => v.ItemId == "ammonite_fossil").Filled);
        Assert.Equal(3, fossilsWing.Vitrines.Count(v => !v.Filled));

        // Complete the remaining 3 fossils (50%, 75%, 100%)
        var d2 = MuseumSystem.Donate(world, Db, inv, "trilobite_fossil");
        Assert.True(d2.Ok);
        Assert.Equal(50, d2.WingPercent);
        Assert.Equal(["fossils:50"], d2.NewlyClaimedRewards);

        var d3 = MuseumSystem.Donate(world, Db, inv, "fern_fossil");
        Assert.True(d3.Ok);
        Assert.Equal(75, d3.WingPercent);
        Assert.Equal(["fossils:75"], d3.NewlyClaimedRewards);

        var d4 = MuseumSystem.Donate(world, Db, inv, "amber_fossil");
        Assert.True(d4.Ok);
        Assert.Equal(100, d4.WingPercent);
        Assert.Equal(["fossils:100"], d4.NewlyClaimedRewards);
        Assert.Contains("fossil_wing_complete", world.Tech);
        Assert.Equal(3, inv.Count("mythic_seed")); // 1 at 75% + 2 at 100%

        // Fish wing (6 items): 1/6 = 16% -> claims 10% milestone only
        inv.Add(Db, "sardine", 1);
        var f1 = MuseumSystem.Donate(world, Db, inv, "sardine");
        Assert.True(f1.Ok);
        Assert.Equal("fish", f1.WingId);
        Assert.Equal(16, f1.WingPercent);
        Assert.Equal(["fish:10"], f1.NewlyClaimedRewards);
    }

    [Fact]
    public void InsectSystem_TickSpawnsDeterministically_ExpiresAndCaps_AndCatchRequiresNetAndReach()
    {
        var w1 = new World { Seed = 424242UL };
        var w2 = new World { Seed = 424242UL };

        // Advance both worlds over 15 spawn intervals at day time (Spring day 1)
        for (var i = 1; i <= InsectSystem.SpawnIntervalTicks * 15; i++)
        {
            w1.Clock.Restore(1, WorldClock.DayBandStartTick + (i % 1000), i);
            w2.Clock.Restore(1, WorldClock.DayBandStartTick + (i % 1000), i);
            InsectSystem.Tick(w1, Db);
            InsectSystem.Tick(w2, Db);
        }

        Assert.NotEmpty(w1.TransientInsects);
        Assert.InRange(w1.TransientInsects.Count, 1, InsectSystem.MaxActiveInsects);
        Assert.Equal(
            w1.TransientInsects.Select(i => (i.SpawnId, i.InsectId, i.X, i.Y, i.ExpiresTick)),
            w2.TransientInsects.Select(i => (i.SpawnId, i.InsectId, i.X, i.Y, i.ExpiresTick)));

        // Cap at MaxActiveInsects
        Assert.True(w1.TransientInsects.Count <= InsectSystem.MaxActiveInsects);

        var target = w1.TransientInsects[0];
        var inv = new Inventory();

        // Missing bug_net rejected
        var noNet = InsectSystem.Catch(w1, Db, inv, target.X, target.Y, target.SpawnId);
        Assert.False(noNet.Ok);
        Assert.Contains(w1.TransientInsects, x => x.SpawnId == target.SpawnId);

        // Give bug_net; too far (> CatchReachTiles = 2) rejected
        inv.Add(Db, InsectSystem.BugNetItemId, 1);
        var tooFar = InsectSystem.Catch(w1, Db, inv, target.X + InsectSystem.CatchReachTiles + 1, target.Y, target.SpawnId);
        Assert.False(tooFar.Ok);
        Assert.Contains(w1.TransientInsects, x => x.SpawnId == target.SpawnId);

        // Within reach succeeds, removes spawn, adds insect to inventory
        var caught = InsectSystem.Catch(w1, Db, inv, target.X + InsectSystem.CatchReachTiles, target.Y - InsectSystem.CatchReachTiles, target.SpawnId);
        Assert.True(caught.Ok);
        Assert.Equal(target.InsectId, caught.InsectId);
        Assert.Equal(1, inv.Count(target.InsectId));
        Assert.DoesNotContain(w1.TransientInsects, x => x.SpawnId == target.SpawnId);

        // Catching same spawnId again fails
        Assert.False(InsectSystem.Catch(w1, Db, inv, target.X, target.Y, target.SpawnId).Ok);

        // Remaining spawns expire after InsectLifetimeTicks (step to non-spawn-interval tick so no fresh spawn replaces them)
        var maxExpire = w1.TransientInsects.Max(x => x.ExpiresTick);
        w1.Clock.Restore(1, WorldClock.DayBandStartTick, maxExpire + 1);
        InsectSystem.Tick(w1, Db);
        Assert.Empty(w1.TransientInsects);
    }
}
