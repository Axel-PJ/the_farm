using Farm.Protocol;
using Farm.Protocol.Client;
using Farm.Server;
using Farm.Sim;
using Farm.Sim.Content;
using Farm.Sim.Masteries;
using Farm.Sim.Save;
using Farm.Sim.Stations;
using Farm.Sim.WorldGen;

namespace Farm.Client;

/// <summary>
/// One play session: either solo (integrated <see cref="SoloHost"/> over the in-memory transport) or networked
/// (Godot ENet). Owns the <see cref="GameClient"/>, local-player prediction, remote interpolation and the server-tick clock.
/// Godot scene code only reads from this and calls <see cref="Send"/>/<see cref="Frame"/>.
/// </summary>
public sealed class GameSession : IDisposable
{
    public const double PxPerUnit = (double)Atlas.TilePx / WorldConstants.SubTile;

    private readonly SoloHost? _solo;
    private readonly LanHost? _lan;
    private readonly SaveStore? _store;
    private readonly ContentDatabase _db;
    private double _moveAccum;
    private int _prevX, _prevY; // predicted position before the last tick, for drawing between ticks
    private double _saveAccum;
    private readonly Dictionary<uint, string> _sent = [];
    private readonly FeedbackTracker _feedback = new();

    public GameSession(ContentDatabase db, GameClient client, SoloHost? solo, SaveStore? store, LanHost? lan = null)
    {
        _db = db; Client = client; _solo = solo; _store = store; _lan = lan;
        client.SnapshotReceived += OnSnapshot;
        client.AckReceived += a =>
        {
            Sleep.OnAck(a);
            Fishing.OnAck(a);
            _sent.Remove(a.ClientSeq, out var what);
            LastMessage = a.Status == CommandStatus.Ok ? "" : $"{what ?? "Command"}: {(string.IsNullOrEmpty(a.Error) ? a.Status.ToString() : a.Error)}";
            if (_feedback.OnAck(a) is { } cue) Feedback?.Invoke(cue);
        };
    }

    /// <summary>Raised as soon as a tool command is sent, before the server answers.</summary>
    public event Action? ToolUsed;
    /// <summary>Raised when the server accepts a command that has effects to play.</summary>
    public event Action<FeedbackCue>? Feedback;

    public ContentDatabase Db => _db;
    public GameClient Client { get; }
    public MovementPredictor? Predictor { get; private set; }
    public ServerClock? Clock { get; private set; }
    public EntityInterpolator<int> Players { get; } = new() { SnapDistance = 3 * WorldConstants.SubTile };
    /// <summary>Workers step tile by tile: the longer delay lets each step glide into the next (they show ~0.5 s late).</summary>
    public EntityInterpolator<ulong> Workers { get; } = new() { DelayTicks = 12, MaxGlideTicks = 10, SnapDistance = 3 * WorldConstants.SubTile };
    /// <summary>Minecarts glide smoothly between rail tiles (10 tiles/s).</summary>
    public EntityInterpolator<ulong> Minecarts { get; } = new() { DelayTicks = 3, MaxGlideTicks = 4, SnapDistance = 3 * WorldConstants.SubTile };
    public string LastMessage { get; set; } = "";
    public SleepTracker Sleep { get; } = new();
    public FishingController Fishing { get; } = new();
    public bool IsSolo => _solo is not null;
    /// <summary>The integrated server's world in solo play (smoke check set-up only).</summary>
    internal World? SoloWorld => _solo?.Server.World;
    /// <summary>
    /// Smoke check set-up (solo only): a Treant ready to become a Sapling and a Golem beside the Grove Shrine, both with
    /// every job switched off so they stay put. Null when this is not a solo session.
    /// </summary>
    public (ulong Treant, ulong Golem)? SeedShrineSmoke()
    {
        if (_solo is null) return null;
        var world = _solo.Server.World;
        var treant = Farm.Sim.Logistics.Workers.Spawn(world, _db, "treant", 124, 129);
        var golem = Farm.Sim.Logistics.Workers.Spawn(world, _db, "cobble_golem", 125, 129);
        var state = Farm.Sim.Logistics.Workers.GetState(treant);
        state.EligibleStage = "sapling";
        Farm.Sim.Logistics.Workers.SetState(treant, state);
        foreach (var worker in new[] { treant, golem })
            foreach (var capability in _db.Species[worker.Def!].Capabilities.Keys)
                Farm.Sim.Logistics.Workers.SetPriority(worker, capability, 0);
        return (treant.Id.Value, golem.Id.Value);
    }

    /// <summary>True when this process also serves other players (host-from-save).</summary>
    public bool IsHosting => _lan is not null;
    public ServerHost? Hosted => _lan?.Host;
    /// <summary>Movement direction wanted this frame; sampled once per server tick.</summary>
    public (int X, int Y) Wish { get; set; }
    private long _lastSnapshotTick = -1;
    /// <summary>Simulated one-way extra latency (dev switch: <c>--sim-latency-ms</c>) is applied by the in-memory network in solo mode.</summary>

    public static GameSession Solo(ContentDatabase db, string secret, string name, string? savePath, bool dev, bool smoke = false)
    {
        SaveStore? store = savePath is null ? null : new SaveStore(savePath);
        var items = new List<ItemStack> { new("wheat_seed", 12), new("sunberry_seed", 12), new("mana_bloom_seed", 12) };
        if (dev) items.AddRange([new("wheat", 20), new("sunberry", 20), new("mana_bloom", 20), new("flour", 5), new("sunberry_jam", 5), new("mana_fuel", 10)]);
        if (smoke) items.AddRange([new("rich_mulch", 1), new("brass_core", 1), new("copper_bar", 2), new("plank", 2)]);
        var options = new ServerOptions { MaxPlayers = 1, StartingItems = items, StartingTreasury = 500 };
        var world = store is { Exists: true }
            ? store.Load(db.Config.DaysPerSeason).World
            : WorldFactory.CreateNew(db, options.WorldSeed ?? (ulong)Random.Shared.NextInt64());
        var host = new SoloHost(world, db, secret, name, options);
        return new GameSession(db, host.Client, host, store);
    }

    /// <summary>
    /// Host-from-save: integrated server (autosaving to <paramref name="savePath"/>) plus an ENet listener on <see cref="ServerConfig.Port"/>
    /// for direct-IP/LAN co-op (up to <see cref="ServerConfig.MaxPlayers"/>, the host included). The host plays over the in-memory transport.
    /// </summary>
    public static GameSession Host(ContentDatabase db, string secret, string name, string savePath, ServerConfig config, bool dev)
    {
        var items = new List<ItemStack> { new("wheat_seed", 12), new("sunberry_seed", 12), new("mana_bloom_seed", 12) };
        if (dev) items.AddRange([new("wheat", 20), new("sunberry", 20), new("mana_bloom", 20), new("flour", 5), new("sunberry_jam", 5), new("mana_fuel", 10)]);
        var lan = new LanHost(db, config with { SavePath = savePath }, secret, name, new ServerOptions { StartingItems = items, StartingTreasury = 500 }, Console.WriteLine);
        return new GameSession(db, lan.Client, null, null, lan);
    }

    public static GameSession Network(ContentDatabase db, string secret, string name, string address, int port, string? password) =>
        new(db, new GameClient(new GodotEnetClientTransport(address, port), db.Hash, secret, name, password), null, null);

    public bool Ready => Client.State == ClientState.Connected && Predictor is not null;

    /// <summary>Sub-tile position of the local player for rendering: predicted + correction offset, blended between the last two ticks.</summary>
    public (double X, double Y) LocalPosition
    {
        get
        {
            if (Client.IsRidingCart && Clock is not null && Minecarts.Sample(Client.RidingCartId, Clock.Tick) is { } ridePos)
                return ridePos;
            if (Predictor is not { } p) return (Client.X, Client.Y);
            var alpha = _moveAccum * Client.TickRateHz; // fraction of the current tick: _moveAccum / step
            return (RenderSmoothing.BetweenTicks(p.RenderX, _prevX, p.X, alpha),
                RenderSmoothing.BetweenTicks(p.RenderY, _prevY, p.Y, alpha));
        }
    }

    public uint Send(Intent intent, string what)
    {
        var seq = Client.Send(intent);
        _sent[seq] = what;
        var tile = Predictor is { } p ? (p.X / WorldConstants.SubTile, p.Y / WorldConstants.SubTile) : (Client.TileX, Client.TileY);
        _feedback.Sent(seq, intent, Client.ResourceNodes, tile);
        // The hand-tool rows of the FeedbackTracker table; placing and forging swing nothing.
        if (intent is TillIntent or AreaTillIntent or WaterIntent or AreaWaterIntent or PlantIntent or AreaPlantIntent
            or PlantSaplingIntent or HarvestIntent or GatherNodeIntent) ToolUsed?.Invoke();
        if (intent is SleepIntent sl) Sleep.Sent(seq, sl.Sleeping);
        else if (intent is RespawnIntent) Sleep.Sent(seq, false); // respawning gets you out of bed
        return seq;
    }

    /// <summary>Per-frame driver: fixed-rate input sampling + prediction, network/server pump, interpolation clock.</summary>
    public void Frame(double dt)
    {
        if (Client.State == ClientState.Connected && Predictor is null)
        {
            // A chunk not received yet counts as walkable; the server corrects.
            Predictor = new MovementPredictor(
                Client.TickRateHz,
                passable: (tx, ty) =>
                    !Client.Chunks.TryGetValue(ChunkCoord.FromTile(tx, ty), out var chunk)
                    || _db.IsWalkable(chunk.Cells[ty % WorldConstants.ChunkSize * WorldConstants.ChunkSize + tx % WorldConstants.ChunkSize].Kind),
                speedMultiplierAtTile: (tx, ty) =>
                {
                    ushort tileKind = TerrainKinds.Grass;
                    if (Client.Chunks.TryGetValue(ChunkCoord.FromTile(tx, ty), out var curChunk))
                        tileKind = curChunk.Cells[ty % WorldConstants.ChunkSize * WorldConstants.ChunkSize + tx % WorldConstants.ChunkSize].Kind;
                    var walkBonus = PlayerMasteries.ComputeBonuses(_db, Client.MasteryXp).WalkSpeedBonus;
                    return Farm.Sim.Mounts.MountRules.EffectiveSpeedMultiplier(_db, walkBonus, Client.MountedId, tileKind);
                });
            Predictor.Reset(Client.X, Client.Y);
            (_prevX, _prevY) = (Predictor.X, Predictor.Y);
            Clock = new ServerClock(Client.TickRateHz);
        }
        if (Predictor is not null)
        {
            SyncPredictorSuspension(Client.IsRidingCart, Client.X, Client.Y);
            var step = 1.0 / Client.TickRateHz;
            _moveAccum = Math.Min(_moveAccum + dt, step * 5);
            while (_moveAccum >= step)
            {
                _moveAccum -= step;
                var seq = Client.SendMove(Wish.X, Wish.Y);
                (_prevX, _prevY) = (Predictor.X, Predictor.Y);
                Predictor.Apply(seq, Wish.X, Wish.Y);
            }
            Predictor.Decay(dt);
        }
        if (_solo is not null) _solo.Pump(TimeSpan.FromSeconds(dt));
        else if (_lan is not null) _lan.Pump(TimeSpan.FromSeconds(dt)); // also autosaves per server.toml
        else Client.Poll();
        Clock?.Update(dt, _lastSnapshotTick);
        Sleep.Observe(Client.TimeSkipping);
        if (Sleep.Sleeping && !Sleep.Pending && Wish != (0, 0)) Send(new SleepIntent { Sleeping = false }, "Get up"); // walking off gets you up

        if (_store is not null && _solo is not null && (_saveAccum += dt) > 300) { _saveAccum = 0; Save(); }
    }

    private void OnSnapshot(EntitySnapshot s)
    {
        _lastSnapshotTick = s.Tick;
        var alive = new HashSet<int>();
        foreach (var p in s.Players)
        {
            if (p.Slot == Client.Slot)
            {
                SyncPredictorSuspension(p.RidingCartId != 0, p.X, p.Y);
                Reconcile(p.X, p.Y, p.LastMoveSeq);
                continue;
            }
            alive.Add(p.Slot);
            Players.Add(p.Slot, s.Tick, p.X, p.Y);
        }
        Players.Retain(alive);
        var aliveW = new HashSet<ulong>();
        foreach (var w in s.Workers)
        {
            aliveW.Add(w.Id);
            Workers.Add(w.Id, s.Tick, w.X * WorldConstants.SubTile + WorldConstants.SubTile / 2.0, w.Y * WorldConstants.SubTile + WorldConstants.SubTile / 2.0);
        }
        Workers.Retain(aliveW);
        var aliveC = new HashSet<ulong>();
        foreach (var mc in Client.Minecarts)
        {
            aliveC.Add(mc.Id);
            Minecarts.Add(mc.Id, s.Tick, mc.X * WorldConstants.SubTile + WorldConstants.SubTile / 2.0, mc.Y * WorldConstants.SubTile + WorldConstants.SubTile / 2.0);
        }
        Minecarts.Retain(aliveC);
    }

    private void SyncPredictorSuspension(bool riding, int x, int y)
    {
        if (Predictor is not { } p) return;
        var wasSuspended = p.Suspended;
        p.SetSuspended(riding, x, y);
        if (riding || wasSuspended)
            (_prevX, _prevY) = (p.X, p.Y);
    }

    private void Reconcile(int x, int y, uint lastMoveSeq)
    {
        if (Predictor is not { } p) return;
        var (beforeX, beforeY) = (p.X, p.Y);
        p.Reconcile(x, y, lastMoveSeq);
        // Move the previous tick along with the correction, which the predictor's offset already smooths.
        _prevX += p.X - beforeX;
        _prevY += p.Y - beforeY;
    }

    public void Save()
    {
        if (_store is null || _solo is null) return;
        try { _store.Save(_solo.Server.World, _db.Hash); } catch (Exception e) { LastMessage = $"Save failed: {e.Message}"; }
    }

    public void Dispose()
    {
        Save();
        if (_lan is not null) _lan.Dispose(); // final save + close the listener
        else if (_solo is not null) _solo.Dispose(); else Client.Dispose();
    }
}
