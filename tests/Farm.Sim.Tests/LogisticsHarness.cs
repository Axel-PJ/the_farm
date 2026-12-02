using System.Text;
using Farm.Sim;
using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Logistics;
using Farm.Sim.Stations;

namespace Farm.Sim.Tests;

/// <summary>Small test town: a world, tick loop and logistics engine over the real M1 content.</summary>
internal sealed class Town_
{
    public static readonly ContentDatabase Db = ContentLoader.LoadDirectory(TestPaths.ContentDir);

    public World World { get; }
    public TickLoop Loop { get; }
    public FarmingSystem Farming { get; }
    public LogisticsEngine Engine { get; }

    public Town_(int startTickOfDay = WorldClock.DayBandStartTick) : this(NewWorld(startTickOfDay)) { }

    private static World NewWorld(int startTickOfDay)
    {
        var w = new World();
        w.Clock.Restore(1, startTickOfDay, 0);
        return w;
    }

    public Town_(World world)
    {
        World = world;
        Loop = new TickLoop(World);
        Farming = new FarmingSystem(Db);
        Loop.AddSystem(Farming);
        Engine = new LogisticsEngine(Db, Farming);
        Engine.Install(Loop);
    }

    public Entity Station(string def, int x, int y) => Workstations.Place(World, Db, def, x, y) ?? throw new InvalidOperationException($"cannot place {def}");
    public Entity Stock(int x, int y, int w = 3, int h = 3, StockpileFilter? filter = null, int priority = 2) =>
        Stockpiles.Create(World, Db, x, y, w, h, filter, priority) ?? throw new InvalidOperationException("cannot place stockpile");
    public Entity Habitat(string def, int x, int y) => Habitats.Place(World, Db, def, x, y) ?? throw new InvalidOperationException($"cannot place {def}");
    public Entity Worker(string species, int x, int y) => Workers.Spawn(World, Db, species, x, y);

    public int Store(string item, int n) => Logistics.Town.Store(World, Db, item, n);
    public int Count(string item) => Logistics.Town.Count(World, item);

    public void Run(int ticks)
    {
        for (var i = 0; i < ticks; i++)
        {
            Loop.Step();
            var bad = Engine.CheckInvariants(World);
            if (bad.Count > 0) throw new InvalidOperationException($"tick {World.Clock.TickCount}: {string.Join("; ", bad)}");
        }
    }

    /// <summary>Runs until <paramref name="done"/> or <paramref name="maxTicks"/>; returns ticks used (or -1 on timeout).</summary>
    public int RunUntil(Func<bool> done, int maxTicks)
    {
        for (var i = 0; i < maxTicks; i++)
        {
            if (done()) return i;
            Run(1);
        }
        return done() ? maxTicks : -1;
    }

    public WorkerState State(Entity w) => Workers.GetState(w);

    /// <summary>Stable text digest of everything the sim holds (determinism checks).</summary>
    public string Fingerprint()
    {
        var sb = new StringBuilder();
        sb.Append(World.Clock.Day).Append('/').Append(World.Clock.TickOfDay).Append('/').Append(World.Treasury).Append('\n');
        foreach (var e in World.Entities)
            sb.Append(e.Id).Append(' ').Append(e.Kind).Append(' ').Append(e.Def).Append(' ').Append(e.X).Append(',').Append(e.Y)
              .Append(' ').Append(e.Data?.ToJsonString()).Append('\n');
        foreach (var l in World.Ledger) sb.Append(l.Tick).Append(l.Kind).Append(l.Message).Append('\n');
        return sb.ToString();
    }
}
