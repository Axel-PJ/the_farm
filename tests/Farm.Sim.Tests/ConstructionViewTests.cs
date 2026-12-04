using Farm.Protocol;
using Farm.Protocol.Client;
using Farm.Server;
using Farm.Sim.Construction;
using Farm.Sim.Content;
using Con = Farm.Sim.Construction.Construction;

namespace Farm.Sim.Tests;

/// <summary>M2 client 8b (Godot-free): roof fade, construction read model, interaction order, bed state and building replication.</summary>
public sealed class ConstructionViewTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir);

    private static SoloHost Town(Action<World>? setup = null)
    {
        var world = new World(Db.Config.DaysPerSeason);
        WorldSeeder.Seed(world, Db);
        setup?.Invoke(world);
        var host = new SoloHost(world, Db, "client-secret-number-0001-abcdef", "p");
        for (var i = 0; i < 30; i++) host.Step();
        Assert.Equal(ClientState.Connected, host.Client.State);
        return host;
    }

    [Fact]
    public void RoofFade_OpensInside_ClosesOutside_AndClamps()
    {
        var v = RoofFade.Step(0f, true, 0.125);
        Assert.Equal(0.5f, v, 3);
        Assert.InRange(RoofFade.Alpha(v), RoofFade.OpenAlpha, 1f);
        v = RoofFade.Step(v, true, 10);
        Assert.Equal(1f, v);
        Assert.Equal(RoofFade.OpenAlpha, RoofFade.Alpha(v), 3);
        Assert.Equal(RoofFade.LiftPx, RoofFade.Lift(v), 3);
        v = RoofFade.Step(v, false, 10);
        Assert.Equal(0f, v);
        Assert.Equal(1f, RoofFade.Alpha(v));
        Assert.Equal(0f, RoofFade.Lift(v));
    }

    [Fact]
    public void Footprint_ContainsAndDistance()
    {
        var a = new Footprint(10, 10, 3, 2);
        Assert.True(a.Contains(10, 10));
        Assert.True(a.Contains(12, 11));
        Assert.False(a.Contains(13, 11));
        Assert.Equal(0, a.Distance(11, 11));
        Assert.Equal(3, a.Distance(15, 12));
        Assert.Equal(2, a.Distance(8, 10));
        Assert.False(a.Overlaps(new Footprint(13, 10, 2, 2)));
        Assert.True(a.Overlaps(new Footprint(12, 11, 2, 2)));
    }

    [Fact]
    public void Farmhouse_IsARunDownRoofedShell_LandmarkRuinsAreNot()
    {
        using var host = Town();
        var c = host.Client;
        var roofs = ConstructionView.Roofed(c, Db).ToList();
        var house = Assert.Single(roofs);
        Assert.Equal("farmhouse_repair", house.Def);
        Assert.True(house.RunDown);
        Assert.Contains(c.Sites, s => s.Def == "landmark_botanical" && !ConstructionView.IsStandingShell(s, Db, c.Chunks));
    }

    [Fact]
    public void CompletedBuilding_IsReplicated_AndRoofedAsRestored()
    {
        using var host = Town(w =>
        {
            var site = Con.Sites(w).Single(e => e.Def == "farmhouse_repair");
            var inv = new Farm.Sim.Stations.Inventory(30);
            inv.Add(Db, "wood", 20); inv.Add(Db, "stone", 10);
            Assert.True(Con.Deliver(Db, site, inv).Ok);
            Assert.True(Con.AddWork(w, Db, site, 1000).Completed);
        });
        var c = host.Client;
        var b = Assert.Single(c.Buildings);
        Assert.Equal("farmhouse_repair", b.Def);
        Assert.DoesNotContain(c.Sites, s => s.Def == "farmhouse_repair");
        var roof = Assert.Single(ConstructionView.Roofed(c, Db));
        Assert.False(roof.RunDown);
        Assert.Equal(new Footprint(122, 124, 6, 5), roof.Area);
    }

    [Fact]
    public void Progress_TracksMaterialsAndWork()
    {
        var site = new SiteSnapshot { Def = "farmhouse_repair", Missing = [new() { Item = "wood", N = 5 }, new() { Item = "stone", N = 10 }], ProgressPercent = 25 };
        var (mat, work) = ConstructionView.Progress(site, Db);
        Assert.Equal(0.5f, mat, 3);
        Assert.Equal(0.25f, work, 3);
        site.Missing = [];
        Assert.Equal(1f, ConstructionView.Progress(site, Db).Materials);
    }

    [Fact]
    public void BlueprintProblem_ReportsLockDuplicateOverlapAndRange()
    {
        using (var locked = Town())
        {
            Assert.Contains("Locked", ConstructionView.BlueprintProblem(locked.Client, Db, "workshop_shed", 129, 126));
            Assert.Contains("Already", ConstructionView.BlueprintProblem(locked.Client, Db, "farmhouse_repair", 129, 126));
            Assert.NotNull(ConstructionView.BlueprintProblem(locked.Client, Db, "landmark_market", 129, 126));
        }
        using var host = Town(w => w.Tech.Add("farmhouse_restored"));
        var c = host.Client;
        Assert.Null(ConstructionView.BlueprintProblem(c, Db, "workshop_shed", 129, 126));
        Assert.Equal("Blocked.", ConstructionView.BlueprintProblem(c, Db, "workshop_shed", 126, 126));
        Assert.Equal("Too far away.", ConstructionView.BlueprintProblem(c, Db, "workshop_shed", 140, 126));
    }

    [Fact]
    public void Interaction_PutsBedBeforeTheSiteAroundIt_AndCycles()
    {
        using var host = Town();
        var c = host.Client;
        var targets = Interaction.Reachable(c, Db);
        Assert.Equal([TargetKind.Bed, TargetKind.Site], targets.Select(t => t.Kind));
        var first = Interaction.Next(targets, null);
        Assert.Equal(targets[0], first);
        Assert.Equal(targets[1], Interaction.Next(targets, first));
        Assert.Equal(targets[0], Interaction.Next(targets, targets[1]));
        Assert.Null(Interaction.Next([], first));

        var bed = c.Beds[0];
        Assert.Equal(TargetKind.Bed, Interaction.At(c, Db, bed.X, bed.Y)!.Value.Kind);
        Assert.Equal(TargetKind.Site, Interaction.At(c, Db, bed.X - 3, bed.Y)!.Value.Kind);
        Assert.Null(Interaction.At(c, Db, 100, 100));
    }

    [Fact]
    public void SleepTracker_FollowsAcks_AndWakesWhenTheNightSkipEnds()
    {
        var t = new SleepTracker();
        t.Sent(1, true);
        Assert.True(t.Pending);
        t.OnAck(new CommandAck { ClientSeq = 1, Status = CommandStatus.Rejected });
        Assert.False(t.Sleeping);
        t.Sent(2, true);
        t.OnAck(new CommandAck { ClientSeq = 99, Status = CommandStatus.Ok });
        Assert.False(t.Sleeping);
        t.OnAck(new CommandAck { ClientSeq = 2, Status = CommandStatus.Ok });
        Assert.True(t.Sleeping);
        t.Observe(false);
        Assert.True(t.Sleeping);
        t.Observe(true);
        t.Observe(false);
        Assert.False(t.Sleeping);
    }
}
