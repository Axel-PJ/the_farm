# ADR-002 — Authoritative Client/Server Model

> **Status:** Accepted · Spike 0 verified · **Owner:** `tech-lead`
> Depends on [ADR-001](./ADR-001-engine-and-language.md).

## Decisions
| Area | Decision |
|---|---|
| Topology | One server codebase (`Farm.Server`), three launch modes (below). |
| Authority | Server owns **all** game state. Clients send *intents*; the server validates and applies. |
| Transport | Custom **`ITransport`** abstraction. **ENet** implementation for network (server: xENet; client: Godot's `ENetConnection`; see ADR-001 Spike 0), **in-memory** implementation for solo. No Godot `MultiplayerAPI` RPCs (node-bound, string-named, requires a scene tree). |
| Serialization | **MessagePack** for all `Farm.Protocol` messages. |
| Player cap | 4 players. |
| World size (M1) | **256×256 tiles**, stored as **sparse 16×16 chunks** so the world can grow later without a rewrite. |
| Identity | **Per-save player ID** (see below) + optional server password. |

## Launch Modes
1. **Integrated (solo):** server in-process, in-memory `ITransport` (same code path as multiplayer, no socket).
2. **Host-from-save:** integrated server plus an ENet listener.
3. **Dedicated:** plain .NET console app (`Farm.Dedicated`) hosting `Farm.Server` on a common save. M1 connects by **direct IP/LAN** only; relay/Steam deferred behind `ITransport`.

## Simulation & Replication
- `Farm.Sim` runs on a **fixed tick** with no scene-tree dependency. Target 20 Hz (tune in Spike 0).
- **Reliable deltas** for tiles, structures, inventory, stockpiles, bills, treasury.
- **Unreliable snapshots + interpolation** for players and workers.
- **Join:** chunked full snapshot, then deltas.
- **Prediction:** local player movement only. No prediction for farm actions.
- **Hauler/worker AI** runs server-only; clients just render replicated positions.

## Handshake & Versioning
- Handshake carries protocol version, **content hash**, client ID, display name, and server password (if set).
- Mismatched protocol version or content hash → clean rejection with a readable message.

## Player Identity
- Client generates a random secret ID once per install and stores it in local config.
- Sent in the handshake. Server stores only a **hash** of it in the save, mapped to a player slot.
- **Known ID** → player gets their existing character. **Unknown ID** → new slot if the server is not full.
- All character data (inventory, position, etc.) lives **only** in the server save. The client owns only the key.
- Same ID connecting twice → reject the second connection (or kick the first; decide at implementation).
- **Lost ID / new PC:** host can reassign a slot to a new ID via an admin action.
- Display name is separate from the ID and freely changeable.
- **Server password** (optional) protects dedicated and hosted servers against slot-claiming.

- **Transport security (M1):** the handshake `ClientSecret` and server password travel **unencrypted** over ENet. Acceptable for LAN/friends play; relay and encryption are deferred behind `ITransport`.
- **Movement (Step 5):** positions are fixed-point sub-tile ints (`WorldConstants.SubTile` = 16 units/tile). Clients send a per-tick `MoveInput {seq, dirX, dirY}`; the server consumes one per tick, normalises, integrates at `max_speed` (default 5 tiles/s) and clamps to the world. No per-move ack: the last processed `seq` rides in the player's snapshot for client prediction/reconcile. No tile collision yet.

## Time, Sleep & Offline
- Server owns the world clock. Co-op sleep % (`playersSleepingPercentage`) is a server rule that fast-forwards time.
- **Offline sim** = the same tick loop with 0 clients at a configurable rate. Modes:
  - `paused`
  - `bills_and_projects` (**default**): seasons and merchant timers frozen; runs only until queued bills / stockpile caps / projects complete, or a safe offline cap is hit.
  - `slow_continuous`
- Server records events for the **Morning Town Ledger** recap.

## Commands & Resync
- **Commands (C→S)**, each with a `client_seq`: move input, interact, till/plant/water/harvest, place/remove, transfer item, set bill, set stockpile filter, assign/pin worker, sleep on/off.
- Chunk-interest-based delta snapshots at 10–20 Hz; full chunk on interest enter. A client can request a chunk/world **resync** on desync.
- Treasury and stockpiles are server singletons mutated only via validated commands.

## Saves
- Versioned, chunked, **server-only**. Clients never read or write it.
- Directory layout: `world.json.gz` (meta, clock, treasury, tech, ledger), `chunks/x_y.bin` (tiles, crops), `entities.json.gz` (workers, stations, stockpiles, bills, players).
- `schema_version` + ordered migrations. Atomic writes (temp + rename), rolling backups, autosave every N minutes and on shutdown.
- Includes the worker `age_days` / `stage_id` hook for M2.

## Server Config (`server.toml`)
`sleep_percentage` (default 50), `offline_sim_mode` (default `bills_and_projects`), `offline_speed_mult` (0.25), `offline_max_hours` (8), `max_players` (≤4), `tick_rate` (20), `password`, `save_path`.

## Reconnect & Drops
- Dropped client: character stays in the world for a short grace period, then is removed to its saved state. Reconnect with the same ID restores it.

## Anti-Cheat Stance
- Server validates every intent (range, ownership, resources). No trust in client state. Full anti-cheat is out of scope.

## Open Items
- ~~Tick rate, snapshot rate, per-tick pathfinding budget~~ — **resolved (Spike 0 defaults; re-tune with real load in M1):**
  - Sim tick **20 Hz** (`SimClock.DefaultTickRateHz`, `server.toml: tick_rate`).
  - Reliable deltas flush **every tick** (20 Hz); unreliable player/worker snapshots every **2nd tick (10 Hz)** with client-side interpolation. Both inside the 10–20 Hz band above.
  - Pathfinding budget: **≤ 2 ms per tick**, amortised (queue path requests, resume next tick). Not yet measured under load — first real number comes with workers (M1 later steps).
  - Wire reliability is channel-based: channel 0 reliable ordered, channel 1 unreliable.
- Wire vs save format boundaries (MessagePack on the wire; JSON/binary on disk) — revisit if saves get large.
- ~~Duplicate-ID policy (reject new vs kick old).~~ — **resolved (Step 5): reject the newcomer**; the existing session is untouched.
- Workstation + Bill + Worker data schema → [ADR-003](./ADR-003-workstation-bill-worker-schema.md). Tick order, jobs and offline details → [ADR-004](./ADR-004-simulation-and-logistics.md).

## Step 10 — Hosting, Drops & Soak (implemented)
- **`server.toml`** is parsed by `ServerConfig` (flat `key = value`; unknown keys and out-of-range values are errors that name the line). Besides the ADR keys it takes `port`, `bind`, `autosave_minutes` (default 5; `0` = off) and `disconnect_grace_seconds` (default 30). `sleep_percentage` / `offline_*` feed Step 8's `TimeRules`. `server.example.toml` documents every key. `Farm.Dedicated --config PATH` (or `./server.toml`) plus CLI overrides; stdin admin console (`players`, `candidates`, `reassign`, `save`, `status`, `stop`); SIGINT/SIGTERM/SIGHUP → graceful shutdown with a final save.
- **`ServerHost`** is the one server runtime (world load/save, tick loop, `GameServer`, autosave, shutdown save) shared by the dedicated console, host-from-save (`LanHost`: in-memory local client + ENet listener through `CompositeServerTransport`; `max_players` counts the host) and the soak test. A failed save is logged and counted, never fatal.
- **Grace period:** a dropped player's character stays visible and stationary for `disconnect_grace_seconds`, then is parked at its saved state (the character entity, inventory and position always live in the save). Reconnecting with the same id hash — inside or after the grace window, or after a server restart — restores slot, inventory and position. Duplicate id while connected: newcomer rejected (unchanged).
- **Lost ID / new PC:** `reassign <slot> <idhash|#n> [force]` rebinds a character to a new identity hash. Identities turned away with `ServerFull` are remembered (bounded) so the host can pick them with `#n` instead of copying a hash. An online owner needs `force` (kicks them).
- **Soak (ADR-005):** `SoakTests` runs 4 bot clients over xENet loopback against a real `ServerHost` for 36,000 ticks (30 sim-minutes), with a grace-window reconnect, a parked reconnect, periodic saves and a server restart from the save; it asserts no entity/heap growth after warm-up, replica convergence, p99 server tick < 25 ms and save/reconnect integrity.
