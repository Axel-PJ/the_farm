# ADR-002 — Authoritative Client/Server Model

> **Status:** Accepted (pending Spike 0 verification) · **Owner:** `tech-lead`
> Depends on [ADR-001](./ADR-001-engine-and-language.md).

## Decisions
| Area | Decision |
|---|---|
| Topology | One server codebase (`Farm.Server`), three launch modes (below). |
| Authority | Server owns **all** game state. Clients send *intents*; the server validates and applies. |
| Transport | Custom **`ITransport`** abstraction. **ENet** implementation for network, **in-memory** implementation for solo. No Godot `MultiplayerAPI` RPCs (node-bound, string-named, requires a scene tree). |
| Serialization | **MessagePack** for all `Farm.Protocol` messages. |
| Player cap | 4 players. |
| World size (M1) | **256×256 tiles**, stored as **sparse 16×16 chunks** so the world can grow later without a rewrite. |
| Identity | **Per-save player ID** (see below) + optional server password. |

## Launch Modes
1. **Integrated (solo):** server in-process, in-memory `ITransport` (same code path as multiplayer, no socket).
2. **Host-from-save:** integrated server plus an ENet listener.
3. **Dedicated:** headless Godot export (`Farm.Dedicated`) hosting `Farm.Server`, on a common save.

## Simulation & Replication
- `Farm.Sim` runs on a **fixed tick** with no scene-tree dependency. Target 20 Hz (tune in Spike 0).
- **Reliable deltas** for tiles, structures, inventory, stockpiles, bills, treasury.
- **Unreliable snapshots + interpolation** for players and workers.
- **Join:** chunked full snapshot, then deltas.
- **Prediction:** local player movement only. No prediction for farm actions.
- **Hauler/worker AI** runs server-only; clients just render replicated positions.

## Handshake & Versioning
- Handshake carries protocol version, client ID, display name, and server password (if set).
- Mismatched protocol version → clean rejection with a readable message.

## Player Identity
- Client generates a random secret ID once per install and stores it in local config.
- Sent in the handshake. Server stores only a **hash** of it in the save, mapped to a player slot.
- **Known ID** → player gets their existing character. **Unknown ID** → new slot if the server is not full.
- All character data (inventory, position, etc.) lives **only** in the server save. The client owns only the key.
- Same ID connecting twice → reject the second connection (or kick the first; decide at implementation).
- **Lost ID / new PC:** host can reassign a slot to a new ID via an admin action.
- Display name is separate from the ID and freely changeable.
- **Server password** (optional) protects dedicated and hosted servers against slot-claiming.

## Time, Sleep & Offline
- Server owns the world clock. Co-op sleep % (`playersSleepingPercentage`) is a server rule that fast-forwards time.
- **Offline sim** = the same tick loop with 0 clients at a configurable rate. Modes:
  - `paused`
  - `bills_and_projects` (**default**): seasons and merchant timers frozen; runs only until queued bills / stockpile caps / projects complete, or a safe offline cap is hit.
  - `slow_continuous`
- Server records events for the **Morning Town Ledger** recap.

## Saves
- Versioned, chunked, **server-only** format. Clients never read or write it.
- Includes worker `age/stage` hook for M2.
- Format (binary vs JSON) and migration strategy: open, see below.

## Reconnect & Drops
- Dropped client: character stays in the world for a short grace period, then is removed to its saved state. Reconnect with the same ID restores it.

## Anti-Cheat Stance
- Server validates every intent (range, ownership, resources). No trust in client state. Full anti-cheat is out of scope.

## Open Items
- Tick rate, snapshot rate, and per-tick pathfinding budget (tune in Spike 0).
- Save format (binary vs JSON) and migration strategy.
- Offline sim rate and how "bills finished" is detected.
- Duplicate-ID policy (reject new vs kick old).
- Workstation + Bill + Worker data schema → ADR-003.
