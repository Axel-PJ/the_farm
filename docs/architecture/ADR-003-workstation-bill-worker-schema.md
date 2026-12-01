# ADR-003 — Workstation + Bill + Worker Schema

> **Status:** Accepted (designer inputs from issue #1 folded in) · **Owner:** `tech-lead`
> Depends on [ADR-001](./ADR-001-engine-and-language.md) (JSON content) and [ADR-002](./ADR-002-client-server-model.md) (server-authoritative sim). Job execution lives in [ADR-004](./ADR-004-simulation-and-logistics.md).

## Decisions
| Area | Decision |
|---|---|
| Job model | **Hybrid:** pull-based job board by default; optional per-worker **pinning** to a station. |
| Items | **Plain stacks** (`item` + count). No per-item quality in M1; add optional fields later without breaking saves. |
| Tag rules | **Hard eligibility:** a worker cannot take a job outside its schedule or environment. |
| Shift end | A worker **finishes its current job, then stops** and goes to rest/habitat. Eligibility is checked only when **picking** a job. |
| Watering | **Water is a job** (`tend` work type). Water comes from a placed **well/trough** workstation; workers fetch and water tiles. |
| Content vs runtime | **Content** = static JSON in `content/`. **Runtime state** lives in the sim and the save, referencing content by string ID. |
| Naming | JSON keys and IDs are `snake_case`; IDs namespaced later for mods (`core:wheat`). |
| Generality | Farming, milling, crafting, hauling, fueling are all **work types** on one engine. No trade-specific code paths. |
| Validation | Loader validates every ID reference at startup. Unknown fields = error in dev, warning in release. |

## Enums
- `time_band`: `day | night | any`
- `environment`: `outdoor | indoor | cave` (M1 ships `outdoor` + an `indoor` flag on tiles; `cave` reserved)
- `work_type`: open, data-defined set (`farm`, `tend`, `haul`, `mill`, `press`, `infuse`, `cook`, `refuel`, `build`, ...)
- `power_kind`: `food | fuel`

## Content Definitions
*(Examples are illustrative; real JSON files contain no comments.)*

### Item
```json
{ "id": "flour", "name": "Flour", "stack": 99, "tags": ["food_ingredient"], "value": 6 }
```

### Crop
```json
{ "id": "mana_bloom", "growth_days": 4, "stages": 4,
  "water_need": "low",
  "seasons": ["spring", "summer"],
  "grow_band": "night", "harvest_band": "night",
  "yield": { "item": "mana_bloom", "min": 1, "max": 2 } }
```
`water_need`: `low | normal | high`. Season windows are stored in M1 but the calendar is fixed; wired up in M2.

### Workstation
```json
{ "id": "mill", "name": "Mill", "size": [2, 2],
  "work_type": "mill", "worker_slots": 1,
  "environment": "indoor",
  "power": null,
  "input_buffer": 20, "output_buffer": 20,
  "recipes": ["flour_from_wheat"] }
```
`press`, `hearth`, `infuser`, `well` use the same schema with different `work_type` and recipes. Stations may carry `"power": {"kind": "fuel"}`.

### Recipe
```json
{ "id": "flour_from_wheat", "station": "mill", "work_type": "mill",
  "inputs":  [{ "item": "wheat", "n": 2 }],
  "outputs": [{ "item": "flour", "n": 1 }],
  "work_units": 40 }
```
Time = `work_units` ÷ worker `work_speed`. The same recipe is usable by a player (hands-on) or a worker. Convergence chains (e.g. Sunberry Tart = flour + jam) are just recipes whose inputs are other recipes' outputs.

### Species
```json
{ "id": "treant", "name": "Treant", "kind": "organic",
  "capabilities": { "farm": 1.2, "haul": 0.8 },
  "schedule": "day",
  "environments": ["outdoor"],
  "stats": { "work_speed": 1.0, "move_speed": 3.0, "carry": 6 },
  "upkeep": { "food": ["sunberry", "bread"], "habitat": ["cozy_bed"] },
  "stages": [
    { "id": "young", "min_age_days": 0,  "stat_mult": { "work_speed": 0.8 } },
    { "id": "mid",   "min_age_days": 20, "requires": ["fed", "habitat_ok"], "adds_capabilities": { "mill": 1.0 } },
    { "id": "elder", "min_age_days": 60, "requires": ["fed", "habitat_ok"], "stat_mult": { "work_speed": 1.3 } }
  ] }
```
- `capabilities`: map `work_type → multiplier`. **Absent = cannot do** (a fairy has no `forge`).
- `schedule`: `day | night | 24_7`.
- **Golem:** `kind: "construct"`, `schedule: "24_7"`, `upkeep: { "power": { "kind": "fuel", "item": "mana_fuel", "burn_per_hour": 1 } }`. Unpowered → state `idle_unpowered`.
- Organics neglected → `napping` (slow), never die.
- **M1:** only `stages[0]` is defined; `age_days` and `stage_id` are saved on every worker. M2 adds the evolution system reading `stages` with no schema change. The multi-stage example above shows the target shape.
- Backstory is flavor text on the worker instance, never read by the sim.
- Upkeep values are **proposals** pending `designer` (issue #1).

### Contract / Merchant (M1 minimal)
```json
{ "id": "tart_order_1", "wants": [{ "item": "sunberry_tart", "n": 5 }], "reward_gold": 120, "expires_day": 7 }
```
Merchant stock: `{ "sells": [{ "item": "golem_basic", "price": 800 }, ...] }`. Treasury is a single `long gold`.

### Habitat
```json
{ "id": "cozy_nest", "name": "Cozy Nest", "size": [1, 1],
  "environment": "outdoor", "for_schedule": "day", "capacity": 1 }
```
Placed structure. M1: 1 worker per habitat, **auto-claimed** when a creature moves in. At shift end the worker walks home to rest. Missing habitat → `groggy`/`napping` penalty; the worker never dies or leaves.

### Lure Rule (M1 worker acquisition)
```json
{ "id": "lure_diurnal", "species": "treant_diurnal",
  "requires_habitat": "cozy_nest", "requires_stocked": [{ "item": "wheat", "n": 1 }],
  "time_band": "any" }
```
- A lure fires when an **unclaimed** matching habitat exists **and** the required items are stocked in any stockpile. A new worker spawns and claims the habitat.
- Nocturnal: `lantern_roost` + `sunberry_jam`, `time_band: night`.
- **Timing (M1, deterministic, no RNG):** the server checks every in-game hour (1,000 ticks) while inside the species' `time_band`. Once an unclaimed habitat and the lure items have stayed valid for a **dwell of 1 in-game hour**, the creature spawns at the map edge, walks to the habitat, claims it, and consumes 1 lure item on arrival. If the conditions break during the dwell, the timer resets.
- Per-habitat dwell timers are runtime state and are saved. M2 may add longer dwell or `chance_per_hour` per species.
- **Purchased workers** (Merchant Golem) are merchant stock entries that spawn a worker on purchase instead of a lure.
- Players start Day 1 with **0 workers**.
- **Offline:** lures keep firing during offline sim (time of day advances). Each arrival is logged to the Morning Town Ledger. Capped at 1 creature per unclaimed habitat.

## Needs & Upkeep Constants
Values come from the `designer`'s M1 spec (GDD §5, v0.1) and live in content JSON, not code.
- **Time:** 20 real min/day = 24,000 ticks @ 20 Hz = 1,000 ticks per in-game hour. `day` band 06:00–20:00 (14,000 ticks); `night` band 20:00–06:00 (10,000 ticks).
- **Organic food:** `need.food` in 0–1. Below `0.3` (~2 meals/day) the worker interrupts **between jobs**, walks to the nearest stockpile item matching `upkeep.food`, eats 1 (`food = 1.0`), and resumes. No stock → `napping` (50% speed, intermittent pauses). Players can hand-feed anytime.
- **Golem fuel:** burns `mana_fuel` only while actively working. Below 25% it self-refuels from the nearest stockpile; at 0% → `idle_unpowered` until refueled by a player or a `refuel`-capable worker.
- Species `upkeep.power`: `{ "kind": "fuel", "item": "mana_fuel", "burn_per_hour": 0.5, "tank": 8 }`.
- **Hauling (M1):** one item type per trip.
- Baseline stats, work units, crop days and prices: GDD §5 item 4 (single source for v0.1 numbers, copied into `content/`).

## Runtime State (sim + save)

### Worker
```json
{ "id": 903, "species": "treant", "name": "Moss", "backstory_key": "treant_moss_01",
  "age_days": 3, "stage_id": "young",
  "need": { "food": 0.8, "habitat_ok": true },
  "fuel": null, "pinned_station": null,
  "priorities": { "farm": 2, "haul": 3 },
  "job": null, "pos": [12, 40] }
```
- `priorities`: per work type, `0` (off) to `4`. UI exposure is unlocked by the Town Ledger tech.
- `pinned_station`: set by the player (hybrid model). Pinned workers prefer their station's jobs.

### Workstation (placed)
`{ id, def, pos, bills[], assigned_workers[], fuel, input_buffer, output_buffer }`

### Bill
```json
{ "id": 118, "station": 42, "recipe": "flour_from_wheat",
  "mode": "do_n", "target": 50,
  "count_in": "stockpile:any",
  "priority": 3, "paused": false }
```
- `mode`: `do_n | until_stock | forever`. `count_in`: `stockpile:any` or `stockpile:<zoneId>`.
- `until_stock` counts items in the target zone(s) **plus** items in transit, in station buffers, and pending outputs of the bill's own queued runs, so bills don't overproduce.
- **Runnable** = inputs available (reachable and unreserved) ∧ station free ∧ mode check ∧ output space. The block reason is recorded for the Ledger.

### Stockpile Zone
```json
{ "id": 7, "rect": [x, y, w, h],
  "filter": { "allow_tags": ["food_ingredient"], "allow_items": [], "deny_items": [] },
  "priority": 2, "capacity_per_tile": 1 }
```
Shared by all players (shared town economy).

## M1 Content Mapping
| GDD item | Schema |
|---|---|
| Wheat / Sunberry / Mana-Bloom | 3 crops (Mana-Bloom: `grow_band` and `harvest_band` = `night`) |
| Mill, Press, Hearth, Infuser, Well | 5 workstations |
| Flour, Jam, Tart, Mana Fuel | 4 recipes + items |
| Diurnal organic | species `schedule: day`, `farm` + `tend`; lured by Cozy Nest + wheat |
| Nocturnal organic | species `schedule: night`, `farm` + `infuse` + `cook` (harvests night crops, runs Infuser and Hearth); lured at night by Lantern Roost + sunberry jam |
| Merchant Golem | species `kind: construct`, `schedule: 24_7`, fuel `mana_fuel`, `haul` + `mill` + `press`; bought from the Merchant |
| Habitats | Cozy Nest, Lantern Roost |

## Open Items
- Mixed-item haul loads (post-M1).
- Server-configurable day length (planned later).
- Tuning of all v0.1 numbers stays with `designer` via content JSON.
