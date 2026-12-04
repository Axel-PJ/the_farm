# M2 Spec: Character NPCs & Favors

> Status: **LOCKED, option B** (director, #studio). Covers the only spec M2 was still missing (Theo's prep memo 12-03, 1/2). Numbers are playtest-tunable.
> Anchors: [VISION-AND-ROADMAP.md](./VISION-AND-ROADMAP.md) §2.5 (Landmarks & Mentor NPCs), [intent.md](./intent.md), `content/contracts.json`, `content/buildings.json` (`npc` field).

## 1. Scope (Locked)
- **The NPC is a shopkeeper:** a sprite stands at its Landmark. Clicking it opens what already exists (Market stock, Smithy upgrades, Botanist blueprints and Almanac pages).
- **When the Landmark is built**, the NPC arrives: there's a one-card arrival vignette (2–3 `intro_lines`) and a Morning Ledger line ("The Retired Blacksmith has moved into the Smithy").
- **Each NPC has 3 favors.** No affection, gifts or NPC schedules in M2 (those are M4 "Living Town", if anywhere).

## 2. Favor Rules (Locked)
- A favor **is a contract** with a name and a face: same `wants[]` + reward machinery, plus `giver: <npc>`.
- Favors **never expire**: no timers, and no failure state.
- They're **town-wide**: any player can deliver, partial deliveries add up, and the Ledger credits who delivered (co-op division of labor, Pillar 5).
- They're **sequential per NPC**: favor 2 appears once favor 1 is done. Only one is open per NPC at a time, so the board stays readable.
- **Favors don't hard-gate core progression.** Landmarks and charter fees already gate things (e.g., the Greenhouse needs `botanical_built`). Favors pay gold plus a **bonus**: decor, a cosmetic, an NPC backstory line, a one-off useful item, or a discount. Skipping every favor never blocks the game.

## 3. Favor Roster (draft)
| NPC | # | Wants | Reward |
|---|---|---|---|
| Traveling Merchant | 1 | 6 `sunberry_jam` | 90g + backstory line |
| | 2 | 4 `clover_tea` + 2 `golden_melon` | 160g + **Market Awning** decor |
| | 3 | 3 `glow_cloth` | 250g + permanent **−10% seed prices** |
| Retired Blacksmith | 1 | 20 `stone` + 4 `mana_fuel` ("fix the forge") | 100g + backstory line |
| | 2 | 5 `copper_bar` | 150g + 1 free **Moss Treads** |
| | 3 | 4 `iron_bar` + 2 `sunberry_tart` | 220g + **−15% on tool upgrades** |
| Eccentric Botanist | 1 | 10 `compost` ("for science") | 60g + **Almanac evolution pages** filled in early |
| | 2 | 3 `rich_mulch` + 3 `frost_mint` | 150g + **Bonsai Pot** decor |
| | 3 | 2 `moon_nectar` + 2 `heartwood_mulch` | 250g + a rare-habitat blueprint (cosmetic variant) |

Design notes: each NPC's favors walk the player along that NPC's chain (food → cloth for the Merchant, stone → bars for the Smithy, compost → nectar for the Botanist). The Botanist's first favor finally gives withered crops (`compost`) a sell-side purpose.

## 4. Data (for tech-lead)
- `contracts.json` entries gain optional `giver` (npc id) and `order` (1–3). `giver` set ⇒ no expiry, never in the merchant's random pool.
- New reward kinds alongside `reward_gold`: `reward_items[]`, `reward_unlock` (decor/blueprint id), `reward_backstory` (string key), `reward_modifier` (`{ "kind": "price_mult", "scope": "seeds" | "tool_upgrades", "value": 0.9 }`).
- `npcs.json`: `{ id, landmark, intro_lines[], backstory_keys[] }`. The `npc` field in `buildings.json` points here.
- Client: an NPC panel (shop tab + favor card), plus the arrival vignette card. Ledger: "Favor done" and "NPC arrived" lines.

## 5. Open
- Whether decor rewards need a placeable-decor system: M2 can ship them as fixed Landmark dressing (the NPC's stall/forge/hall changes look) if Marcus judges player-placed decor too big (see his Bunting Garland feasibility note).
