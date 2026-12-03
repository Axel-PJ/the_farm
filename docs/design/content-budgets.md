# Content balance budgets — DRAFT (Theo to confirm, then the validator can enforce)

Derived from the current `content/` (3 species, 37 items, 16 recipes, 8 workstations). Numbers are guard-rails for generated content, not final balance.

## Creatures
| | Organic | Golem / construct |
|---|---|---|
| work_speed | 1.0-1.3 (stage 3: up to 1.4) | 0.6-0.8 |
| move_speed | 3.2-3.8 (evolved: up to 4.3) | 2.0-2.4 |
| carry | 3-5 (evolved: 6-8) | 8-12 |
| schedule | day or night | 24_7 |
| upkeep | food + habitat | fuel (`mana_fuel`) |
- **Capabilities:** 2-4 work types per species. One main at 1.1-1.5, others 0.75-1.1. Never above 1.5 before stage 3, never all four strong.
- **Trade-off rule:** organics are faster and better but sleep and need care; golems are slower, work overnight and burn fuel. A new species must be clearly better at something and clearly worse at something.
- **Evolution:** stages need `min_age_seasons`, `fed_ratio` and `habitat_ratio` (about 0.8), a `treat_item`, and at most two condition branches (`environment`: outdoor / indoor / cave). A stat_mod adds to a stat, it never doubles it.
- **Rarity:** common = a starter-biome species reachable with a basic lure; uncommon = needs a seasonal or processed lure; rare = a biome beyond the first or a multi-step treat.

## Items and recipes (values in gold)
- Raw crops: 3-8; premium or seasonal crops: 12-22. Seeds cost 50-60% of the crop.
- A processed item is worth **1.1x to 1.6x** the total value of its inputs; a second-step item up to **2.0x**; the best 3-step product tops out around 40-60.
- Chains are 2-4 steps and should converge with at least one other chain.
- Recipe `work_units`: 20-40 simple, 40-80 medium, 80-120 heavy. Output n of 1-3.

## Stations / jobs
- A **job** is a free-text `work_type` (the validator only checks it is a valid identifier, and that a recipe's work_type matches its station's) plus a workstation (size, `worker_slots` 1-2, environment, optional power) plus 3-6 recipes.
- A new job should be useful to at least one existing creature's capabilities, or ship with a creature that suits it.

## Events and contracts
- Seasonal contract rewards: 100-350 gold for 3-6 items of the matching tier; never gate progress behind a single event; no punishing failure.
