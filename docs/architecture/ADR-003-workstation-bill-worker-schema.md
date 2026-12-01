# ADR-003 — Workstation + Bill + Worker Schema

> **Status:** Proposed · **Owner:** `tech-lead`
> Depends on [ADR-001](./ADR-001-engine-and-language.md) (JSON data defs) and [ADR-002](./ADR-002-client-server-model.md) (server-authoritative sim).

## Decisions
| Area | Decision |
|---|---|
| Job model | **Hybrid:** pull-based job board by default; optional per-worker **pinning** to a station. |
| Items | **Plain stacks** (`itemId` + `count`). No per-item quality in M1. Add optional fields later without breaking saves. |
| Tag rules | **Hard eligibility:** a worker cannot take a job outside its schedule or environment. |
| Shift end | A worker **finishes its current job, then stops** and goes to rest/habitat. Eligibility is checked only when **picking** a job. |
| Watering | **Water is a job** (`tending` capability). Water comes from a placed **well/trough** workstation; workers fetch and water tiles. |
| Defs vs runtime | **Defs** are static JSON in `data/`. **Runtime state** lives in the sim and the save, referencing defs by string ID. |
| Generality | Farming, milling, crafting, hauling and fueling are all **job types** on one engine. No trade-specific code paths. |

## Static Definitions (JSON)

### ItemDef
```json
{ "id": "flour", "name": "Flour", "stackSize": 99, "tags": ["food_ingredient"] }
```

### CropDef (tile entity with growth)
```json
{
  "id": "sunberry",
  "seasons": ["spring", "summer"],
  "growthStages": 4, "ticksPerStage": 6000,
  "waterNeed": "high",
  "growsWhen": "any",          // "any" | "night" (Mana-Bloom blooms/harvests at night)
  "yield": { "itemId": "sunberry", "count": [2, 4] }
}
```

### WorkstationDef
```json
{
  "id": "mill",
  "footprint": [2, 2],
  "environment": "indoor",     // where it may be built
  "workerSlots": 1,
  "recipes": ["wheat_to_flour"],
  "fuel": null,
  "unlockedBy": null
}
```

### RecipeDef
```json
{
  "id": "wheat_to_flour",
  "inputs":  [{ "itemId": "wheat", "count": 3 }],
  "outputs": [{ "itemId": "flour", "count": 1 }],
  "workTicks": 600,
  "requiredCapability": "milling",
  "timeOfDay": "any"           // "any" | "day" | "night"
}
```
Convergence chains (e.g. Sunberry Tart = flour + jam) are just recipes whose inputs are other recipes' outputs.

### SpeciesDef
```json
{
  "id": "treant",
  "kind": "organic",           // "organic" | "construct"
  "capabilities": ["farming", "tending", "hauling_light"],
  "schedule": "day",           // "day" | "night" | "always"
  "environments": ["outdoor"], // subset of outdoor | indoor | cave
  "stats": { "workSpeed": 1.0, "moveSpeed": 1.0, "carryCapacity": 10 },
  "upkeep": { "food": "any_crop", "habitat": "outdoor_nook" },
  "stages": [                  // M1: one stage; M2 adds more
    { "id": "young", "minAgeDays": 0, "statMods": {}, "addCapabilities": [] }
  ],
  "fuel": null                 // constructs: { "itemId": "mana_fuel", "ticksPerUnit": 2400 }
}
```
Backstory is flavor text on the **instance**, never read by the sim.

## Runtime State (sim + save)

### Worker
`{ id, speciesId, stageId, ageDays, name, backstory, pos, carrying, pinnedStationId?, fuelTicks?, state }`
- **Age/stage hook (M1):** `ageDays` increments and `stageId` exists, but only one stage is defined. M2 adds stage transitions and conditions.
- **Unpowered constructs** and **napping/neglected organics** go to an idle/slow state. Nothing dies.

### Workstation (placed)
`{ id, defId, pos, bills[], assignedWorkerIds[], fuelTicks?, inputBuffer, outputBuffer }`

### Bill
```json
{ "id": 17, "recipeId": "wheat_to_flour",
  "mode": "until_stock",      // "do_x" | "until_stock" | "forever"
  "target": 50, "stockpileFilter": "flour_zone", "paused": false, "priority": 3 }
```
- `until_stock` counts matching items in the bill's target zone(s) **plus** items in transit and in station buffers, plus pending outputs of the bill's own queued runs, so bills don't overproduce.

### StockpileZone
`{ id, rect, filter: { allowItems|allowTags }, priority, capPerCell }`
- Shared by all players (shared town economy).

## Job Board
- Sources **post jobs**: field tiles (till/water/harvest), stations with a runnable bill, fuel requests, haul requests (item at A → zone B).
- Each job: `{ type, targetRef, requiredCapability, timeOfDay, environment, priority }`.
- **Eligibility (hard):** worker capability ✔, schedule/time ✔, environment ✔, stage ✔, powered/rested ✔, not pinned elsewhere ✔.
- **Selection:** highest priority, then nearest. Pinned workers consider their station's jobs first.
- **Reservation:** a worker **claims** a job, so no two workers take it. The claim is **released** if the worker becomes ineligible mid-travel (unpowered, napping) or the target disappears. Items being carried are dropped into the nearest valid stockpile.
- Server-only; clients see only worker position and state.

## Day/Night, Environment & Offline Interaction
- `schedule` and `timeOfDay` use the **server world clock**. Offline sim runs the same job board (ADR-002).
- Environment tags attach to **areas** (outdoor now; indoor/cave as they unlock in M2). M1 maps zones to `outdoor` plus placed indoor stations.

## M1 Content Mapping
| GDD item | Schema |
|---|---|
| Wheat / Sunberry / Mana-Bloom | 3 `CropDef` (Mana-Bloom `growsWhen: night`) |
| Mill, Press, Hearth, Infuser | 4 `WorkstationDef` |
| Flour, Jam, Tart, Mana Fuel | 4 recipes + items |
| Diurnal organic | `SpeciesDef` `schedule: day`, farming/tending |
| Nocturnal organic | `SpeciesDef` `schedule: night`, crafting/infusing, **plus `farming` (night crops only, via `CropDef.growsWhen: night`)** so it can harvest Mana-Bloom |
| Well / trough | `WorkstationDef` supplying water for `tending` jobs |
| Merchant Golem | `SpeciesDef` `kind: construct`, `schedule: always`, `fuel: mana_fuel`, hauling |

## Open Items
- Exact job priority scale and UI exposure (tied to the Town Ledger unlock).
- Max worker count and job-board scan budget per tick.
- Data validation: a loader that checks all ID references at startup (planned in `Farm.Sim`).
- Hauling granularity (one item type per trip vs mixed loads).
- **Day length** (real minutes per in-game day) — needed from `designer` to set `ticksPerStage`, schedule windows and worker upkeep timings.
- **Worker upkeep jobs** (feeding, habitat) — who feeds organics and how; and how the 3 M1 workers are acquired (granted vs bought vs lured). Needs `designer`.
- Drop JSON `//` comments from real data files (examples only).
