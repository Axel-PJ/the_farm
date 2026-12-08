# ADR-008 — M3a : Fluidité & rendu, Île 1, grottes, routes, errances, maîtrises

> **Statut :** Proposé · **Responsable :** `tech-lead` (Marcus)
> **Specs :** [M3-spec-complete.md](../design/M3-spec-complete.md), [M4-M7-endgame.md §1](../design/M4-M7-endgame.md) (Charte Fluidité & Rendu), [ART-BIBLE.md](../art/ART-BIBLE.md).
> **S'appuie sur :** ADR-002, ADR-004, ADR-006, ADR-007.

## 1. Passe client (en tête de M3a)
La prédiction locale (`MovementPredictor`) et l'interpolation (`EntityInterpolator`) existent déjà : on les **mesure et on les corrige**, on ne les réécrit pas.

| Sujet | Décision |
|---|---|
| Interpolation | Tout ce qui bouge et vient du serveur passe par `EntityInterpolator`, avec un tampon fixe. Snapshots à 10 Hz aujourd'hui (ADR-002) : passer à 20 Hz seulement si la mesure montre des saccades. |
| Sprites | Un atlas unique chargé depuis `assets/`, indexé par id de contenu. Un id sans sprite affiche un repère visible **et** fait échouer un test de couverture (liste des exceptions explicite, vidée avant la clôture de M3a). |
| Terrain | Autotiling par `TileMapLayer`, calculé côté client à partir des types de tuiles. La sim ne connaît pas les variantes visuelles. |
| Redessin | Les couches qui appellent `QueueRedraw()` à chaque image ne redessinent plus que sur changement ou animation. |
| Game feel | Particules, secousses, gestes d'outil et sons sont **purement client**, déclenchés par la prédiction ou par l'accusé de réception. Aucun effet sur la sim. |
| Mesure | Compteur de temps par image en mode debug. La CI ne peut pas vérifier les 60 FPS : validation par playtest du Directeur. Le soak serveur (p99 < 25 ms) reste obligatoire. |

## 2. Île 1
- **Génération déterministe** à partir d'une graine `world_seed` sauvegardée. Carte unique, 256×256, 4 régions, aucun chargement.
- Les types de terrain (eau, rivière, roche, paroi) utilisent le champ `Kind` existant de `Tile`, avec une table `terrain.json` (praticable, pêchable, constructible).
- Les grottes sont des zones de la même carte, marquées par un nouveau bit de tuile `Cave` (format de chunk v4). `environment` d'une tuile = `cave`, sinon `indoor`, sinon `outdoor`.
- **Fermes existantes :** la zone déjà jouée devient le Centre. La migration ne génère le terrain que dans les chunks **jamais modifiés** et hors des emprises de structures. Rien de construit ou de planté n'est déplacé.
- Le pathfinding traite l'eau et les parois comme bloquantes ; le déplacement du joueur aussi (première collision de tuile : à ajouter côté serveur **et** prédiction).

## 3. Lumière des grottes
- La lumière est **dérivée**, jamais stockée par tuile. Une lanterne ne sauvegarde que `tended_tick` ; `brightness = max(0, 1 - (maintenant - tended_tick) / 12000)`, en ticks de l'horloge du monde (12 h de jeu). Le job apparaît sous 0,25.
- `lit(tuile)` = une source avec `brightness > 0` à portée (rayon dans `content/`). Elle ne filtre que l'éligibilité des créatures diurnes.
- `tend_light` est un job normal avec réservation. Il **ne compte pas** comme travail restant pour la condition d'arrêt hors ligne (sinon la simulation hors ligne ne s'arrêterait jamais).

## 4. Routes A→B
- Une route est un **état de partie** (pas un contenu) : `{ id, source, cible, item?, maintenir? }`, avec `pinned_route` sur la créature.
- Elle réutilise le job `haul` et les réservations. La quantité en transit compte dans le seuil, pour ne pas dépasser « maintenir N ».
- Source ou cible supprimée : la route est supprimée, les créatures redeviennent libres, l'objet porté retourne dans une réserve.

## 5. Errances nocturnes
- État sur la créature : `errand { depart_day }`. Elle marche jusqu'au bord, est masquée, revient à l'aube, puis dépose son butin par un trajet normal.
- Butin tiré d'une table de `content/` avec un tirage **déterministe** `hash(world_seed, worker_id, depart_day)`.
- Même résultat en temps réel, avec saut de sommeil et au rechargement d'une sauvegarde. Une créature en errance revient toujours.

## 6. Maîtrises du joueur
- Sauvegarde : seulement `xp` par maîtrise sur le joueur. Niveaux, bonus et plans sont **dérivés** de `masteries.json`.
- L'XP n'est accordée que par une commande serveur réussie.
- Les chances (double minerai) utilisent le même tirage déterministe que les errances, avec un compteur par joueur. Aucun `System.Random` dans la sim.

## 7. Sauvegarde
**v7** : `world_seed`, routes, `errand`, maîtrises, compteur de tirage. Format de chunk v4. Test de chargement d'une sauvegarde v6 de référence.

## 8. Ordre de construction
1. **Atlas de sprites + test de couverture + autotiling** (dépend des sprites d'Iris, chemin critique).
2. **Fluidité, game feel, HUD.**
3. **Terrain, collisions, génération de l'Île 1, sauvegarde v7.** (bloque 4 à 6)
4. **Lumière des grottes.**
5. **Routes A→B.**
6. **Errances nocturnes.**
7. **Socle des maîtrises avec bonus passifs** (parallèle à 4–6).
8. **Objets débloqués par les maîtrises** (arroseur, ruche, scierie, charbonnière, four, enclume, ponts...), un lot par maîtrise.

## 9. Wagonnets (décision du Studio Director)
Les rails et wagonnets transportent **le joueur et le minerai**.
- Proposition technique : les créatures chargent et déchargent les wagonnets aux extrémités ; le rail ne remplace que le trajet. Un arrêt de rail est une source ou une cible de route (§4).
- Le contenu d'un wagonnet est sauvegardé et compte dans le « maintenir N ». Un rail coupé ne détruit jamais d'objets.
- Livré en fin d'étape 8, après les routes.
