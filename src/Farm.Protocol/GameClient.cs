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
    public IReadOnlyList<PlayerSnapshot> Players { get; private set; } = [];
    public Dictionary<ChunkCoord, ReplicatedChunk> Chunks { get; } = [];
    public Dictionary<string, int> Inventory { get; } = [];
    public Dictionary<uint, CommandAck> Acks { get; } = [];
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
                if (s.Players.FirstOrDefault(p => p.Slot == Slot) is { } me) { X = me.X; Y = me.Y; LastProcessedMoveSeq = me.LastMoveSeq; }
                break;
            case InventorySync inv when inv.Items is not null && inv.Counts is not null && inv.Items.Count == inv.Counts.Count:
                Inventory.Clear();
                for (var i = 0; i < inv.Items.Count; i++) Inventory[inv.Items[i]] = inv.Counts[i];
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
