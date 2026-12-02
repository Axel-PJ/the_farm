using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Farm.Protocol;
using Farm.Sim;
using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Stations;

namespace Farm.Server;

/// <summary>
/// Authoritative host loop (ADR-002). Transport-agnostic (in-memory for solo, ENet for multiplayer/dedicated) and
/// Godot-free. One <see cref="Tick"/> = poll network → apply queued intents + step the sim → replicate.
/// Peers are untrusted: every packet is size-checked, safely decoded, validated and rate limited.
/// </summary>
public sealed class GameServer : IDisposable
{
    public const string PlayerKind = "player";
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private sealed class Session(PeerId peer, long connectedTick)
    {
        public PeerId Peer { get; } = peer;
        public long ConnectedTick { get; } = connectedTick;
        public bool Authed;
        /// <summary>Set when a Reject was sent; the connection is dropped at this tick so the Reject can be delivered first.</summary>
        public long CloseAtTick = long.MaxValue;
        public bool Closing => CloseAtTick != long.MaxValue;
        public string IdHash = "";
        public string Name = "";
        public int Slot;
        public Entity? Player;
        public Inventory Inventory = new();
        public int CommandsThisTick;
        /// <summary>Authoritative position, fixed-point sub-tile units (<see cref="WorldConstants.SubTile"/>/tile). Persisted in the entity's data.</summary>
        public int PosX, PosY;
        public double FracX, FracY;
        public uint LastInputSeq, LastMoveSeq;
        public Queue<MoveInput> MoveQueue { get; } = new();
        public long LastResyncAllTick = long.MinValue / 2;
        public Dictionary<ChunkCoord, long> LastResyncTick { get; } = [];
        public Dictionary<ChunkCoord, ReplicatedChunk> Known { get; } = [];
    }

    private readonly IServerTransport _transport;
    private readonly TickLoop _loop;
    private readonly ContentDatabase _db;
    private readonly FarmingSystem _farming;
    private readonly ServerOptions _opt;
    private readonly byte[]? _passwordHash;
    private readonly Dictionary<PeerId, Session> _sessions = [];
    private readonly Dictionary<ChunkCoord, ReplicatedChunk> _tickCache = [];
    private double _accumulator;

    public GameServer(IServerTransport transport, TickLoop loop, ContentDatabase db, FarmingSystem farming, ServerOptions? options = null)
    {
        _transport = transport;
        _loop = loop;
        _db = db;
        _farming = farming;
        _opt = options ?? new ServerOptions();
        if (_opt.MaxPlayers is < 1 or > 4) throw new ArgumentOutOfRangeException(nameof(options), "MaxPlayers must be 1..4.");
        _passwordHash = string.IsNullOrEmpty(_opt.Password) ? null : SHA256.HashData(Encoding.UTF8.GetBytes(_opt.Password));
        transport.PeerConnected += OnConnected;
        transport.PeerDisconnected += OnDisconnected;
        transport.PacketReceived += OnPacket;
    }

    /// <summary>Optional diagnostics sink (dedicated console, tests). Never carries secrets.</summary>
    public Action<string>? Log { get; set; }

    public World World => _loop.World;
    /// <summary>Ticks this server has run (replication clock; distinct from the in-world clock).</summary>
    public long Tick { get; private set; }
    public int ConnectedPlayers => _sessions.Values.Count(s => s.Authed);
    public int RejectedHandshakes { get; private set; }
    public int MalformedPackets { get; private set; }

    /// <summary>One-way hash of a client secret as stored in the save (the secret itself is never stored).</summary>
    public static string HashIdentity(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("farm-identity-v1:" + secret))).ToLowerInvariant();

    /// <summary>Real-time driver: runs whole ticks for the elapsed wall time (capped). Returns ticks run.</summary>
    public int Pump(TimeSpan elapsed, int maxTicks = 5)
    {
        _accumulator += elapsed.TotalSeconds;
        var interval = 1.0 / _loop.TickRateHz;
        var run = 0;
        while (_accumulator >= interval && run < maxTicks) { Tick1(); _accumulator -= interval; run++; }
        if (_accumulator >= interval) _accumulator = 0;
        return run;
    }

    /// <summary>Runs exactly one tick.</summary>
    public void Tick1()
    {
        Tick++;
        _tickCache.Clear();
        foreach (var s in _sessions.Values) s.CommandsThisTick = 0;
        _transport.Poll();
        foreach (var s in _sessions.Values.Where(s => s.Closing && Tick >= s.CloseAtTick).ToList()) _transport.Disconnect(s.Peer);
        foreach (var s in _sessions.Values.Where(s => !s.Authed && !s.Closing && Tick - s.ConnectedTick > _opt.HandshakeTimeoutTicks).ToList())
            RejectAndClose(s, RejectReason.Timeout, "Handshake timed out.");
        _loop.Enqueue(new ServerCommand(_ => IntegrateMovement()));
        _loop.Step();
        foreach (var s in _sessions.Values.Where(s => s.Authed).ToList()) Replicate(s);
    }

    // ------------------------------------------------------------ connection lifecycle

    private void OnConnected(PeerId peer) => _sessions[peer] = new Session(peer, Tick);

    private void OnDisconnected(PeerId peer)
    {
        if (!_sessions.Remove(peer, out var s)) return;
        if (s.Authed) PersistInventory(s); // character stays in the world/save; only the connection goes
    }

    private void OnPacket(PeerId peer, byte[] data, bool reliable)
    {
        if (!_sessions.TryGetValue(peer, out var s) || s.Closing) return; // stale/unknown peer id, or already being rejected
        if (data.Length == 0 || data.Length > _opt.MaxPacketBytes || !NetMessage.TryDecode(data, out var msg) || msg is null)
        {
            Malformed(s);
            return;
        }
        if (!reliable) return; // clients only speak on the reliable channel

        if (msg is Hello hello)
        {
            if (s.Authed) { Malformed(s); return; }
            HandleHello(s, hello);
            return;
        }
        if (!s.Authed) { Malformed(s); return; } // anything before a successful Hello is a protocol violation

        switch (msg)
        {
            case CommandMsg cmd: HandleCommand(s, cmd); break;
            case ResyncRequest rr: HandleResync(s, rr); break;
            case MoveInput mi: HandleMoveInput(s, mi); break;
            default: Malformed(s); break; // server→client message types sent by a client
        }
    }

    private void Malformed(Session s)
    {
        MalformedPackets++;
        Log?.Invoke($"malformed packet from {s.Peer}; dropping peer");
        _transport.Disconnect(s.Peer);
    }

    private void RejectAndClose(Session s, RejectReason reason, string message)
    {
        RejectedHandshakes++;
        Log?.Invoke($"rejected {s.Peer}: {reason}");
        _transport.Send(s.Peer, new Reject { Reason = reason, Message = message }.Serialize(), reliable: true);
        // Don't hard-drop yet: ENet discards undelivered packets when the disconnect arrives. Close a few ticks later.
        s.CloseAtTick = Tick + _opt.RejectCloseDelayTicks;
    }

    // ------------------------------------------------------------ handshake

    private void HandleHello(Session s, Hello h)
    {
        Log?.Invoke($"hello from {s.Peer}: proto={h.ProtocolVersion} name={CleanName(h.DisplayName)}");
        if (h.ProtocolVersion != ProtocolInfo.Version)
        { RejectAndClose(s, RejectReason.ProtocolMismatch, $"Protocol version mismatch: server {ProtocolInfo.Version}, client {h.ProtocolVersion}."); return; }
        if (!string.Equals(h.ContentHash, _db.Hash, StringComparison.Ordinal))
        { RejectAndClose(s, RejectReason.ContentMismatch, "Game content differs from the server (different mods or game version)."); return; }
        if (_passwordHash is not null)
        {
            var given = SHA256.HashData(Encoding.UTF8.GetBytes(h.Password ?? ""));
            if (!CryptographicOperations.FixedTimeEquals(given, _passwordHash))
            { RejectAndClose(s, RejectReason.BadPassword, "Wrong server password."); return; }
        }
        if (h.ClientSecret is null || h.ClientSecret.Length is < 16 or > 128)
        { RejectAndClose(s, RejectReason.Malformed, "Missing or invalid client identity."); return; }

        var idHash = HashIdentity(h.ClientSecret);
        if (_sessions.Values.Any(o => o.Authed && o.IdHash == idHash))
        { RejectAndClose(s, RejectReason.DuplicateIdentity, "This identity is already connected."); return; } // policy: reject the newcomer

        var player = FindPlayer(idHash);
        if (player is null)
        {
            var slots = Players().Select(p => p.Data!["slot"]!.GetValue<int>()).ToHashSet();
            if (slots.Count >= _opt.MaxPlayers) { RejectAndClose(s, RejectReason.ServerFull, $"Server is full ({_opt.MaxPlayers} players)."); return; }
            var slot = Enumerable.Range(0, _opt.MaxPlayers).First(i => !slots.Contains(i));
            player = World.Spawn(PlayerKind, null, _opt.SpawnX, _opt.SpawnY);
            var inv = new Inventory(_opt.InventorySlots);
            foreach (var st in _opt.StartingItems) if (_db.Items.ContainsKey(st.Item)) inv.Add(_db, st.Item, st.N);
            player.Data = new JsonObject { ["id_hash"] = idHash, ["slot"] = slot, ["name"] = "", ["inventory"] = JsonSerializer.SerializeToNode(inv, Json) };
        }

        s.Authed = true;
        s.IdHash = idHash;
        s.Player = player;
        s.Slot = player.Data!["slot"]!.GetValue<int>();
        const int Sub = WorldConstants.SubTile;
        s.PosX = player.Data["px"]?.GetValue<int>() ?? player.X * Sub + Sub / 2;
        s.PosY = player.Data["py"]?.GetValue<int>() ?? player.Y * Sub + Sub / 2;
        s.PosX = Math.Clamp(s.PosX, 0, WorldConstants.WorldSizeSubTiles - 1);
        s.PosY = Math.Clamp(s.PosY, 0, WorldConstants.WorldSizeSubTiles - 1);
        SyncPosition(s);
        s.Name = CleanName(h.DisplayName);
        player.Data["name"] = s.Name; // display name is separate from identity and freely changeable
        s.Inventory = player.Data["inventory"].Deserialize<Inventory>(Json) ?? new Inventory(_opt.InventorySlots);
        s.Inventory.MaxSlots ??= _opt.InventorySlots;

        _transport.Send(s.Peer, new Welcome { Slot = s.Slot, PlayerEntityId = player.Id.Value, TickRateHz = _loop.TickRateHz, ServerTick = Tick, X = s.PosX, Y = s.PosY }.Serialize(), reliable: true);
        SendInventory(s);
    }

    /// <summary>Writes the sub-tile position back to the entity (tile coords derived) and its persisted data.</summary>
    private static void SyncPosition(Session s)
    {
        var p = s.Player!;
        p.X = s.PosX / WorldConstants.SubTile;
        p.Y = s.PosY / WorldConstants.SubTile;
        p.Data!["px"] = s.PosX;
        p.Data["py"] = s.PosY;
    }

    private static string CleanName(string? name)
    {
        var n = new string((name ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (n.Length > 24) n = n[..24];
        return n.Length == 0 ? "Player" : n;
    }

    private IEnumerable<Entity> Players() => World.Entities.Where(e => e.Kind == PlayerKind && e.Data is not null);
    private Entity? FindPlayer(string idHash) => Players().FirstOrDefault(p => p.Data!["id_hash"]?.GetValue<string>() == idHash);

    // ------------------------------------------------------------ commands

    private void HandleCommand(Session s, CommandMsg msg)
    {
        if (msg.Command is null) { Malformed(s); return; }
        if (++s.CommandsThisTick > _opt.MaxCommandsPerTick) { Ack(s, msg.ClientSeq, CommandStatus.RateLimited, "Too many commands."); return; }
        _loop.Enqueue(new ServerCommand(w => ApplyIntent(w, s, msg)));
    }

    /// <summary>Queues a movement input. At most one is consumed per tick, so flooding cannot speed a player up.</summary>
    private void HandleMoveInput(Session s, MoveInput m)
    {
        if (m.DirX is < -1 or > 1 || m.DirY is < -1 or > 1) { Malformed(s); return; }
        if (m.Seq <= s.LastInputSeq) return; // stale / replayed
        s.LastInputSeq = m.Seq;
        if (s.MoveQueue.Count >= _opt.MaxQueuedMoveInputs) return; // drop excess
        s.MoveQueue.Enqueue(m);
    }

    /// <summary>Integrates one queued input per player at the server's max speed; diagonals are normalised; clamped to the world.</summary>
    private void IntegrateMovement()
    {
        var unitsPerTick = _opt.MaxSpeedTilesPerSecond * WorldConstants.SubTile / _loop.TickRateHz;
        foreach (var s in _sessions.Values)
        {
            if (!s.Authed || s.Player is null || !s.MoveQueue.TryDequeue(out var m)) continue;
            s.LastMoveSeq = m.Seq;
            if (m.DirX == 0 && m.DirY == 0) continue;
            var len = Math.Sqrt(m.DirX * m.DirX + m.DirY * m.DirY);
            s.FracX += m.DirX / len * unitsPerTick;
            s.FracY += m.DirY / len * unitsPerTick;
            var dx = (int)Math.Truncate(s.FracX); var dy = (int)Math.Truncate(s.FracY);
            s.FracX -= dx; s.FracY -= dy;
            s.PosX = Math.Clamp(s.PosX + dx, 0, WorldConstants.WorldSizeSubTiles - 1);
            s.PosY = Math.Clamp(s.PosY + dy, 0, WorldConstants.WorldSizeSubTiles - 1);
            SyncPosition(s);
        }
    }

    private sealed record ServerCommand(Action<World> Run) : ISimCommand { public void Apply(World world) => Run(world); }

    private void Ack(Session s, uint seq, CommandStatus status, string error = "") =>
        _transport.Send(s.Peer, new CommandAck { ClientSeq = seq, Status = status, Error = error, Tick = Tick }.Serialize(), reliable: true);

    private void ApplyIntent(World world, Session s, CommandMsg msg)
    {
        if (!_sessions.TryGetValue(s.Peer, out var live) || live != s || s.Player is null) return; // disconnected while queued
        var p = s.Player;
        void Fail(string why, CommandStatus st = CommandStatus.Rejected) => Ack(s, msg.ClientSeq, st, why);

        switch (msg.Command)
        {
            case TillIntent t: Farm(s, msg, t.X, t.Y, w => _farming.Till(w, t.X, t.Y)); return;
            case WaterIntent t: Farm(s, msg, t.X, t.Y, w => _farming.Water(w, t.X, t.Y)); return;
            case PlantIntent t:
                if (!_db.Crops.TryGetValue(t.CropId ?? "", out var crop)) { Fail("Unknown crop.", CommandStatus.Invalid); return; }
                if (crop.Seed is null || s.Inventory.Count(crop.Seed) < 1) { Fail("No seed in inventory."); return; }
                Farm(s, msg, t.X, t.Y, w => _farming.Plant(w, t.X, t.Y, t.CropId!), r => { s.Inventory.Remove(r.SeedItem ?? crop.Seed!, 1); });
                return;
            case HarvestIntent t:
                // Pre-check inventory room for the worst-case yield so a harvest can never destroy produce.
                if (World.InBounds(t.X, t.Y) && world.TryGetCrop(t.X, t.Y, out var cs) && _db.Crops.TryGetValue(cs.CropId, out var cd)
                    && s.Inventory.Room(_db, cd.Yield.Item) < cd.Yield.Max) { Fail("Inventory full."); return; }
                Farm(s, msg, t.X, t.Y, w => _farming.Harvest(w, t.X, t.Y), r =>
                {
                    if (r.Yield is { } y) s.Inventory.Add(_db, y.ItemId, y.Count);
                });
                return;
            default: Fail("Unknown command.", CommandStatus.Invalid); return;
        }
    }

    private void Farm(Session s, CommandMsg msg, int x, int y, Func<World, FarmResult> op, Action<FarmResult>? onOk = null)
    {
        var p = s.Player!;
        if (!World.InBounds(x, y)) { Ack(s, msg.ClientSeq, CommandStatus.Invalid, "Out of bounds."); return; }
        // p.X/p.Y are the tile derived from the sub-tile position.
        if (Math.Max(Math.Abs(x - p.X), Math.Abs(y - p.Y)) > _opt.InteractRange) { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Too far away."); return; }
        var r = op(World);
        if (!r.Ok) { Ack(s, msg.ClientSeq, CommandStatus.Rejected, r.Error.ToString()); return; }
        if (onOk is not null) { onOk(r); PersistInventory(s); SendInventory(s); }
        Ack(s, msg.ClientSeq, CommandStatus.Ok);
    }

    private void PersistInventory(Session s)
    {
        if (s.Player?.Data is { } d) d["inventory"] = JsonSerializer.SerializeToNode(s.Inventory, Json);
    }

    private void SendInventory(Session s)
    {
        var m = new InventorySync();
        foreach (var g in s.Inventory.Stacks.GroupBy(x => x.Item)) { m.Items.Add(g.Key); m.Counts.Add(g.Sum(x => x.N)); }
        _transport.Send(s.Peer, m.Serialize(), reliable: true);
    }

    // ------------------------------------------------------------ replication

    private ReplicatedChunk Current(ChunkCoord c)
    {
        if (_tickCache.TryGetValue(c, out var rc)) return rc;
        World.TryGetChunk(c, out var chunk);
        return _tickCache[c] = ReplicatedChunk.From(chunk, _db);
    }

    private HashSet<ChunkCoord> Interest(Session s)
    {
        var center = ChunkCoord.FromTile(s.Player!.X, s.Player.Y);
        var set = new HashSet<ChunkCoord>();
        for (var dy = -_opt.InterestRadius; dy <= _opt.InterestRadius; dy++)
            for (var dx = -_opt.InterestRadius; dx <= _opt.InterestRadius; dx++)
            {
                var c = new ChunkCoord(center.X + dx, center.Y + dy);
                if (c.InBounds) set.Add(c);
            }
        return set;
    }

    private void Replicate(Session s)
    {
        var interest = Interest(s);
        foreach (var gone in s.Known.Keys.Where(k => !interest.Contains(k)).ToList())
        {
            s.Known.Remove(gone);
            _transport.Send(s.Peer, new ChunkUnload { ChunkX = gone.X, ChunkY = gone.Y }.Serialize(), reliable: true);
        }
        foreach (var c in interest.OrderBy(c => c.Y).ThenBy(c => c.X))
        {
            if (s.Known.TryGetValue(c, out var known))
            {
                World.TryGetChunk(c, out var wc);
                if (known.SourceRevision == (wc?.Revision ?? 0)) continue; // unchanged since last replicated
            }
            var now = Current(c);
            if (!s.Known.TryGetValue(c, out var baseline))
            {
                var full = CloneAt(now, 1);
                s.Known[c] = full;
                _transport.Send(s.Peer, full.ToFull(c, Tick).Serialize(), reliable: true);
                continue;
            }
            var (tiles, crops) = baseline.Diff(now);
            if (tiles.Count == 0 && crops.Count == 0) continue;
            var next = CloneAt(now, baseline.Version + 1);
            s.Known[c] = next;
            _transport.Send(s.Peer, new ChunkDelta { ChunkX = c.X, ChunkY = c.Y, Version = next.Version, Tick = Tick, Tiles = tiles, Crops = crops }.Serialize(), reliable: true);
        }

        if (Tick % _opt.SnapshotEveryTicks == 0)
        {
            var center = ChunkCoord.FromTile(s.Player!.X, s.Player.Y);
            var snap = new EntitySnapshot { Tick = Tick };
            foreach (var o in _sessions.Values.Where(o => o.Authed && o.Player is not null))
            {
                var oc = ChunkCoord.FromTile(o.Player!.X, o.Player.Y);
                if (Math.Max(Math.Abs(oc.X - center.X), Math.Abs(oc.Y - center.Y)) > _opt.InterestRadius) continue;
                snap.Players.Add(new PlayerSnapshot { Slot = o.Slot, Name = o.Name, X = o.PosX, Y = o.PosY, LastMoveSeq = o.LastMoveSeq });
            }
            _transport.Send(s.Peer, snap.Serialize(), reliable: false);
        }
    }

    private static ReplicatedChunk CloneAt(ReplicatedChunk src, uint version)
    {
        var c = new ReplicatedChunk { Version = version, SourceRevision = src.SourceRevision };
        Array.Copy(src.Cells, c.Cells, src.Cells.Length);
        foreach (var (i, e) in src.Crops) c.Crops[i] = new CropEntry { Index = e.Index, CropId = e.CropId, Stage = e.Stage, Dry = e.Dry, Ripe = e.Ripe };
        return c;
    }

    private void HandleResync(Session s, ResyncRequest r)
    {
        if (r.All)
        {
            if (Tick - s.LastResyncAllTick < _opt.ResyncCooldownTicks) return;
            s.LastResyncAllTick = Tick;
            foreach (var c in s.Known.Keys.ToList()) SendResync(s, c);
            return;
        }
        var coord = new ChunkCoord(r.ChunkX, r.ChunkY);
        if (!s.Known.ContainsKey(coord)) return; // not in interest: nothing to resync
        if (s.LastResyncTick.TryGetValue(coord, out var last) && Tick - last < _opt.ResyncCooldownTicks) return;
        s.LastResyncTick[coord] = Tick;
        SendResync(s, coord);
    }

    /// <summary>Replaces the baseline with the current world state and resends the chunk, keeping the version stream monotonic.</summary>
    private void SendResync(Session s, ChunkCoord c)
    {
        var fresh = CloneAt(Current(c), s.Known[c].Version);
        s.Known[c] = fresh;
        _transport.Send(s.Peer, fresh.ToFull(c, Tick).Serialize(), reliable: true);
    }

    public void Dispose()
    {
        _transport.PeerConnected -= OnConnected;
        _transport.PeerDisconnected -= OnDisconnected;
        _transport.PacketReceived -= OnPacket;
        foreach (var s in _sessions.Values.Where(s => s.Authed)) PersistInventory(s);
    }
}
