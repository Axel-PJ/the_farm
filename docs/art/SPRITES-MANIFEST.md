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

## Lot 2 (suite immédiate M2/M3a)
- **Cultures M2 :** `clover_herb`, `golden_melon`, `amber_pumpkin`, `frost_mint`.
- **Postes M2 & Sanctuaire :** `smelter`, `brewer`, `loom`, `grove_shrine`.
- **Évolutions M2 :** `treant_sapling`, `treant_elder_oak`, `treant_bonsai` (+ pot au repos), `moth_lantern`, `moth_luna_weaver`.
- **Nœuds de ressources & PNJ M2 :** `tree`, `stone`, `copper_ore`, `iron_ore`, `traveling_merchant`, `retired_blacksmith`, `eccentric_botanist`.
- **Props M3a :** wagonnet sur rail (`minecart`), rails (`rail`).
