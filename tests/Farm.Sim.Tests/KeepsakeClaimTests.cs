using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Farm.Sim.Content;
using Farm.Sim.Logistics;
using Xunit;

namespace Farm.Sim.Tests;

/// <summary>M2.5 C3 (ADR-007 §6): <see cref="Keepsakes.TryClaim"/> picks an item and a stockpile and reserves one unit.</summary>
public sealed class KeepsakeClaimTests
{
    private const string CopperJson = "{\"item\":\"copper_bar\",\"stat_mods\":{\"move_speed\":1.1}}";
    private const string MaterialJson = "{\"tag\":\"material\",\"stat_mods\":{\"move_speed\":1.1}}";

    /// <summary>Real content, with <paramref name="species"/> given the keepsake <paramref name="keepsakeJson"/> in memory only.</summary>
    private static ContentDatabase Load(string species, string keepsakeJson)
    {
        var src = ContentLoader.KnownFiles.Where(f => File.Exists(Path.Combine(TestPaths.ContentDir, f)))
            .ToDictionary(f => f, f => File.ReadAllText(Path.Combine(TestPaths.ContentDir, f)));
        var all = JsonNode.Parse(src[ContentLoader.SpeciesFile])!.AsArray();
        all.Single(s => (string)s!["id"]! == species)!["keepsake"] = JsonNode.Parse(keepsakeJson);
        src[ContentLoader.SpeciesFile] = all.ToJsonString();
        return ContentLoader.Load(src);
    }

    private static Entity Zone(World world, ContentDatabase db, int x, int y) =>
        Stockpiles.Create(world, db, x, y, 3, 3) ?? throw new InvalidOperationException("cannot place stockpile");

    private static void Put(Entity zone, ContentDatabase db, string item, int n)
    {
        var st = Stockpiles.GetState(zone);
        Assert.Equal(n, st.Items.Add(db, item, n));
        Stockpiles.SetState(zone, st);
    }

    [Fact]
    public void Treant_claims_one_copper_bar_from_the_stockpile_in_reach()
    {
        var db = Load("treant", CopperJson);
        var world = new World();
        var zone = Zone(world, db, 10, 5);
        Put(zone, db, "copper_bar", 2);
        var treant = Workers.Spawn(world, db, "treant", 5, 5);
        var res = new Reservations();
        var snap = new Snapshot(world, db, res);

        var job = Keepsakes.TryClaim(snap, snap.Crew.Single());

        Assert.NotNull(job);
        Assert.Equal(JobKind.TakeKeepsake, job.Kind);
        Assert.Equal($"keepsake:{treant.Id}", job.Key);
        Assert.Equal("", job.WorkType);
        var stop = Assert.Single(job.Stops);
        Assert.Equal(StopAction.TakeKeepsake, stop.Action);
        Assert.Equal(zone.Id, stop.Entity);
        Assert.Equal("copper_bar", stop.Item);
        Assert.Equal(1, stop.N);
        Assert.Equal(1, res.Get(Keys.Src(zone.Id, "copper_bar")));
    }

    [Fact]
    public void Species_without_keepsake_claims_nothing()
    {
        var db = ContentLoader.LoadDirectory(TestPaths.ContentDir);
        var world = new World();
        Put(Zone(world, db, 10, 5), db, "copper_bar", 2);
        Workers.Spawn(world, db, "treant", 5, 5);
        var res = new Reservations();
        var snap = new Snapshot(world, db, res);

        Assert.Null(Keepsakes.TryClaim(snap, snap.Crew.Single()));
        Assert.Equal(0, res.Count);
    }

    [Fact]
    public void A_single_unit_is_never_taken()
    {
        var db = Load("treant", CopperJson);
        var world = new World();
        var zone = Zone(world, db, 10, 5);
        Put(zone, db, "copper_bar", 1);
        Workers.Spawn(world, db, "treant", 5, 5);
        var res = new Reservations();
        var snap = new Snapshot(world, db, res);

        Assert.Null(Keepsakes.TryClaim(snap, snap.Crew.Single()));
        Assert.Equal(0, res.Count);
    }

    [Fact]
    public void Two_treants_share_three_units_but_not_two()
    {
        var db = Load("treant", CopperJson);
        var world = new World();
        var zone = Zone(world, db, 10, 5);
        Put(zone, db, "copper_bar", 3);
        Workers.Spawn(world, db, "treant", 5, 5);
        Workers.Spawn(world, db, "treant", 5, 6);
        var res = new Reservations();
        var snap = new Snapshot(world, db, res);

        Assert.NotNull(Keepsakes.TryClaim(snap, snap.Crew[0]));
        Assert.NotNull(Keepsakes.TryClaim(snap, snap.Crew[1]));
        Assert.Equal(2, res.Get(Keys.Src(zone.Id, "copper_bar")));
    }

    [Fact]
    public void With_two_units_the_second_treant_gets_nothing()
    {
        var db = Load("treant", CopperJson);
        var world = new World();
        var zone = Zone(world, db, 10, 5);
        Put(zone, db, "copper_bar", 2);
        Workers.Spawn(world, db, "treant", 5, 5);
        Workers.Spawn(world, db, "treant", 5, 6);
        var res = new Reservations();
        var snap = new Snapshot(world, db, res);

        Assert.NotNull(Keepsakes.TryClaim(snap, snap.Crew[0]));
        Assert.Null(Keepsakes.TryClaim(snap, snap.Crew[1]));
        Assert.Equal(1, res.Get(Keys.Src(zone.Id, "copper_bar")));
    }

    [Fact]
    public void The_nearest_stockpile_is_chosen()
    {
        var db = Load("treant", CopperJson);
        var world = new World();
        var far = Zone(world, db, 20, 5);
        var near = Zone(world, db, 5, 8);
        Put(far, db, "copper_bar", 2);
        Put(near, db, "copper_bar", 2);
        Workers.Spawn(world, db, "treant", 5, 5);
        var snap = new Snapshot(world, db, new Reservations());

        var stop = Assert.Single(Keepsakes.TryClaim(snap, snap.Crew.Single())!.Stops);
        Assert.Equal(near.Id, stop.Entity);
    }

    [Fact]
    public void At_equal_distance_the_stockpile_created_first_is_chosen()
    {
        var db = Load("treant", CopperJson);
        var world = new World();
        var first = Zone(world, db, 10, 5); // Manhattan 5 from (5, 5)
        var second = Zone(world, db, 0, 5); // Manhattan 5 from (5, 5)
        Put(first, db, "copper_bar", 2);
        Put(second, db, "copper_bar", 2);
        Workers.Spawn(world, db, "treant", 5, 5);
        var snap = new Snapshot(world, db, new Reservations());

        var stop = Assert.Single(Keepsakes.TryClaim(snap, snap.Crew.Single())!.Stops);
        Assert.Equal(first.Id, stop.Entity);
    }

    [Fact]
    public void Material_tag_picks_copper_bar_when_wood_and_stone_are_also_stored()
    {
        var db = Load("treant", MaterialJson);
        var world = new World();
        var zone = Zone(world, db, 10, 5);
        Put(zone, db, "wood", 2);
        Put(zone, db, "stone", 2);
        Put(zone, db, "copper_bar", 2);
        Workers.Spawn(world, db, "treant", 5, 5);
        var snap = new Snapshot(world, db, new Reservations());

        var stop = Assert.Single(Keepsakes.TryClaim(snap, snap.Crew.Single())!.Stops);
        Assert.Equal("copper_bar", stop.Item);
    }

    [Fact]
    public void A_nearer_stockpile_holding_only_wood_beats_a_farther_one_holding_copper_bar()
    {
        var db = Load("treant", MaterialJson);
        var world = new World();
        var near = Zone(world, db, 5, 8);
        var far = Zone(world, db, 20, 5);
        Put(near, db, "wood", 2);
        Put(far, db, "copper_bar", 2);
        Workers.Spawn(world, db, "treant", 5, 5);
        var snap = new Snapshot(world, db, new Reservations());

        var stop = Assert.Single(Keepsakes.TryClaim(snap, snap.Crew.Single())!.Stops);
        Assert.Equal(near.Id, stop.Entity);
        Assert.Equal("wood", stop.Item);
    }

    [Fact]
    public void Indoor_stockpile_is_ignored_for_a_treant()
    {
        var db = Load("treant", CopperJson);
        var world = new World();
        var indoor = Zone(world, db, 10, 5);
        world.SetTile(10, 5, world.GetTile(10, 5).WithIndoor(true));
        var outdoor = Zone(world, db, 5, 12); // farther, but outdoor
        Put(indoor, db, "copper_bar", 2);
        Put(outdoor, db, "copper_bar", 2);
        Workers.Spawn(world, db, "treant", 5, 5);
        var snap = new Snapshot(world, db, new Reservations());

        var stop = Assert.Single(Keepsakes.TryClaim(snap, snap.Crew.Single())!.Stops);
        Assert.Equal(outdoor.Id, stop.Entity);
    }

    [Fact]
    public void Only_an_indoor_stockpile_yields_nothing_for_a_treant()
    {
        var db = Load("treant", CopperJson);
        var world = new World();
        var indoor = Zone(world, db, 10, 5);
        world.SetTile(10, 5, world.GetTile(10, 5).WithIndoor(true));
        Put(indoor, db, "copper_bar", 2);
        Workers.Spawn(world, db, "treant", 5, 5);
        var res = new Reservations();
        var snap = new Snapshot(world, db, res);

        Assert.Null(Keepsakes.TryClaim(snap, snap.Crew.Single()));
        Assert.Equal(0, res.Count);
    }
}
