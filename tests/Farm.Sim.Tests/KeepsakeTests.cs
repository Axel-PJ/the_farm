using System.Text;
using System.Text.Json.Nodes;
using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Logistics;
using Farm.Sim.Save;
using Farm.Sim.Stations;
using Farm.Sim.Time;
using Xunit;
using Con = Farm.Sim.Construction.Construction;

namespace Farm.Sim.Tests;

/// <summary>M2.5 C5 (ADR-007 §3, §5, §6): the keepsake job in the running engine. Invariants are checked after every tick.</summary>
public sealed class KeepsakeTests : IDisposable
{
    private const int Scan = LogisticsEngine.KeepsakeScanTicks;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "farm-keepsake-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    /// <summary>A town over the real content, with one species given a keepsake in memory only.</summary>
    private sealed class Rig
    {
        public ContentDatabase Db { get; }
        public World World { get; }
        public TickLoop Loop { get; }
        public LogisticsEngine Engine { get; }

        public Rig(string species, string item, int startTickOfDay = WorldClock.DayBandStartTick)
            : this(Load(species, item), NewWorld(startTickOfDay)) { }

        public Rig(ContentDatabase db, World world)
        {
            Db = db;
            World = world;
            Loop = new TickLoop(world);
            var farming = new FarmingSystem(db);
            Loop.AddSystem(farming);
            Engine = new LogisticsEngine(db, farming);
            Engine.Install(Loop);
        }

        private static World NewWorld(int startTickOfDay)
        {
            var w = new World();
            w.Clock.Restore(1, startTickOfDay, 0);
            return w;
        }

        private static ContentDatabase Load(string species, string item)
        {
            var src = ContentLoader.KnownFiles.Where(f => File.Exists(Path.Combine(TestPaths.ContentDir, f)))
                .ToDictionary(f => f, f => File.ReadAllText(Path.Combine(TestPaths.ContentDir, f)));
            var all = JsonNode.Parse(src[ContentLoader.SpeciesFile])!.AsArray();
            all.Single(s => (string)s!["id"]! == species)!["keepsake"] =
                JsonNode.Parse($"{{\"item\":\"{item}\",\"stat_mods\":{{\"move_speed\":1.1}}}}");
            src[ContentLoader.SpeciesFile] = all.ToJsonString();
            return ContentLoader.Load(src);
        }

        public Entity Worker(string species, int x = 5, int y = 5, string? name = null) => Workers.Spawn(World, Db, species, x, y, name);

        /// <summary>A creature that never accepts work, so that a bill or a site only counts as demand.</summary>
        public Entity Loafer(string species)
        {
            var w = Worker(species);
            foreach (var workType in Db.Species[species].Capabilities.Keys) Workers.SetPriority(w, workType, 0);
            return w;
        }

        public Entity Pile(string item, int n, int x = 10, int y = 5)
        {
            var z = Stockpiles.Create(World, Db, x, y, 3, 3) ?? throw new InvalidOperationException("cannot place stockpile");
            SetStock(z, item, n);
            return z;
        }

        public void SetStock(Entity zone, string item, int n)
        {
            var st = Stockpiles.GetState(zone);
            st.Items.Remove(item, st.Items.Count(item));
            Assert.Equal(n, st.Items.Add(Db, item, n));
            Stockpiles.SetState(zone, st);
        }

        public static WorkerState State(Entity w) => Workers.GetState(w);

        public static void Edit(Entity w, Action<WorkerState> change)
        {
            var s = Workers.GetState(w);
            change(s);
            Workers.SetState(w, s);
        }

        public int Stocked(string item) => Town.Count(World, item);
        public int Held(string item) => Workers.All(World).Count(w => State(w).KeepsakeItem == item);
        public List<LedgerEntry> Entries => World.Ledger.Where(l => l.Kind == LedgerKinds.Keepsake).ToList();

        public void Check() => Assert.Empty(Engine.CheckInvariants(World));

        public void Run(int ticks)
        {
            for (var i = 0; i < ticks; i++)
            {
                Loop.Step();
                Check();
            }
        }

        public void RunUntil(Func<bool> done, int maxTicks = 2000)
        {
            for (var i = 0; i < maxTicks && !done(); i++) Run(1);
            Assert.True(done(), "timed out");
        }

        /// <summary>Runs until <paramref name="worker"/> has set off for its keepsake.</summary>
        public void RunUntilOnItsWay(Entity worker) => RunUntil(() => State(worker).Job?.Kind == JobKind.TakeKeepsake);

        public string Fingerprint()
        {
            var sb = new StringBuilder();
            sb.Append(World.Clock.Day).Append('/').Append(World.Clock.TickOfDay).Append('\n');
            foreach (var e in World.Entities)
                sb.Append(e.Id).Append(' ').Append(e.Def).Append(' ').Append(e.X).Append(',').Append(e.Y)
                  .Append(' ').Append(e.Data?.ToJsonString()).Append('\n');
            foreach (var l in World.Ledger) sb.Append(l.Tick).Append(l.Kind).Append(l.Message).Append('\n');
            return sb.ToString();
        }
    }

    // ------------------------------------------------------------------ the take

    [Theory]
    [InlineData("copper_bar", "Pip helped itself to a copper bar. It looks very pleased.")]
    [InlineData("iron_bar", "Pip helped itself to an iron bar. It looks very pleased.")]
    public void An_idle_creature_takes_one_unit_once_and_writes_the_ledger(string item, string message)
    {
        var r = new Rig("treant", item);
        r.Pile(item, 5);
        var pip = r.Worker("treant", name: "Pip");

        for (var i = 0; i < 6 * Scan; i++)
        {
            r.Run(1);
            Assert.Equal(5, r.Stocked(item) + r.Held(item));
        }

        Assert.Equal(item, Rig.State(pip).KeepsakeItem);
        Assert.Null(Rig.State(pip).Carry);
        Assert.Equal(4, r.Stocked(item));
        var entry = Assert.Single(r.Entries);
        Assert.Equal((message, item, 1.0), (entry.Message, entry.Subject, entry.Amount));
        Assert.Equal(0, r.Engine.Reservations.Count);
    }

    [Fact]
    public void One_unit_in_each_of_two_stockpiles_is_left_alone()
    {
        var r = new Rig("treant", "copper_bar");
        r.Pile("copper_bar", 1);
        r.Pile("copper_bar", 1, 20, 5);
        r.Worker("treant");

        r.Run(5 * Scan);

        Assert.Equal(2, r.Stocked("copper_bar"));
        Assert.Empty(r.Entries);
    }

    [Theory]
    [InlineData(3, 2)]
    [InlineData(2, 1)]
    public void Two_creatures_are_served_only_while_a_unit_remains(int stock, int served)
    {
        var r = new Rig("treant", "copper_bar");
        r.Pile("copper_bar", stock);
        r.Worker("treant", 5, 5);
        r.Worker("treant", 5, 6);

        r.Run(5 * Scan);

        Assert.Equal(served, r.Held("copper_bar"));
        Assert.Equal(1, r.Stocked("copper_bar"));
    }

    // ------------------------------------------------------------------ demand

    [Theory]
    [InlineData("bill", "copper_ore", 6)]
    [InlineData("site", "wood", 20)]
    [InlineData("contract", "flour", 5)]
    [InlineData("favor", "copper_bar", 5)]
    public void Demand_is_protected_plus_one_spare_unit(string source, string item, int demand)
    {
        foreach (var (stock, taken) in new[] { (demand + 1, 0), (demand + 2, 1) })
        {
            var r = new Rig("treant", item);
            switch (source)
            {
                case "bill":
                    var smelter = Workstations.Place(r.World, r.Db, "smelter", 30, 30)!;
                    Assert.NotNull(Bills.Add(r.World, r.Db, smelter, "smelt_copper_bar", BillModes.DoN, 5));
                    break;
                case "site":
                    Assert.True(Con.Place(r.World, r.Db, "farmhouse_repair", 40, 40).Ok);
                    break;
                case "favor":
                    r.World.Spawn(Con.BuildingKind, "landmark_smithy", 60, 60);
                    r.World.Contracts.Completed.Add("favor_blacksmith_1");
                    break;
            }
            r.Pile(item, stock);
            r.Loafer("treant");

            r.Run(5 * Scan);

            Assert.Equal(taken, r.Held(item));
            Assert.Equal(stock - taken, r.Stocked(item));
        }
    }

    [Fact]
    public void A_paused_bill_protects_nothing()
    {
        var r = new Rig("treant", "copper_ore");
        var smelter = Workstations.Place(r.World, r.Db, "smelter", 30, 30)!;
        var bill = Bills.Add(r.World, r.Db, smelter, "smelt_copper_bar", BillModes.DoN, 5)!;
        Bills.SetPaused(smelter, bill.Id, true);
        r.Pile("copper_ore", 2);
        r.Loafer("treant");

        r.Run(5 * Scan);

        Assert.Equal(1, r.Held("copper_ore"));
    }

    // ------------------------------------------------------------------ priority and blockers

    [Fact]
    public void Available_work_comes_first()
    {
        var r = new Rig("treant", "copper_bar");
        r.Pile("copper_bar", 3);
        var mill = Workstations.Place(r.World, r.Db, "mill", 14, 10)!;
        var ms = Workstations.GetState(mill);
        Assert.Equal(40, ms.Output.Add(r.Db, "wood", 40));
        Workstations.SetState(mill, ms);
        r.Run(Scan - 1);
        var treant = r.Worker("treant"); // first assignment falls on a keepsake scan tick

        r.Run(1);
        Assert.Equal(JobKind.Haul, Rig.State(treant).Job?.Kind);
        while (Workstations.GetState(mill).Output.Total > 0)
        {
            Assert.NotEqual(JobKind.TakeKeepsake, Rig.State(treant).Job?.Kind);
            r.Run(1);
        }
        r.RunUntil(() => r.Held("copper_bar") == 1);
    }

    [Fact]
    public void A_napping_creature_waits()
    {
        var r = new Rig("treant", "copper_bar");
        r.Pile("copper_bar", 3);
        var treant = r.Worker("treant");
        Rig.Edit(treant, s => s.Need.Food = 0); // nothing to eat

        r.Run(5 * Scan);
        Assert.True(Rig.State(treant).Napping);
        Assert.Empty(r.Entries);

        Rig.Edit(treant, s => s.Need.Food = 1);
        r.RunUntil(() => r.Held("copper_bar") == 1);
    }

    [Theory]
    [InlineData(false)] // off shift, no home: idle
    [InlineData(true)]  // off shift, at home: resting
    public void An_off_shift_creature_waits(bool housed)
    {
        var r = new Rig("treant", "copper_bar", WorldClock.NightBandStartTick);
        r.Pile("copper_bar", 3);
        var treant = r.Worker("treant");
        if (housed)
        {
            var home = Habitats.Place(r.World, r.Db, "loam_patch", 5, 8)!;
            var hs = Habitats.GetState(home);
            hs.Occupant = treant.Id;
            Habitats.SetState(home, hs);
            Rig.Edit(treant, s => s.Home = home.Id);
        }

        r.Run(5 * Scan);

        Assert.Equal(housed ? Activities.Resting : Activities.Idle, Rig.State(treant).Activity);
        Assert.Empty(r.Entries);
    }

    [Fact]
    public void An_unpowered_construct_waits()
    {
        var r = new Rig("cobble_golem", "copper_bar");
        r.Pile("copper_bar", 3);
        var golem = r.Worker("cobble_golem");
        Rig.Edit(golem, s => s.Fuel = 0);

        r.Run(5 * Scan);
        Assert.Equal(Activities.IdleUnpowered, Rig.State(golem).Activity);
        Assert.Empty(r.Entries);

        Rig.Edit(golem, s => { s.Fuel = 8; s.Activity = Activities.Idle; });
        r.RunUntil(() => r.Held("copper_bar") == 1);
    }

    [Fact]
    public void An_arriving_creature_waits()
    {
        var r = new Rig("treant", "copper_bar");
        r.Pile("copper_bar", 3);
        var treant = r.Worker("treant");
        Rig.Edit(treant, s => s.Activity = Activities.Arriving);

        r.Run(5 * Scan);

        Assert.Empty(r.Entries);
    }

    // ------------------------------------------------------------------ failures on the way

    [Fact]
    public void Units_withdrawn_on_the_way_make_the_take_fail_without_loss()
    {
        var r = new Rig("treant", "copper_bar");
        var zone = r.Pile("copper_bar", 2, 40, 5);
        var treant = r.Worker("treant");
        r.RunUntilOnItsWay(treant);

        r.SetStock(zone, "copper_bar", 1); // a player withdraws one
        r.RunUntil(() => Rig.State(treant).Job is null);

        Assert.Null(Rig.State(treant).KeepsakeItem);
        Assert.Equal(1, r.Stocked("copper_bar"));
        Assert.Equal(0, r.Engine.Reservations.Count);
        Assert.Empty(r.Entries);
    }

    [Fact]
    public void A_bill_added_on_the_way_makes_the_take_fail_without_loss()
    {
        var r = new Rig("treant", "copper_ore");
        r.Pile("copper_ore", 3, 40, 5);
        var treant = r.Loafer("treant");
        r.RunUntilOnItsWay(treant);

        var smelter = Workstations.Place(r.World, r.Db, "smelter", 30, 30)!;
        Assert.NotNull(Bills.Add(r.World, r.Db, smelter, "smelt_copper_bar", BillModes.Forever));
        r.RunUntil(() => Rig.State(treant).Job is null);

        Assert.Null(Rig.State(treant).KeepsakeItem);
        Assert.Equal(3, r.Stocked("copper_ore"));
        Assert.Equal(0, r.Engine.Reservations.Count);
        Assert.Empty(r.Entries);
    }

    [Fact]
    public void An_item_unknown_to_the_content_makes_the_take_fail_without_loss()
    {
        var r = new Rig("treant", "copper_bar");
        var zone = r.Pile("copper_bar", 3, 40, 5);
        var treant = r.Worker("treant");
        r.RunUntilOnItsWay(treant);

        // As after a reload with content that dropped the item: both the stock and the trip name an unknown id.
        var st = Stockpiles.GetState(zone);
        st.Items.Stacks = [new ItemStack("ghost_bar", 3)];
        Stockpiles.SetState(zone, st);
        Rig.Edit(treant, s => s.Job!.Stops[0].Item = "ghost_bar");
        r.RunUntil(() => Rig.State(treant).Job is null);

        Assert.Null(Rig.State(treant).KeepsakeItem);
        Assert.Equal(3, r.Stocked("ghost_bar"));
        Assert.Equal(0, r.Engine.Reservations.Count);
        Assert.Empty(r.Entries);
    }

    [Fact]
    public void An_unreachable_stockpile_fails_then_waits_for_the_cooldown()
    {
        var r = new Rig("treant", "copper_bar");
        r.Pile("copper_bar", 3, 30, 30);
        var walls = new List<Entity>();
        for (var y = 28; y <= 34; y++)
            for (var x = 28; x <= 34; x++)
                if (x is 28 or 34 || y is 28 or 34) walls.Add(r.World.Spawn(Landmarks.EntityKind, "wall", x, y));
        var treant = r.Worker("treant");

        r.Run(Scan); // first scan: claimed, no path, released in the same tick
        Assert.Null(Rig.State(treant).Job);
        Assert.Equal((5, 5), (treant.X, treant.Y));
        Assert.Equal(0, r.Engine.Reservations.Count);
        Assert.Equal(3, r.Stocked("copper_bar"));

        // The way is now clear, but the offer stays ignored until the cooldown (from tick 100) is over.
        foreach (var wall in walls) r.World.RemoveEntity(wall.Id);
        while (r.World.Clock.TickCount < Scan + LogisticsEngine.FailCooldownTicks - 1)
        {
            r.Run(1);
            Assert.Null(Rig.State(treant).Job);
        }
        r.Run(1);
        Assert.Equal(JobKind.TakeKeepsake, Rig.State(treant).Job?.Kind);
        r.RunUntil(() => r.Held("copper_bar") == 1);
    }

    // ------------------------------------------------------------------ persistence

    [Fact]
    public void Saving_and_reloading_on_the_way_takes_exactly_one_unit()
    {
        var r = new Rig("treant", "copper_bar");
        r.Pile("copper_bar", 3, 40, 5);
        var treant = r.Worker("treant");
        r.RunUntilOnItsWay(treant);

        var path = Path.Combine(_dir, "save");
        new SaveStore(path).Save(r.World, r.Db.Hash);
        var back = new Rig(r.Db, new SaveStore(path).Load().World);
        back.Run(6 * Scan);

        Assert.Equal(1, back.Held("copper_bar"));
        Assert.Equal(2, back.Stocked("copper_bar"));
        Assert.Single(back.Entries);
        Assert.Equal(0, back.Engine.Reservations.Count);
    }

    [Fact]
    public void Evolution_keeps_the_keepsake()
    {
        var r = new Rig("treant", "copper_bar");
        r.Pile("copper_bar", 3);
        var treant = r.Worker("treant");
        r.RunUntil(() => r.Held("copper_bar") == 1);

        var shrine = Landmarks.EnsureGroveShrine(r.World);
        var player = r.World.Spawn("player", null, shrine.X, shrine.Y + 1);
        treant.X = shrine.X + 1;
        treant.Y = shrine.Y;
        Rig.Edit(treant, s => s.EligibleStage = "sapling");
        var bag = new Inventory();
        bag.Add(r.Db, "rich_mulch", 1);
        EvolveResult? result = null;
        r.Loop.Enqueue(new EvolveCommand(r.Db, player.Id, treant.Id, shrine.Id, bag, OnResult: x => result = x));
        r.Run(2 * Scan);

        Assert.Equal(EvolveStatus.Ok, result!.Value.Status);
        Assert.Equal("copper_bar", Rig.State(treant).KeepsakeItem);
        Assert.Single(r.Entries);
    }

    [Fact]
    public void Swapping_a_part_and_interrupting_a_job_keep_the_keepsake()
    {
        var r = new Rig("cobble_golem", "copper_bar");
        r.Pile("copper_bar", 3);
        var golem = r.Worker("cobble_golem");
        r.RunUntil(() => r.Held("copper_bar") == 1);

        var shrine = Landmarks.EnsureGroveShrine(r.World);
        var player = r.World.Spawn("player", null, shrine.X, shrine.Y + 1);
        golem.X = shrine.X + 1;
        golem.Y = shrine.Y;
        var bag = new Inventory();
        bag.Add(r.Db, "moss_treads", 1);
        FitPartResult? result = null;
        r.Loop.Enqueue(new FitPartCommand(r.Db, player.Id, golem.Id, shrine.Id, "moss_treads", 0, bag, x => result = x));
        r.Run(1);
        Assert.True(result!.Value.Ok);
        Assert.Equal("copper_bar", Rig.State(golem).KeepsakeItem);

        var mill = Workstations.Place(r.World, r.Db, "mill", 14, 10)!;
        var ms = Workstations.GetState(mill);
        ms.Output.Add(r.Db, "wood", 10);
        Workstations.SetState(mill, ms);
        r.RunUntil(() => Rig.State(golem).Carry is not null);
        Rig.Edit(golem, s => s.Fuel = 0.0001); // runs dry mid-haul: the job fails and the load is dropped
        r.Run(1);

        Assert.Null(Rig.State(golem).Job);
        Assert.Null(Rig.State(golem).Carry);
        Assert.Equal("copper_bar", Rig.State(golem).KeepsakeItem);
        Assert.Equal(2, r.Stocked("copper_bar"));
    }

    // ------------------------------------------------------------------ determinism

    private static Rig Crowd()
    {
        var r = new Rig("treant", "copper_bar");
        r.Pile("copper_bar", 2, 40, 5);
        r.Pile("copper_bar", 1, 10, 20);
        r.Worker("treant", 5, 5);
        r.Worker("treant", 30, 8);
        return r;
    }

    [Fact]
    public void Two_live_runs_are_identical()
    {
        var a = Crowd();
        var b = Crowd();

        a.Run(10 * Scan);
        b.Run(10 * Scan);

        Assert.Single(a.Entries);
        Assert.Equal(a.Fingerprint(), b.Fingerprint());
    }

    [Fact]
    public void Live_and_fast_forward_give_the_same_creature_item_and_stock()
    {
        var live = Crowd();
        var fast = Crowd();

        live.Run(10 * Scan);
        var ff = new FastForward(fast.Loop);
        ff.Start(10 * Scan, TimeFlags.All);
        ff.RunToEnd();
        fast.Check();

        static List<(ulong, string?)> Holders(Rig r) =>
            Workers.All(r.World).Select(w => (w.Id.Value, Rig.State(w).KeepsakeItem)).ToList();
        static List<int> Piles(Rig r) =>
            Stockpiles.All(r.World).Select(z => Stockpiles.GetState(z).Items.Count("copper_bar")).ToList();
        Assert.Single(live.Entries);
        Assert.Equal(Holders(live), Holders(fast));
        Assert.Equal(Piles(live), Piles(fast));
        Assert.Equal(live.Entries[0].Message, Assert.Single(fast.Entries).Message);
    }
}
