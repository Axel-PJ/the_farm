namespace Farm.Protocol;

/// <summary>
/// In-process network for solo (integrated) mode and tests. Packets travel through per-link queues with a fixed
/// latency (in ticks), optional jitter and optional unreliable loss, all driven by a seeded RNG so runs are
/// reproducible. Reliable packets are never lost and stay ordered; unreliable ones may be dropped or reordered.
/// Call <see cref="Advance"/> once per tick.
/// </summary>
public sealed class InMemoryNetwork
{
    internal enum Kind { Connect, Data, Disconnect }

    internal sealed record Item(Kind Kind, long DeliverAt, long Seq, byte[]? Payload, bool Reliable);

    internal sealed class Link(PeerId id, InMemoryClientTransport client)
    {
        public PeerId Id { get; } = id;
        public InMemoryClientTransport Client { get; } = client;
        public List<Item> ToServer { get; } = [];
        public List<Item> ToClient { get; } = [];
        public long LastReliableToServer, LastReliableToClient;
        public bool ServerClosed, ClientClosed;
    }

    private readonly Random _rng;
    private readonly Dictionary<PeerId, Link> _links = [];
    private ulong _nextPeer = 1;
    private long _seq;
    private long _now;

    public InMemoryNetwork(int seed = 1) => _rng = new Random(seed);

    /// <summary>One-way delay in ticks applied to every packet.</summary>
    public int LatencyTicks { get; set; }
    /// <summary>Extra random delay (0..JitterTicks) for unreliable packets only (reliable ordering is preserved).</summary>
    public int JitterTicks { get; set; }
    /// <summary>Probability [0,1] that an unreliable packet is dropped.</summary>
    public double UnreliableLoss { get; set; }
    /// <summary>Test hook: return true to drop a data packet (even a reliable one) to simulate a desync. Args: toServer, reliable, payload.</summary>
    public Func<bool, bool, byte[], bool>? DropFilter { get; set; }

    public long Now => _now;
    public InMemoryServerTransport Server { get; } = new();

    public void Advance() => _now++;

    public InMemoryClientTransport CreateClient()
    {
        var client = new InMemoryClientTransport(this);
        var link = new Link(new PeerId(_nextPeer++), client);
        client.Link = link;
        Server.Network = this;
        _links[link.Id] = link;
        link.ToServer.Add(new Item(Kind.Connect, _now + LatencyTicks, _seq++, null, true));
        link.ToClient.Add(new Item(Kind.Connect, _now + 2 * LatencyTicks, _seq++, null, true));
        return client;
    }

    private void Enqueue(Link link, bool toServer, byte[] payload, bool reliable)
    {
        if (DropFilter?.Invoke(toServer, reliable, payload) == true) return;
        if (!reliable && _rng.NextDouble() < UnreliableLoss) return;
        var at = _now + LatencyTicks + (reliable || JitterTicks <= 0 ? 0 : _rng.Next(JitterTicks + 1));
        if (reliable)
        {
            if (toServer) at = link.LastReliableToServer = Math.Max(at, link.LastReliableToServer);
            else at = link.LastReliableToClient = Math.Max(at, link.LastReliableToClient);
        }
        (toServer ? link.ToServer : link.ToClient).Add(new Item(Kind.Data, at, _seq++, (byte[])payload.Clone(), reliable));
    }

    private static List<Item> TakeDue(List<Item> queue, long now)
    {
        var due = queue.Where(i => i.DeliverAt <= now).OrderBy(i => i.DeliverAt).ThenBy(i => i.Seq).ToList();
        if (due.Count > 0) queue.RemoveAll(i => i.DeliverAt <= now);
        return due;
    }

    // ---- server side ----

    public sealed class InMemoryServerTransport : IServerTransport
    {
        internal InMemoryNetwork? Network;

        public event Action<PeerId>? PeerConnected;
        public event Action<PeerId>? PeerDisconnected;
        public event Action<PeerId, byte[], bool>? PacketReceived;

        public void Poll(int timeoutMs = 0)
        {
            if (Network is null) return;
            foreach (var link in Network._links.Values.OrderBy(l => l.Id.Value).ToList())
            {
                foreach (var item in TakeDue(link.ToServer, Network._now))
                {
                    if (link.ServerClosed) continue;
                    switch (item.Kind)
                    {
                        case Kind.Connect: PeerConnected?.Invoke(link.Id); break;
                        case Kind.Data: PacketReceived?.Invoke(link.Id, item.Payload!, item.Reliable); break;
                        case Kind.Disconnect:
                            link.ServerClosed = true;
                            PeerDisconnected?.Invoke(link.Id);
                            break;
                    }
                }
                if (link.ServerClosed && link.ClientClosed) Network._links.Remove(link.Id);
            }
        }

        public void Send(PeerId peer, byte[] payload, bool reliable)
        {
            if (Network is null || !Network._links.TryGetValue(peer, out var link) || link.ServerClosed) return;
            Network.Enqueue(link, toServer: false, payload, reliable);
        }

        public void Disconnect(PeerId peer)
        {
            if (Network is null || !Network._links.TryGetValue(peer, out var link) || link.ServerClosed) return;
            link.ServerClosed = true;
            link.ToServer.Clear();
            link.ToClient.Add(new Item(Kind.Disconnect, link.LastReliableToClient = Math.Max(Network._now + Network.LatencyTicks, link.LastReliableToClient), Network._seq++, null, true));
            PeerDisconnected?.Invoke(peer);
        }

        public void Dispose() { }
    }

    // ---- client side ----

    public sealed class InMemoryClientTransport(InMemoryNetwork network) : IClientTransport
    {
        internal Link Link = null!;

        public event Action? Connected;
        public event Action? Disconnected;
        public event Action<byte[], bool>? PacketReceived;

        public bool IsConnected { get; private set; }

        /// <summary>The id the server will see for this connection (test convenience).</summary>
        public PeerId PeerId => Link.Id;

        public void Poll(int timeoutMs = 0)
        {
            foreach (var item in TakeDue(Link.ToClient, network._now))
            {
                if (Link.ClientClosed) break;
                switch (item.Kind)
                {
                    case Kind.Connect: IsConnected = true; Connected?.Invoke(); break;
                    case Kind.Data: PacketReceived?.Invoke(item.Payload!, item.Reliable); break;
                    case Kind.Disconnect:
                        IsConnected = false;
                        Link.ClientClosed = true;
                        Disconnected?.Invoke();
                        break;
                }
            }
        }

        public void Send(byte[] payload, bool reliable)
        {
            if (!IsConnected || Link.ClientClosed) return;
            network.Enqueue(Link, toServer: true, payload, reliable);
        }

        public void Disconnect()
        {
            if (Link.ClientClosed) return;
            Link.ClientClosed = true;
            IsConnected = false;
            Link.ToClient.Clear();
            Link.ToServer.Add(new Item(Kind.Disconnect, Link.LastReliableToServer = Math.Max(network._now + network.LatencyTicks, Link.LastReliableToServer), network._seq++, null, true));
            Disconnected?.Invoke();
        }

        public void Dispose() => Disconnect();
    }
}
