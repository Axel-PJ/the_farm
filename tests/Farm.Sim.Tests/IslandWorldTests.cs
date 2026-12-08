using System.Text.RegularExpressions;
using Farm.Protocol;
using Farm.Server;
using Farm.Sim.Construction;
using Farm.Sim.Content;
using Farm.Sim.Logistics;
using Farm.Sim.Save;
using Farm.Sim.Tools;
using Farm.Sim.WorldGen;

namespace Farm.Sim.Tests;

/// <summary>M3a-1l: every new game starts on Île 1 (ADR-008 §2), loaded saves are left as they are, v6 saves are refused.</summary>
public sealed class IslandWorldTests : IDisposable
{
    private static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir);
    private const int Spawn = WorldConstants.WorldSizeTiles / 2;
    private readonly string _dir = TestPaths.NewTempDir();
    private string SaveDir => Path.Combine(_dir, "world");

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* best effort */ }
    }

    public static TheoryData<ulong> Seeds => [0UL, 1UL, 42UL, 1234UL, ulong.MaxValue];

    private static List<Tile> Tiles(World w) =>
        Enumerable.Range(0, WorldConstants.WorldSizeTiles * WorldConstants.WorldSizeTiles)
            .Select(i => w.GetTile(i % WorldConstants.WorldSizeTiles, i / WorldConstants.WorldSizeTiles))
            .ToList();

    private static List<(string, string?, int, int)> Entities(World w) =>
        w.Entities.Select(e => (e.Kind, e.Def, e.X, e.Y)).ToList();

    [Fact]
    public void CreateNew_SameSeed_GivesTheSameWorld_AndSurvivesSaveLoad()
    {
        var a = WorldFactory.CreateNew(Db, 42);
        var b = WorldFactory.CreateNew(Db, 42);
        Assert.Equal(Tiles(a), Tiles(b));
        Assert.Equal(Entities(a), Entities(b));
        Assert.Contains(Tiles(a), t => t.Kind == TerrainKinds.Water); // it is the island, not the empty meadow
        Assert.True(ResourceNodes.All(a).Count() > ResourceNodeSeeder.Seed(new World(), Db)); // starter ring + regions

        var store = new SaveStore(SaveDir);
        store.Save(a, Db.Hash);
        var loaded = store.Load(Db.Config.DaysPerSeason).World;
        Assert.Equal(42UL, loaded.Seed);
        Assert.Equal(Tiles(a), Tiles(loaded));
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void CreateNew_PutsNothingOnImpassableTerrain(ulong seed)
    {
        var w = WorldFactory.CreateNew(Db, seed);
        void Walkable(int x, int y, string what) =>
            Assert.True(Db.IsWalkable(w.GetTile(x, y).Kind), $"seed {seed}: {what} at ({x},{y}) is on impassable terrain");

        Walkable(Spawn, Spawn, "spawn");
        var sites = Farm.Sim.Construction.Construction.Sites(w).ToList();
        Assert.NotEmpty(sites);
        foreach (var site in sites)
        {
            var size = Db.Buildings[site.Def!].Footprint;
            for (var y = site.Y; y < site.Y + size[1]; y++)
            for (var x = site.X; x < site.X + size[0]; x++)
                Walkable(x, y, site.Def!);
        }
        Assert.NotEmpty(Beds.All(w));
        foreach (var bed in Beds.All(w)) Walkable(bed.X, bed.Y, "bed");
        foreach (var node in ResourceNodes.All(w)) Walkable(node.X, node.Y, node.Def!);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void CreateNew_SpawnReachesTheMineTheDockAndTheForest_WithinTheDefaultBudget(ulong seed)
    {
        var w = WorldFactory.CreateNew(Db, seed);
        var layout = IslandGenerator.Layout(seed);
        var paths = new Pathfinder();
        paths.Sync(w, Db);

        var goals = new (string Name, int X, int Y)[]
        {
            ("mine entrance", layout.MineX + layout.EntranceOffset + 1, IslandGenerator.MineY + IslandGenerator.MineHeight - 1),
            ("dock", layout.DockX + 1, 250),
            ("forest west of the river", layout.RiverX2 - 3, layout.FordY2 + 1),
        };
        foreach (var (name, x, y) in goals)
        {
            Assert.True(paths.Walkable(x, y), $"seed {seed}: {name} ({x},{y}) is not walkable");
            Assert.True(paths.FindPath(Spawn, Spawn, new GoalRect(x, y, 1, 1)) is not null,
                $"seed {seed}: no path to the {name} ({paths.LastExpansions} expansions)");
        }
    }

    [Fact]
    public void ServerHost_NewWorld_UsesTheConfiguredSeed_AndALoadedSaveIsNeitherRegeneratedNorRepopulated()
    {
        var config = new ServerConfig { SavePath = SaveDir };
        List<Tile> tiles;
        using (var host = new ServerHost(Db, config, new InMemoryNetwork(1).Server, new ServerOptions { WorldSeed = 42 }))
        {
            Assert.Equal(42UL, host.World.Seed);
            tiles = Tiles(WorldFactory.CreateNew(Db, 42));
            Assert.Equal(tiles, Tiles(host.World));
            foreach (var node in ResourceNodes.All(host.World).ToList()) host.World.RemoveEntity(node.Id); // all harvested
        }

        using var again = new ServerHost(Db, config, new InMemoryNetwork(1).Server, new ServerOptions { WorldSeed = 7 });
        Assert.Equal(42UL, again.World.Seed);
        Assert.Equal(tiles, Tiles(again.World));
        Assert.Empty(ResourceNodes.All(again.World));
    }

    private sealed class TrackingTransport : IServerTransport
    {
        public bool Disposed { get; private set; }
        public event Action<PeerId>? PeerConnected { add { } remove { } }
        public event Action<PeerId>? PeerDisconnected { add { } remove { } }
        public event Action<PeerId, byte[], bool>? PacketReceived { add { } remove { } }
        public void Poll(int timeoutMs = 0) { }
        public void Send(PeerId peer, byte[] payload, bool reliable) { }
        public void Disconnect(PeerId peer) { }
        public void Dispose() => Disposed = true;
    }

    [Fact]
    public void ServerHost_RefusesAV6Save_ChangesNoFile_AndReleasesTheTransport()
    {
        new SaveStore(SaveDir, new SaveMigrator(6)).Save(new World(), Db.Hash);
        var before = Snapshot();
        var transport = new TrackingTransport();

        Assert.Throws<SaveException>(() => new ServerHost(Db, new ServerConfig { SavePath = SaveDir }, transport));

        Assert.Equal(before, Snapshot());
        Assert.True(transport.Disposed);
    }

    private List<string> Snapshot() =>
        Directory.GetFileSystemEntries(_dir, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(p => Path.GetRelativePath(_dir, p) + (File.Exists(p) ? ":" + Convert.ToHexString(File.ReadAllBytes(p)) : "/"))
            .ToList();

    [Fact]
    public void Sim_UsesNoSystemRandom()
    {
        var forbidden = new Regex(@"new Random|Random\.Shared|System\.Random");
        var hits = Directory.EnumerateFiles(Path.Combine(TestPaths.RepoRoot, "src", "Farm.Sim"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && forbidden.IsMatch(File.ReadAllText(f)))
            .Select(Path.GetFileName);
        Assert.Empty(hits);
    }
}
