using Farm.Sim.Content;
using Farm.Sim.Logistics;
using Farm.Sim.Stations;

namespace Farm.Sim.Tests;

/// <summary>M2 Step 6 (#39): the atomic FitPartCommand at the Grove Shrine.</summary>
public sealed class FitPartCommandTests
{
    private static readonly ContentDatabase Db = Town_.Db;

    private sealed class Shed
    {
        public Town_ Town { get; } = new();
        public Entity Shrine { get; }
        public Entity Player { get; }
        public Entity Worker { get; }
        public Inventory Pack { get; } = new(8);

        public Shed(string species = "cobble_golem")
        {
            Shrine = Landmarks.EnsureGroveShrine(Town.World);
            Player = Town.World.Spawn("player", null, Shrine.X + 1, Shrine.Y);
            Worker = Town.Worker(species, Shrine.X, Shrine.Y + 2);
        }

        public FitPartResult Fit(string item, int slot, Entity? worker = null, Entity? player = null, Inventory? pack = null)
        {
            FitPartResult? result = null;
            Town.Loop.Enqueue(new FitPartCommand(Db, (player ?? Player).Id, (worker ?? Worker).Id, Shrine.Id, item, slot, pack ?? Pack, r => result = r));
            Town.Loop.Step();
            return result!.Value;
        }

        public WorkerState State => Workers.GetState(Worker);

        public void Edit(Action<WorkerState> f)
        {
            var s = Workers.GetState(Worker);
            f(s);
            Workers.SetState(Worker, s);
        }
    }

    private static void Snapshot(Shed r, out string[] parts, out int brass, out int treads, out int rune)
    {
        parts = (string[])r.State.Parts.Clone();
        brass = r.Pack.Count("brass_core");
        treads = r.Pack.Count("moss_treads");
        rune = r.Pack.Count("rune_tank");
    }

    [Fact]
    public void Fit_IntoEmptySlot_MovesThePartIntoTheConstruct()
    {
        var r = new Shed();
        r.Pack.Add(Db, "brass_core", 1);

        var res = r.Fit("brass_core", 0);

        Assert.Equal(FitPartStatus.Ok, res.Status);
        Assert.True(res.Ok);
        Assert.Null(res.Replaced);
        Assert.Equal(["brass_core", ""], r.State.Parts);
        Assert.Equal(0, r.Pack.Count("brass_core"));
    }

    [Fact]
    public void Fit_IntoOccupiedSlot_SwapsTheOldPartBackToInventory()
    {
        var r = new Shed();
        r.Edit(s => s.Parts = ["brass_core", ""]);
        r.Pack.Add(Db, "moss_treads", 1);

        var res = r.Fit("moss_treads", 0);

        Assert.Equal(FitPartStatus.Ok, res.Status);
        Assert.Equal("brass_core", res.Replaced);
        Assert.Equal(1, r.Pack.Count("brass_core"));
        Assert.Equal(0, r.Pack.Count("moss_treads"));
        Assert.Equal("moss_treads", r.State.Parts[0]);
    }

    [Fact]
    public void Fit_BothSlots_BothModsApply()
    {
        var r = new Shed();
        r.Pack.Add(Db, "brass_core", 1);
        r.Pack.Add(Db, "moss_treads", 1);

        Assert.True(r.Fit("brass_core", 0).Ok);
        Assert.True(r.Fit("moss_treads", 1).Ok);

        Assert.Equal(["brass_core", "moss_treads"], r.State.Parts);
        var stats = WorkerStatsCalc.Compute(Db, r.State.Species, r.State.StageId, r.State.Parts);
        var baseline = WorkerStatsCalc.Compute(Db, r.State.Species, r.State.StageId, ["", ""]);
        Assert.Equal(0.85, stats.WorkSpeed);
        Assert.Equal(2.6, stats.MoveSpeed);
        Assert.NotEqual(baseline.WorkSpeed, stats.WorkSpeed);
        Assert.NotEqual(baseline.MoveSpeed, stats.MoveSpeed);
    }

    [Fact]
    public void Fit_RuneTankThenSwappedOut_ClampsFuelToTheBaseTank()
    {
        var r = new Shed();
        r.Pack.Add(Db, "rune_tank", 1);
        r.Pack.Add(Db, "moss_treads", 1);
        Assert.True(r.Fit("rune_tank", 0).Ok);
        Assert.Equal(12, WorkerStatsCalc.Compute(Db, r.State.Species, r.State.StageId, r.State.Parts).Tank);

        r.Edit(s => s.Fuel = 12);
        var res = r.Fit("moss_treads", 0);

        Assert.True(res.Ok);
        Assert.Equal("rune_tank", res.Replaced);
        Assert.Equal(8, r.State.Fuel);
    }

    [Fact]
    public void Fit_OrganicWorker_IsRejectedAsNotAConstruct()
    {
        var r = new Shed();
        var treant = r.Town.Worker("treant", r.Shrine.X, r.Shrine.Y + 2);
        r.Pack.Add(Db, "brass_core", 1);
        var before = (string[])Workers.GetState(treant).Parts.Clone();

        Assert.Equal(FitPartStatus.NotAConstruct, r.Fit("brass_core", 0, worker: treant).Status);
        Assert.Equal(1, r.Pack.Count("brass_core"));
        Assert.Equal(before, Workers.GetState(treant).Parts);
    }

    [Fact]
    public void Fit_GolemOutOfRange_IsRejectedAndNothingChanges()
    {
        var r = new Shed();
        r.Pack.Add(Db, "brass_core", 1);
        r.Worker.Y = r.Shrine.Y + 4;
        Snapshot(r, out var parts, out var brass, out _, out _);

        Assert.Equal(FitPartStatus.OutOfRange, r.Fit("brass_core", 0).Status);
        Assert.Equal(parts, r.State.Parts);
        Assert.Equal(brass, r.Pack.Count("brass_core"));
    }

    [Fact]
    public void Fit_PlayerOutOfRange_IsRejectedAndNothingChanges()
    {
        var r = new Shed();
        r.Pack.Add(Db, "brass_core", 1);
        r.Player.X = r.Shrine.X + 4;
        Snapshot(r, out var parts, out var brass, out _, out _);

        Assert.Equal(FitPartStatus.OutOfRange, r.Fit("brass_core", 0).Status);
        Assert.Equal(parts, r.State.Parts);
        Assert.Equal(brass, r.Pack.Count("brass_core"));
    }

    [Fact]
    public void Fit_ExactlyAtRange_IsAccepted()
    {
        var r = new Shed();
        r.Pack.Add(Db, "brass_core", 1);
        r.Player.X = r.Shrine.X + 3;
        r.Worker.Y = r.Shrine.Y + 3;

        Assert.Equal(FitPartStatus.Ok, r.Fit("brass_core", 0).Status);
    }

    [Fact]
    public void Fit_NonShrineEntity_IsRejectedAsNotAShrine()
    {
        var r = new Shed();
        r.Pack.Add(Db, "brass_core", 1);
        var bystander = r.Town.World.Spawn("stockpile", null, r.Shrine.X, r.Shrine.Y + 1);
        FitPartResult? res = null;
        r.Town.Loop.Enqueue(new FitPartCommand(Db, r.Player.Id, r.Worker.Id, bystander.Id, "brass_core", 0, r.Pack, x => res = x));
        r.Town.Loop.Step();

        Assert.Equal(FitPartStatus.NotAShrine, res!.Value.Status);
        Assert.Equal(1, r.Pack.Count("brass_core"));
    }

    [Fact]
    public void Fit_NonWorkerEntity_IsRejectedAsNotAWorker()
    {
        var r = new Shed();
        r.Pack.Add(Db, "brass_core", 1);
        var bystander = r.Town.World.Spawn("stockpile", null, r.Shrine.X, r.Shrine.Y + 1);

        Assert.Equal(FitPartStatus.NotAWorker, r.Fit("brass_core", 0, worker: bystander).Status);
        Assert.Equal(1, r.Pack.Count("brass_core"));
    }

    [Fact]
    public void Fit_MissingEntityIds_AreRejected()
    {
        var r = new Shed();
        r.Pack.Add(Db, "brass_core", 1);
        var ghost = new Entity(new EntityId(9999), "player", null, 0, 0);

        Assert.Equal(FitPartStatus.NoPlayer, r.Fit("brass_core", 0, player: ghost).Status);
        Assert.Equal(FitPartStatus.NotAWorker, r.Fit("brass_core", 0, worker: ghost).Status);
        Assert.Equal(1, r.Pack.Count("brass_core"));
    }

    [Fact]
    public void Fit_UnknownPart_IsRejected()
    {
        var r = new Shed();
        r.Pack.Add(Db, "wheat", 1);
        Snapshot(r, out var parts, out _, out _, out _);

        Assert.Equal(FitPartStatus.UnknownPart, r.Fit("wheat", 0).Status);
        Assert.Equal(parts, r.State.Parts);
        Assert.Equal(1, r.Pack.Count("wheat"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(-1)]
    public void Fit_BadSlot_IsRejectedAndNothingChanges(int slot)
    {
        var r = new Shed();
        r.Pack.Add(Db, "brass_core", 1);
        Snapshot(r, out var parts, out _, out _, out _);

        Assert.Equal(FitPartStatus.BadSlot, r.Fit("brass_core", slot).Status);
        Assert.Equal(parts, r.State.Parts);
        Assert.Equal(1, r.Pack.Count("brass_core"));
    }

    [Fact]
    public void Fit_NoPartInInventory_IsMissingPart()
    {
        var r = new Shed();
        r.Edit(s => s.Parts = ["", "moss_treads"]);
        Snapshot(r, out var parts, out _, out _, out _);

        Assert.Equal(FitPartStatus.MissingPart, r.Fit("brass_core", 0).Status);
        Assert.Equal(parts, r.State.Parts);
    }

    [Fact]
    public void Fit_SameItemIntoSameSlot_NeedsASecondCopy()
    {
        var r = new Shed();
        r.Edit(s => s.Parts = ["brass_core", ""]);
        Assert.Equal(FitPartStatus.MissingPart, r.Fit("brass_core", 0).Status);

        r.Pack.Add(Db, "brass_core", 1);
        var res = r.Fit("brass_core", 0);
        Assert.Equal(FitPartStatus.Ok, res.Status);
        Assert.Equal("brass_core", res.Replaced);
        Assert.Equal(["brass_core", ""], r.State.Parts);
        Assert.Equal(1, r.Pack.Count("brass_core"));
    }

    [Fact]
    public void Fit_SamePartInBothSlots_IsAllowed()
    {
        var r = new Shed();
        r.Pack.Add(Db, "brass_core", 2);

        Assert.True(r.Fit("brass_core", 0).Ok);
        Assert.True(r.Fit("brass_core", 1).Ok);
        Assert.Equal(["brass_core", "brass_core"], r.State.Parts);
        Assert.Equal(0, r.Pack.Count("brass_core"));
    }

    [Fact]
    public void Fit_WhenRemovalFreesASlot_SwapSucceedsInAFullInventory()
    {
        var r = new Shed();
        r.Edit(s => s.Parts = ["moss_treads", ""]);
        var pack = new Inventory(1);
        pack.Add(Db, "brass_core", 1);

        var res = r.Fit("brass_core", 0, pack: pack);

        Assert.Equal(FitPartStatus.Ok, res.Status);
        Assert.Equal("moss_treads", res.Replaced);
        Assert.Equal(0, pack.Count("brass_core"));
        Assert.Equal(1, pack.Count("moss_treads"));
    }

    [Fact]
    public void Apply_WithoutCallback_DoesNotThrow()
    {
        var r = new Shed();
        r.Pack.Add(Db, "brass_core", 1);
        r.Town.Loop.Enqueue(new FitPartCommand(Db, r.Player.Id, r.Worker.Id, r.Shrine.Id, "brass_core", 0, r.Pack));
        r.Town.Loop.Step();

        Assert.Equal(["brass_core", ""], r.State.Parts);
    }

    [Fact]
    public void Fit_Success_WritesALedgerEntry()
    {
        var r = new Shed();
        r.Pack.Add(Db, "brass_core", 1);
        var before = r.Town.World.Ledger.Count;

        r.Fit("brass_core", 0);

        Assert.Equal(before + 1, r.Town.World.Ledger.Count);
        Assert.Contains(r.Town.World.Ledger, e => e.Kind == LedgerKinds.Evolved && e.Subject == "brass_core");
    }
}
