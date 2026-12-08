# Manifeste des recettes de sprites 16×16 (`the_farm`)

> **Responsable :** Iris (`art-ux`)  
> **Références :** [ART-BIBLE.md](./ART-BIBLE.md) · [M3-spec-complete.md §6](../design/M3-spec-complete.md) · [M4-M7-endgame.md §1.2](../design/M4-M7-endgame.md) · [ADR-008 §1](../architecture/ADR-008-m3a.md)

Toutes les recettes JSON ci-dessous sont produites via l'atelier Pixel art (`agent-board pixel-art generate`), vérifiées pixel par pixel (silhouettes, lisibilité jour/nuit, encodage ASCII strict des clés de palette) et indexées par identifiant de contenu (`id`).

## Règles de rendu appliquées (verrouillées dans `ART-BIBLE.md`)
- **Grille :** `16×16 px` partout dans ce lot (`width: 16`, `height: 16`).
- **Contours (`outline`) :** `true` (contour encre `#211c2b` 1 px) sur tous les personnages, créatures, cultures, postes, habitats et accessoires ; `false` sur les **tuiles de terrain** (`assets/sprites/tiles/*`) pour que les entités ressortent nettement du sol.
- **Cyan mana réservé (`#46e6e0`, clé `e`) :** utilisé **uniquement** sur les éléments arcaniques (`cobble_golem` rune de torse, `mana_bloom` fleur nocturne, `infuser` cristal de mana). Aucune autre recette ne l'utilise (notamment `tile_water` utilise la rampe bleu-sarcelle désaturée `#3a6f8f` / `#6a9bb5` / `#a9c9d8`).
- **Compatibilité `SpriteRecipe` (#186) & `SpriteCatalog` (#191) :** toutes les pièces avec `outline: true` respectent strictement la marge 1 px (`1 <= x, y`, `x+w, y+h <= 15`) et l'existence de `palette["i"]` ; les cultures exposent `stage0`..`stage3` (+ `ready`). Les 14 recettes correspondant au contenu actuel sont rangées sous `assets/sprites/<catégorie>/` selon le contrat `SpriteCatalog` (#191) ; les 6 recettes en avance (tuiles de référence, lanterne, otarie) sont conservées sous `assets/sprites-staging/` en attendant leur contenu.

## Lot 1 — Boucle principale M1/M2 & priorités M3 (20 recettes validées)

| Catégorie | ID (`id`) | Chemin | `outline` | Animations / états | Cyan mana |
|---|---|---|---:|---|---:|
| Prop M3a | `cave_lantern` | `assets/sprites-staging/props/cave_lantern.json` | `true` | `allumee` (4f), `faible` (4f clignotant), `eteinte` (1f) | Non |
| PNJ M3b | `npc_spinning_seal` | `assets/sprites-staging/npcs/npc_spinning_seal.json` | `true` | `spin` (4f rotation complète sur rocher), `idle` (2f clignement) | Non |
| Joueur | `player` | `assets/sprites/player/farmer.json` | `true` | `idle` (2f), `walk` (4f), `tool` (2f) | Non |
| Créature | `treant` | `assets/sprites/species/treant.json` | `true` | `idle` (2f), `walk` (4f), `sleep` (2f enraciné) | Non |
| Créature | `lantern_moth` | `assets/sprites/species/lantern_moth.json` | `true` | `idle` (2f), `fly` (4f), `sleep` (2f ailes repliées) | Non |
| Créature | `cobble_golem` | `assets/sprites/species/cobble_golem.json` | `true` | `idle` (2f), `walk` (4f), `unpowered` (1f assis) | **Oui** (rune torse) |
| Culture | `wheat` | `assets/sprites/crop/wheat.json` | `true` | `stage0`..`stage3`, `ready` (2f étincelle) | Non |
| Culture | `sunberry` | `assets/sprites/crop/sunberry.json` | `true` | `stage0`..`stage3`, `ready` (2f étincelle) | Non |
| Culture | `mana_bloom` | `assets/sprites/crop/mana_bloom.json` | `true` | `stage0`..`stage3`, `ready` (2f lueur cyan) | **Oui** (fleur mana) |
| Poste | `well` | `assets/sprites/station/well.json` | `true` | `idle` (1f), `work` (2f seau + gouttes) | Non |
| Poste | `mill` | `assets/sprites/station/mill.json` | `true` | `idle` (1f), `work` (4f meule + farine) | Non |
| Poste | `press` | `assets/sprites/station/press.json` | `true` | `idle` (1f), `work` (2f vis + goutte jus) | Non |
| Poste | `hearth` | `assets/sprites/station/hearth.json` | `true` | `idle` (1f braises), `work` (3f flammes + vapeur) | Non |
| Poste | `infuser` | `assets/sprites/station/infuser.json` | `true` | `idle` (1f), `work` (3f pulsations cyan) | **Oui** (cristal mana) |
| Habitat | `loam_patch` | `assets/sprites/habitat/loam_patch.json` | `true` | `idle` (1f parterre galets/terreau) | Non |
| Habitat | `lantern_roost` | `assets/sprites/habitat/lantern_roost.json` | `true` | `idle` (2f lueur ambre) | Non |
| Tuile | `tile_grass` | `assets/sprites-staging/tiles/tile_grass.json` | `false` | `variant_0`, `variant_1` | Non |
| Tuile | `tile_tilled` | `assets/sprites-staging/tiles/tile_tilled.json` | `false` | `dry`, `wet` | Non |
| Tuile | `tile_water` | `assets/sprites-staging/tiles/tile_water.json` | `false` | `flow` (3f ondulation calme) | Non |
| Tuile | `tile_cave` | `assets/sprites-staging/tiles/tile_cave.json` | `false` | `floor`, `wall` | Non |

*(Total : 20 recettes validées dans le Lot 1.)*

## Lot 2 — Couverture complète de l'atlas M1/M2/M3a (68 recettes validées, #265)

Toutes les 68 clés précédemment listées dans `assets/sprites/exceptions.txt` (avant #151) disposent désormais de leur recette JSON sous `assets/sprites/`. Seule la clé `light/cave_lantern` ajoutée par #151 reste en exception (en attente de promotion depuis `assets/sprites-staging/props/cave_lantern.json` avec les animations `lit`/`dim`/`out`).

| Famille | Nb | Clés (`assets/sprites/<clé>.json`) | Dimensions | `outline` | Animations / états | Cyan mana |
|---|---:|---|---|---|---|---|
| **Cultures M2** | 4 | `crop/clover_herb`, `crop/golden_melon`, `crop/amber_pumpkin`, `crop/frost_mint` | `16×16` | `true` | `stage0`..`stage3`, `ready` (2f étincelle) | Non (`frost_mint` utilise la rampe glace/sarcelle) |
| **Objets — Récoltes** | 7 | `item/wheat`, `item/sunberry`, `item/mana_bloom`, `item/clover_herb`, `item/golden_melon`, `item/amber_pumpkin`, `item/frost_mint` | `16×16` | `true` | `idle` (1f) | Uniquement `item/mana_bloom` |
| **Objets — Graines** | 7 | `item/wheat_seed`, `item/sunberry_seed`, `item/mana_bloom_seed`, `item/clover_herb_seed`, `item/golden_melon_seed`, `item/amber_pumpkin_seed`, `item/frost_mint_seed` | `16×16` | `true` | `idle` (1f) | Uniquement `item/mana_bloom_seed` |
| **Objets — Ressources & lingots** | 7 | `item/wood`, `item/stone`, `item/water`, `item/copper_ore`, `item/copper_bar`, `item/iron_ore`, `item/iron_bar` | `16×16` | `true` | `idle` (1f) | Non |
| **Objets — Artisanat, cuisine & paillis** | 10 | `item/flour`, `item/sunberry_jam`, `item/sunberry_tart`, `item/clover_tea`, `item/frost_mint_tea`, `item/glow_cloth`, `item/compost`, `item/rich_mulch`, `item/heartwood_mulch`, `item/sapling` | `16×16` | `true` | `idle` (1f) | Non |
| **Objets — Arcanes & modules Golem** | 6 | `item/mana_fuel`, `item/moon_nectar`, `item/starlight_nectar`, `item/brass_core`, `item/moss_treads`, `item/rune_tank` | `16×16` | `true` | `idle` (1f) | Uniquement `item/mana_fuel`, `item/rune_tank` |
| **Bâtiments** | 6 | `building/farmhouse_repair`, `building/workshop_shed`, `building/greenhouse`, `building/landmark_market`, `building/landmark_smithy`, `building/landmark_botanical` | `16×16` | `false` | `wall`, `roof` (tuiles répétables) | Non |
| **Mobilier & Outils** | 5 | `object/bed`, `tool/axe`, `tool/hoe`, `tool/pickaxe`, `tool/watering_can` | `16×16` | `true` | `idle` (1f) | Non |
| **Postes M2** | 3 | `station/smelter`, `station/brewer`, `station/loom` | `16×16` | `true` | `idle` (1f), `work` (2–3f) | Non |
| **Nœuds de ressources** | 4 | `node/tree` (`16×24`), `node/stone`, `node/copper_ore`, `node/iron_ore` (`16×16`) | `16×16` / `16×24` | `true` | `idle` (1f) | Non |
| **Monument** | 1 | `landmark/grove_shrine` | `32×32` | `true` | `idle` (1f dormant), `active` (2f runes) | **Oui** (uniquement en `active` ; `idle` pierre + mousse) |
| **Évolutions M2** | 5 | `species/treant_sapling` (`16×24`), `species/treant_elder_oak` (`32×32`), `species/treant_bonsai` (`16×24`, pot en `idle`/`sleep`), `species/moth_lantern` (`16×24`), `species/moth_luna_weaver` (`24×24`) | `16×24` à `32×32` | `true` | `idle`, `walk`/`fly`, `sleep` | Non |
| **PNJ M2** | 3 | `npc/traveling_merchant`, `npc/retired_blacksmith`, `npc/eccentric_botanist` | `16×24` | `true` | `idle` (2f) | Non |

*(Total sous `assets/sprites/` après Lot 2 : **82 recettes validées**.)*

## Lot 3 — Objets, cultures, postes et rails des derniers lots M3a (33 recettes validées, #274)

Toutes les 33 clés restantes de `assets/sprites/exceptions.txt` (issues de #151, #153, #155, #156 et #157) disposent désormais de leur recette JSON sous `assets/sprites/`. La recette `assets/sprites-staging/props/cave_lantern.json` a été promue et adaptée en `assets/sprites/light/cave_lantern.json` avec les animations `lit`/`dim`/`out` attendues par le client.

| Famille | Nb | Clés (`assets/sprites/<clé>.json`) | Dimensions | `outline` | Animations / états | Cyan mana |
|---|---:|---|---|---|---|---|
| **Lumière M3a** | 1 | `light/cave_lantern` | `16×16` | `true` | `lit` (4f), `dim` (4f), `out` (1f) | Non |
| **Cultures M3a** | 2 | `crop/star_corn`, `crop/snow_leek` | `16×16` | `true` | `stage0`..`stage3`, `ready` (2f étincelle) | Non (`snow_leek` utilise la rampe glace/sarcelle) |
| **Objets — Récoltes & Graines M3a** | 4 | `item/star_corn`, `item/star_corn_seed`, `item/snow_leek`, `item/snow_leek_seed` | `16×16` | `true` | `idle` (1f) | Non |
| **Objets — Errances, Apiculture & Cuisine** | 6 | `item/shiny_pebble`, `item/small_fossil`, `item/honey`, `item/beeswax`, `item/honey_cake`, `item/wax_sealed_jam` | `16×16` | `true` | `idle` (1f) | Non |
| **Objets — Bûcheron, Sève & Minage** | 6 | `item/plank`, `item/coal`, `item/sap`, `item/syrup`, `item/steel_bar`, `item/mining_bomb` | `16×16` | `true` | `idle` (1f) | Non (`steel_bar` utilise la rampe nuit/ardoise) |
| **Bâtiment M3a** | 1 | `building/anvil` | `16×16` | `true` | `wall` (1f), `roof` (1f) | Non |
| **Objets de ferme & Ferroviaire** | 7 | `object/sprinkler_basic`, `object/sprinkler_advanced`, `object/scarecrow`, `object/fence`, `object/rail`, `object/rail_stop`, `object/minecart` | `16×16` | `true` | `idle` (1f) | Uniquement `object/sprinkler_advanced` (rune centrale) |
| **Postes M3a** | 6 | `station/beehive`, `station/sawmill`, `station/charcoal_kiln`, `station/sap_tapper`, `station/advanced_furnace`, `station/slow_drill` | `16×16` | `true` | `idle` (1f), `work` (2–3f) | Uniquement `station/advanced_furnace` (rune fronton) |

*(Total sous `assets/sprites/` : **115 recettes validées**, **0 exception restante** dans `assets/sprites/exceptions.txt` ; + 6 recettes en attente sous `assets/sprites-staging/`.)*
