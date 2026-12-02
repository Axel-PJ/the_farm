# ADR-004 — Simulation Loop, Logistics Engine & Offline Time

> **Status:** Proposed · **Owner:** `tech-lead`
> Depends on [ADR-002](./ADR-002-client-server-model.md) and [ADR-003](./ADR-003-workstation-bill-worker-schema.md).

## Tick Model
- Fixed **20 Hz** sim tick (50 ms). Rendering interpolates.
- Tick order: `ApplyCommands → Time → Crops → Needs/Upkeep → JobAssign → WorkerMove/Work → Stations → Events → BuildSnapshot`.
- Systems are plain classes over a `World`. Each has a cost budget and can run at a **coarse step** (e.g. 1 s) for fast-forward.
- Entities have a stable `EntityId` (uint64). Tiles and crops live in **16×16 chunk arrays**, not entity objects.
- Budget: tick time < 25 ms (50% of the tick) with 4 players and the M1 worker count.

## Time Constants
20 real min/day = 24,000 ticks = 1,000 ticks per in-game hour. `day` band 06:00–20:00, `night` band 20:00–06:00.

## Needs System (runs before job assignment)
Self-care actions pre-empt job picking, **between jobs only**: eat (food < 0.3), refuel (Golem < 25%), go home at shift end. Unmet needs set `napping` / `idle_unpowered`. These are worker behaviors, not job-board jobs, so there is no special feeder or fueler job.

## Living Logistics Engine (RimWorld-lite)
1. **Work sources** post job offers: runnable bill → `craft`; ripe crop → `harvest`; dry crop → `water`; stockpile mismatch or ground item → `haul` (src → dst, one item type per trip in M1); low fuel → `refuel`.
2. **Assignment:** each idle worker scores offers: `eligible × priority × distance`. Pinned workers consider their station first.
   - **Eligible (hard):** capability ✔, schedule/time band ✔, environment ✔, stage ✔, powered and rested ✔.
3. **Reservation:** the worker claims the target (tile, item, station slot) so no two workers collide. Claims are **released** if the worker becomes ineligible mid-travel (unpowered, napping) or the target disappears. Carried items are dropped into the nearest valid stockpile.
4. **Execution:** state machine `move → work (progress by work_speed) → carry (≤ carry capacity) → deliver`. **Shift end:** the worker finishes the current job, then stops.
5. **Pathfinding:** A* on the tile grid with chunk-level cached walkability. Path requests are budgeted per tick.
6. **Players** take the same jobs by hand; manual and automated paths share the same station-interaction logic (Pillar 1).
7. **Progressive UX** is only a *view gate* (`TechUnlocks` flags). Bills and stockpiles exist from the start.

## Time, Sleep & Offline
- `WorldClock { day, minute, season, tick_count }` is server state.
- **Sleep skip:** when `sleeping_online / online ≥ sleep_percentage`, the server **fast-forwards** to morning by running the sim at coarse steps, so crops, stations and workers advance consistently. Fast-forward is capped per frame; clients show a fade.
- **Offline sim** (0 players connected), controlled by `offline_sim_mode`:
  - `paused`: freeze everything.
  - `bills_and_projects` (**default**): season and merchant timers frozen; stations, workers and Town Projects run at `offline_speed_mult` at coarse step **until no bill is runnable** (targets met, stockpile caps hit, no fuel, no inputs) or the `offline_max_hours` cap. Then the sim idles.
  - `slow_continuous`: everything runs at `offline_speed_mult`.
- Implementation: the offline run uses the **same systems** with `TimeFlags` (which clocks advance), not a forked code path. Time of day still advances so night-shift workers work; the **calendar (season/merchant) does not**.
- Events during offline are appended to a `LedgerLog`. On the first player join the **Morning Town Ledger** is generated (items produced, fuel burned, projects completed, blocked-bill reasons).

## Implementation Notes (Step 7, `Farm.Sim/Logistics`)
- **Engine:** `LogisticsEngine.Install(loop)` registers one adapter per phase (NeedsUpkeep, JobAssign, WorkerMoveWork, Stations) plus `LureSystem` (Events). Coarse steps replay Needs → Assign → Work tick by tick, so fast-forward matches real time (cost scales with steps).
- **Jobs** are ordered *stops* (walk next to target, optionally work, then act); every job persists its stops and its reservation claims in the worker's save data. The claim table is rebuilt from saved jobs on load. `CheckInvariants` verifies no double claims / leaks.
- **Job board scan** runs every 5 ticks while workers are idle (immediately when a worker frees up); only the nearest ripe and nearest dry crop are offered per worker, keeping the board small.
- **Bills:** only the highest-priority runnable bill per station feeds/starts runs (avoids mixed input buffers). "Inputs available" counts unreserved stockpile stock; per-path reachability is checked when the job walks (an unreachable offer backs off for 200 ticks).
- **Napping** is eligible-but-slow (ADR-003: 50% speed); hard ineligibility mid-job only applies to an empty tank. Tunables (`food_decay_per_hour`, `eat_threshold`, `refuel_threshold`, `napping_speed_mult`, `lure_dwell_hours`, `path_requests_per_tick`) live in `content/config.json`.
- **Not yet built:** ground items, station refuel jobs (no powered M1 station), mixed-item hauls.

## Implementation Notes (Step 8, `Farm.Sim/Time` + `Farm.Server`)
- **`FastForward`** runs the normal systems at coarse steps (default 20 ticks, aligned to the `TickCount` grid so hour boundaries and the lure recheck land exactly where real time puts them) in bounded slices. `TimeRules.MaxTicksPerSlice` (400) caps ticks replayed per server frame, so a 10,000-tick night skip takes ~25 frames instead of stalling the server.
- **Co-op sleep:** `SleepIntent` (night only) sets a per-session flag; when `sleeping/online ≥ sleep_percentage` at night the server fast-forwards to 06:00 with `TimeFlags.All` (the calendar advances). Waking up cancels the skip. `TimeStatus` tells clients when to fade; at morning everyone wakes.
- **`OfflineSim`** (0 authed players): `paused` does nothing; `bills_and_projects` uses `TimeFlags.TimeOfDay` (calendar frozen) at `offline_speed_mult` of real time, until `LogisticsEngine.HasRunnableWork` is false (no job/run in flight, runnable bill, pending lure, haul or crop work) or `offline_max_hours` of sim time is hit, then idles until the next empty period; `slow_continuous` uses `TimeFlags.All`. Going idle logs why each bill is blocked.
- **Ledger:** entries carry `Subject`/`Amount` (`produced`, `fuel_burned` per in-game hour, `lure`, `bill_blocked` incl. `TargetMet`). `World.LedgerCursor` (saved) marks what was already reported and follows the end of the log while players are online, so only offline events are recapped. The first player to join gets `MorningLedgerMsg` (structured + rendered text); `MorningLedger.Render()` is the golden-file format.
- **Open (designer):** `SleepIntent` is allowed anywhere at night; M1 has no beds, so a bed/habitat requirement is undecided.
- **Open:** offline catch-up for a *solo* world by wall-clock time since the last save is not implemented (solo has no running server while the game is closed); ledger entries are not yet trimmed in saves.

## Open Items
- Path cache invalidation rules when tiles change.
- Project (Town Project) data schema — with `designer`, likely M1 stretch.
