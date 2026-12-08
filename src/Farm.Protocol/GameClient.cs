using Farm.Sim;

namespace Farm.Protocol;

public enum ClientState { Connecting, Handshaking, Connected, Rejected, Disconnected }

/// <summary>
/// Godot-free client session: handshake, intent sending (with <c>client_seq</c>), and the replicated world view.
/// Used by the Godot client (solo and multiplayer alike), headless bots and the net tests. Never trusts a delta
/// stream blindly: a missing/out-of-order delta triggers a chunk resync request.
/// </summary>
public sealed class GameClient : IDisposable
{
    private readonly IClientTransport _transport;
    private readonly Hello _hello;
    private readonly HashSet<ChunkCoord> _awaitingFull = [];
    private uint _nextSeq = 1;
    private uint _nextMoveSeq = 1;
    private long _lastSnapshotTick = -1;
    private long _lastStructureTick = -1;

    public GameClient(IClientTransport transport, string contentHash, string clientSecret, string displayName,
        string? password = null, int protocolVersion = ProtocolInfo.Version)
    {
        _transport = transport;
        _hello = new Hello { ProtocolVersion = protocolVersion, ContentHash = contentHash, ClientSecret = clientSecret, DisplayName = displayName, Password = password };
        transport.Connected += () => { State = ClientState.Handshaking; SendMessage(_hello); };
        transport.Disconnected += () => { if (State != ClientState.Rejected) State = ClientState.Disconnected; };
        transport.PacketReceived += OnPacket;
    }

    public ClientState State { get; private set; } = ClientState.Connecting;
    public Reject? Rejection { get; private set; }
    public int Slot { get; private set; } = -1;
    public ulong PlayerEntityId { get; private set; }
    public int TickRateHz { get; private set; }
    public long ServerTick { get; private set; }
    /// <summary>Authoritative position in sub-tile units.</summary>
    public int X { get; private set; }
    public int Y { get; private set; }
    public int TileX => X / WorldConstants.SubTile;
    public int TileY => Y / WorldConstants.SubTile;
    /// <summary>Last move seq the server has applied (from our snapshot); inputs above it are still unconfirmed.</summary>
    public uint LastProcessedMoveSeq { get; private set; }
    /// <summary>Minecart entity id this player is riding (0 = on foot).</summary>
    public ulong RidingCartId { get; private set; }
    public bool IsRidingCart => RidingCartId != 0;
    /// <summary>Active mount id for this player ("" = on foot; M3b, ADR-009).</summary>
    public string MountedId { get; private set; } = "";
    public IReadOnlyList<PlayerSnapshot> Players { get; private set; } = [];
    public IReadOnlyList<WorkerSnapshot> Workers { get; private set; } = [];
    public IReadOnlyList<LivestockSnapshot> Livestock { get; private set; } = [];
    public IReadOnlyList<InsectSnapshot> Insects { get; private set; } = [];
    public FishingStateMsg? FishingState { get; private set; }
    public int SealSardines { get; private set; }
    public HashSet<int> SealClaimed { get; } = [];
    public HashSet<string> MuseumDonated { get; } = new(StringComparer.Ordinal);
    public HashSet<string> MuseumClaimed { get; } = new(StringComparer.Ordinal);
    public HashSet<string> UnlockedLivestock { get; } = new(StringComparer.Ordinal);
    public HashSet<string> UnlockedMounts { get; } = new(StringComparer.Ordinal);
    /// <summary>Deterministic island seed received from the server (shared Port NPC coordinates).</summary>
    public ulong WorldSeed { get; private set; }
    public IReadOnlyList<StationSnapshot> Stations { get; private set; } = [];
    public IReadOnlyList<StockpileSnapshot> Stockpiles { get; private set; } = [];
    /// <summary>Resource nodes (trees, rocks, ore) in interest.</summary>
    public IReadOnlyList<ResourceNodeSnapshot> ResourceNodes { get; private set; } = [];
    /// <summary>This player's current tier id per tool (<c>hoe</c> -> <c>copper</c>); a tool missing here is still on its starter tier.</summary>
    public Dictionary<string, string> ToolTiers { get; } = [];
    /// <summary>This player's raw XP per mastery id (levels, bonuses and unlocks are derived from <c>masteries.json</c>).</summary>
    public Dictionary<string, int> MasteryXp { get; } = [];
    /// <summary>Non-normal culinary quality counts keyed by (item id, quality tag).</summary>
    public Dictionary<(string Item, string Quality), int> QualityInventory { get; } = [];
    public IReadOnlyList<SiteSnapshot> Sites { get; private set; } = [];
    public IReadOnlyList<BedSnapshot> Beds { get; private set; } = [];
    /// <summary>Completed buildings in interest.</summary>
    public IReadOnlyList<BuildingSnapshot> Buildings { get; private set; } = [];
    /// <summary>Cave light sources in interest.</summary>
    public IReadOnlyList<LightSnapshot> Lights { get; private set; } = [];
    /// <summary>Town-wide transport routes.</summary>
    public IReadOnlyList<RouteSnapshot> Routes { get; private set; } = [];
    /// <summary>Placed farm objects (sprinklers and decor) in interest.</summary>
    public IReadOnlyList<FarmObjectSnapshot> FarmObjects { get; private set; } = [];
    /// <summary>Island 1 natural shortcuts and their open state.</summary>
    public IReadOnlyList<ShortcutSnapshot> Shortcuts { get; private set; } = [];
    /// <summary>Mine rails in interest.</summary>
    public IReadOnlyList<RailSnapshot> Rails { get; private set; } = [];
    /// <summary>Mine rail stops in interest.</summary>
    public IReadOnlyList<RailStopSnapshot> RailStops { get; private set; } = [];
    /// <summary>Minecarts in interest.</summary>
    public IReadOnlyList<MinecartSnapshot> Minecarts { get; private set; } = [];
    /// <summary>World clock from the latest snapshot (day 1+, tick of day 0..23,999); defaults to Day 1 06:00 until the first snapshot.</summary>
    public int ClockDay { get; private set; } = 1;
    public int ClockTickOfDay { get; private set; } = 6000;
    /// <summary>Raised for every accepted (non-stale) snapshot, after state is updated. Used by prediction/interpolation buffers.</summary>
    public event Action<EntitySnapshot>? SnapshotReceived;
    /// <summary>Raised for every <see cref="CommandAck"/>.</summary>
    public event Action<CommandAck>? AckReceived;
    public Dictionary<ChunkCoord, ReplicatedChunk> Chunks { get; } = [];
    public Dictionary<string, int> Inventory { get; } = [];
    public long Treasury { get; private set; }
    /// <summary>Unlocked tech flags (view gates such as <c>town_ledger</c>).</summary>
    public HashSet<string> Tech { get; } = [];
    public IReadOnlyList<ContractSnapshot> Contracts { get; private set; } = [];
    public bool HasTech(string tech) => Tech.Contains(tech);
    /// <summary>Favor chains of the NPCs that have arrived.</summary>
    public IReadOnlyList<FavorSnapshot> Favors { get; private set; } = [];
    /// <summary>True once the first <see cref="EconomySync"/> arrived, i.e. <see cref="Tech"/> reflects the server.</summary>
    public bool HasEconomy { get; private set; }
    public Dictionary<uint, CommandAck> Acks { get; } = [];
    /// <summary>True while the server fast-forwards the night (the UI shows a fade).</summary>
    public bool TimeSkipping { get; private set; }
    public int SleepingPlayers { get; private set; }
    public int OnlinePlayers { get; private set; }
    public int WorldDay { get; private set; }
    public int WorldTickOfDay { get; private set; }
    /// <summary>Calendar season 0..3 (spring..winter) from the last <see cref="TimeStatus"/>.</summary>
    public int WorldSeason { get; private set; }
    public int WorldYear { get; private set; } = 1;
    /// <summary>Latest Morning Town Ledger received (null until the server sends one).</summary>
    public MorningLedgerMsg? MorningLedger { get; private set; }
    /// <summary>Resync requests sent (gap detection or explicit).</summary>
    public int ResyncsRequested { get; private set; }
    public int MalformedPackets { get; private set; }

    public void Poll() => _transport.Poll();

    /// <summary>Sends an intent and returns its <c>client_seq</c>; the result arrives later in <see cref="Acks"/>.</summary>
    public uint Send(Intent intent)
    {
        var seq = _nextSeq++;
        SendMessage(new CommandMsg { ClientSeq = seq, Command = intent });
        return seq;
    }

    /// <summary>Sends this tick's movement input (dir components are clamped to -1..1) and returns its seq.</summary>
    public uint SendMove(int dirX, int dirY)
    {
        var seq = _nextMoveSeq++;
        SendMessage(new MoveInput { Seq = seq, DirX = Math.Clamp(dirX, -1, 1), DirY = Math.Clamp(dirY, -1, 1) });
        return seq;
    }

    public void RequestResync(ChunkCoord chunk)
    {
        if (!_awaitingFull.Add(chunk)) return;
        ResyncsRequested++;
        SendMessage(new ResyncRequest { ChunkX = chunk.X, ChunkY = chunk.Y });
    }

    public void RequestFullResync()
    {
        ResyncsRequested++;
        foreach (var c in Chunks.Keys) _awaitingFull.Add(c);
        SendMessage(new ResyncRequest { All = true });
    }

    /// <summary>Sends a raw protocol message on the reliable channel (tools/tests; normal play uses <see cref="Send(Intent)"/>).</summary>
    public void SendMessage(NetMessage m) => _transport.Send(m.Serialize(), reliable: true);

    private void OnPacket(byte[] data, bool reliable)
    {
        if (!NetMessage.TryDecode(data, out var msg) || msg is null) { MalformedPackets++; return; }
        switch (msg)
        {
            case Welcome w:
                State = ClientState.Connected;
                Slot = w.Slot; PlayerEntityId = w.PlayerEntityId; TickRateHz = w.TickRateHz; ServerTick = w.ServerTick; X = w.X; Y = w.Y;
                break;
            case Reject r:
                Rejection = r; State = ClientState.Rejected;
                break;
            case CommandAck a:
                Acks[a.ClientSeq] = a;
                AckReceived?.Invoke(a);
                break;
            case ChunkFull f: OnFull(f); break;
            case ChunkDelta d: OnDelta(d); break;
            case ChunkUnload u:
                var uc = new ChunkCoord(u.ChunkX, u.ChunkY);
                Chunks.Remove(uc); _awaitingFull.Remove(uc);
                break;
            case EntitySnapshot s when State == ClientState.Connected && s.Tick > _lastSnapshotTick && s.Players is not null:
                _lastSnapshotTick = s.Tick;
                Players = s.Players;
                Workers = s.Workers ?? [];
                Livestock = s.Livestock ?? [];
                Insects = s.Insects ?? [];
                ClockDay = Math.Max(1, s.Day);
                ClockTickOfDay = Math.Clamp(s.TickOfDay, 0, 23_999);
                if (s.Players.FirstOrDefault(p => p.Slot == Slot) is { } me) { X = me.X; Y = me.Y; LastProcessedMoveSeq = me.LastMoveSeq; RidingCartId = me.RidingCartId; MountedId = me.MountedId ?? ""; }
                SnapshotReceived?.Invoke(s);
                break;
            case FishingStateMsg fm:
                FishingState = fm.Active ? fm : null;
                break;
            case M3bSync m3b:
                SealSardines = m3b.SealSardines;
                SealClaimed.Clear();
                if (m3b.SealClaimed is not null) foreach (var m in m3b.SealClaimed) SealClaimed.Add(m);
                MuseumDonated.Clear();
                if (m3b.MuseumDonated is not null) foreach (var d in m3b.MuseumDonated) MuseumDonated.Add(d);
                MuseumClaimed.Clear();
                if (m3b.MuseumClaimed is not null) foreach (var r in m3b.MuseumClaimed) MuseumClaimed.Add(r);
                UnlockedLivestock.Clear();
                if (m3b.UnlockedLivestock is not null) foreach (var l in m3b.UnlockedLivestock) UnlockedLivestock.Add(l);
                UnlockedMounts.Clear();
                if (m3b.UnlockedMounts is not null) foreach (var mt in m3b.UnlockedMounts) UnlockedMounts.Add(mt);
                WorldSeed = m3b.WorldSeed;
                break;
            case StructureSync ss when State == ClientState.Connected && ss.Stations is not null && ss.Stockpiles is not null && ss.Tick >= _lastStructureTick:
                _lastStructureTick = ss.Tick;
                Stations = ss.Stations;
                Stockpiles = ss.Stockpiles;
                ResourceNodes = ss.Nodes ?? [];
                Sites = ss.Sites ?? [];
                Beds = ss.Beds ?? [];
                Buildings = ss.Buildings ?? [];
                Lights = ss.Lights ?? [];
                Routes = ss.Routes ?? [];
                FarmObjects = ss.FarmObjects ?? [];
                Shortcuts = ss.Shortcuts ?? [];
                Rails = ss.Rails ?? [];
                RailStops = ss.RailStops ?? [];
                Minecarts = ss.Minecarts ?? [];
                break;
            case TimeStatus ts:
                TimeSkipping = ts.Skipping; SleepingPlayers = ts.Sleeping; OnlinePlayers = ts.Online; WorldDay = ts.Day; WorldTickOfDay = ts.TickOfDay; WorldSeason = Math.Clamp(ts.Season, 0, 3); WorldYear = Math.Max(1, ts.Year);
                break;
            case MorningLedgerMsg ml when ml.ProducedItems is not null && ml.ProducedCounts is not null && ml.ProducedItems.Count == ml.ProducedCounts.Count
                && ml.FuelItems is not null && ml.FuelAmounts is not null && ml.FuelItems.Count == ml.FuelAmounts.Count
                && ml.Lures is not null && ml.BlockedBills is not null && ml.BlockedReasons is not null && ml.BlockedBills.Count == ml.BlockedReasons.Count:
                MorningLedger = ml;
                break;
            case EconomySync eco when eco.Tech is not null && eco.Contracts is not null:
                Treasury = eco.Treasury;
                Tech.Clear();
                foreach (var t in eco.Tech) Tech.Add(t);
                Contracts = eco.Contracts;
                Favors = eco.Favors?.Where(f => f?.Delivered is not null && f.Completed is not null).ToList() ?? [];
                HasEconomy = true;
                break;
            case InventorySync inv when inv.Items is not null && inv.Counts is not null && inv.Items.Count == inv.Counts.Count:
                Treasury = inv.Treasury;
                Inventory.Clear();
                for (var i = 0; i < inv.Items.Count; i++) Inventory[inv.Items[i]] = inv.Counts[i];
                if (inv.ToolIds is not null && inv.ToolTiers is not null && inv.ToolIds.Count == inv.ToolTiers.Count)
                {
                    ToolTiers.Clear();
                    for (var i = 0; i < inv.ToolIds.Count; i++) ToolTiers[inv.ToolIds[i]] = inv.ToolTiers[i];
                }
                if (inv.MasteryIds is not null && inv.MasteryXp is not null && inv.MasteryIds.Count == inv.MasteryXp.Count)
                {
                    MasteryXp.Clear();
                    for (var i = 0; i < inv.MasteryIds.Count; i++) MasteryXp[inv.MasteryIds[i]] = inv.MasteryXp[i];
                }
                if (inv.QualityItemIds is not null && inv.QualityTags is not null && inv.QualityCounts is not null
                    && inv.QualityItemIds.Count == inv.QualityTags.Count && inv.QualityItemIds.Count == inv.QualityCounts.Count)
                {
                    QualityInventory.Clear();
                    for (var i = 0; i < inv.QualityItemIds.Count; i++)
                        QualityInventory[(inv.QualityItemIds[i], inv.QualityTags[i])] = inv.QualityCounts[i];
                }
                break;
        }
    }

    private void OnFull(ChunkFull f)
    {
        var coord = new ChunkCoord(f.ChunkX, f.ChunkY);
        if (!coord.InBounds) { MalformedPackets++; return; }
        var rc = ReplicatedChunk.FromFull(f);
        if (rc is null) { MalformedPackets++; return; }
        Chunks[coord] = rc;
        _awaitingFull.Remove(coord);
        ServerTick = Math.Max(ServerTick, f.Tick);
    }

    private void OnDelta(ChunkDelta d)
    {
        var coord = new ChunkCoord(d.ChunkX, d.ChunkY);
        if (_awaitingFull.Contains(coord)) return; // stale stream; the full snapshot is on its way
        if (!Chunks.TryGetValue(coord, out var chunk) || d.Version != chunk.Version + 1 || !chunk.TryApply(d))
        {
            RequestResync(coord);
            return;
        }
        ServerTick = Math.Max(ServerTick, d.Tick);
    }

    public void Dispose() => _transport.Dispose();
}
