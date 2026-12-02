# ADR-006 — M2 Schema Extensions & Build Order

> **Status:** Proposed · **Owner:** `tech-lead`
> Builds on [ADR-003](./ADR-003-workstation-bill-worker-schema.md) and [ADR-004](./ADR-004-simulation-and-logistics.md). Specs: `docs/design/M2-seasonal-calendar.md`, `M2-creature-evolution.md`, `M2-buildings-and-tools.md`.

## Principles
- **Extend, don't fork.** Every M2 feature rides an existing M1 mechanism (job board, stations, bills, atomic commands, `TimeFlags`). No new engine.
- **Data first.** All numbers live in `content/`; new fields are optional so M1 content stays valid. The save schema goes **v4** with a `SaveMigrator` step (defaults for every new field).
- **One event spine.** The clock raises a single `SeasonChanged` event (calendar only, so it stays frozen offline per ADR-004). Crops, merchant, evolution and the Ledger subscribe to it. No system polls the calendar.

## Decisions
| Area | Decision |
|---|---|
| Calendar | `WorldClock` gains `season` and `year` derived from `day` and `days_per_season`. `SeasonChanged` fires once per turn, in the Time phase. Offline sim and sleep-skip cross turns through the same path, so equivalence tests cover it. |
| Crop windows | `crops.json` `seasons[]` (empty = all). The Crops phase handles the turn: mature out-of-season crops get `season_grace_days`, then wither to `compost`; immature wither at once to `compost`. Indoor tiles (greenhouse) ignore windows. |
| Tile environment | Tiles carry an `indoor` flag in chunk data (**chunk format v3**). Buildings stamp it; crop and job eligibility already read `environment`. |
| Merchant | `season_price_mods` and per-season `contract_pools` in `merchant.json`; resolved at the time of purchase/fulfilment from the current season (no stored prices). |
| Buildings | `buildings.json` + a `construction_site` structure. The site is a **stockpile sink with a fixed material bill**; the existing `haul` job fills it, a new `build` work type accrues `work_units`. Players deliver and build by hand through the same station-interaction logic. Cancel = 100% refund via an atomic command. |
| Farmhouse / bed | Pre-placed run-down building; restoring it is a normal construction site. The **bed** is a structure with a sleep command (feeds the `TimeRules` sleep quorum and respawn). |
| Tools | Player `tool_tier` per tool (inventory data, versioned). Area and speed come from `tools.json`. Area actions are **one atomic command with a tile list**; the server range-checks and validates each tile and applies all or nothing. Hold-to-charge is client-side only: the client sends the final area. |
| Evolution | Worker gains `age_seasons`, `days_fed_this_season`, `days_housed_this_season`, `env_ticks_this_season{}`, `eligible_stage`. The needs/habitat systems increment the counters; the `SeasonChanged` handler evaluates eligibility and resets the season counters. `EvolveCommand(worker, shrine)` is atomic over the player inventory (treat consumed, stage set, capabilities merged), same pattern as #20. |
| Recipes | `hands_on_only` flag; the **bill creator and job board reject** such recipes (hard validation at load and at command time). |
| Golem parts | `parts.json` + `parts[2]` on the worker. `FitPartCommand` is atomic. Stat mods are recomputed from species + stage + parts in one pure function, never stored. |
| Grove Shrine | A **world landmark** entity placed at world creation (anchor in worldgen), not buildable. Commands range-check against it. |
| Replication | Season/year in the time status message; construction sites ride `StructureSync`; evolution icons ride the existing worker snapshot flags. |

## Invariants (tests required)
- Season turn is identical in live, sleep-skip and offline runs.
- Atomic commands never leave a half-spent inventory (extend the #20 failure-injection tests).
- `CheckInvariants` still holds with construction-site claims.
- Stat recompute is deterministic from `(species, stage, parts)`.

## M2 Build Order (internal sequence for `pm`)
1. **Calendar:** clock season/year, `SeasonChanged`, crop windows, grace/compost, save v4 + migrator. *(serial; gates 2–3)*
2. **Tile `indoor` flag + chunk v3**, greenhouse crop rule.
3. **Construction sites + `build` work type**, restorable farmhouse, bed/sleep. *(parallel with 4)*
4. **Tool tiers**: `tools.json`, tier on player, atomic area commands, Smithy upgrade purchase.
5. **Evolution**: counters, eligibility, Grove Shrine landmark, `EvolveCommand`, stage-3 branching, hands-on-only treats.
6. **Golem parts** and `FitPartCommand`.
7. **Economy hooks:** season price mods, contract pools, Season Turned Ledger card.
8. **Client:** seasonal tiles/palette (per Art Bible once signed off), building ghosts, shrine ritual UI, eligibility icons.

Steps 3 and 4 can run in parallel after 2; 5 needs 1; 6 needs 5; 7 needs 1.

## Risks
| Risk | Mitigation |
|---|---|
| Season turn diverges between live/skip/offline | Single event path + equivalence tests (extends R3). |
| Save churn (v4 plus chunk v3) | Both migrate with defaults and have golden-file load tests of M1 saves. |
| Build jobs starve the board | Build jobs use the same priority/eligibility rules; sites are capped per M2 scope. |
| Evolution counters drift offline | Counters only advance in ticks that advance the calendar (`TimeFlags`). |

## Additions from the M2 content spec (PR #32)
| Area | Decision |
|---|---|
| Resource nodes | New `resource_node` structure (wood/stone/copper/iron) in chunk entity data: `{ def, hp, regen_at_tick? }`. Chopping/mining is an atomic command gated by tool tier; trees do not regenerate (player replants saplings), rock nodes regenerate on a **deterministic tick timer** (no RNG, saved). Placed by worldgen at the Meadow rim. |
| Crop environments | `crops.json` `environments[]` (outdoor/indoor); `frost_mint` is indoor-only, so planting validates the tile's `indoor` flag. |
| Compost | Tile gets a `fertilized` bit (cleared on harvest); applying compost is an atomic command; growth takes `-1 day` (min 1). Fits chunk v3 beside `indoor`. |
| Landmarks | `landmark_*` ruins are pre-placed **construction sites** with a gold **charter fee** taken from the treasury at placement of the first delivery (atomic with the site start). Completion fires an `NpcSettled` unlock that flips tech flags (Market, Smithy, Botanical), reusing `Tech`. |
| Merchant | The Market landmark gates the permanent stall, contract pools and the daily `stone`/`copper_bar` batch (same merchant stock path). |
| New work types | `smelt`, `brew`, `weave`, `build` are plain data on stations/species; no new engine code. |

## Open Items
- ~~Material sources, compost rule~~ resolved by `M2-content-and-materials.md`.
- ~~Merchant schedule~~ resolved: visits every 3rd day, 06:00-20:00, until the Market landmark is built, then permanent. **Presence is derived, not stored:** `merchant.json` `visit_every_days` / `visit_hours` plus the `market_built` tech flag, evaluated from the clock at purchase/fulfil time (so live, sleep-skip and offline agree). Buy/contract commands reject cleanly when the merchant is away; the client shows the next visit day.
- Iron ore needs a Copper Pickaxe, which needs a Smithy, which needs copper ore: fine, but QA should test the soft-lock path (stone/copper batch from the Market is the safety net, so the Market must not depend on the Smithy).
