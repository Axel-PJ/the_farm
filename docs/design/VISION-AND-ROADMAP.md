# Full-Game Vision & Multi-Milestone Roadmap — `the_farm` *(Working Title)*

> **Status:** Phase 2 Vision Locked v0.1 (Settled Pillars with Studio Director)  
> **Owner:** `designer` (Theo)  
> **Anchors:** [GDD.md](./GDD.md) · [M1-content-and-creatures.md](./M1-content-and-creatures.md) · [M2-seasonal-calendar.md](./M2-seasonal-calendar.md)

---

## 1. World Premise & Tone
- **Premise — Fresh Frontier Charter Around Ancient Ruins:** 1–4 pioneer friends are chartered to settle an untamed valley teeming with quirky wild creatures and mysterious ancient ruins (dormant Waystones, forgotten Golem workshops, overgrown landmarks). Explains why players start hands-on with 0 workers, why every server world feels fresh, and why NPCs gradually arrive as landmarks are built.
- **Tech / Visual Vibe:** To be refined deeper alongside `art-ux` (building on the settled *Core Keeper*-style top-down pixel art baseline).
- **Working Title:** Keep `the_farm` for now.

---

## 2. Full-Game Pillars (Beyond M1)

1. **Procedurally Generated Multi-Biome World:**
   - Seeded procedural worlds (*Core Keeper*-style exploration) with **4–5 starter biomes** (baseline to refine in world-building):
     - *Sunlit Meadow* (starter town, farming, cozy homesteading)
     - *Whispering Woods* (forestry, carpentry, mushrooms, nocturnal ecology)
     - *Glowing Caves / Deep Hollow* (mining, cave-affinity creatures, **light optional combat**)
     - *Ember Quarry / Frost Peaks* (late-game smithing, arcane mana refinement, winter/frost creatures)
   - **Cozy Safety Guarantee:** Combat is strictly **light, optional & expedition-scoped** (caves/outer biomes for rare ores, relics, wild seeds). **Your town and outposts are never raided.**

2. **Pre-Built Structures with Seamless Roof-Off Interiors:**
   - Players place pre-built structures (Farmhouse, Greenhouse, Millhouse, Barn, Smithy, Observatory) directly on the world map.
   - Walking inside smoothly lifts/fades the roof — **no loading screens or separate interior maps** — and automatically tags interior tiles as `environment: indoor` so indoor stations and creatures run live in the same simulation.

3. **Declarative Flat-File Trades ("Content Packs"):**
   - Every trade — Farming, Baking, Forestry/Carpentry, Mining/Smithing, Alchemy/Mana-craft, Ranching, Tavern/Brewing — runs on the **exact same declarative JSON engine** (`items`, `crops`, `workstations`, `recipes`, `species`, `habitats`, `lure_rules`, `contracts`, `buildings`).
   - Adding a new trade or recipe chain should require **dropping in flat JSON config files**, with zero trade-specific code paths (and clean mod support down the road).

4. **Multi-Biome Outposts & Pure Living Logistics:**
   - Players can build satellite bases across every biome.
   - **Player Travel:** Unlockable **Arcane Waystones** connect outposts for fast travel.
   - **Goods Transport:** **Caravan Golems & Pack-Critters** physically trek roads between outposts — preserving the Pure Living Logistics pillar at world scale (no teleporter belts).

5. **Personal Tool Progression + Town Reconstruction + Character NPCs:**
   - **Tools & Gear:** Players upgrade personal tools (e.g., *Wood → Copper → Iron → Mana* watering cans, hoes, axes, picks, lanterns) so hands-on play scales cleanly alongside worker automation.
   - **Town Reconstruction & Character NPCs:** Rebuilding ruined landmarks invites memorable **Character NPCs** with light stories, quests, and blueprint unlocks — while **players and creatures** remain the ones running the actual stations.
   - **Starter 3 Landmarks & Mentor NPCs:**
     1. **Market Square** → Traveling Merchant settles in (expanded stock, seasonal contracts, occasional Mystery Pods).
     2. **The Smithy** → Retired Blacksmith NPC (tool upgrades & metalworking blueprints).
     3. **Botanical Hall** → Eccentric Botanist NPC (Creature Almanac, evolution research, Greenhouse & rare habitat blueprints).

6. **Collect-Them-All Creature Almanac, Variants & Branching Evolution (In-Game Only, Zero MTX):**
   - **Deterministic Core + Discovery Excitement:** Essential worker roles remain reliably earnable, layered with:
     - **Primary — Rare Lures & Variants:** Top-tier habitats, seasonal windows, biome placement, and high-tier treats unlock surprise rare species and rare color/quirk variants.
     - **Secondary — Mystery Eggs / Sprout-Pods:** Occasional cave finds or merchant curiosities that hatch surprise quirky beings.
   - **Rarity Perk Rule:** Rare/shiny variants grant **visual & Almanac prestige + a modest fun perk** (e.g., +10–15% speed or unique glow/aura) — exciting without ever gating progression behind RNG.
   - **Age + Condition Evolution (Selective Branching):**
     - **Treant (Signature Multi-Biome Branching Line):** *Sproutling Treant* → *Sapling Treant* → **branches by Biome or Interior** where it matures (e.g., Meadow *Elder Oak Treant*, **Indoor/Greenhouse *Bonsai/Conservatory Treant***, Cave *Fungal/Crystal Treant*, Woods *Hollow-Bark Treant*, Quarry/Peaks *Ashwood/Frost-Pine Treant*).
     - **Lantern-Moth (Clean Linear Nocturnal Line):** *Mothling* → *Lantern-Moth* → **Luna-Weaver** (no branching).

---

## 3. High-Level Milestone Roadmap (Draft)

- **Milestone 1 — The Toy Test *(wrapping up)*:** 1–4p client/server, 3 crops, 1 interlocking chain (`Wheat + Sunberry → Tart`) + `Mana-Bloom → Mana Fuel`, 3 starter workers (`Treant`, `Lantern-Moth`, `Moss-Cobble Golem`), stockpiles/bills, Merchant & Town Ledger unlock, dedicated server & offline sim.
- **Milestone 2 — Seasons, Interiors & Evolution:** 28-day seasonal calendar (1-day harvest grace + compost, indoorsy winter), first pre-built roof-off interiors (Farmhouse w/ bed & respawn + Greenhouse + Workshop Shed), Age + Condition creature evolution (incl. Treant Meadow/Bonsai branching & Lantern-Moth → Luna-Weaver), personal tool upgrades, first rebuilt Landmarks + Character NPCs.
- **Milestone 3 — Procedural Biomes, Caves & Outposts:** Procedural biome generation (Whispering Woods + Glowing Caves), Mining/Smithing & Forestry/Carpentry flat-file trade packs, light optional cave combat, Arcane Waystones (player travel) + Caravan Golems (inter-base goods). Spec input: **Overnight Errands** (send an idle creature off-map overnight to forage seeds/lure items/ruin trinkets; it always returns; finds in the Morning Ledger). Parked here by director 12-04; reconcile with Caravan Golems so goods don't "teleport". **Biome creatures parked here** (director 12-04): Lichensnout, Gravelsnout (caves) and Frostbell Ptarmigan (peaks). They're data-only and wait for M3 world-gen.
- **Idea-deck creature calls (director 12-04):** keep **Cairnshell Tortoise** (data-only; day-schedule + sleeps, so it doesn't overlap the Golem's slow/high-carry 24/7 niche; buildable now), and **cut Prismshell Tortoise** (duplicate tortoise; "never tires" is flavor only).
- **Milestone 4 — Living Town & Almanac (1.0 Scope):** Full 4–5 biome world, full Landmark/NPC cast, Creature Almanac with rare lures/variants + Mystery Pods, late-game Alchemy/Tavern trades, **Town Festivals** (dated seasonal events with a town-wide decor goal and per-player Ledger contributions, e.g. Lantern Parade, Bunting Garland; shelved here by director 12-04, needs an event + decor ADR), Steam/relay co-op polish & moddable content packs.

---

## 4. Queued Next Design Deep-Dives
- [x] **Buildings, Greenhouses & Tools (M2):** Done in [M2-buildings-and-tools.md](./M2-buildings-and-tools.md): trio locked (run-down pre-built Farmhouse + Greenhouse + Workshop as construction sites), tools scale area + speed.
- [ ] **World Tech/Art Vibe & Biome Lore:** Flesh out visual tone with `art-ux` and detail the 4–5 biomes + Character NPC arcs.
- [x] **M2 Evolution Data Spec:** Done in [M2-creature-evolution.md](./M2-creature-evolution.md): `SeasonChanged` eligibility, Grove Shrine ritual, Treant branch-by-environment rule, `branches[]` schema.
- [ ] **Game Title:** Working title remains `the_farm` until ready to brainstorm.
