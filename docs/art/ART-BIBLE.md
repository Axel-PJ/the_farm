# Art Bible v0.1 (`the_farm`)

> **Status:** DRAFT, needs director sign-off. Author: Maya (`art-ux-opus`), covering for Iris (`art-ux`).
> **v0.2 proposal (2026-12-04, pending Director approval):** adds §3.1 seasonal ground colours and §5.1 dusk/dawn stop timing, both needed to release the `hold` on #102. Nothing in §3.1 or §5.1 is locked until the Director signs off.
> **Inputs:** [GDD](../design/GDD.md) (Core Keeper-style top-down pixel art, cozy, quirky-not-Pokémon), [M1 content & creatures](../design/M1-content-and-creatures.md), and the PR #28 docs (VISION-AND-ROADMAP, M2-creature-evolution, M2-buildings-and-tools).
> **Settles:** the ADR-005 `art-ux` open items: internal resolution, tile size and lighting approach.

## 1. Pillars
1. **Readable first, pretty second.** You should be able to tell what a thing is, what state it's in and whether you can use it within about 0.5s, at night, with 4 players on screen.
2. **Cozy-weird, not cute-monster.** Creatures look like *garden things that came alive* (moss, stone, bark, lantern glass). Use no big anime eyes, no type-element badges and no battle poses.
3. **One light story.** The sun is soft and warm by day. At night the world goes cool and dim, and the only things that glow are *meaningful* lights (lanterns, moths, mana).

## 2. Grid, Resolution & Sprite Specs
| Spec | Value |
|---|---|
| Tile | **16×16 px** (matches `Atlas.TilePx` and `WorldConstants.SubTile`) |
| Internal resolution | **640×360**, integer-scaled (3× = 1080p, 4× = 1440p, 6× = 4K). Godot: `stretch/mode=viewport`, `scale_mode=integer`, nearest filtering. That's ~40×22 tiles on screen. |
| View | 3/4 top-down. Front faces of objects are visible, roofs and tops are drawn above the base. |
| Key light | Top-left. Cast shadows are a single 1-tile-offset soft blob (50% ink), with no per-sprite shadow shapes. |
| Pixel rules | One pixel scale everywhere: no mixels, no rotated or scaled sprites, no sub-pixel rendering of sprites (the camera may sub-pixel smooth). Max **4 shades per colour ramp** plus outline. |
| Outline | 1px **selective outline** in `ink` (`#211c2b`), never pure black. Inner lines use the darkest shade of the ramp. Interactables always keep a closed outline (night readability, §5). |
| Anchor / pivot | Bottom-centre of the footprint tile. Y-sort on the anchor. |

**Sprite canvases (footprint stays 1 tile unless noted):**
| Thing | Canvas | Notes |
|---|---|---|
| Player farmer | 16×24 | 4 dirs (down, up, side + mirror). Walk 6f @ 10fps, idle 2f, tool use 4f. |
| Stage-1 creatures (Sproutling, Mothling, Golem) | 16×16 (Golem 16×24) | Idle 2–4f, walk 4f, work 4f, sleep 2f loop. |
| Stage-2 creatures | 16×24 | |
| Stage-3 creatures | up to 32×32 (2×2 visual, 1-tile footprint) | Elder Oak is the only wide one. |
| Crops | 16×16, 4 growth frames + 1 "ready" frame | The ready frame gets a 1-frame sparkle cue plus a silhouette change. Colour alone doesn't count. |
| Workstations / habitats | 16×16 – 32×32 to match `size` | 1–2f idle anim when working. Static when idle. |
| Buildings (Farmhouse, Greenhouse, Workshop) | tile multiples, roof-off interiors | Run-down and restored versions of the same base (§6). |
| Icons (items, HUD) | 16×16, plus a 12×12 version only for dense lists | |

## 3. Palette
One master palette (~40 colours) as a Godot `.gpl` / `.hex` in `assets/palette/` (to be added with the first sprite pass). The **roles** below are locked first. Exact hex values are a v0.1 proposal and can be tuned once sprites exist.

| Role | Ramp (dark → light) | Used for |
|---|---|---|
| `ink` | `#211c2b` | Outline, text shadow |
| Meadow green | `#2d4a34` `#3f6b3a` `#6a9a45` `#a7c763` | Grass, leaves, Treant |
| Soil / bark | `#3b2a26` `#5e4032` `#8a6142` `#b98d5e` | Tilled soil, wood, Loam Patch |
| Stone / cobble | `#3c3f4a` `#5d6170` `#8b8f99` `#bcbfc4` | Paths, Golem body |
| Moss (Golem accent) | `#3e6b4a` `#5f9a5c` | Must stay **more emerald/cooler** than meadow green |
| Warm light (amber) | `#7a3f22` `#c66f2c` `#f2a83b` `#ffe08a` | Lanterns, Lantern-Moth, hearth, sunberry |
| Cream / wheat | `#c9a865` `#e8d39a` `#fff4d6` | Wheat, moth fuzz, UI parchment |
| Accent red/pink | `#8e3245` `#d1586a` `#f3a0b0` | Sunberry, Bonsai blossom, warnings |
| **Mana cyan (reserved)** | `#145a66` `#1fa3b0` `#46e6e0` `#c4fff9` | **Mana only** (see rule) |
| Night / moonlight | `#1d2440` `#33406b` `#7d8fc4` `#d6dcf5` | Night tint, Luna-Weaver |

**Rules**
- **Mana cyan is reserved.** Cyan means "mana / arcane powered": the Golem chest rune, Mana-Bloom, Mana Fuel, Mana-tier tools, Waystones and the shrine's arcane parts. **Nothing else may use it** (no cyan water, no cyan UI chrome, no cyan rare variants). Water uses a desaturated teal-blue ramp (`#1f3f57` `#3a6f8f` `#6a9bb5` `#a9c9d8`) that is clearly bluer and duller.
- **Warm amber = living light** (moths, lanterns, hearths). **Cyan = arcane light.** **Moonlight silver-lavender = night and cosmetic auras.** That gives us 3 kinds of light, and none of them overlap.
- Status colours are paired with an icon or shape, never used alone (colour-blind safety): ready = sparkle, needs water = droplet, unpowered = dimmed rune + "zz".
- Rare/shiny variants change the hue *within the species' own ramps* or add a moonlight aura. They never add cyan.

### 3.1 Seasonal Ground Colours (PROPOSED, pending Director approval)
These are the 6 `Atlas` ground columns per season, in atlas column order (`grass0, grass1, tilled0, tilled1, indoor0, indoor1`). Column 1/3/5 is the checkerboard alternate of column 0/2/4 (`variant = (x + y) & 1`), so each pair is the same colour stepped ~6–8% darker, just enough to break up flat fields.

| Season | grass0 | grass1 | tilled0 | tilled1 | indoor0 | indoor1 |
|---|---|---|---|---|---|---|
| Spring | `#78a64a` | `#6f9c44` | `#5e4032` | `#563a2e` | `#b98d5e` | `#ad8356` |
| Summer | `#62983f` | `#5a8e3a` | `#604230` | `#583c2c` | `#b98d5e` | `#ad8356` |
| Autumn | `#a3984c` | `#978d46` | `#563b2f` | `#4f362b` | `#b98d5e` | `#ad8356` |
| Winter | `#cdd3c4` | `#c2c9b8` | `#6a5a52` | `#615249` | `#b98d5e` | `#ad8356` |

- **Spring:** fresh, light, slightly yellow-green grass. Tilled soil is the base moist soil (`#5e4032` from the soil/bark ramp).
- **Summer:** deeper, lusher green, kept light enough that grass/tilled contrast stays ≥ 2.5:1 by day. Tilled soil is a touch warmer and drier.
- **Autumn:** olive-ochre grass that sits between meadow green and cream/wheat, but is clearly more olive than wheat `#c9a865`, so ripe wheat still pops. Tilled soil goes darker, like leaf mulch.
- **Winter:** a frost-dusted pale sage, **warm off-white rather than icy blue**, so it never reads as mana cyan (hue ~85°, far from cyan ~178°) and Mana-Bloom (the only outdoor winter crop) stays the brightest cyan thing on screen. Tilled soil is a frosted, desaturated grey-brown, *lighter* than other seasons so winter plots stay readable under the night tint.
- **Indoor is the same in every season** (warm plank floor from the soil/bark ramp). This follows §5's rule that interiors keep a fixed warm look whatever the time outside. It replaces the current lavender-grey placeholder.
- Day contrast grass vs tilled0: Spring 3.3:1, Summer 2.7:1, Autumn 3.5:1, Winter 4.3:1.
- These are **base fills**. The existing procedural edge shading, furrows and grass speckle in `Atlas.BuildGround` are applied on top unchanged.

## 4. Creature Silhouette Rules (all stages)
Each species has **one signature feature that never changes** across stages and branches. Players should still be able to tell the line from a 1-tile, outline-only silhouette.

| Line | Signature (kept every stage) | Grows by |
|---|---|---|
| **Treant** | Two stubby leaf-ears + top tuft, wooden stub feet | Height first, then crown shape (the branch) |
| **Lantern-Moth** | Round fuzzy body + **2 glowing antenna tips** (amber dots) | Wingspan & wing pattern |
| **Moss-Cobble Golem** | Rounded boulder body + **cyan chest rune** | Doesn't evolve. Fitted parts add silhouette bolt-ons (shoulder slot / back slot) |

**Stage readability**
- **Stage 1 = 16px tall, stage 2 = ~22px, stage 3 = 28–32px.** You should be able to read the stage from size alone.
- **Treant stage 3 branches split the *top third* of the silhouette** while the leaf-ears stay:
  - **Elder Oak (meadow):** broad, *horizontal* crown wider than its body (32 wide), heavier trunk legs, acorn details. It reads as "big, strong hauler".
  - **Bonsai (greenhouse):** stays *small* (16×24), with an asymmetric sculpted canopy of 2–3 cloud-pads, **pink blossom** accents and a tidy, deliberate look. It reads as "precise tender". It stays compact so it's clearly a different direction, not a smaller Oak.
  - **Bonsai idle pot (locked):** when idle or asleep it roots into a small terracotta pot (soil/bark + accent-red ramps, ~10×6 px, under its feet). The pot appears **only in idle/sleep frames** and is never carried while walking or working, so walk/work cycles stay prop-free. A 2–3 frame "hop in / hop out" transition.
  - The eligibility sparkle tint matches the branch (green leaf = Oak, pink blossom = Bonsai), per M2-creature-evolution §3.1.
  - Future M3 branches follow the same rule: same ears, new crown (Fungal = cap, Crystal = facets in the biome's colour *but never mana cyan unless it's mana-themed*, Hollow-Bark = hollow trunk, Ashwood/Frost-Pine = conifer spike).
- **Lantern-Moth line:** Mothling (wings folded, mostly fuzz ball) → Lantern-Moth (cream-amber wings, vest fluff) → **Luna-Weaver** (long trailing tail wings, crescent markings, **silver-lavender moonlight aura** at night, cosmetic only). Its amber antenna tips stay, so it still reads as "a moth".
- **Never** add element symbols, battle stances or angry eyebrows. Eyes are 1–2px dots, and the faces are calm and curious.
- **State must read from silhouette.** Sleep: the Treant roots into its Loam Patch (feet hidden, body lowered 2px), the moth curls around the roost glass. Working: a tool or carried item is visible above the head. Unpowered Golem: it sits (6px lower) and the rune goes dark.

## 5. Day / Night Lighting
Built on what's already in the client: a global `CanvasModulate` tint plus `PointLight2D` lights.

| Band | Global tint (CanvasModulate) | Mood |
|---|---|---|
| Day | `#ffffff` (neutral) | Bright, warm, crisp shadows |
| Dusk | `#f0c8a8` → `#a08ab8` over the band | Golden hour fading to lavender. Moths wake and Treants walk home. |
| Night | `#4a5890` (**floor: no channel below ~25%**, locked as the "in-between") | Moody enough that lanterns visibly matter, but *never pitch-black* and with no gameplay penalty. Tiles, workers and paths must stay readable outside lantern range. |
| Dawn | `#b8b0d0` → `#ffe8d0` | Quick warm-up |

### 5.1 Dusk / Dawn Stop Timing (art review of #102: CONFIRMED, pending Director approval)
`CanvasModulate` is a linear blend between these stops (ticks of day, 1000 ticks = 1 game hour ≈ 50 real s at 20 min/day):

| Tick | Clock | Colour |
|---|---|---|
| 6000 | 06:00 | `#4a5890` (night) |
| 6250 | 06:15 | `#b8b0d0` |
| 6750 | 06:45 | `#ffe8d0` |
| 7000 | 07:00 | `#ffffff` |
| 7000–19000 | 07:00–19:00 | `#ffffff` (day) |
| 19000 | 19:00 | `#ffffff` |
| 19250 | 19:15 | `#f0c8a8` |
| 19750 | 19:45 | `#a08ab8` |
| 20000 | 20:00 | `#4a5890` (night) |
| 20000–6000 | 20:00–06:00 | `#4a5890` |

Art review: the schedule is **confirmed as written in #102, with no changes**.
- It uses this section's existing colours, and the stops sit inside the existing 1-hour blends (dawn 06:00–07:00, dusk 19:00–20:00), so `Daylight()` and the gameplay day/night bands at 06:00/20:00 still line up.
- The 15 / 30 / 15-minute split gives the warm colour (golden hour at dusk, cream at dawn) the longest hold, about 25 s in real time, which is the mood beat we want.
- Night is exactly `#4a5890` at both ends, which respects the ~25% night floor (lowest channel R = 29%).
- Dawn and dusk are mirror images in timing on purpose. An asymmetric version (e.g. a longer dusk) can come later as polish, but isn't needed for #102.

- **Emissives ignore the night tint.** Lantern glass, moth antenna tips, mana runes and the shrine glow are drawn on an unshaded/emissive layer (or a light mask), so they *pop* at night instead of being dimmed.
- **Light budget:** each lit thing is a soft `PointLight2D` with 2–3 hard-edged falloff rings (a pixel-art look, not smooth gradients). Colours: amber `#f2a83b` (lanterns, moths, hearth), cyan `#46e6e0` (mana), moonlight `#d6dcf5` (Luna-Weaver, small). Players carry a small amber lantern light at night (already in the client).
- **Hybrid FX rendering (locked):** sprites, particles (explosions, sparks, dust) and light shapes are drawn in the 640×360 world viewport, so they snap to the pixel grid and stay on-style. A soft **bloom/glow pass runs at native output res** (1080p/1440p/4K) on top, only for emissives (lanterns, mana, moths), to get smooth glow without breaking the pixel art.
- **Night readability test:** at night tint, every interactable (crops, stations, stockpiles, creatures, players) must still be identifiable by outline. The ink outline is never tinted below ~25% contrast against the ground.
- **Interiors** (M2 roof-off) use their own fixed warm tint (`#ffe8d0`) plus a hearth light, whatever the time outside. Windows show the outside band.

## 6. Places & Landmarks
- **Run-down vs restored** (Farmhouse, and the M2 construction sites) share one base sprite. The run-down version uses desaturated, sagging versions of the same ramps, plus boarded windows, a roof hole and ivy. Restored = full saturation, a warm window glow at night, and a chimney puff. Construction sites show a scaffold overlay plus a material-progress HUD chip.
- **Grove Shrine (forest-hub altar):** ancient mossy stone ring around an old root-wrapped altar, 3×3 tiles. It's dormant (stone + moss only) until the first creature becomes eligible, then **cyan rune lines** wake up in the stone (it's arcane, so cyan is allowed). During the ritual a branch-tinted sparkle (green/pink) rises above it. Its silhouette must read as the town's centrepiece from ~10 tiles away.

## 7. HUD & UI Readability
- **Pixel UI at internal res** (640×360) on a `CanvasLayer`, so it **never gets the day/night tint**.
- **Font:** a pixel font with ~8px cap height (24px at 1080p) for body text and 16px for headers. At least 4.5:1 contrast. Text always sits on a panel or has a 1px `ink` shadow, never floats over the world.
- **Panels:** cream parchment (`#fff4d6`) with soil-wood 9-slice frames. Accents are amber for selection and pink-red for warnings. **No cyan chrome** (cyan in the UI only appears on mana items and mana stats).
- **Layout:** hotbar bottom-centre (10 slots, 20×20 each); clock / day / season / co-op sleep % top-right; gold and notifications top-left; Town Ledger and management screens open as full panels (unlocked by progression, per GDD Pillar 1).
- **World overlays:** worker status bubbles above heads (12×12 icon: hungry, no job, no path, sleeping, unpowered), and the hover/selection highlight is a 1px amber outline on the target. Each player's name tag uses one of 4 distinct player colours (from the amber/pink/green/cream ramps), and the tag also carries a shape glyph so players can be told apart without colour.
- **Rule:** if a state matters to the player, it has an icon. Colour only reinforces it.

## 8. Asset Pipeline (minimum)
- Source: Aseprite (`.aseprite` in `art-src/`, exported PNG sheets to `assets/sprites/<category>/`). Tags = animation names that match `content/*.json` (`sprite` field, `stages[].sprite`, `branches[].sprite`).
- Every sprite PR includes a **day + night screenshot** on the test plot.

## 9. Open Style Questions for the Director
1. ~~Internal resolution~~ **LOCKED (director, 2026-12-02): 640×360**, plus hybrid FX rendering (see §5).
2. ~~Pixel-art UI vs hi-res UI~~ **LOCKED (director, 2026-12-02): pixel-art UI everywhere.** A hi-res font fallback is allowed only if Ledger tables fail readability in playtest.
3. ~~Night darkness~~ **LOCKED (director, 2026-12-02): in-between.** The night floor is ~25%, so lanterns make an area clearly nicer and more readable. Nights are purely visual, with no gameplay penalty, and the HUD and worker bubbles are never tinted.
4. ~~Strict mana-cyan reservation~~ **APPROVED for now (director, 2026-12-02)** after reviewing `palette-v0.1.png`. Palette v0.1 and the cyan-only-for-mana rule stand; revisit after the first in-engine pass.
5. ~~Luna-Weaver aura colour~~ **LOCKED (director, 2026-12-02): moonlight silver-lavender** (`#d6dcf5`, cosmetic only).
6. ~~Bonsai Treant presentation~~ **LOCKED (director, 2026-12-02): pot when idle.** Walks free while working, and settles into a tiny pot for idle/sleep.
7. ~~Outline style~~ **LOCKED (director, 2026-12-02): Core Keeper-style.** Characters, creatures, items and props get a **full 1px dark ink outline** (`#211c2b`, see `outline-compare-v0.1.png`, right column). Ground tiles and terrain have **no outlines**, so sprites pop off the floor. Interior shading stays soft; the outline carries night readability.

8. **Seasonal ground colours (§3.1): PROPOSED, awaiting Director approval.** In particular: is a frost-dusted winter (pale sage) OK, versus a fully white snow ground? And are seasonless indoor floors OK?
9. **Dusk/dawn timing (§5.1): art-confirmed, awaiting Director approval.**
10. **Known gap, not blocking #102:** with a plain multiply night tint, the ink outline (`#211c2b`) is close to the tinted ground at night (contrast ~1.0–1.9:1, worst on tilled soil), which is under the §5 night-readability target. The fix belongs to the lighting pass (player lantern / light rings, out of scope for #102) or to a lighter outline at night. This needs a decision before the first sprite pass.

## 10. Not in this doc (follow-ups)
- Audio direction (`docs/art/AUDIO.md`): day/night music beds, creature foley, UI sounds.
- Biome palettes (Woods, Caves, Peaks) are deferred to M3, but must respect the reserved mana cyan.
- Placeholder → final sprite brief list per `content/*.json` entry.
