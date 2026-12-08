using Farm.Sim.Stations;
using Farm.Sim.Time;

namespace Farm.Server;

/// <summary>Server rules (subset of ADR-002 <c>server.toml</c> relevant to the net layer).</summary>
public sealed record ServerOptions
{
    /// <summary>Co-op sleep % and offline sim rules (ADR-002).</summary>
    public TimeRules Time { get; init; } = new();
    public int MaxPlayers { get; init; } = 4;
    /// <summary>Optional shared password; null/empty = open.</summary>
    public string? Password { get; init; }
    /// <summary>Chunks replicated around the player's chunk in each direction (2 = 5x5 chunks).</summary>
    public int InterestRadius { get; init; } = 2;
    /// <summary>Entity snapshots every N ticks (2 @ 20 Hz = 10 Hz); chunk deltas flush every tick.</summary>
    public int SnapshotEveryTicks { get; init; } = 2;
    public int HandshakeTimeoutTicks { get; init; } = 100;
    /// <summary>Ticks to keep a rejected connection open so the Reject message is delivered before the drop.</summary>
    public int RejectCloseDelayTicks { get; init; } = 6;
    public int MaxCommandsPerTick { get; init; } = 16;
    public int MaxPacketBytes { get; init; } = 2048;
    public int InteractRange { get; init; } = 3;
    /// <summary>Server-enforced max walking speed, tiles per second (diagonals are normalised, so no faster).</summary>
    public double MaxSpeedTilesPerSecond { get; init; } = 5.0;
    /// <summary>Queued unprocessed move inputs per player; extra inputs are dropped (one is consumed per tick).</summary>
    public int MaxQueuedMoveInputs { get; init; } = 8;
    public int ResyncCooldownTicks { get; init; } = 10;
    public int InventorySlots { get; init; } = 30;
    /// <summary>Generation seed of a new world; null = drawn at random. Ignored when a save is loaded.</summary>
    public ulong? WorldSeed { get; init; }
    /// <summary>Spawn tile.</summary>
    public int SpawnX { get; init; } = 128;
    public int SpawnY { get; init; } = 128;
    /// <summary>Coins added to the treasury when the very first character of a world is created (solo bootstrap so a worker can be hired).</summary>
    public long StartingTreasury { get; init; }
    /// <summary>Server-side caps on player-placed structures / hired workers (anti-abuse).</summary>
    public int MaxStations { get; init; } = 64;
    public int MaxStockpiles { get; init; } = 64;
    public int MaxWorkers { get; init; } = 16;
    public int MaxLights { get; init; } = 256;
    public int MaxFarmObjects { get; init; } = 512;
    public int MaxRails { get; init; } = 512;
    public int MaxMinecarts { get; init; } = 16;
    /// <summary>Open construction sites allowed at once (build jobs must not starve the board, ADR-006).</summary>
    public int MaxSites { get; init; } = 8;
    /// <summary>Work units one hands-on build swing adds to a site.</summary>
    public double HandBuildUnits { get; init; } = 5;
    public int MaxBillsPerStation { get; init; } = 8;
    public int MaxRoutes { get; init; } = 64;
    /// <summary>Largest stockpile zone edge, tiles.</summary>
    public int MaxStockpileEdge { get; init; } = 8;
    /// <summary>Granted once, when a new character is created.</summary>
    public IReadOnlyList<ItemStack> StartingItems { get; init; } = [];
    /// <summary>A dropped player's character stays in the world (visible, stationary) this long, then is parked at its saved state (ADR-002).</summary>
    public double DisconnectGraceSeconds { get; init; } = 30;
    /// <summary>Max remembered "server full" identities offered to the host's slot-reassignment command.</summary>
    public int MaxReassignCandidates { get; init; } = 8;
}
