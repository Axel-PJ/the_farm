using Farm.Protocol;
using Farm.Sim.Content;

namespace Farm.Server;

/// <summary>
/// Host-from-save (ADR-002): the integrated server of a normal game plus an ENet listener, so friends can join by direct
/// IP/LAN while the host plays through the in-memory transport — the same code path as solo and dedicated.
/// Godot-free; the client drives <see cref="Pump"/> from its frame loop.
/// </summary>
public sealed class LanHost : IDisposable
{
    private readonly InMemoryNetwork _network = new(1);

    public LanHost(ContentDatabase db, ServerConfig config, string clientSecret, string displayName, ServerOptions? baseOptions = null, Action<string>? log = null)
    {
        var enet = new EnetServerTransport(checked((ushort)config.Port), config.MaxPlayers, config.Bind);
        Host = new ServerHost(db, config, new CompositeServerTransport(_network.Server, enet), baseOptions, log);
        Client = new GameClient(_network.CreateClient(), db.Hash, clientSecret, displayName, config.Password); // the host's own client satisfies the password too
    }

    public ServerHost Host { get; }
    public GameClient Client { get; }
    public GameServer Server => Host.Server;
    public int Port => Host.Config.Port;

    /// <summary>Advances wall time: server ticks at the sim rate (plus autosave), the local client polls every call.</summary>
    public void Pump(TimeSpan elapsed)
    {
        var ticks = Host.Pump(elapsed);
        for (var i = 0; i < ticks; i++) _network.Advance();
        Client.Poll();
    }

    /// <summary>Exactly one server tick plus one local client poll (deterministic stepping for tests/tools).</summary>
    public void Step()
    {
        Server.Tick1();
        _network.Advance();
        Client.Poll();
    }

    public void Dispose()
    {
        Client.Dispose();
        Host.Dispose(); // final save, then the listener closes
    }
}
