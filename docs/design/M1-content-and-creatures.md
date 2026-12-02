# Milestone 1 Content & Creature Roster — `the_farm`

> **Status:** Locked v0.1 (ready for `content/*.json` & `art-ux` sprite brief)  
> **Owner:** `designer` (with Studio Director)  
> **Schema Reference:** [ADR-003](../architecture/ADR-003-workstation-bill-worker-schema.md) · **GDD:** [GDD.md](./GDD.md)

---

## 1. M1 Starter Worker Roster (3 Species)

Every worker instance receives a **quirky 1-line flavor backstory** (blend of warm-whimsical charm and dry deadpan wit; zero mechanical impact) chosen from its species pool (`backstory_key`), plus a charming random name.

### 1.1 Sproutling Treant (`treant`) — Diurnal Organic
- **Visual Brief (for `art-ux`):** Stumpy knee-high mossy sprout with two stubby leaf-ears, stubby wooden feet, and a tiny leaf tuft on top. At dusk, waddles to its **Loam Patch**, tucks its feet in, and **roots itself into the soil** like a potted sapling to sleep.
- **Role:** Fast daytime farmer & crop tender (water/harvest/plant) + light hauling.
- **Acquisition:** **Lured** during `day` once an unclaimed **`loam_patch`** exists and `wheat` (≥1) is stocked for 1 in-game hour (consumes 1 `wheat` on arrival).
- **Schema Values:**
  - `kind`: `"organic"` · `schedule`: `"day"` · `environments`: `["outdoor"]`
  - `capabilities`: `{ "farm": 1.25, "tend": 1.25, "haul": 0.75 }`
  - `stats`: `{ "work_speed": 1.2, "move_speed": 3.5, "carry": 4 }`
  - `upkeep`: `{ "food": ["wheat", "sunberry"], "habitat": ["loam_patch"] }` (~2 meals/day, self-serve)
  - `stages` (M1 ships `stages[0]` only; M2 wires evolution):
    - M1: `sproutling` (`min_age_days: 0`)
    - *M2 preview:* `sapling` → `elder_treant` (age + fed/habitat conditions; unlocks heavier hauling/milling)
- **Sample Names:** *Moss, Bramble, Pip, Fern, Twig, Sprout, Clover, Rooty*
- **Backstory Pool (`treant_*`):**
  - `treant_01`: *"Left its previous farm over an irreconcilable mulch dispute."*
  - `treant_02`: *"Firmly believes it invented the afternoon nap."*
  - `treant_03`: *"Will water a rock twice just in case it decides to sprout."*
  - `treant_04`: *"Technically three acorns standing on each other's shoulders."*
  - `treant_05`: *"Prefers loam with a subtle earthy bouquet and zero beetles."*
  - `treant_06`: *"Has strong opinions about wheat. Refuses to elaborate."*

---

### 1.2 Lantern-Moth (`lantern_moth`) — Nocturnal Organic
- **Visual Brief (for `art-ux`):** Plump, fuzzy, oversized cream-and-amber moth with glowing antennae tips and tiny vest-like wing fluff. By day, folds its wings tight and perches/curls around the warm glass of its **Lantern Roost**; at dusk, flutters out with soft warm light motes.
- **Role:** Night-shift specialist — harvests night-blooming `mana_bloom`, runs the **Infuser** (crafting `mana_fuel`), and bakes at the **Hearth** (`sunberry_tart`).
- **Acquisition:** **Lured during `night`** once an unclaimed **`lantern_roost`** exists and `sunberry_jam` (≥1) is stocked for 1 in-game hour (consumes 1 `sunberry_jam` on arrival).
- **Schema Values:**
  - `kind`: `"organic"` · `schedule`: `"night"` · `environments`: `["outdoor", "indoor"]`
  - `capabilities`: `{ "farm": 1.1, "infuse": 1.3, "cook": 1.25, "haul": 0.75 }`
  - `stats`: `{ "work_speed": 1.2, "move_speed": 3.8, "carry": 4 }`
  - `upkeep`: `{ "food": ["sunberry_jam", "sunberry_tart", "sunberry"], "habitat": ["lantern_roost"] }` (~2 meals/day, self-serve)
  - `stages` (M1 ships `stages[0]` only):
    - M1: `mothling` (`min_age_days: 0`)
    - *M2 preview:* `lantern_moth` → `luna_weaver` (age + sweet-treat/lantern conditions)
- **Sample Names:** *Flicker, Wick, Glow, Mote, Dusk, Amber, Flutter, Pippin*
- **Backstory Pool (`lantern_moth_*`):**
  - `lantern_moth_01`: *"Came for the jam, stayed because the lantern is 3 degrees warmer than the moon."*
  - `lantern_moth_02`: *"Once flew into the same window four times out of sheer principle."*
  - `lantern_moth_03`: *"Considers daylight an offensive rumor."*
  - `lantern_moth_04`: *"Measures all culinary achievements in jam-to-crumb ratio."*
  - `lantern_moth_05`: *"Hums softly while infusing mana. Nobody knows the tune."*
  - `lantern_moth_06`: *"Retired night-watch inspector; still grades your porch lighting."*

---

### 1.3 Moss-Cobble Golem (`cobble_golem`) — Merchant Construct
- **Visual Brief (for `art-ux`):** Chunky, rounded garden-stone golem bound together with soft emerald moss patches and a steady cyan-blue glowing mana rune carved into its chest. Heavy deliberate footsteps; when unpowered (`idle_unpowered`), chest rune dims and it sits down like a peaceful garden boulder.
- **Role:** Slow, tireless 24/7 heavy hauler, miller, presser, and backup refueler — keeps bulk logistics moving overnight while diurnal organics sleep.
- **Acquisition:** **Bought** from the Traveling Merchant for **500g** (Shared Town Treasury; spawns on purchase near the merchant stall).
- **Schema Values:**
  - `kind`: `"construct"` · `schedule`: `"24_7"` · `environments`: `["outdoor", "indoor"]`
  - `capabilities`: `{ "haul": 1.2, "mill": 1.0, "press": 1.0, "refuel": 1.0 }`
  - `stats`: `{ "work_speed": 0.7, "move_speed": 2.2, "carry": 10 }`
  - `upkeep`: `{ "power": { "kind": "fuel", "item": "mana_fuel", "burn_per_hour": 0.5, "tank": 8 } }` *(burns only while working; self-refuels < 25%; `idle_unpowered` at 0%)*
  - `stages`: `[{ "id": "standard", "min_age_days": 0 }]` *(constructs do not age-evolve)*
- **Sample Names:** *Cobble, Pebbles, Grit, Boulder, Slate, Cairn, Crumb, Mossblock*
- **Backstory Pool (`cobble_golem_*`):**
  - `cobble_golem_01`: *"Previously employed as a garden wall for forty years. Prefers walking."*
  - `cobble_golem_02`: *"Has never hurried once in its existence and sees no reason to start."*
  - `cobble_golem_03`: *"Technically owes its moss rent."*
  - `cobble_golem_04`: *"Carries ten sacks of flour with the emotional range of a paperweight."*
  - `cobble_golem_05`: *"Guaranteed waterproof, frostproof, and mildly stubborn."*
  - `cobble_golem_06`: *"Merchant swore it was 'gently used.' One knee squeaks in damp weather."*

---

## 2. M1 Habitats (2 Structures)

| ID | Name | Size | Environment | For Schedule | Capacity | Visual / Notes |
|---|---|---|---|---|---|---|
| `loam_patch` | Loam Patch | `[1, 1]` | `outdoor` | `day` | `1` | Rich dark soil bed bordered by pebbles; Treant roots inside at dusk. *(Replaces earlier `cozy_nest` placeholder.)* |
| `lantern_roost` | Lantern Roost | `[1, 1]` | `outdoor` | `night` | `1` | Warm timber post with hanging brass glass lantern; Moth curls up by day. |

---

## 3. M1 Crops, Workstations & Interlocking Recipes

### Crops (`crops.json`)
| ID | Name | Growth Days | Stages | Water Need | Grow Band | Harvest Band | Yield | Seed Price | Sell Value |
|---|---|---:|---:|---|---|---|---|---:|---:|
| `wheat` | Wheat | 2 | 4 | `low` | `any` | `any` | 2–3 | 3g | 4g |
| `sunberry` | Sunberry | 3 | 4 | `high` | `day` | `any` | 2–3 | 6g | 6g |
| `mana_bloom` | Mana-Bloom | 3 | 4 | `low` | `night` | `night` | 1–2 | 10g | 12g |

### Workstations (`workstations.json`)
| ID | Name | Size | Work Type | Slots | Environment | Recipes |
|---|---|---|---|---:|---|---|
| `well` | Stone Well | `[2, 2]` | `tend` | 1 | `outdoor` | *(Water source for `tend` jobs)* |
| `mill` | Quern Mill | `[2, 2]` | `mill` | 1 | `outdoor` | `flour_from_wheat` |
| `press` | Berry Press | `[2, 2]` | `press` | 1 | `outdoor` | `jam_from_sunberry` |
| `hearth` | Stone Hearth | `[2, 2]` | `cook` | 1 | `outdoor` | `tart_from_flour_jam` |
| `infuser` | Mana Infuser | `[2, 2]` | `infuse` | 1 | `outdoor` | `fuel_from_mana_bloom` |

*(M1 note: stations default to `outdoor` so players aren't forced to build walls/roofs before M1 core loop is tested; indoor bonus/tags wire cleanly in M2.)*

### Recipes (`recipes.json`)
| ID | Station | Inputs | Outputs | `work_units` | ~Real Time (`work_speed 1.0`) | Output Value |
|---|---|---|---|---:|---:|---:|
| `flour_from_wheat` | `mill` | 2× `wheat` | 1× `flour` | 40 | ~4s | 10g |
| `jam_from_sunberry` | `press` | 2× `sunberry` | 1× `sunberry_jam` | 60 | ~6s | 16g |
| `tart_from_flour_jam` | `hearth` | 1× `flour` + 1× `sunberry_jam` | 1× `sunberry_tart` | 80 | ~8s | 40g |
| `fuel_from_mana_bloom` | `infuser` | 2× `mana_bloom` | 2× `mana_fuel` | 60 | ~6s | 15g |

---

## 4. M1 Traveling Merchant & Starter Contracts

- **Visit Cadence (M1):** Merchant visits every morning (or remains camped at the roadside stall in M1 so playtesting never waits on travel timers; rotating contract board refreshes every 3 in-game days or upon completion).
- **Merchant Stock:**
  - Seeds: `wheat_seed` (3g), `sunberry_seed` (6g), `mana_bloom_seed` (10g)
  - Tech Unlock: **`town_ledger`** (**150g**) — unlocks the RimWorld-style Town Ledger UI (stockpile zone filters, global bill editor, worker priority matrix)
  - Construct Worker: **`cobble_golem`** (**500g**) — spawns a Moss-Cobble Golem on purchase (comes pre-filled with 4 `mana_fuel` so it gets straight to work!)
- **Starter Rotating Contracts (3 tiers to guide M1 progression):**
  1. `contract_flour_starter`: Wants `5× flour` → **80g** *(early cash flow before tarts)*
  2. `contract_jam_order`: Wants `4× sunberry_jam` → **100g** *(bridges toward Town Ledger)*
  3. `contract_tart_feast`: Wants `5× sunberry_tart` → **250g** *(convergent chain payoff → fuels Golem purchase!)*
