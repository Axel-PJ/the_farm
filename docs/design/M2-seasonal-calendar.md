# M2 Draft — Seasonal Calendar & Crop Windows

> Status: **DRAFT for director review** (Julian / `designer-opus`, covering for Theo). Non-blocking for M1.
> Anchors: GDD §2 "Farming, Seasons & Economy", Pillar 4 (Cozy Friction), `content/config.json → days_per_season: 28`.

## 1. Year Shape
- 4 seasons × **28 days** = 112-day year. At 20 real min/day, one season ≈ **9.3 h of active play** (Stardew ≈ 6.5 h).
  - ⚠️ Pacing flag: that's long for a co-op group playing 2–3 h sessions (~3–4 sessions per season). Playtest M2 at 28; fallback is 21 (≈7 h). It's config-only, so no code risk.
- Order: `spring → summer → autumn → winter`. Year counter increments on winter → spring.
- Seasons **pause when the server is offline** (already settled in GDD); only online days count.
- Day/Night bands stay fixed at 06:00–20:00 / 20:00–06:00 in M2 (no seasonal day-length shift) — avoids ADR-003/004 churn. Revisit post-M2 as polish.

## 2. Season-Change Rule (Cozy, Not Punishing)
Stardew-style instant crop death conflicts with Pillar 4. Proposal:
- **Mature** out-of-season crops stay harvestable for a **3-day grace** (`season_grace_days: 3`), then wither.
- **Immature** out-of-season crops wither immediately on the season turn but drop **`compost`** (1 per tile) — a loss with a consolation, never zero.
- `compost` feeds M2 fertilizer (`+1 quality` or `−1 growth day`, TBD), so the mistake becomes an input.
- The Morning Town Ledger on day 1 gets a **"Season Turned"** card: what withered, what's in season, merchant demand shifts.

## 3. Crop Windows (M1 crops + M2 slots)
| Crop | Seasons | Why |
|---|---|---|
| `wheat` | spring, summer, autumn | Hardy staple; keeps the flour chain alive 3/4 of the year. |
| `sunberry` | spring, summer | Water-hungry summer fruit. **Jam is the preserve** → stockpiling jam in summer is the winter tart strategy. |
| `mana_bloom` | autumn, winter | Night arcane crop; makes winter the **Golem season** (fuel peaks when organics have little to tend). |

- **Winter is deliberately thin outdoors** → this is where M2's indoor/greenhouse and cave content earns its place (GDD open question). Winter = crafting, Town Projects, evolution payoffs.
- M2 adds ~1 new crop per season (4 total) to make each season feel distinct; names/specs are a follow-up.
- Data: `crops.json` gains `"seasons": ["spring", "summer"]` (empty/missing = all seasons, so M1 data stays valid).

## 4. Economy Hooks
- Merchant `season_price_mods`: in-season raw crops **×0.8**, out-of-season **preserves/processed goods ×1.3**. Rewards storage and chains over raw selling.
- Seasonal contract pool: each season draws from its own contract list (e.g., winter *Hearth Feast* wants tarts → only feasible if you stored summer jam).
- Optional (playtest): a **season-end festival contract** on day 28 as a shared co-op goal.

## 5. Creature Hooks (bridges to the evolution spec)
- Some M2 species are **lured only in certain seasons** (e.g., a winter-only frost species), so each season has a "who might show up" beat.
- **Age is counted in seasons lived.** Stage-up is checked **at the season turn**: e.g., `sapling → elder_treant` if, over the past season, the creature was fed on ≥80% of days and had a claimed habitat. No XP, no hidden math, and it pays off at a predictable moment (the Season Turned ledger).
- Full Age + Condition evolution spec = separate doc (next).

## 6. Data Summary (for tech-lead)
- `content/config.json`: `days_per_season`, `season_grace_days`, `season_order`.
- `crops.json`: optional `seasons` array.
- `merchant.json`: `season_price_mods`, per-season `contract_pools`.
- `creatures.json`: optional `lure_seasons`; stage `conditions` evaluated on `SeasonChanged` event.
- Sim: one `SeasonChanged` event fired by the clock; crops, merchant, evolution and the Ledger subscribe to it.

## 7. Open Questions for Director
1. Keep 28 days, or pre-commit to 21 if early playtests drag?
2. Withered-to-compost grace (proposed) vs. harsher Stardew-style death?
3. Should winter have **zero** outdoor crops other than mana-bloom (strong greenhouse pull) or one hardy winter crop?
