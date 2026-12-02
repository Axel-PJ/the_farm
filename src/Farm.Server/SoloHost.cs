using Farm.Protocol;
using Farm.Sim;
using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Logistics;

namespace Farm.Server;

/// <summary>
/// Integrated (solo) mode, ADR-002: the game talks to a real <see cref="GameServer"/> over the in-memory transport —
/// the same code path as multiplayer, minus the socket. The client never touches <see cref="World"/> directly.
/// Drive with <see cref="Pump"/> from the host's frame loop (or <see cref="Step"/> in tests).
/// </summary>
public sealed class SoloHost : IDisposable
{
    public SoloHost(World world, ContentDatabase db, string clientSecret, string displayName, ServerOptions? options = null, int networkSeed = 1)
    {
        Network = new InMemoryNetwork(networkSeed);
        Farming = new FarmingSystem(db);
        Loop = new TickLoop(world);
        Loop.AddSystem(Farming);
        Logistics = new LogisticsEngine(db, Farming);
        Logistics.Install(Loop);
        Server = new GameServer(Network.Server, Loop, db, Farming, options, Logistics);
        Client = new GameClient(Network.CreateClient(), db.Hash, clientSecret, displayName);
    }

    public InMemoryNetwork Network { get; }
    public TickLoop Loop { get; }
    public FarmingSystem Farming { get; }
    public LogisticsEngine Logistics { get; }
    public GameServer Server { get; }
    public GameClient Client { get; }

    /// <summary>Advances wall time: server ticks at the sim rate, the client polls every call.</summary>
    public void Pump(TimeSpan elapsed)
    {
        var ticks = Server.Pump(elapsed);
        for (var i = 0; i < ticks; i++) Network.Advance();
        Client.Poll();
    }

    /// <summary>Exactly one server tick plus one client poll (deterministic stepping for tests/tools).</summary>
    public void Step()
    {
        Server.Tick1();
        Network.Advance();
        Client.Poll();
    }

    public void Dispose()
    {
        Client.Dispose();
        Server.Dispose();
    }
}
