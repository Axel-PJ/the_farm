# M2 Spec — Buildings & Tool Progression

> Status: **LOCKED with director (DM)**. Numbers are playtest-tunable defaults. Anchors: [VISION-AND-ROADMAP.md](./VISION-AND-ROADMAP.md) §2.5, GDD Pillar 1 (Earned Living Automation), ADR-004 (jobs/hauling).

## 1. Starter Interior Trio (Locked)
All three are roof-off pre-built interiors (`environment: indoor`).
- **Farmhouse:** exists **from day 1 but run-down**: leaky roof, creaky bed, boarded windows. It has a working bed (co-op sleep + respawn, per the GDD bed decision). **Restoring it is the player's first construction site**, which doubles as the construction tutorial. Restoration adds storage and a hearth slot, and fixes the roof (cosmetic + "cozy" Ledger beat).
- **Greenhouse:** construction site. `indoor` crop tiles that ignore season windows, so it's the winter food answer. Home of the Bonsai Treant branch.
- **Workshop Shed:** construction site. `indoor` station slots (warm, dry crafting for winter).

## 2. Construction Sites (Locked)
- The player places a **blueprint ghost** → it becomes a `construction_site` entity with a material bill (e.g., 40 wood, 20 stone).
- **Workers haul the materials** (it reuses the ADR-004 job board: site = stockpile sink with a fixed recipe). Then a `build` job accrues `work_units`, and players can also build by hand.
- Players can always deliver and build by hand too, so solo/early play never stalls without workers.
- A site can be cancelled any time with a 100% material refund (cozy, no punishment).
- Data: `buildings.json` → `{ id, footprint, materials{}, build_work_units, interior, unlock }`.

## 3. Tool Progression (Locked: area + speed)
Tiers: **Wood → Copper → Iron → Mana**. Upgrades come from **The Smithy** (Blacksmith NPC). Each tier gives **both** a bigger area and faster use:
| Tier | Area (hoe / watering can) | Use speed |
|---|---|---|
| Wood | 1 tile | 1.0× |
| Copper | 3 tiles (line) | 1.15× |
| Iron | 3×3 | 1.3× |
| Mana | 5×5 (charged hold) | 1.5× |
- Area tools use **hold-to-charge** (tap = 1 tile always available), so precision is never lost.
- Axes/picks: tier gates which nodes they can break (M3 biomes) plus speed, with no area.
- Design intent: hands-on play stays competitive with workers on *small* plots, while workers win on scale (Pillar 1).

## 4. Open Question
1. "Use speed" vs. **stamina**: M1 has no stamina/energy system. Proposal: **no stamina** (cozy, nothing to manage), with tier speed as the only cost/benefit. Confirm?
