# Game Design Document — `the_farm` *(Working Title)*

> **Status:** Phase 1 Locked — Ready for `tech-lead` Architecture & `pm` Milestone 1 Planning  
> **Owner:** `designer` (with Studio Director)

---

## 1. High Concept & Player Fantasy
**Working Pitch:** A cozy bridge from *Stardew Valley* to deeper production simulations — combining *Stardew*’s tactile homesteading, *Graveyard Keeper*’s "do it by hand, then assign a worker to the workstation" loop, *RimWorld*’s readable colony logistics, and *Satisfactory*’s satisfying production scaling — all powered by **pure living logistics** (no conveyor belts) run by quirky whimsical creatures (an *Aniimo*-like creature farm vibe, **not** Pokémon-style monster catching/battling).

- **Target Audience & Positioning:** Built to delight *Stardew Valley* players while gently introducing deeper logistics and production chains — cozy and readable, **not** *Factorio*-level spreadsheet complexity.
- **Core Fantasy:** Grow a single plot into a **bustling, living town** — solo or with **3–4 friends in co-op from day one** — where weird little creatures and steady Golems haul crates, run mills, tend crops, and fulfill merchant orders.
- **Day-One Co-op & Generalizable Economy:** Built for small communities of **1–4 players on the same shared map** so friends can naturally divide roles in a shared town economy. The core *Workstation + Stockpile + Bill + Living Worker* engine is designed to generalize beyond farming to any trade (baking, carpentry, alchemy, smithing, etc.).
- **Worker Identity (Scoped & Punchy):** Each creature has a quirky flavor backstory (no game-breaking modifiers), **species-driven work capabilities** (e.g., fairies tend crops/alchemy, not heavy forges; golems haul/forge), simple core stats (`Work Speed`, `Movement Speed`, `Carry Capacity`), and **Age + Condition Growth/Evolution** across seasons (e.g., small Treant → mid Treant → Elder Treant). **Explicitly out of scope:** RPG XP grinding, skill trees, passions, and RimWorld-style health/injury simulation.

## 2. Core Pillars & Tone
- **Pillar 1 — Earned Living Automation (*Graveyard Keeper* × *Satisfactory*-lite):** Feel the tactile satisfaction of farming and crafting by hand early, then delegate to dedicated workstations and living haulers as your homestead grows into a miniature town. Even **management UIs are unlocked through progression** rather than dumped on the player at minute one.
- **Pillar 2 — Pure Living Logistics (*RimWorld*-lite, Zero Belts):** Stockpile zones, crafting bills/thresholds (e.g., *"mill wheat until 50 flour"*), work priorities, and creature/Golem haulers moving goods by hand/foot — making the farm feel alive and bustling.
- **Pillar 3 — Quirky Creature Workforce:** Expressive, weird little beings with personality, job specialties, and light backstories rather than sterile machines or combat monsters.
- **Pillar 4 — Cozy Friction (Zero Lose State):** No game-over or punishing failure. Engagement comes from *adaptation* — rotating seasons, merchant contracts, and balancing workforce upkeep so bottlenecks nudge creative redesigns rather than punishing the player.
- **Pillar 5 — Small-Community Co-op (1–4 Players, Day One):** Built from the ground up for 1–4 players sharing one living map and town economy, where modular interlocking chains encourage natural division of labor.
- **Tone & Visual Direction:** Cozy, bustling, whimsical-weird living settlement in a **Core Keeper-style top-down pixel art** aesthetic *(visual bible & palette to be developed with `art-ux`)*.

## 3. Core Gameplay Loop
- **Minute-to-minute:** Embodied farmer with **Core Keeper**-style top-down movement & tactile tile interaction — manually tilling, planting, harvesting, building workstations, placing stockpiles, and tuning bills/assignments as automation scales.
- **Day-to-day / Session (Meaningful Day/Night + Skippable Sleep):** Days roll smoothly into nights with **no 2am pass-out penalty**. Night is designed to have genuine cozy meaning so players don't reflexively auto-sleep every dusk:
  - *Nocturnal Systems:* Certain quirky creatures are **nocturnal** (only attracted at night, working night shifts while diurnal organics sleep), alongside night-only activities (e.g., night-blooming *Mana-Bloom* harvesting, nocturnal visitors/events, lantern-lit town ambiance) and 24/7 fueled Golems.
  - *Co-op Sleep:* Night is skippable whenever a configurable percentage of online players rest in bed (Minecraft-style `playersSleepingPercentage`).
  - *Dedicated Server "Night-Shift" (Offline Sim):* Active play stays brisk and snappy. When 0 players are connected, **seasons & merchant timers pause** (zero missed seasons/starvation spirals), while workstations, haulers, and big **Town Projects** continue at a slower configurable speed strictly until queued *RimWorld* bills/stockpile caps (or a safe offline cap) finish — greeting players with a **"Morning Town Ledger — While You Were Away"** summary. Server config exposes `offline_sim_mode` (`paused` / `bills_and_projects` [default] / `slow_continuous`).
- **Long-term Progression & Unlockable UX:**
  - *Early Game (Hands-On):* Direct walk-up farming, crafting, and chest/station interaction — keeps onboarding cozy and tactile for *Stardew* players.
  - *Mid Game (Settlement Ledger / Overseer Desk Unlock):* Unlock tech/furniture that grants a higher-level logistics UI (zone painting, crafting bills, task priorities, worker assignments).
  - *Late Game (Town-Scale Overview Unlock):* Unlock macro management/overlay tools to orchestrate multi-trade interlocking chains across a full living town.

## 4. Key Systems & Mechanics
- **Workstations & Production Chains (Generalizable Engine):**
  - Unified, data-driven **Workstation + Recipe/Bill + Worker Slot** architecture that starts with farming & food processing and scales cleanly to other town trades (woodworking, alchemy, masonry, etc.).
  - **Modular Interlocking Chains:** Each individual chain stays snappy and readable (**2–4 steps**), while depth comes from **converging two or more short chains** into richer outputs (e.g., *Wheat → Flour* + *Sunberry → Jam* → **Sunberry Tart** for contracts or luring rarer creatures; *Mana-Herb → Essence* + *Clay → Vessel* → **Golem Fuel Core**). This keeps solo play cozy and also creates natural specialization lanes for 3–4 player co-op.
- **Pure Living Logistics (Stockpiles, Bills, Priorities, Haulers):**
  - No belts or mechanical pipes — goods travel via creature haulers and Golem porters moving between fields, stockpiles, and stations.
  - *RimWorld*-inspired stockpile filters, crafting bills/target stock counts, and simple task priorities — unlocked progressively alongside settlement tech level so early play stays uncluttered.
- **Creature Workers (Acquisition, Archetypes, Stats, Upkeep):**
  - **Acquisition (Tiered / Varied Sources):** No monster-catching.
    - *Primary — Farm-Driven Attraction:* Most quirky beings are lured by specific crops, processed treats, and cozy habitats (*Viva Piñata*-style closed loop).
    - *Secondary — Grown / Hatched / Crafted:* Select weird beings can be cultivated or hatched directly via farm stations/recipes.
    - *Specialty — Merchant / Purchased Constructs:* Specialized workers (e.g., **Golems**) can be purchased from traveling merchants, giving the gold economy a high-value automation sink.
  - **Worker Stat Card & Species Identity:**
    - *Backstory:* Quirky 1-line flavor text (pure charm, no game-breaking modifiers).
    - *Work Capabilities (Species/Type-Driven):* Determines which jobs/stations a creature can do and excels at (*Aniimo*-style work types — e.g., a fairy won't man a heavy forge; a Golem is a natural heavy hauler).
    - *Schedule & Environment:* `Day` / `Night` / `24/7`, plus environment affinity (`Outdoor` / `Indoor` / `Cave` as new areas unlock).
    - *Core Stats:* `Work Speed`, `Movement Speed`, `Carry Capacity`.
    - *Growth / Evolution (Age + Conditions, No XP Grind):* Organic creatures can mature through life stages over seasons when age + care/habitat conditions are met (e.g., *Young Treant* → *Mid Treant* → *Elder Treant*, unlocking new/stronger work roles).
  - **Asymmetric Upkeep & Tradeoff:**
    - *Organic Creatures:* **Faster / stronger output**, higher upside, follow a diurnal *or* **nocturnal** sleep schedule, and require **Environment/Habitat + Food** upkeep. If neglected, they nap/slow down rather than die.
    - *Golems (Constructs):* **Slower**, tireless (work 24/7 day and night), low-fuss — powered by a **fuel/mana system** (pause when unpowered). Both archetypes stay useful depending on whether a task values peak speed/quality, shift coverage, or hands-off 24/7 reliability.
- **Farming, Seasons & Economy:**
  - **Simple, Tactile Farming:** Accessible *Stardew*-style core (till, plant, water, harvest) with light, readable crop personality (e.g., water-hungry crops vs. hardy crops, seasonal windows) — no heavy agronomy spreadsheets.
  - **Cozy Friction Loop:** Seasonal crop rotation + merchant visits & contracts drive gold/progression and prevent single-crop monoculture. No game-over state.
- **Co-op Multiplayer (1–4 Players, Day One — Client/Server Model):**
  - **Architecture Model:** Authoritative **client/server** with a shared world save (Minecraft / *Core Keeper* model): single-player runs a local integrated server seamlessly, while multiplayer supports both **host-from-save** and a **standalone dedicated server** hosting the common town save.
  - **Shared Settlement Economy:** Single **Shared Town Treasury** (zero resentment when players specialize in support roles like Golem fueling or raw farming), shared stockpiles, shared creature workforce, and collaborative contracts.
  - **Time & Offline Policy:** Configurable co-op sleep percentage (`playersSleepingPercentage`) to skip night; configurable offline server simulation (`bills_and_projects` default with paused seasons + Morning Town Ledger recap).

## 5. Scope, Platform & First Vertical Slice
- **Target Platforms:** Primary = **Windows**; Secondary = **Linux & macOS** (cross-platform desktop).
- **Proposed Engine (for `tech-lead` evaluation):** **Godot** (Studio Director preference — to be validated by `tech-lead` for *Core Keeper*-style 2D top-down rendering, 1–4 player co-op networking, and clean simulation separation).
- **Visual Style:** *Core Keeper*-style top-down pixel art *(to be detailed with `art-ux` once activated)*.
- **First Vertical Slice ("Milestone 1 — The Toy Test") [LOCKED]:**
  - **Multiplayer & World:** 1–4 player Godot authoritative client/server (local integrated + standalone dedicated server) on a shared *Core Keeper*-style top-down tile map with a meaningful Day/Night cycle & configurable `%` co-op sleep.
  - **3 Starter Crops:** *Wheat* (hardy), *Sunberry* (water-hungry), *Mana-Bloom* (night-blooming arcane crop).
  - **1 Interlocking Chain + Fuel Loop:**
    - `Wheat → Mill → Flour` + `Sunberry → Press → Jam` → `Hearth → Sunberry Tart`
    - `Mana-Bloom → Infuser → Mana Fuel` *(powers Golems)*
  - **Pure Living Logistics & 3 Starter Workers:** Stockpile zones + simple crafting bills; **1 Diurnal Organic** (fast daytime farmer/tender), **1 Nocturnal Organic** (night-shift crafter/infuser), and **1 Merchant Golem** (slower 24/7 mana-fueled hauler/worker). *(Include `age/stage` data hook in M1; full multi-stage Age + Condition evolution in M2.)*
  - **Economy & Progressive UX:** 1 traveling merchant with rotating contracts, Golem/seed sales, Shared Town Treasury, and the **Town Ledger** tech unlock (first tier of upgraded *RimWorld*-lite logistics UI).

### Milestone 1 Design Spec for ADR-003 (Issue #1 — Settled)
1. **Day Length & Schedule Windows:**
   - **20 real minutes per 24h cycle** = **24,000 ticks @ 20 Hz** (**50 real sec / 1,000 ticks per in-game hour**).
   - **Day (`day` band):** `06:00–20:00` (14 in-game hours = **11m 40s** = 14,000 ticks).
   - **Night (`night` band):** `20:00–06:00` (10 in-game hours = **8m 20s** = 10,000 ticks).
   - *(Server-configurable day length knob planned for later milestones.)*
2. **Worker Upkeep (Organics vs. Golems):**
   - **Organic Housing:** Player builds a matching **Habitat** (e.g., *Loam Patch* for Sproutling Treant, *Lantern Roost* for Lantern-Moth; 1 creature per habitat in M1, auto-claimed when a creature moves in). At shift end, the creature walks home to rest. Missing habitat → groggy/`napping` penalty, never dies or leaves.
   - **Organic Feeding (Self-Serve):** Haulers stock Food Stockpiles / Feed Troughs using normal stockpile filters (no special "feeder" job). When `food < 0.3` (~2 meals per 24h), an organic interrupts between jobs, walks to the nearest stocked item matching `upkeep.food`, eats 1 (`food = 1.0`), and resumes work. *(Players can also hand-feed directly anytime.)* If no food is available → `napping` (50% speed / intermittent pauses) until food is stocked; never dies.
   - **Golem Fueling:** Burns `mana_fuel` only while actively working (`0` burn while idle). When fuel `< 25%`, the Golem self-refuels from the nearest stockpile containing `mana_fuel`; if it hits `0%` → `idle_unpowered` (pauses cleanly until refueled by a player or `refuel`-capable worker).
3. **M1 Starter Worker Acquisition (Start with 0 Workers):**
   - Players begin Day 1 with **0 workers** to experience the hands-on *Graveyard Keeper* onboarding loop first.
   - **Sproutling Treant** (`treant`, `schedule: day`, `farm` + `tend`): **Lured** once an unclaimed *Loam Patch* is placed and `wheat` is stocked on the farm.
   - **Lantern-Moth** (`lantern_moth`, `schedule: night`, `farm` + `infuse` + `cook`): **Lured during `night`** once an unclaimed *Lantern Roost* is placed and `sunberry_jam` is stocked on the farm.
   - **Moss-Cobble Golem** (`cobble_golem`, `kind: construct`, `schedule: 24_7`, `haul` + `mill` + `press` + `refuel`): **Bought** from the Traveling Merchant using Shared Town Treasury gold from contracts.
   - *Full creature specs, backstory pools, habitats, recipes & starter contracts live in [M1-content-and-creatures.md](./M1-content-and-creatures.md).*
4. **M1 Tunable Baseline Values (v0.1 — JSON-driven, free to rebalance in playtests):**
   - **Hauling granularity (M1):** Single item type per haul trip (simplifies reservations & pathing).
   - **Crop growth:** `wheat` = 2 days (`water_need: low`, `any` band); `sunberry` = 3 days (`water_need: high`, `day` band); `mana_bloom` = 3 days (`water_need: low`, `grow_band: night`, `harvest_band: night`).
   - **Work units (at `work_speed = 1.0`, ~10 work_units/real sec):** `flour_from_wheat` = 40 (~4s), `jam_from_sunberry` = 60 (~6s), `sunberry_tart` = 80 (~8s), `mana_fuel` = 60 (~6s).
   - **Worker baselines:** Diurnal Organic (`work_speed: 1.2`, `move_speed: 3.5`, `carry: 4`, 2 meals/day); Nocturnal Organic (`work_speed: 1.2`, `move_speed: 3.5`, `carry: 4`, 2 meals/day); Merchant Golem (`work_speed: 0.7`, `move_speed: 2.2`, `carry: 10`, `burn_per_hour: 0.5` while active, tank capacity `8` fuel).
   - **Economy baselines:** `wheat` 4g, `flour` 10g, `sunberry` 6g, `sunberry_jam` 16g, `sunberry_tart` 40g; Starter Contract (5 tarts) = 250g; Merchant Golem = 500g; Town Ledger unlock = 150g.

## 6. Open Questions & Design Decisions Log
### Settled Decisions
- [x] **Positioning:** Cozy bridge from *Stardew Valley* to deeper simulations — NOT *Factorio*.
- [x] **Genre blend:** *Stardew Valley* × *Satisfactory*-lite × *Graveyard Keeper* (workstation automation) × *RimWorld* (logistics + lightweight worker traits).
- [x] **Multiplayer from Day One:** 1–4 player co-op on a shared map & town economy using an authoritative **client/server model** (local integrated server for single-player, host-from-save or standalone dedicated server for a common save — Minecraft / *Core Keeper* model).
- [x] **Logistics model:** **Pure living logistics** (no conveyor belts) — creature haulers & Golem porters for a "living town" feel.
- [x] **Progressive Management UX:** Start hands-on (walk-up interaction); unlock higher-level logistics/planner UIs through tech progression.
- [x] **Day/night & offline model:** Meaningful day/night cycle (nocturnal creatures & night-only activities so night isn't auto-skipped; configurable % co-op sleep; no 2am pass-out). Dedicated servers default to **Bill- & Project-Capped Offline Sim** with paused seasons + Morning Town Ledger recap.
- [x] **Co-op economy:** Single **Shared Town Treasury** for 1–4 player role specialization.
- [x] **Worker identity & growth:** Quirky flavor backstory (non-mechanical), species-driven work types/capabilities, `Work Speed` / `Move Speed` / `Carry Capacity`, Day/Night + Outdoor/Indoor/Cave affinity, and **Age + Condition evolution** across seasons (no RPG XP grind, passions, or health sim).
- [x] **Worker theme:** Weird, quirky whimsical beings (*Aniimo*-farm vibe, explicitly not Pokémon).
- [x] **Creature acquisition:** Primary = farm-driven attraction (crops/treats/habitats); secondary = grown/hatched on-farm; specialty = purchased constructs (e.g., Golems from merchants).
- [x] **Worker tradeoff (Organics vs. Golems):** Organics = faster/better output, sleep at night, higher care/food upkeep; Golems = slower, work overnight, fuel/mana upkeep. Both remain situationally optimal.
- [x] **Player embodiment & feel:** Embodied farmer with *Core Keeper*-style top-down movement & tile interaction.
- [x] **Stakes & tension:** "Cozy friction" — no lose state; adaptation driven by seasons, merchant contracts, and workforce upkeep.
- [x] **Farming depth:** Simple & readable (*Stardew* base + light per-crop needs like water demand and seasonal windows).
- [x] **Production chains:** Modular **2–4 step snappy chains** that **interlock/converge** into richer crafts.
- [x] **Visual direction:** *Core Keeper*-style top-down pixel art (to refine with `art-ux`).
- [x] **Platform & Engine proposal:** Windows primary (Linux/macOS secondary); propose **Godot** to `tech-lead`.

- [x] **First Vertical Slice ("Milestone 1 — The Toy Test"):** Locked (1–4p Godot client/server, 3 crops, Wheat+Sunberry→Tart interlocking chain, Mana-Bloom→Fuel, 2 Organics + 1 Golem, Stockpiles/Bills, 1 Merchant + Town Ledger unlock).
- [x] **Issue #1 / ADR-003 Spec:** Locked — **20 min/day** (24,000 ticks @ 20 Hz; Day 06:00–20:00, Night 20:00–06:00); **self-serve organic upkeep** (haulers stock Food Stockpiles/Troughs, auto-claimed Habitats, `napping` if neglected; Golems self-refuel `mana_fuel`); **M1 acquisition** starts at 0 workers → lure Diurnal (Nest + Wheat), lure Nocturnal at Night (Lantern Roost + Sunberry Jam), buy Golem from Merchant.

### Open Questions (Non-Blocking for Milestone 1)
- [ ] **Game Title:** Working title `the_farm` — finalize later or brainstorm when ready.
- [ ] **Art Bible & Palette:** Expand *Core Keeper*-style pixel art direction with `art-ux` when activated.
- [ ] **Beds & Sleep Location (M2):** M1 allows sleeping anywhere at night (no beds yet). M2 adds a starter farmhouse bed that is required for co-op sleep and doubles as the respawn point.
- [ ] **Milestone 2 Content:** Full seasonal calendar, Age + Condition multi-stage evolution (e.g., Treants), and indoor/cave environments.
