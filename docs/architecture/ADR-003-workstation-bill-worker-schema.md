# ADR-003 — Workstation + Bill + Worker Schema

> **Status:** Proposed · **Owner:** `tech-lead`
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
| Diurnal organic | species `schedule: day`, `farm` + `tend` |
| Nocturnal organic | species `schedule: night`, crafting/infusing **plus `farm`** so it can harvest night crops |
| Merchant Golem | species `kind: construct`, `schedule: 24_7`, fuel `mana_fuel`, `haul` |

## Open Items
- Hauling granularity (one item type per trip vs mixed loads).
- **Day length** (real minutes per in-game day) from `designer` — sets growth timing, schedule windows, upkeep rates.
- **Upkeep jobs and acquisition** — who feeds and houses organics, and how the 3 M1 workers are obtained. Needs `designer` (issue #1).
- Final work-unit, burn-rate and price numbers from `designer`.
