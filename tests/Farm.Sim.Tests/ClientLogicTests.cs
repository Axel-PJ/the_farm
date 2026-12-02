using Farm.Protocol;
using Farm.Protocol.Client;
using Farm.Server;
using Farm.Sim.Content;

namespace Farm.Sim.Tests;

/// <summary>Step 6 client logic (Godot-free): prediction/reconcile under latency, interpolation, day/night, identity.</summary>
public sealed class ClientLogicTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir);

    [Fact]
    public void Prediction_UnderLatency_ReconcilesWithoutVisibleJitter()
    {
        var net = new InMemoryNetwork(3) { LatencyTicks = 3, JitterTicks = 1 };
        var world = new World(Db.Config.DaysPerSeason);
        var farming = new Farm.Sim.Farming.FarmingSystem(Db);
        var loop = new TickLoop(world); loop.AddSystem(farming);
        using var server = new GameServer(net.Server, loop, Db, farming);
        using var client = new GameClient(net.CreateClient(), Db.Hash, "client-secret-number-0001-abcdef", "p");
        void Frame() { server.Tick1(); net.Advance(); client.Poll(); }
        for (var i = 0; i < 20 && client.State != ClientState.Connected; i++) Frame();
        Assert.Equal(ClientState.Connected, client.State);

        var pred = new MovementPredictor(client.TickRateHz);
        pred.Reset(client.X, client.Y);
        client.SnapshotReceived += s =>
        {
            var me = s.Players.First(p => p.Slot == client.Slot);
            pred.Reconcile(me.X, me.Y, me.LastMoveSeq);
        };

        double lastRx = pred.RenderX, maxStep = 0;
        for (var t = 0; t < 200; t++)
        {
            var dx = t < 120 ? 1 : 0; var dy = t is >= 40 and < 80 ? 1 : 0; // run east, with a diagonal stretch, then stop
            var seq = client.SendMove(dx, dy);
            pred.Apply(seq, dx, dy);
            Frame();
            pred.Decay(1.0 / client.TickRateHz);
            maxStep = Math.Max(maxStep, Math.Abs(pred.RenderX - lastRx));
            lastRx = pred.RenderX;
        }
        // Per-frame visual step never exceeds the walking step (4 units) by more than a small smoothing margin.
        Assert.InRange(maxStep, 0, 6);
        for (var i = 0; i < 30; i++) Frame();
        // Settled: prediction equals the authoritative position.
        Assert.Equal(client.X, pred.X);
        Assert.Equal(client.Y, pred.Y);
        Assert.Equal(0, pred.PendingCount);
    }

    [Fact]
    public void Reconcile_ReplaysPendingInputs()
    {
        var p = new MovementPredictor(20);
        p.Reset(1000, 1000);
        for (uint s = 1; s <= 10; s++) p.Apply(s, 1, 0); // +4 units each
        Assert.Equal(1040, p.X);
        p.Reconcile(1016, 1000, 4); // server has applied 4 inputs
        Assert.Equal(1040, p.X);
        Assert.Equal(6, p.PendingCount);
    }

    [Fact]
    public void Reconcile_LargeError_Snaps()
    {
        var p = new MovementPredictor(20);
        p.Reset(1000, 1000);
        p.Reconcile(3000, 1000, 0);
        Assert.Equal(3000, p.RenderX);
    }

    [Fact]
    public void Interpolator_BlendsBetweenSnapshots_AndHoldsWhenStarved()
    {
        var i = new EntityInterpolator<int> { DelayTicks = 2 };
        i.Add(1, 10, 0, 0); i.Add(1, 12, 20, 40); i.Add(1, 11, 999, 999); // out-of-order ignored
        var (x, y) = i.Sample(1, 13)!.Value; // render at tick 11 → halfway
        Assert.Equal(10, x, 6); Assert.Equal(20, y, 6);
        var held = i.Sample(1, 100)!.Value;
        Assert.Equal(20, held.X);
        Assert.Null(i.Sample(2, 5));
    }

    [Fact]
    public void DayNight_FollowsWorldClockBands()
    {
        Assert.Equal(1f, DayNight.Daylight(12_000));
        Assert.Equal(0f, DayNight.Daylight(23_000));
        Assert.Equal(0f, DayNight.Daylight(3_000));
        Assert.Equal(0f, DayNight.Daylight(6_000 - 1)); // just before 06:00
        Assert.InRange(DayNight.Daylight(6_500), 0.4f, 0.6f); // dawn blend
        Assert.InRange(DayNight.Daylight(19_500), 0.4f, 0.6f); // dusk blend
        Assert.True(DayNight.Ambient(12_000).B > DayNight.Ambient(0).B * 1.0f - 1e-6f);
        Assert.True(DayNight.Ambient(12_000).R > DayNight.Ambient(0).R);
    }

    [Fact]
    public void ClientIdentity_IsGeneratedOnceAndPersisted()
    {
        var dir = TestPaths.NewTempDir();
        try
        {
            var a = ClientIdentity.LoadOrCreate(dir);
            Assert.Equal(64, a.Length);
            Assert.Equal(a, ClientIdentity.LoadOrCreate(dir));
            Assert.NotEqual(a, ClientIdentity.LoadOrCreate(TestPaths.NewTempDir()));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
