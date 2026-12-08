using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Farm.Protocol;
using Farm.Sim;
using Farm.Sim.Content;
using Farm.Sim.Livestock;
using Farm.Sim.Mounts;
using Farm.Sim.Museum;
using Farm.Sim.Farming;
using Farm.Sim.Logistics;
using Farm.Sim.Masteries;
using Farm.Sim.Time;
using Farm.Sim.Stations;
using Farm.Sim.Tools;

namespace Farm.Server;

/// <summary>
/// Authoritative host loop (ADR-002). Transport-agnostic (in-memory for solo, ENet for multiplayer/dedicated) and
/// Godot-free. One <see cref="Tick"/> = poll network → apply queued intents + step the sim → replicate.
/// Peers are untrusted: every packet is size-checked, safely decoded, validated and rate limited.
/// </summary>
public sealed partial class GameServer : IDisposable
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
        public bool Sleeping;
        public Entity? Player;
        public Inventory Inventory = new();
        public int CommandsThisTick;
        /// <summary>Authoritative position, fixed-point sub-tile units (<see cref="WorldConstants.SubTile"/>/tile). Persisted in the entity's data.</summary>
        public int PosX, PosY;
        public double FracX, FracY;
        /// <summary>Runtime accumulator (sub-tiles) for exploration mastery XP (not persisted).</summary>
        public int ExplorationSubTiles;
        /// <summary>Minecart entity currently ridden by this player (<see cref="EntityId.None"/> when on foot).</summary>
        public EntityId RidingCartId;
        public uint LastInputSeq, LastMoveSeq;
        public Queue<MoveInput> MoveQueue { get; } = new();
        public long LastResyncAllTick = long.MinValue / 2;
        public Dictionary<ChunkCoord, long> LastResyncTick { get; } = [];
        public Dictionary<ChunkCoord, ReplicatedChunk> Known { get; } = [];
        /// <summary>Serialized (tick-less) <see cref="StructureSync"/> last sent; resend only when it changes.</summary>
        public byte[]? LastStructures;
        /// <summary>Serialized <see cref="EconomySync"/> last sent (resend only on change).</summary>
        public byte[]? LastEconomy;
    }

    /// <summary>A dropped player's character during the grace period: stays visible and stationary until <see cref="ExpiresTick"/>.</summary>
    private sealed record Ghost(int Slot, string Name, int X, int Y, uint LastMoveSeq, long ExpiresTick);

    private readonly IServerTransport _transport;
    private readonly TickLoop _loop;
    private readonly ContentDatabase _db;
    private readonly FarmingSystem _farming;
    private readonly StationInteraction _stations;
    private readonly ServerOptions _opt;
    private readonly byte[]? _passwordHash;
    private readonly Dictionary<PeerId, Session> _sessions = [];
    private readonly Dictionary<ChunkCoord, ReplicatedChunk> _tickCache = [];
    private readonly Dictionary<string, Ghost> _ghosts = [];
    private readonly List<ReassignCandidate> _candidates = [];
    private double _accumulator;
    private (List<(ChunkCoord C, StationSnapshot S)> Stations, List<(ChunkCoord C, StockpileSnapshot S)> Stockpiles)? _structCache;
    private readonly FastForward _skip;
    private readonly OfflineSim _offline;
    private (bool, int, int, int, int) _lastTimeStatus;

    public GameServer(IServerTransport transport, TickLoop loop, ContentDatabase db, FarmingSystem farming, ServerOptions? options = null, LogisticsEngine? logistics = null)
    {
        _transport = transport;
        _loop = loop;
        _db = db;
        _farming = farming;
        _stations = new StationInteraction(db);
        Landmarks.EnsureGroveShrine(loop.World); // pre-placed hub landmark: new worlds get it at creation, M1 saves on first load
        ClearAllCartRiders(); // on load, no player is riding a cart until they board again
        _opt = options ?? new ServerOptions();
        _skip = new FastForward(loop, _opt.Time.CoarseStepTicks);
        _offline = new OfflineSim(loop, logistics, _opt.Time);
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
    /// <summary>Dropped characters still inside the reconnect grace period.</summary>
    public int GraceCharacters => _ghosts.Count;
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
        _structCache = null;
        ResetConstructionCache();
        _economyCache = null;
        foreach (var s in _sessions.Values) s.CommandsThisTick = 0;
        _transport.Poll();
        ExpireGhosts();
        foreach (var s in _sessions.Values.Where(s => s.Closing && Tick >= s.CloseAtTick).ToList()) _transport.Disconnect(s.Peer);
        foreach (var s in _sessions.Values.Where(s => !s.Authed && !s.Closing && Tick - s.ConnectedTick > _opt.HandshakeTimeoutTicks).ToList())
            RejectAndClose(s, RejectReason.Timeout, "Handshake timed out.");
        StepWorld();
        UpdateFishingBites();
        foreach (var s in _sessions.Values.Where(s => s.Authed).ToList()) Replicate(s);
    }

    // ------------------------------------------------------------ time: sleep skip & offline sim

    /// <summary>True while the night is being fast-forwarded because enough players are asleep.</summary>
    public bool SkippingNight => _skip.Active;
    public int SleepingPlayers => _sessions.Values.Count(s => s.Authed && s.Sleeping);

    /// <summary>One server tick of world time: live step, bounded sleep-skip slice, or a bounded offline slice.</summary>
    private void StepWorld()
    {
        var online = _sessions.Values.Count(s => s.Authed && !s.Closing);
        if (online == 0)
        {
            _skip.Cancel();
            if (!_offlineActive) { _offline.Reset(); _offlineActive = true; } // last player just left: new offline period
            _offline.Pump(TimeSpan.FromSeconds(1.0 / _loop.TickRateHz));
            return;
        }
        _offlineActive = false;

        var sleeping = SleepingPlayers;
        var quorum = _opt.Time.SleepQuorum(sleeping, online) && _loop.World.Clock.Band == TimeBand.Night;
        if (_skip.Active && !quorum) _skip.Cancel();
        if (!_skip.Active && quorum)
            _skip.Start((WorldClock.DayBandStartTick - _loop.World.Clock.TickOfDay + WorldClock.TicksPerDay) % WorldClock.TicksPerDay, TimeFlags.All);

        if (_skip.Active)
        {
            _skip.Run(_opt.Time.MaxTicksPerSlice);
            if (!_skip.Active) foreach (var s in _sessions.Values) s.Sleeping = false; // morning: everyone is up
        }
        else
        {
            _loop.Enqueue(new ServerCommand(_ => { IntegrateMovement(); WorkHandsOn(); }));
            _loop.Step();
            InsectSystem.Tick(World, _db);
            SyncCartRiders();
        }
        World.LedgerCursor = World.Ledger.Count; // only offline events belong in the Morning Town Ledger
        BroadcastTimeStatus(online);
    }

    private bool _offlineActive;

    private void BroadcastTimeStatus(int online)
    {
        var status = (_skip.Active, SleepingPlayers, online, (int)World.Clock.Season, World.Clock.Year);
        if (status == _lastTimeStatus) return;
        _lastTimeStatus = status;
        var msg = new TimeStatus { Skipping = status.Item1, Sleeping = status.Item2, Online = online, Day = World.Clock.Day, TickOfDay = World.Clock.TickOfDay, Season = status.Item4, Year = status.Item5 }.Serialize();
        foreach (var s in _sessions.Values.Where(s => s.Authed)) _transport.Send(s.Peer, msg, reliable: true);
    }

    // ------------------------------------------------------------ connection lifecycle

    private void OnConnected(PeerId peer) => _sessions[peer] = new Session(peer, Tick);

    private void OnDisconnected(PeerId peer)
    {
        ClearM3bSession(peer);
        if (!_sessions.Remove(peer, out var s)) return;
        if (!s.Authed) return;
        DismountSessionCart(s);
        PersistInventory(s); // character stays in the world/save; only the connection goes
        // Grace period: the character lingers (visible, stationary) so a flaky connection can resume seamlessly.
        var grace = (long)Math.Ceiling(_opt.DisconnectGraceSeconds * _loop.TickRateHz);
        if (grace > 0) _ghosts[s.IdHash] = new Ghost(s.Slot, s.Name, s.PosX, s.PosY, s.LastMoveSeq, Tick + grace);
        Log?.Invoke($"slot {s.Slot} dropped; character held {_opt.DisconnectGraceSeconds:0.#}s");
    }

    private void ExpireGhosts()
    {
        if (_ghosts.Count == 0) return;
        foreach (var (hash, g) in _ghosts.Where(kv => Tick >= kv.Value.ExpiresTick).ToList())
        {
            _ghosts.Remove(hash);
            Log?.Invoke($"slot {g.Slot} parked at saved state");
        }
    }

    // ------------------------------------------------------------ host admin: slot reassignment (lost ID / new PC)

    public enum ReassignResult { Ok, NoSuchSlot, InvalidHash, HashInUse, SlotConnected }

    /// <summary>An identity that was turned away because the server was full; the host can hand it a lost slot.</summary>
    public sealed record ReassignCandidate(string IdHash, string Name);

    /// <summary>Recent "server full" identities (newest last), for the admin's reassign command.</summary>
    public IReadOnlyList<ReassignCandidate> Candidates => _candidates;

    public sealed record PlayerInfo(int Slot, string Name, string IdHash, bool Online, bool InGrace);

    public IReadOnlyList<PlayerInfo> ListPlayers() => Players()
        .OrderBy(p => p.Data!["slot"]!.GetValue<int>())
        .Select(p =>
        {
            var hash = p.Data!["id_hash"]?.GetValue<string>() ?? "";
            return new PlayerInfo(p.Data["slot"]!.GetValue<int>(), p.Data["name"]?.GetValue<string>() ?? "", hash,
                _sessions.Values.Any(s => s.Authed && s.IdHash == hash), _ghosts.ContainsKey(hash));
        }).ToList();

    /// <summary>
    /// Host admin action (ADR-002): bind the character in <paramref name="slot"/> (inventory, position, ...) to a new identity hash,
    /// e.g. after the player lost their client id or moved PC. A slot whose current owner is online is refused unless <paramref name="force"/> kicks them.
    /// </summary>
    public ReassignResult ReassignSlot(int slot, string newIdHash, bool force = false)
    {
        newIdHash = (newIdHash ?? "").Trim().ToLowerInvariant();
        if (newIdHash.Length != 64 || !newIdHash.All(Uri.IsHexDigit)) return ReassignResult.InvalidHash;
        var player = Players().FirstOrDefault(p => p.Data!["slot"]!.GetValue<int>() == slot);
        if (player is null) return ReassignResult.NoSuchSlot;
        var oldHash = player.Data!["id_hash"]?.GetValue<string>() ?? "";
        if (oldHash == newIdHash) return ReassignResult.Ok;
        if (FindPlayer(newIdHash) is not null) return ReassignResult.HashInUse;
        var online = _sessions.Values.FirstOrDefault(s => s.Authed && s.IdHash == oldHash);
        if (online is not null)
        {
            if (!force) return ReassignResult.SlotConnected;
            _transport.Disconnect(online.Peer); // raises OnDisconnected (persists + would start a grace period)
        }
        _ghosts.Remove(oldHash); // the old identity no longer owns the character
        player.Data["id_hash"] = newIdHash;
        _candidates.RemoveAll(c => c.IdHash == newIdHash);
        Log?.Invoke($"slot {slot} reassigned to identity {newIdHash[..12]}");
        return ReassignResult.Ok;
    }

    /// <summary>Writes every connected player's live state into the world so a save taken now is complete.</summary>
    public void PersistAll()
    {
        foreach (var s in _sessions.Values.Where(s => s.Authed)) { PersistInventory(s); SyncPosition(s); }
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
            if (slots.Count >= _opt.MaxPlayers)
            {
                RememberCandidate(idHash, CleanName(h.DisplayName));
                RejectAndClose(s, RejectReason.ServerFull, $"Server is full ({_opt.MaxPlayers} players).");
                return;
            }
            var slot = Enumerable.Range(0, _opt.MaxPlayers).First(i => !slots.Contains(i));
            if (_opt.StartingTreasury > 0 && !Players().Any()) World.Treasury += _opt.StartingTreasury;
            player = World.Spawn(PlayerKind, null, _opt.SpawnX, _opt.SpawnY);
            var inv = new Inventory(_opt.InventorySlots);
            foreach (var st in _opt.StartingItems) if (_db.Items.ContainsKey(st.Item)) inv.Add(_db, st.Item, st.N, st.Quality);
            player.Data = new JsonObject { ["id_hash"] = idHash, ["slot"] = slot, ["name"] = "", ["inventory"] = JsonSerializer.SerializeToNode(inv, Json) };
        }

        var firstJoin = !_sessions.Values.Any(o => o.Authed);
        if (_ghosts.Remove(idHash)) Log?.Invoke($"slot {player.Data!["slot"]} reconnected within grace period");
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
        if (firstJoin && !MorningLedger.Build(World).IsEmpty) _transport.Send(s.Peer, ToMessage(MorningLedger.Take(World)).Serialize(), reliable: true);
        SendEconomy(s, force: true);
    }

    private static MorningLedgerMsg ToMessage(MorningLedger l) => new()
    {
        FromTick = l.FromTick, ToTick = l.ToTick,
        ProducedItems = l.Produced.Keys.ToList(), ProducedCounts = l.Produced.Values.ToList(),
        FuelItems = l.FuelBurned.Keys.ToList(), FuelAmounts = l.FuelBurned.Values.ToList(),
        Lures = l.Lures.ToList(), BlockedBills = l.Blocked.Keys.ToList(), BlockedReasons = l.Blocked.Values.ToList(),
        Text = l.Render(),
    };

    /// <summary>Writes the sub-tile position back to the entity (tile coords derived) and its persisted data.</summary>
    private static void SyncPosition(Session s)
    {
        var p = s.Player!;
        p.X = s.PosX / WorldConstants.SubTile;
        p.Y = s.PosY / WorldConstants.SubTile;
        p.Data!["px"] = s.PosX;
        p.Data["py"] = s.PosY;
    }

    private void RememberCandidate(string idHash, string name)
    {
        _candidates.RemoveAll(c => c.IdHash == idHash);
        _candidates.Add(new ReassignCandidate(idHash, name));
        while (_candidates.Count > Math.Max(1, _opt.MaxReassignCandidates)) _candidates.RemoveAt(0);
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

    /// <summary>Integrates one queued input per player at the server's max speed (plus exploration mastery bonus); diagonals are normalised; terrain and world edges block.</summary>
    private void IntegrateMovement()
    {
        var baseUnitsPerTick = _opt.MaxSpeedTilesPerSecond * WorldConstants.SubTile / _loop.TickRateHz;
        foreach (var s in _sessions.Values)
        {
            if (!s.Authed || s.Player is null || !s.MoveQueue.TryDequeue(out var m)) continue;
            s.LastMoveSeq = m.Seq;
            if (s.RidingCartId.IsValid) continue; // riding a cart: ack seq, ignore move input
            if (m.DirX == 0 && m.DirY == 0) continue;
            var walkBonus = PlayerMasteries.ComputeBonuses(_db, s.Player).WalkSpeedBonus;
            var mountId = MountRules.GetMounted(s.Player);
            var tileKind = World.GetTile(s.Player.X, s.Player.Y).Kind;
            var speedMult = MountRules.EffectiveSpeedMultiplier(_db, walkBonus, mountId, tileKind);
            var unitsPerTick = baseUnitsPerTick * speedMult;
            var len = Math.Sqrt(m.DirX * m.DirX + m.DirY * m.DirY);
            s.FracX += m.DirX / len * unitsPerTick;
            s.FracY += m.DirY / len * unitsPerTick;
            var dx = (int)Math.Truncate(s.FracX); var dy = (int)Math.Truncate(s.FracY);
            s.FracX -= dx; s.FracY -= dy;
            var oldX = s.PosX; var oldY = s.PosY;
            (s.PosX, s.PosY) = PlayerMovement.Step(s.PosX, s.PosY, dx, dy, (tx, ty) => _db.IsWalkable(World.GetTile(tx, ty).Kind));
            SyncPosition(s);
            RecordExplorationStep(s, oldX, oldY, s.PosX, s.PosY);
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
            case SleepIntent sl:
                if (sl.Sleeping && world.Clock.Band != TimeBand.Night) { Fail("You can only sleep at night."); return; }
                if (sl.Sleeping && !TryBedSleep(s, out var noBed)) { Fail(noBed); return; }
                s.Sleeping = sl.Sleeping;
                Ack(s, msg.ClientSeq, CommandStatus.Ok);
                return;
            case TillIntent t: Farm(s, msg, t.X, t.Y, w => _farming.Till(w, t.X, t.Y), masteryAction: "till"); return;
            case WaterIntent t:
            {
                var wasDry = World.InBounds(t.X, t.Y) && world.TryGetCrop(t.X, t.Y, out var cropBefore) && cropBefore.Moisture <= 0;
                Farm(s, msg, t.X, t.Y, w => _farming.Water(w, t.X, t.Y), masteryAction: wasDry ? "water" : null);
                return;
            }
            case PlantIntent t:
                if (!_db.Crops.TryGetValue(t.CropId ?? "", out var crop)) { Fail("Unknown crop.", CommandStatus.Invalid); return; }
                if (!CheckMasteryUnlock(p, t.CropId!, out var plantLockError)) { Fail(plantLockError); return; }
                if (crop.Seed is null || s.Inventory.Count(crop.Seed) < 1) { Fail("No seed in inventory."); return; }
                Farm(s, msg, t.X, t.Y, w => _farming.Plant(w, t.X, t.Y, t.CropId!), r => { s.Inventory.Remove(r.SeedItem ?? crop.Seed!, 1); }, masteryAction: "plant");
                return;
            case ApplyCompostIntent t:
                Farm(s, msg, t.X, t.Y, w => _farming.ApplyCompost(w, s.Inventory, t.X, t.Y), _ => { }, masteryAction: "compost");
                return;
            case HarvestIntent t:
                // Pre-check inventory room for the worst-case base yield so a harvest can never destroy produce.
                if (World.InBounds(t.X, t.Y) && world.TryGetCrop(t.X, t.Y, out var cs) && _db.Crops.TryGetValue(cs.CropId, out var cd)
                    && s.Inventory.Room(_db, cd.Yield.Item) < cd.Yield.Max) { Fail("Inventory full."); return; }
                Farm(s, msg, t.X, t.Y, w => _farming.Harvest(w, t.X, t.Y), r =>
                {
                    if (r.Yield is { } y)
                    {
                        var total = y.Count;
                        var doubleChance = PlayerMasteries.ComputeBonuses(_db, p).DoubleHarvestChance;
                        if (doubleChance > 0 && PlayerMasteries.RollChance(world, p, doubleChance, MasteryRollSalts.DoubleHarvest)
                            && s.Inventory.Room(_db, y.ItemId) >= y.Count * 2)
                        {
                            total = y.Count * 2;
                        }
                        s.Inventory.Add(_db, y.ItemId, total);
                    }
                }, masteryAction: "harvest");
                return;
            case UpgradeToolIntent t: UpgradeTool(s, msg, t); return;
            case AreaTillIntent t: AreaCommand(s, msg, t.Xs, t.Ys, tiles => AreaFarming.Till(world, _farming, _db, p, tiles, _opt.InteractRange), false, "till"); return;
            case AreaPlantIntent t: AreaPlant(s, msg, t); return;
            case AreaWaterIntent t:
            {
                var dryTiles = 0;
                AreaCommand(s, msg, t.Xs, t.Ys, tiles =>
                {
                    dryTiles = tiles.Count(c => World.InBounds(c.X, c.Y) && world.TryGetCrop(c.X, c.Y, out var cropBefore) && cropBefore.Moisture <= 0);
                    return AreaFarming.Water(world, _farming, _db, p, tiles, _opt.InteractRange);
                }, false, "water", () => dryTiles);
                return;
            }
            case GatherNodeIntent t: Gather(s, msg, t); return;
            case PlantSaplingIntent t: PlantSapling(s, msg, t); return;
            case StationLoadIntent t: Station(s, msg, t.StationId, (st, inv) => _stations.LoadInput(st, inv, t.Item ?? "", t.N)); return;
            case StationStartIntent t:
                if (!CheckMasteryUnlock(p, t.Recipe ?? "", out var recipeLock)) { Fail(recipeLock); return; }
                Station(s, msg, t.StationId, (st, _) => _stations.StartRecipe(st, t.Recipe ?? "", p.Id), persist: false);
                return;
            case StationCollectIntent t: Station(s, msg, t.StationId, (st, inv) => _stations.CollectOutput(st, inv)); return;
            case StationRefuelIntent t: Station(s, msg, t.StationId, (st, inv) => _stations.Refuel(st, inv)); return;
            case FetchWaterIntent t: Station(s, msg, t.StationId, (st, inv) => _stations.FetchWater(st, inv)); return;
            case StockpileTransferIntent t: Transfer(s, msg, t); return;
            case PlaceStationIntent t: PlaceStation(s, msg, t); return;
            case PlaceStockpileIntent t: PlaceStockpile(s, msg, t); return;
            case HireWorkerIntent t: Hire(s, msg, t); return;
            case BuyItemIntent t: BuyItem(s, msg, t); return;
            case BuyTechIntent t: BuyTech(s, msg, t); return;
            case FulfillContractIntent t: FulfillContract(s, msg, t); return;
            case DeliverFavorIntent t: DeliverFavor(s, msg, t); return;
            case SetWorkerPriorityIntent t: SetPriority(s, msg, t); return;
            case AddBillIntent t: AddBill(s, msg, t); return;
            case BillControlIntent t: ControlBill(s, msg, t); return;
            case SetStockpilePriorityIntent t: SetStockpilePriority(s, msg, t); return;
            case CreateRouteIntent t: CreateRoute(s, msg, t); return;
            case DeleteRouteIntent t: DeleteRoute(s, msg, t); return;
            case PinRouteIntent t: PinRoute(s, msg, t); return;
            case SendErrandIntent t: SendErrand(s, msg, t); return;
            case PlaceSiteIntent t: PlaceSite(s, msg, t); return;
            case StartSiteIntent t: StartSite(s, msg, t); return;
            case SiteDeliverIntent t: DeliverToSite(s, msg, t); return;
            case SiteBuildIntent t: BuildSite(s, msg, t); return;
            case CancelSiteIntent t: CancelSite(s, msg, t); return;
            case RespawnIntent: Respawn(s, msg); return;
            case EvolveIntent t: Evolve(s, msg, t); return;
            case FitPartIntent t: FitPart(s, msg, t); return;
            case PlaceLightIntent t: PlaceLight(s, msg, t); return;
            case TendLightIntent t: TendLight(s, msg, t); return;
            case PlaceFarmObjectIntent t: PlaceFarmObject(s, msg, t); return;
            case RemoveFarmObjectIntent t: RemoveFarmObject(s, msg, t); return;
            case OpenShortcutIntent t: OpenShortcut(s, msg, t); return;
            case UseBombIntent t: UseBomb(s, msg, t); return;
            case PlaceMinecartIntent t: PlaceMinecart(s, msg, t); return;
            case RemoveRailObjectIntent t: RemoveRailObject(s, msg, t); return;
            case BoardCartIntent t: BoardCart(s, msg, t); return;
            case DismountCartIntent: DismountCart(s, msg); return;
            case CallCartIntent t: CallCart(s, msg, t); return;
            default:
                if (ApplyM3bIntent(world, s, msg)) return;
                Fail("Unknown command.", CommandStatus.Invalid);
                return;
        }
    }

    /// <summary>Chebyshev distance from the player's tile to the nearest tile of a (x,y,w,h) footprint.</summary>
    private static int DistanceTo(Session s, int x, int y, int w, int h)
    {
        var dx = Math.Max(Math.Max(x - s.Player!.X, s.Player.X - (x + w - 1)), 0);
        var dy = Math.Max(Math.Max(y - s.Player.Y, s.Player.Y - (y + h - 1)), 0);
        return Math.Max(dx, dy);
    }

    private bool TryFindStation(Session s, CommandMsg msg, ulong id, out Entity station)
    {
        station = null!;
        if (!World.TryGetEntity(new EntityId(id), out var e) || !Workstations.IsStation(e) || !_db.Workstations.TryGetValue(e.Def!, out var def))
        { Ack(s, msg.ClientSeq, CommandStatus.Invalid, "Unknown station."); return false; }
        if (DistanceTo(s, e.X, e.Y, def.Size[0], def.Size[1]) > _opt.InteractRange)
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Too far away."); return false; }
        station = e;
        return true;
    }

    private void Station(Session s, CommandMsg msg, ulong id, Func<Entity, Inventory, StationResult> op, bool persist = true)
    {
        if (!TryFindStation(s, msg, id, out var st)) return;
        var r = op(st, s.Inventory);
        if (!r.Ok) { Ack(s, msg.ClientSeq, CommandStatus.Rejected, r.Status.ToString()); return; }
        if (persist) { PersistInventory(s); SendInventory(s); }
        Ack(s, msg.ClientSeq, CommandStatus.Ok);
    }

    private void Transfer(Session s, CommandMsg msg, StockpileTransferIntent t)
    {
        if (!World.TryGetEntity(new EntityId(t.StockpileId), out var e) || !Stockpiles.IsStockpile(e) || t.N < 1 || !_db.Items.ContainsKey(t.Item ?? ""))
        { Ack(s, msg.ClientSeq, CommandStatus.Invalid, "Unknown stockpile or item."); return; }
        var item = t.Item!;
        var zone = Stockpiles.GetState(e);
        if (DistanceTo(s, e.X, e.Y, zone.W, zone.H) > _opt.InteractRange) { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Too far away."); return; }
        if (t.Deposit)
        {
            if (!Stockpiles.Accepts(_db, zone, item)) { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Stockpile does not accept this item."); return; }
            if (s.Inventory.MoveTo(_db, zone.Items, item, t.N) <= 0) { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Nothing to deposit or no room."); return; }
        }
        else
        {
            if (zone.Items.Count(item) <= 0) { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Nothing to withdraw."); return; }
            if (zone.Items.MoveTo(_db, s.Inventory, item, t.N) <= 0) { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Inventory full."); return; }
        }
        Stockpiles.SetState(e, zone);
        PersistInventory(s); SendInventory(s);
        Ack(s, msg.ClientSeq, CommandStatus.Ok);
    }

    private void PlaceStation(Session s, CommandMsg msg, PlaceStationIntent t)
    {
        if (!_db.Workstations.TryGetValue(t.Def ?? "", out var def) || !World.InBounds(t.X, t.Y)) { Ack(s, msg.ClientSeq, CommandStatus.Invalid, "Unknown station type or bad position."); return; }
        if (_db.FarmObjects.TryGetValue(t.Def ?? "", out var farmObj) && farmObj.Kind is "hive" or "tapper" or "drill" or "fish_pond") { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Must be placed as a farm object."); return; }
        if (DistanceTo(s, t.X, t.Y, def.Size[0], def.Size[1]) > _opt.InteractRange) { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Too far away."); return; }
        if (!CheckMasteryUnlock(s.Player!, t.Def!, out var lockError)) { Ack(s, msg.ClientSeq, CommandStatus.Rejected, lockError); return; }
        if (Workstations.All(World).Count(e => !IsStationFarmObject(e)) >= _opt.MaxStations) { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Station limit reached."); return; }
        if (Stockpiles.All(World).Any(z => { var zs = Stockpiles.GetState(z); return Stockpiles.Overlaps(t.X, t.Y, def.Size[0], def.Size[1], z.X, z.Y, zs.W, zs.H); }))
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Blocked by a stockpile."); return; }
        if (Workstations.Place(World, _db, t.Def!, t.X, t.Y) is null) { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Cannot place here."); return; }
        Ack(s, msg.ClientSeq, CommandStatus.Ok);
    }

    private void PlaceStockpile(Session s, CommandMsg msg, PlaceStockpileIntent t)
    {
        if (t.W < 1 || t.H < 1 || t.W > _opt.MaxStockpileEdge || t.H > _opt.MaxStockpileEdge || !World.InBounds(t.X, t.Y)) { Ack(s, msg.ClientSeq, CommandStatus.Invalid, "Bad stockpile size or position."); return; }
        if (DistanceTo(s, t.X, t.Y, t.W, t.H) > _opt.InteractRange) { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Too far away."); return; }
        if (Stockpiles.All(World).Count() >= _opt.MaxStockpiles) { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Stockpile limit reached."); return; }
        if (Stockpiles.Create(World, _db, t.X, t.Y, t.W, t.H) is null) { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Cannot place here."); return; }
        Ack(s, msg.ClientSeq, CommandStatus.Ok);
    }

    private void Hire(Session s, CommandMsg msg, HireWorkerIntent t)
    {
        if (Workers.All(World).Count() >= _opt.MaxWorkers) { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Worker limit reached."); return; }
        if (Workers.Purchase(World, _db, t.Species ?? "", s.Player!.X, s.Player.Y) is null) { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Not for sale or not enough coins."); return; }
        foreach (var o in _sessions.Values.Where(o => o.Authed)) SendInventory(o); // treasury changed
        Ack(s, msg.ClientSeq, CommandStatus.Ok);
    }

    /// <summary>
    /// Hands-on crafting: a run started by a player (no bill) advances every tick at the base work rate while any
    /// player stands within interact range, so crafting takes real sim time just like worker runs.
    /// </summary>
    private void WorkHandsOn()
    {
        foreach (var e in Workstations.All(World).ToList())
        {
            var st = Workstations.GetState(e);
            if (st.Run is null || st.Run.Bill.IsValid || st.Workers.Count > 0) continue;
            var def = _db.Workstations[e.Def!];
            if (!_sessions.Values.Any(o => o.Authed && o.Player is not null && DistanceTo(o, e.X, e.Y, def.Size[0], def.Size[1]) <= _opt.InteractRange)) continue;
            AdvanceHandsOnRun(e, st);
        }
    }

    private void Farm(Session s, CommandMsg msg, int x, int y, Func<World, FarmResult> op, Action<FarmResult>? onOk = null, string? masteryAction = null)
    {
        var p = s.Player!;
        if (!World.InBounds(x, y)) { Ack(s, msg.ClientSeq, CommandStatus.Invalid, "Out of bounds."); return; }
        // p.X/p.Y are the tile derived from the sub-tile position.
        if (Math.Max(Math.Abs(x - p.X), Math.Abs(y - p.Y)) > _opt.InteractRange) { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Too far away."); return; }
        var r = op(World);
        if (!r.Ok) { Ack(s, msg.ClientSeq, CommandStatus.Rejected, r.Error.ToString()); return; }
        var granted = masteryAction is not null && GrantMasteryAction(s, MasteryIds.Farming, masteryAction);
        if (onOk is not null) { onOk(r); PersistInventory(s); SendInventory(s); }
        else if (granted) SendInventory(s);
        Ack(s, msg.ClientSeq, CommandStatus.Ok);
    }

    private void PersistInventory(Session s)
    {
        if (s.Player?.Data is { } d) d["inventory"] = JsonSerializer.SerializeToNode(s.Inventory, Json);
    }

    private void SendInventory(Session s)
    {
        var m = new InventorySync();
        m.Treasury = World.Treasury;
        foreach (var g in s.Inventory.Stacks.GroupBy(x => x.Item)) { m.Items.Add(g.Key); m.Counts.Add(g.Sum(x => x.N)); }
        FillToolTiers(s, m);
        FillMasteries(s, m);
        FillQualityStacks(s, m);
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
        SendEconomy(s);
        SendM3b(s);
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
                snap.Players.Add(new PlayerSnapshot { Slot = o.Slot, Name = o.Name, X = o.PosX, Y = o.PosY, LastMoveSeq = o.LastMoveSeq, RidingCartId = o.RidingCartId.Value, MountedId = MountRules.GetMounted(o.Player) ?? "" });
            }
            foreach (var g in _ghosts.Values)
            {
                var gc = ChunkCoord.FromTile(g.X / WorldConstants.SubTile, g.Y / WorldConstants.SubTile);
                if (Math.Max(Math.Abs(gc.X - center.X), Math.Abs(gc.Y - center.Y)) > _opt.InterestRadius) continue;
                snap.Players.Add(new PlayerSnapshot { Slot = g.Slot, Name = g.Name, X = g.X, Y = g.Y, LastMoveSeq = g.LastMoveSeq });
            }
            snap.Day = World.Clock.Day;
            snap.TickOfDay = World.Clock.TickOfDay;
            foreach (var w in Workers.All(World))
            {
                var wc = ChunkCoord.FromTile(w.X, w.Y);
                if (Math.Max(Math.Abs(wc.X - center.X), Math.Abs(wc.Y - center.Y)) > _opt.InterestRadius) continue;
                var ws = Workers.GetState(w);
                snap.Workers.Add(new WorkerSnapshot { Id = w.Id.Value, Species = w.Def ?? "", Name = ws.Name, X = w.X, Y = w.Y, Activity = ws.Activity, CarryItem = ws.Carry?.Item ?? "", CarryN = ws.Carry?.N ?? 0, Priorities = PriorityCounts(ws), Stage = ws.StageId, EligibleStage = ws.EligibleStage, LeadingBranch = ws.LeadingBranch, Parts = PartSnapshot(w.Def ?? "", ws), KeepsakeItem = ws.KeepsakeItem ?? "", PinnedRoute = ws.PinnedRoute.Value, CanErrand = Errands.Check(World, _db, w) == ErrandError.None });
            }
            foreach (var lv in LivestockSystem.All(World))
            {
                var lc = ChunkCoord.FromTile(lv.X, lv.Y);
                if (Math.Max(Math.Abs(lc.X - center.X), Math.Abs(lc.Y - center.Y)) > _opt.InterestRadius) continue;
                var ls = LivestockSystem.GetState(lv);
                snap.Livestock.Add(new LivestockSnapshot { Id = lv.Id.Value, Species = ls.Species, X = lv.X, Y = lv.Y, Wild = ls.Wild, Rare = ls.Rare, PenId = ls.PenId, Fed = ls.FedTicksRemaining > 0, StoredProduce = ls.StoredProduce, LeashedToPlayerId = ls.LeashedToPlayerId });
            }
            foreach (var ins in World.TransientInsects)
            {
                var ic = ChunkCoord.FromTile(ins.X, ins.Y);
                if (Math.Max(Math.Abs(ic.X - center.X), Math.Abs(ic.Y - center.Y)) > _opt.InterestRadius) continue;
                snap.Insects.Add(new InsectSnapshot { SpawnId = ins.SpawnId, InsectId = ins.InsectId, X = ins.X, Y = ins.Y });
            }
            _transport.Send(s.Peer, snap.Serialize(), reliable: false);
            SendStructures(s, interest);
        }
    }

    private (List<(ChunkCoord C, StationSnapshot S)> Stations, List<(ChunkCoord C, StockpileSnapshot S)> Stockpiles) Structures()
    {
        if (_structCache is { } cached) return cached;
        var stations = new List<(ChunkCoord, StationSnapshot)>();
        var stockpiles = new List<(ChunkCoord, StockpileSnapshot)>();
        static List<ItemCount> Counts(Inventory inv) =>
            inv.Stacks.GroupBy(x => x.Item).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => new ItemCount { Item = g.Key, N = g.Sum(x => x.N) }).ToList();
        foreach (var e in World.Entities)
        {
            var c = ChunkCoord.FromTile(e.X, e.Y);
            if (Workstations.IsStation(e))
            {
                var st = Workstations.GetState(e);
                var pct = 0;
                if (st.Run is not null && _db.Recipes.TryGetValue(st.Run.Recipe, out var rd) && rd.WorkUnits > 0)
                    pct = (int)Math.Clamp(st.Run.Progress / rd.WorkUnits * 100, 0, 100);
                stations.Add((c, new StationSnapshot
                {
                    Id = e.Id.Value, Def = e.Def!, X = e.X, Y = e.Y, Input = Counts(st.Input), Output = Counts(st.Output),
                    Run = st.Run?.Recipe ?? "", RunPercent = pct, Fuel = (int)Math.Round(st.Fuel),
                    Workers = st.Workers.Select(w => w.Value).ToList(),
                    Bills = st.Bills.Select(b => new BillSnapshot { Id = b.Id.Value, Recipe = b.Recipe, Mode = b.Mode, Target = b.Target, Done = b.Done, Paused = b.Paused, Block = (int)b.Block }).ToList(),
                }));
            }
            else if (Stockpiles.IsStockpile(e))
            {
                var z = Stockpiles.GetState(e);
                stockpiles.Add((c, new StockpileSnapshot { Id = e.Id.Value, X = e.X, Y = e.Y, W = z.W, H = z.H, Priority = z.Priority, Items = Counts(z.Items) }));
            }
        }
        return (_structCache = (stations, stockpiles)).Value;
    }

    private void SendStructures(Session s, HashSet<ChunkCoord> interest)
    {
        var (stations, stockpiles) = Structures();
        var (sites, beds) = ConstructionSnapshots(interest);
        var msg = new StructureSync
        {
            Sites = sites, Beds = beds,
            Stations = stations.Where(x => interest.Contains(x.C)).Select(x => x.S).ToList(),
            Stockpiles = stockpiles.Where(x => interest.Contains(x.C)).Select(x => x.S).ToList(),
            Nodes = NodeSnapshots(interest),
            Buildings = BuildingSnapshots(interest),
            Lights = LightSnapshots(interest),
            Routes = RouteSnapshots(),
            FarmObjects = FarmObjectSnapshots(interest),
            Shortcuts = ShortcutSnapshots(),
            Rails = RailSnapshots(interest),
            RailStops = RailStopSnapshots(interest),
            Minecarts = MinecartSnapshots(interest),
        };
        var bytes = msg.Serialize(); // Tick is 0 here: it must not make every comparison differ
        if (s.LastStructures is not null && bytes.AsSpan().SequenceEqual(s.LastStructures)) return;
        s.LastStructures = bytes;
        msg.Tick = Tick;
        _transport.Send(s.Peer, msg.Serialize(), reliable: true);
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
