# M2 Draft — Creature Evolution (Age + Condition) & Golem Upgrades

> Status: **LOCKED, ready to merge** (Julian / `designer-opus`). Numbers in §3–4 are playtest-tunable defaults. Locked with director in DM: player-triggered, shared Grove Shrine + hand-crafted treat, new job + stat boost, 3 stages, Golems upgrade via parts.
> Aligned with [VISION-AND-ROADMAP.md](./VISION-AND-ROADMAP.md) §2.5–2.6 (Treant branching, Botanical Hall). Anchors: GDD §2 "Worker Identity" (Age + Condition growth, no XP grind), `M1-content-and-creatures.md` (`stages` hook), `M2-seasonal-calendar.md` (season turn, `compost`).

## 1. Core Rules (Locked)
- **Organics have 3 stages.** Becoming *eligible* is automatic; *evolving* is always **player-triggered** — you can keep a creature small forever if you like it.
- **Eligibility is checked at the season turn** (`SeasonChanged`), using the season just lived:
  - `min_age_seasons` reached (age = seasons lived on the farm; offline-paused seasons don't count), and
  - fed on **≥ 80% of days** (`fed_ratio`), and
  - had a **claimed habitat** for ≥ 80% of days (`habitat_ratio`).
  - An eligible creature shows a small sparkle/leaf icon. The Morning Town Ledger's "Season Turned" card lists who's ready.
- **The trigger is a ritual:** walk the creature to the shared **Grove Shrine** and offer its **species treat**.
  - Treats are **hands-on only** (`hands_on_only: true`): the player has to craft them at a station by hand. They can't be queued as bills or made by workers, so every evolution comes from the player's own work.
- **Evolving gives** the creature **+1 new job capability** (it keeps its old jobs) plus a **stat boost** (≈ +15% on its signature stat). There's also a new sprite and a new name tag (e.g., "Moss the Sapling").
- No de-evolution and no death. If upkeep lapses, the creature just stays eligible-pending until a season meets the ratios (cozy friction).

## 2. Grove Shrine (`grove_shrine`)
- **Pre-placed world landmark, not buildable:** the ancient heart of the forest the farm sits in, present from day 1 as the hub of town. Players can't build or move it. Before any creature is eligible it's just a cozy, mysterious spot; the first eligibility makes it glow.
- Interaction: the player stands at the shrine with the treat in hand, and a creature within ~3 tiles is selected → a short ~3s ritual animation → evolve.
- Co-op: any player can perform it, and the Ledger credits who did ("Pip evolved by Axel").

## 3. Stage Tables (draft numbers — tune in playtest)
| Species | Stage 1 (M1) | Stage 2 | Stage 3 | Treant/Moth treat |
|---|---|---|---|---|
| Treant | `sproutling` | `sapling` (min 1 season) | **branches** (min 2 more seasons): `elder_oak_treant` (meadow/outdoor) or `bonsai_treant` (indoor/greenhouse) — see §3.1 | **Rich Mulch** = 2 `compost` + 1 `flour` (Mill, hands-on) |
| Lantern-Moth | `mothling` | `lantern_moth` (min 1 season) | `luna_weaver` (min 2 more seasons) | **Moon Nectar** = 1 `sunberry_jam` + 1 `mana_bloom` (Press, hands-on) |

What each stage adds:
- **Sapling:** + `mill` (0.8) · `carry` 4 → 6
- **Elder Oak Treant (meadow):** + `haul_heavy` (moves large/bulk items, M2 logistics) · `work_speed` 1.2 → 1.4 · `carry` 6 → 8
- **Bonsai Treant (indoor/greenhouse):** + `prune` (greenhouse crop quality, M2 Greenhouse) · `tend` 1.25 → 1.5 · `environments` += `indoor` · stays small (`carry` 6)
- **Lantern-Moth:** + `brew` (M2 station) · `move_speed` 3.8 → 4.3
- **Luna Weaver:** + `weave` (M2 cloth/textile chain) · `work_speed` 1.2 → 1.4. Also gives off a soft light aura at night (**purely cosmetic**).
- Stage-3 treats cost more: ×2 of the stage-2 recipe plus 1 seasonal ingredient (TBD with the M2 crop list).

### 3.1 Treant Branching (Stage 3)
- **Rule:** the branch is decided by **where the Sapling spent most of its hours in the eligibility season**, counting both work and sleep ticks per `environment` (`outdoor` meadow vs. `indoor`/greenhouse). The majority wins, and a tie goes to `outdoor`.
- **Readable, not hidden:** the eligibility sparkle is tinted by the leading branch (green leaf = Oak, pink blossom = Bonsai), and the Season Turned card says "Moss is growing toward Bonsai." To steer it, move its habitat or job zone next season.
- **M2 ships 2 branches** (Meadow Elder Oak, Greenhouse Bonsai). Cave (Fungal/Crystal), Woods (Hollow-Bark) and Peaks (Ashwood/Frost-Pine) arrive with the M3+ biomes and reuse the same rule with `biome` added as a key.
- Lantern-Moth stays **linear** (Mothling → Lantern-Moth → Luna-Weaver).
- Data: stage 3 becomes `branches[]`: `{ id, when: { environment | biome }, add_capabilities{}, stat_mods{}, sprite }`, and the worker tracks `env_ticks_this_season{}`.

### 3.2 Botanist & Botanical Hall
- The **Grove Shrine** is where the ritual happens. The **Botanist** (Botanical Hall, VISION §2.5) is the guide and does not gate evolution.
- She fills in **Almanac evolution pages** (what each stage and branch needs), shows a creature's **branch preview** a season early, and sells Greenhouse and rare-habitat blueprints.
- Evolution works before the Hall is rebuilt; it's just less explained. That keeps it from becoming a hard progression gate.

Design notes:
- Rich Mulch is the reason `compost` exists: it turns withered crops into progression.
- The 3-season path to stage 3 means the first Elder Oak or Bonsai shows up around Year 1 winter, which fits "winter = indoor crafting & payoffs".

## 4. Golem Upgrades (constructs don't age)
- Golems **don't evolve**. Instead you fit **crafted parts at the same Grove Shrine** (one place for creature growth).
- Each Golem has **2 part slots**. Parts are hands-on crafted and can be swapped:
  - **Brass Core:** `work_speed` 0.7 → 0.85
  - **Moss Treads:** `move_speed` 2.2 → 2.6
  - **Rune Tank:** tank 8 → 12, `burn_per_hour` 0.5 → 0.4
- No age or feeding conditions: it's purely an economic choice (spend gold/materials on parts vs. buying another Golem).
- Part blueprints come from **The Smithy** (Blacksmith NPC, VISION §2.5). Recipes depend on M2 materials (ore/brass), TBD with the cave content.

## 5. Data (for tech-lead)
- `creatures.json` → `stages[]`: `{ id, min_age_seasons, fed_ratio, habitat_ratio, treat_item, add_capabilities{}, stat_mods{}, sprite }`.
- Worker state: `age_seasons`, `days_fed_this_season`, `days_housed_this_season`, `eligible_stage`.
- `recipes.json`: `hands_on_only: true` flag (bill/job system must reject it).
- `parts.json`: `{ id, slot_kind, stat_mods{} }`. Golem state gets `parts[2]`.
- Events: `SeasonChanged` → eligibility pass; `EvolveCommand(worker, shrine)` and `FitPartCommand(golem, part, slot)` are atomic over the player inventory (same pattern as #20).

## 6. Open Questions
1. ~~Shrine unlock?~~ **Locked:** it's a pre-placed forest-hub landmark that exists from day 1 (needs a world-gen/map anchor in M2).
2. ~~Upkeep growth on evolve?~~ **Locked: no.** Evolution is pure reward, and upkeep stays the same at every stage.
3. ~~Luna Weaver aura?~~ **Locked: purely cosmetic.**
