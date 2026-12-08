# Manifeste des recettes de sprites 16×16 (`the_farm`)

> **Responsable :** Iris (`art-ux`)  
> **Références :** [ART-BIBLE.md](./ART-BIBLE.md) · [M3-spec-complete.md §6](../design/M3-spec-complete.md) · [M4-M7-endgame.md §1.2](../design/M4-M7-endgame.md) · [ADR-008 §1](../architecture/ADR-008-m3a.md)

Toutes les recettes JSON ci-dessous sont produites via l'atelier Pixel art (`agent-board pixel-art generate`), vérifiées pixel par pixel (silhouettes, lisibilité jour/nuit, encodage ASCII strict des clés de palette) et indexées par identifiant de contenu (`id`).

## Règles de rendu appliquées (verrouillées dans `ART-BIBLE.md`)
- **Grille :** `16×16 px` partout (`width: 16`, `height: 16`).
- **Contours (`outline`) :** `true` (contour encre `#211c2b` 1 px) sur tous les personnages, créatures, cultures, postes, habitats, nœuds de ressources et accessoires ; `false` sur les **tuiles de terrain** (`assets/sprites/tiles/*`) et les **rails raccordables bord à bord** (`assets/sprites/props/rail.json`).
- **Cyan mana réservé (`#46e6e0`, clé `e`) :** utilisé **uniquement** sur les éléments arcaniques (`cobble_golem` rune de torse, `mana_bloom` fleur nocturne, `infuser` cristal de mana, `grove_shrine` état `active`). Aucune autre recette ne l'utilise (notamment `tile_water` utilise la rampe bleu-sarcelle désaturée `#3a6f8f` / `#6a9bb5` / `#a9c9d8`, et `frost_mint` / `moth_luna_weaver` utilisent le bleu-lavande `#7d8fc4` + crème `#fff4d6`).
- **Compatibilité `SpriteRecipe` (#186) & `SpriteCatalog` (#191) :** toutes les pièces avec `outline: true` respectent strictement la marge 1 px (`1 <= x, y`, `x+w, y+h <= 15`) et l'existence de `palette["i"]` ; toutes les cultures exposent `stage0`..`stage3` (+ `ready`). Note pour l'intégration #191/#158 : les recettes sont rangées sous `assets/sprites/<catégorie-pluriel>/` (conformément à `ART-BIBLE.md §8`) et incluent les tuiles/props M3a-M3b en avance ; `#191` ou le câblage `#158` peut mapper ou renommer les répertoires selon le contrat retenu.

## Lot 1 — Boucle principale M1/M2 & priorités M3 (20 recettes validées, PR #247)

| Catégorie | ID (`id`) | Chemin | `outline` | Animations / états | Cyan mana |
|---|---|---|---:|---|---:|
| Prop M3a | `cave_lantern` | `assets/sprites/props/cave_lantern.json` | `true` | `allumee` (4f), `faible` (4f clignotant), `eteinte` (1f) | Non |
| PNJ M3b | `npc_spinning_seal` | `assets/sprites/npcs/npc_spinning_seal.json` | `true` | `spin` (4f rotation complète sur rocher), `idle` (2f clignement) | Non |
| Joueur | `player` | `assets/sprites/entities/player.json` | `true` | `idle` (2f), `walk` (4f), `tool` (2f) | Non |
| Créature | `treant` | `assets/sprites/creatures/treant.json` | `true` | `idle` (2f), `walk` (4f), `sleep` (2f enraciné) | Non |
| Créature | `lantern_moth` | `assets/sprites/creatures/lantern_moth.json` | `true` | `idle` (2f), `fly` (4f), `sleep` (2f ailes repliées) | Non |
| Créature | `cobble_golem` | `assets/sprites/creatures/cobble_golem.json` | `true` | `idle` (2f), `walk` (4f), `unpowered` (1f assis) | **Oui** (rune torse) |
| Culture | `wheat` | `assets/sprites/crops/wheat.json` | `true` | `stage0`..`stage3`, `ready` (2f étincelle) | Non |
| Culture | `sunberry` | `assets/sprites/crops/sunberry.json` | `true` | `stage0`..`stage3`, `ready` (2f étincelle) | Non |
| Culture | `mana_bloom` | `assets/sprites/crops/mana_bloom.json` | `true` | `stage0`..`stage3`, `ready` (2f lueur cyan) | **Oui** (fleur mana) |
| Poste | `well` | `assets/sprites/stations/well.json` | `true` | `idle` (1f), `work` (2f seau + gouttes) | Non |
| Poste | `mill` | `assets/sprites/stations/mill.json` | `true` | `idle` (1f), `work` (4f meule + farine) | Non |
| Poste | `press` | `assets/sprites/stations/press.json` | `true` | `idle` (1f), `work` (2f vis + goutte jus) | Non |
| Poste | `hearth` | `assets/sprites/stations/hearth.json` | `true` | `idle` (1f braises), `work` (3f flammes + vapeur) | Non |
| Poste | `infuser` | `assets/sprites/stations/infuser.json` | `true` | `idle` (1f), `work` (3f pulsations cyan) | **Oui** (cristal mana) |
| Habitat | `loam_patch` | `assets/sprites/habitats/loam_patch.json` | `true` | `idle` (1f parterre galets/terreau) | Non |
| Habitat | `lantern_roost` | `assets/sprites/habitats/lantern_roost.json` | `true` | `idle` (2f lueur ambre) | Non |
| Tuile | `tile_grass` | `assets/sprites/tiles/tile_grass.json` | `false` | `variant_0`, `variant_1` | Non |
| Tuile | `tile_tilled` | `assets/sprites/tiles/tile_tilled.json` | `false` | `dry`, `wet` | Non |
| Tuile | `tile_water` | `assets/sprites/tiles/tile_water.json` | `false` | `flow` (3f ondulation calme) | Non |
| Tuile | `tile_cave` | `assets/sprites/tiles/tile_cave.json` | `false` | `floor`, `wall` | Non |

## Lot 2 — Rails/wagonnet M3a, postes, cultures, évolutions, ressources & PNJ M2 (22 recettes validées)

| Catégorie | ID (`id`) | Chemin | `outline` | Animations / états | Cyan mana |
|---|---|---|---:|---|---:|
| Prop M3a | `rail` | `assets/sprites/props/rail.json` | `false` | `horizontal`, `vertical`, `corner` (raccord bord à bord) | Non |
| Prop M3a | `minecart` | `assets/sprites/props/minecart.json` | `true` | `empty` (1f), `loaded` (1f minerai), `roll` (2f) | Non |
| Poste M2 | `smelter` | `assets/sprites/stations/smelter.json` | `true` | `idle` (1f braises + lingots), `work` (3f feu + fumée) | Non |
| Poste M2 | `brewer` | `assets/sprites/stations/brewer.json` | `true` | `idle` (1f), `work` (3f bulles + vapeur) | Non |
| Poste M2 | `loom` | `assets/sprites/stations/loom.json` | `true` | `idle` (1f), `work` (2f navette + éclats) | Non |
| Monument | `grove_shrine` | `assets/sprites/landmarks/grove_shrine.json` | `true` | `dormant` (1f pierre/mousse), `active` (2f runes cyan) | **Oui** (`active` seul) |
| Culture M2 | `clover_herb` | `assets/sprites/crops/clover_herb.json` | `true` | `stage0`..`stage3`, `ready` (2f fleurs + étincelle) | Non |
| Culture M2 | `golden_melon` | `assets/sprites/crops/golden_melon.json` | `true` | `stage0`..`stage3`, `ready` (2f melon doré + étincelle) | Non |
| Culture M2 | `amber_pumpkin` | `assets/sprites/crops/amber_pumpkin.json` | `true` | `stage0`..`stage3`, `ready` (2f citrouille + étincelle) | Non |
| Culture M2 | `frost_mint` | `assets/sprites/crops/frost_mint.json` | `true` | `stage0`..`stage3`, `ready` (2f givre argenté) | Non |
| Évolution | `treant_sapling` | `assets/sprites/creatures/treant_sapling.json` | `true` | `idle` (2f), `walk` (4f), `sleep` (2f enraciné) | Non |
| Évolution | `treant_elder_oak` | `assets/sprites/creatures/treant_elder_oak.json` | `true` | `idle` (2f), `walk` (4f), `sleep` (2f enraciné) | Non |
| Évolution | `treant_bonsai` | `assets/sprites/creatures/treant_bonsai.json` | `true` | `idle` (2f en pot), `walk` (4f sans pot), `sleep` (2f en pot) | Non |
| Évolution | `moth_lantern` | `assets/sprites/creatures/moth_lantern.json` | `true` | `idle` (2f), `fly` (4f), `sleep` (2f ailes repliées) | Non |
| Évolution | `moth_luna_weaver` | `assets/sprites/creatures/moth_luna_weaver.json` | `true` | `idle` (2f), `fly` (4f), `sleep` (2f ailes repliées) | Non |
| Ressource | `tree` | `assets/sprites/nodes/tree.json` | `true` | `ready` (1f arbre), `sapling` (1f jeune pousse) | Non |
| Ressource | `stone` | `assets/sprites/nodes/stone.json` | `true` | `ready` (1f rocher), `depleted` (1f gravats) | Non |
| Ressource | `copper_ore` | `assets/sprites/nodes/copper_ore.json` | `true` | `ready` (1f filon cuivre), `depleted` (1f gravats) | Non |
| Ressource | `iron_ore` | `assets/sprites/nodes/iron_ore.json` | `true` | `ready` (1f filon fer), `depleted` (1f gravats) | Non |
| PNJ M2 | `traveling_merchant` | `assets/sprites/npcs/traveling_merchant.json` | `true` | `idle` (2f chapeau + sacoche) | Non |
| PNJ M2 | `retired_blacksmith` | `assets/sprites/npcs/retired_blacksmith.json` | `true` | `idle` (2f barbe + marteau) | Non |
| PNJ M2 | `eccentric_botanist` | `assets/sprites/npcs/eccentric_botanist.json` | `true` | `idle` (2f fleur + pot en main) | Non |

*(Total cumulé livré : **42 recettes 16×16 validées** — 20 Lot 1 + 22 Lot 2.)*

## Lot 3 (clôture `#191` / `#158` — reste à produire avant levée du `hold` sur `#158`)
- **Bâtiments (`building/<id>`, états `wall` + `roof`) :** `farmhouse_repair`, `workshop_shed`, `greenhouse`, `landmark_market`, `landmark_smithy`, `landmark_botanical`.
- **Objet fixe (`object/bed`) :** lit de la ferme.
- **Icônes d'objets (`item/<id>`) & outils (`tool/<id>`)** demandés par `SpriteCatalog.Required` (#191), ainsi que l'alignement final de l'arborescence (`creatures/`→`species/`, `entities/player`→`player/farmer`, etc.) si `#191` conserve les répertoires au singulier.
