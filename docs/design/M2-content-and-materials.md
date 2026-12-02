# M2 Content Spec — Seasonal Crops, Materials, Landmarks & Upgrades

> **Status:** Proposal v0.1 for Director sign-off & `tech-lead` M2 ADR (Theo / `designer`).  
> **Anchors:** [M1-content-and-creatures.md](./M1-content-and-creatures.md) · [M2-seasonal-calendar.md](./M2-seasonal-calendar.md) · [M2-buildings-and-tools.md](./M2-buildings-and-tools.md) · [M2-creature-evolution.md](./M2-creature-evolution.md)  
> All numeric values below are playtest-tunable v0.1 defaults living in `content/*.json`.

---

## 1. M2 New Seasonal & Greenhouse Crops (4 Crops)

Added alongside M1's `wheat` (`spring, summer, autumn`), `sunberry` (`spring, summer`), and `mana_bloom` (`autumn, winter`):

| ID | Name | Seasons | Environment | Growth Days | Water Need | Grow / Harvest Band | Yield | Seed Price | Sell Value | Role in M2 |
|---|---|---|---|---:|---|---|---|---:|---:|---|
| `clover_herb` | Clover-Leaf | `spring` | `outdoor`, `indoor` | 2 | `low` | `any` / `any` | 2–3 | 4g | 5g | Quick spring staple; brews *Clover Tea*; also yields easy early `compost` if left past spring. |
| `golden_melon` | Golden Melon | `summer` | `outdoor`, `indoor` | 4 | `high` | `day` / `any` | 1–2 | 12g | 22g | High-value water-hungry summer contract crop & summer brew input. |
| `amber_pumpkin` | Amber Pumpkin | `autumn` | `outdoor`, `indoor` | 4 | `normal` | `any` / `any` | 1–2 | 10g | 20g | Hearty autumn staple + Stage-3 Treant evolution treat ingredient. |
| `frost_mint` | Frost-Mint | `winter` | **`indoor` only** *(Greenhouse)* | 3 | `low` | `night` / `any` | 2–3 | 12g | 18g | Winter Greenhouse specialty + *Frost-Mint Tea* + Stage-3 Moth evolution treat ingredient. |

- **Compost Fertilizer Rule (M2):** Applying 1 `compost` to a tilled tile sets `fertilized = true` for that crop cycle, granting **`-1 growth_day` (minimum 1 day)**. *(Also used in Treant's `rich_mulch` treat and Botanical Hall repair.)*

---

## 2. M2 Material Sources (Pre-M3 Biomes Bridge)

Before M3 procedural biomes and Glowing Caves arrive, M2 seeds the starter Meadow perimeter with gatherable resource nodes so Blueprint Sites, tools, and Golem parts work end-to-end:

| Material | Source in M2 | Renewal Rule (Settled) | Tool Gate |
|---|---|---|---|
| `wood` (+ `sapling`) | Starter trees around Meadow perimeter + player-planted saplings | **Player-managed forestry:** trees do not auto-respawn; chop yields `4–6 wood` + `1–2 sapling` (workers/players replant & harvest). | Any Axe (Wood+) |
| `stone` | Surface boulders on the rocky north rim of the Meadow | **Slow natural replenish:** depleted rocky rim spots slowly regenerate over 3–5 in-game days. | Any Pickaxe (Wood+) |
| `copper_ore` | Surface copper veins on the rocky north rim | **Slow natural replenish** (4–6 days); yields `2–3 copper_ore`. | Wood Pickaxe+ |
| `iron_ore` | Deeper/outer rocky outcrops on the north rim | **Slow natural replenish** (5–7 days); yields `2–3 iron_ore`. | **Copper Pickaxe+** |

- **Anti-Stall Safety Net:** Once **Market Square** is rebuilt, the Traveling Merchant stocks small daily batches of `stone` (4g) and `copper_bar` (25g) so co-op groups are never soft-locked waiting on node respawns.

---

## 3. M2 Workstations & New Recipes (Declarative Flat Files)

| Station ID | Name | Size | Work Type | Environment | Unlock | Recipes |
|---|---|---|---|---|---|---|
| `smelter` | Stone Smelter | `[2, 2]` | `smelt` | `outdoor`, `indoor` | **The Smithy** rebuilt | `copper_bar`, `iron_bar`, Golem parts (`hands_on_only`) |
| `brewer` | Copper Kettle | `[2, 2]` | `brew` | `outdoor`, `indoor` | Discovery (harvest `clover_herb` or `frost_mint`) | `clover_tea`, `frost_mint_tea` |
| `loom` | Moon Loom | `[2, 2]` | `weave` | `indoor` | Stage-3 `luna_weaver` / Botanical Hall | `glow_cloth` *(M2 prestige contract / late-winter sink)* |

### M2 Recipes (`recipes.json` additions)
| Recipe ID | Station | Inputs | Outputs | `work_units` | `hands_on_only` | Notes |
|---|---|---|---|---:|---|---|
| `smelt_copper_bar` | `smelter` | 3× `copper_ore` + 1× `wood` | 1× `copper_bar` (20g) | 60 | `false` | Core M2 metal; unlocks Copper tools & Greenhouse. |
| `smelt_iron_bar` | `smelter` | 3× `iron_ore` + 1× `wood` | 1× `iron_bar` (35g) | 80 | `false` | Mid/late M2 metal; unlocks Iron tools & Golem parts. |
| `brew_clover_tea` | `brewer` | 2× `clover_herb` + 1× `water` | 1× `clover_tea` (22g) | 50 | `false` | Uses Stage-2 Lantern-Moth's `brew` capability! |
| `brew_frost_tea` | `brewer` | 2× `frost_mint` + 1× `sunberry_jam` | 1× `frost_mint_tea` (55g) | 70 | `false` | Winter interlocking chain (summer jam + winter greenhouse herb!). |
| `weave_glow_cloth` | `loom` | 2× `mana_bloom` + 1× `clover_herb` | 1× `glow_cloth` (65g) | 90 | `false` | Gives Stage-3 Luna-Weaver's `weave` a high-value M2 payoff. |
| `treat_rich_mulch` | `mill` | 2× `compost` + 1× `flour` | 1× `rich_mulch` | 60 | **`true`** | Stage-2 Treant (`sproutling → sapling`). |
| `treat_heartwood_mulch` | `mill` | 4× `compost` + 2× `flour` + 1× `amber_pumpkin` | 1× `heartwood_mulch` | 90 | **`true`** | Stage-3 Treant (`sapling → elder_oak` / `bonsai`). |
| `treat_moon_nectar` | `press` | 1× `sunberry_jam` + 1× `mana_bloom` | 1× `moon_nectar` | 60 | **`true`** | Stage-2 Moth (`mothling → lantern_moth`). |
| `treat_starlight_nectar` | `press` | 2× `sunberry_jam` + 2× `mana_bloom` + 1× `frost_mint` | 1× `starlight_nectar` | 90 | **`true`** | Stage-3 Moth (`lantern_moth → luna_weaver`). |
| `part_brass_core` | `smelter` | 4× `copper_bar` + 2× `iron_bar` | 1× `brass_core` | 100 | **`true`** | Golem part (`work_speed` 0.7 → 0.85). |
| `part_moss_treads` | `smelter` | 3× `copper_bar` + 4× `compost` + 4× `wood` | 1× `moss_treads` | 90 | **`true`** | Golem part (`move_speed` 2.2 → 2.6). |
| `part_rune_tank` | `smelter` | 4× `iron_bar` + 4× `mana_fuel` | 1× `rune_tank` | 110 | **`true`** | Golem part (tank 8 → 12, burn 0.5 → 0.4). |

*(Note: `cobble_golem` gains `"smelt": 1.0` in M2 species data so Golems can tend the Stone Smelter overnight, fitting the "Golem winter" loop!)*

---

## 4. Starter Buildings, Landmarks & Tool Upgrade Costs (`buildings.json`)

### Buildable Roof-Off Interiors (Construction Sites)
| ID | Name | Footprint | Interior Tiles | Materials | `build_work_units` | Unlock |
|---|---|---|---|---|---:|---|
| `farmhouse_repair` | Farmhouse Restoration | `[6, 5]` *(pre-placed ruin)* | `4×3` (`indoor`, beds + respawn + hearth slot) | `20 wood`, `10 stone` | 120 | Available Day 1 *(tutorial construction site)* |
| `workshop_shed` | Workshop Shed | `[6, 5]` | `4×3` (`indoor` floor for stations/stockpiles) | `40 wood`, `25 stone` | 200 | Farmhouse repaired |
| `greenhouse` | Greenhouse | `[7, 6]` | `5×4` (`indoor` soil, ignores seasons) | `40 wood`, `20 stone`, `10 copper_bar` | 260 | Blueprint from Botanical Hall (or 250g) |

### 3 Starter Ruined Town Landmarks (Pre-Placed Ruin Sites → Rebuilt as Construction Sites)
| Landmark ID | NPC Invited | Construction Materials | Charter Fee (Treasury) | `build_work_units` | Unlocks |
|---|---|---|---|---:|---|
| `landmark_market` | **Traveling Merchant** (settles in) | `30 wood`, `20 stone` | `100g` | 180 | Permanent stall, seasonal contract pools, emergency `stone`/`copper_bar` stock, seasonal seeds. |
| `landmark_smithy` | **Retired Blacksmith** | `40 wood`, `40 stone`, `15 copper_ore` | `250g` | 260 | `smelter` blueprint, Copper & Iron tool upgrades, Golem part recipes (`brass_core`, `moss_treads`, `rune_tank`). |
| `landmark_botanical` | **Eccentric Botanist** | `40 wood`, `20 stone`, `10 compost` | `250g` | 260 | Creature Almanac evolution pages, early Treant branch preview, `greenhouse` & `loom` blueprints. |

### M2 Personal Tool Upgrades (At The Smithy — Wood → Copper → Iron; Mana Reserved for M3)
- **Starter Tools (Day 1, Free):** Wood Hoe, Wood Watering Can, Wood Axe, Wood Pickaxe.
- **Copper Upgrade (per tool):** `5× copper_bar` + `100g` *(Hoe/Can = 3-tile line, 1.15× speed; Pickaxe breaks `iron_ore`).*
- **Iron Upgrade (per tool):** `5× iron_bar` + `250g` *(Hoe/Can = 3×3 area, 1.3× speed; faster chopping/mining).*

---

## 5. Merchant Visit Cadence & Seasonal Contract Pools (M2 Starter Set)
- **Visit Cadence:** Before **Market Square** is rebuilt, the Traveling Merchant visits **every 3rd day** (Days 1, 4, 7, 10... during `day` band 06:00–20:00). Once **Market Square** is rebuilt, the Merchant settles in **permanently** (open daily, with seasonal contracts + emergency `stone`/`copper_bar` stock).
- **Spring:** *Spring Sprouts* (`6× clover_tea` → 180g), *Bakery Restock* (`5× flour` → 80g)
- **Summer:** *Melon Fair* (`4× golden_melon` → 140g), *Jam Harvest* (`5× sunberry_jam` → 130g)
- **Autumn:** *Autumn Harvest* (`4× amber_pumpkin` + `4× flour` → 180g), *Mana Reserve* (`6× mana_fuel` → 140g)
- **Winter:** *Hearth Feast* (`5× sunberry_tart` → 320g, out-of-season preserve bonus!), *Winter Warmth* (`4× frost_mint_tea` → 280g), *Starlight Weave* (`3× glow_cloth` → 260g)
