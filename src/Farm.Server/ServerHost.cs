using Farm.Protocol;
using Farm.Sim;
using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Logistics;
using Farm.Sim.Save;
using Farm.Sim.WorldGen;

namespace Farm.Server;

/// <summary>
/// The shared host for every networked server: the dedicated console, the client's host-from-save mode and the soak test.
/// Owns the world (loaded from <see cref="ServerConfig.SavePath"/> when a save exists), the tick loop with its systems,
/// the <see cref="GameServer"/>, periodic autosave and the final shutdown save, and the host admin commands.
/// Godot-free. Not thread-safe: drive <see cref="Pump"/> and <see cref="Execute"/> from one thread.
/// </summary>
public sealed class ServerHost : IDisposable
{
    private readonly ContentDatabase _db;
    private readonly IServerTransport _transport;
    private readonly SaveStore? _store;
    private readonly TimeSpan _autosaveEvery;
    private TimeSpan _sinceSave;
    private bool _disposed;

    /// <param name="transport">Owned by the host (disposed with it).</param>
    public ServerHost(ContentDatabase db, ServerConfig config, IServerTransport transport, ServerOptions? baseOptions = null, Action<string>? log = null)
    {
        _db = db;
        _transport = transport;
        Config = config;
        Log = log ?? (_ => { });
        _store = config.SavePath is null ? null : new SaveStore(config.SavePath);
        if (_store is { Exists: true })
        {
            LoadedSave loaded;
            try { loaded = _store.Load(db.Config.DaysPerSeason); }
            catch { transport.Dispose(); throw; } // the host owns the transport: a refused save must not keep the port open
            if (loaded.ContentHash != db.Hash) Log("warning: save was written with different content");
            World = loaded.World;
            Log($"loaded save {config.SavePath}");
        }
        else
        {
            World = WorldFactory.CreateNew(db, baseOptions?.WorldSeed ?? (ulong)Random.Shared.NextInt64());
            Log(_store is null ? "no save_path: world is not persisted" : $"new world at {config.SavePath}");
            Log($"world seed {World.Seed}");
        }

        Farming = new FarmingSystem(db);
        Loop = new TickLoop(World, config.TickRate);
        Loop.AddSystem(Farming);
        Logistics = new LogisticsEngine(db, Farming);
        Logistics.Install(Loop);
        Server = new GameServer(transport, Loop, db, Farming, config.ApplyTo(baseOptions), Logistics) { Log = Log };
        _autosaveEvery = config.AutosaveMinutes > 0 ? TimeSpan.FromMinutes(config.AutosaveMinutes) : TimeSpan.Zero;
    }

    /// <summary>Opens a plain ENet listener on <see cref="ServerConfig.Port"/> (dedicated mode).</summary>
    public static ServerHost Listen(ContentDatabase db, ServerConfig config, ServerOptions? baseOptions = null, Action<string>? log = null) =>
        new(db, config, new EnetServerTransport(checked((ushort)config.Port), config.MaxPlayers, config.Bind), baseOptions, log);

    public ServerConfig Config { get; }
    public World World { get; }
    public TickLoop Loop { get; }
    public FarmingSystem Farming { get; }
    public LogisticsEngine Logistics { get; }
    public GameServer Server { get; }
    public Action<string> Log { get; }
    public bool HasStore => _store is not null;
    public int Autosaves { get; private set; }
    public int FailedSaves { get; private set; }
    /// <summary>Set by the <c>stop</c> admin command; the console loop exits and saves.</summary>
    public bool StopRequested { get; private set; }

    /// <summary>Real-time driver: server ticks for the elapsed wall time, then autosave when due. Returns ticks run.</summary>
    public int Pump(TimeSpan elapsed)
    {
        var ticks = Server.Pump(elapsed);
        AdvanceAutosave(elapsed);
        return ticks;
    }

    /// <summary>Accrues time toward the next autosave (separate from <see cref="Pump"/> so simulated-time drivers can use it).</summary>
    public void AdvanceAutosave(TimeSpan elapsed)
    {
        if (_store is null || _autosaveEvery == TimeSpan.Zero) return;
        _sinceSave += elapsed;
        if (_sinceSave < _autosaveEvery) return;
        _sinceSave = TimeSpan.Zero;
        if (TrySave()) { Autosaves++; Log("autosaved"); }
    }

    /// <summary>Saves now. A failure is logged and counted, never thrown (a full disk must not kill a running server).</summary>
    public bool TrySave()
    {
        if (_store is null) return false;
        try
        {
            Server.PersistAll();
            _store.Save(World, _db.Hash);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            FailedSaves++;
            Log($"SAVE FAILED: {e.Message}");
            return false;
        }
    }

    // ------------------------------------------------------------ host admin commands

    public const string Help =
        "commands: players | candidates | reassign <slot> <idhash|#n> [force] | save | status | stop\n" +
        "  reassign gives a lost slot to a new identity: pass the 64-hex id hash, or #n from 'candidates'\n" +
        "  (identities turned away because the server was full).";

    /// <summary>Runs one admin command line and returns the human-readable reply.</summary>
    public string Execute(string line)
    {
        var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "";
        switch (parts[0].ToLowerInvariant())
        {
            case "help": return Help;
            case "stop": case "quit": case "exit": StopRequested = true; return "stopping...";
            case "save": return TrySave() ? "saved" : (_store is null ? "no save_path configured" : "save failed (see log)");
            case "status":
                return $"tick {Server.Tick} | day {World.Clock.Day} | players {Server.ConnectedPlayers}/{Config.MaxPlayers} | grace {Server.GraceCharacters} | autosaves {Autosaves}";
            case "players":
                var ps = Server.ListPlayers();
                return ps.Count == 0 ? "no players" : string.Join('\n', ps.Select(p =>
                    $"slot {p.Slot}  {p.Name,-24} {(p.Online ? "online" : p.InGrace ? "grace" : "offline"),-7} id {p.IdHash}"));
            case "candidates":
                var cs = Server.Candidates;
                return cs.Count == 0 ? "no candidates (nobody was turned away because the server was full)"
                    : string.Join('\n', cs.Select((c, i) => $"#{i}  {c.Name,-24} id {c.IdHash}"));
            case "reassign":
                if (parts.Length < 3 || !int.TryParse(parts[1], out var slot)) return "usage: reassign <slot> <idhash|#n> [force]";
                var hash = parts[2];
                if (hash.StartsWith('#'))
                {
                    if (!int.TryParse(hash[1..], out var n) || n < 0 || n >= Server.Candidates.Count) return "no such candidate; see 'candidates'";
                    hash = Server.Candidates[n].IdHash;
                }
                var force = parts.Length > 3 && parts[3].Equals("force", StringComparison.OrdinalIgnoreCase);
                return Server.ReassignSlot(slot, hash, force) switch
                {
                    GameServer.ReassignResult.Ok => $"slot {slot} now belongs to identity {hash[..Math.Min(12, hash.Length)]}",
                    GameServer.ReassignResult.NoSuchSlot => $"slot {slot} has no character",
                    GameServer.ReassignResult.InvalidHash => "id hash must be 64 hex characters",
                    GameServer.ReassignResult.HashInUse => "that identity already owns another character",
                    GameServer.ReassignResult.SlotConnected => "the slot's current owner is online; add 'force' to kick them",
                    _ => "failed",
                };
            default: return $"unknown command '{parts[0]}'. {Help}";
        }
    }

    /// <summary>Graceful shutdown: the final save happens exactly once, then the transport closes.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (TrySave()) Log("shutdown save complete");
        Server.Dispose();
        _transport.Dispose(); // GameServer does not own the transport; the host does
    }
}
