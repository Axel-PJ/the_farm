using Farm.Protocol;
using Farm.Protocol.Client;
using Farm.Server;
using Farm.Sim.Content;
using Farm.Sim.Farming;

namespace Farm.Sim.Tests;

/// <summary>Player/terrain collision (ADR-008 §2): the server and the client prediction must agree exactly.</summary>
public sealed class TerrainCollisionTests
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir);
    private const int WallX = 130;

    /// <summary>A server on a world with a water column at x = <see cref="WallX"/>, and one connected predicting client.</summary>
    private sealed class Rig : IDisposable
    {
        private readonly InMemoryNetwork _net;
        private readonly GameServer _server;
        public readonly GameClient Client;
        public readonly MovementPredictor Predictor;

        public Rig(int latency = 0)
        {
            var world = new World();
            for (var y = 112; y < 144; y++) world.SetTile(WallX, y, new Tile { Kind = TerrainKinds.Water });
            _net = new InMemoryNetwork(7) { LatencyTicks = latency };
            var farming = new FarmingSystem(Db);
            var loop = new TickLoop(world);
            loop.AddSystem(farming);
            _server = new GameServer(_net.Server, loop, Db, farming);
            Client = new GameClient(_net.CreateClient(), Db.Hash, "client-secret-number-0001-abcdef", "p");

            var wallChunk = ChunkCoord.FromTile(WallX, 128);
            for (var i = 0; i < 100 && (Client.State != ClientState.Connected || !Client.Chunks.ContainsKey(wallChunk)); i++) Frame();
            Assert.Equal(ClientState.Connected, Client.State);
            Assert.Equal(TerrainKinds.Water, Client.Chunks[wallChunk].Cells[128 % 16 * 16 + WallX % 16].Kind);

            // Same lookup as GameSession.
            Predictor = new MovementPredictor(Client.TickRateHz, passable: (tx, ty) =>
                !Client.Chunks.TryGetValue(ChunkCoord.FromTile(tx, ty), out var chunk)
                || Db.IsWalkable(chunk.Cells[ty % 16 * 16 + tx % 16].Kind));
            Predictor.Reset(Client.X, Client.Y);
        }

        public void Frame()
        {
            _server.Tick1();
            _net.Advance();
            Client.Poll();
        }

        public void Move(int dx, int dy)
        {
            Predictor.Apply(Client.SendMove(dx, dy), dx, dy);
            Frame();
        }

        public void Dispose()
        {
            Client.Dispose();
            _server.Dispose();
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void ServerAndPrediction_AgreeAgainstWaterWall(int latency)
    {
        using var rig = new Rig(latency);
        var reconciles = 0;
        rig.Client.SnapshotReceived += s =>
        {
            var me = s.Players.Single(p => p.Slot == rig.Client.Slot);
            var (x, y) = (rig.Predictor.X, rig.Predictor.Y);
            rig.Predictor.Reconcile(me.X, me.Y, me.LastMoveSeq);
            Assert.Equal((x, y), (rig.Predictor.X, rig.Predictor.Y)); // replay lands where prediction already was
            reconciles++;
        };

        // East into the wall, slide along it both ways, leave, come back diagonally, pause.
        (int Dx, int Dy, int Ticks)[] script =
            [(1, 0, 40), (1, 1, 35), (1, -1, 45), (1, 0, 10), (-1, 1, 13), (1, 1, 31), (0, 0, 5), (1, -1, 27), (0, 1, 7), (1, 1, 23)];
        Assert.True(script.Sum(s => s.Ticks) >= 200);
        var maxX = 0;
        foreach (var (dx, dy, ticks) in script)
            for (var i = 0; i < ticks; i++)
            {
                rig.Move(dx, dy);
                maxX = Math.Max(maxX, rig.Predictor.X);
            }
        for (var i = 0; i < 30; i++) rig.Frame();

        Assert.True(reconciles > 50);
        Assert.Equal(WallX * WorldConstants.SubTile - 1, maxX);
        Assert.Equal(0, rig.Predictor.MaxCorrection);
        Assert.Equal(0, rig.Predictor.PendingCount);
        Assert.Equal((rig.Client.X, rig.Client.Y), (rig.Predictor.X, rig.Predictor.Y));
    }

    [Fact]
    public void PushingEastIntoWater_StopsAtTheTileEdge()
    {
        using var rig = new Rig();
        for (var i = 0; i < 100; i++) rig.Move(1, 0);
        for (var i = 0; i < 10; i++) rig.Frame();

        Assert.Equal(2079, rig.Client.X);
        Assert.Equal(2079, rig.Predictor.X);
    }
}
