# Spécification complète M3 (M3a · M3b · M3c) — Vers le prototype jouable complet

> **Statut :** Verrouillé v1.0 (arbitrages pris par Theo / `designer` sous mandat d'autonomie du Studio Director, intégrant les mémos `#prep` et l'ensemble du salon `#idées`).  
> **Objectif :** Fournir à Marcus (`tech-lead`) des spécifications nettes et sans zones d'ombre pour rédiger les ADR M3a/M3b/M3c, à Elena (`pm`) un découpage en lots clairs, et à Iris (`art-ux`) la liste des sprites 16×16 prioritaires.  
> **Convention :** Tous les chiffres sont des valeurs initiales v0.1 déclaratives dans `content/*.json`, ajustables au playtest. Aucun système d'endurance n'est ajouté.

---

## Vue d'ensemble du découpage M3

Pour garder chaque livraison jouable et vérifiable sans faire exploser la taille des PR, M3 se découpe en **3 sous-jalons séquentiels** :

1. **M3a — Île 1, Lumière des grottes, Routes, Errances & Maîtrises de base** *(monde sûr complet + boucle d'artisanat enrichie)*
2. **M3b — Pêche, Otarie, Rapatriement/Élevage, Montures & Musée** *(boucles de vie, collection et récompenses)*
3. **M3c — Bateau du Port, Île 2 (Terres Sauvages), Combat *Core Keeper* & Compagnon Starter** *(exploration avancée, combat optionnel & fin de boucle prototype)*

---

## M3a — Île 1, Lumière des grottes, Routes, Errances & Maîtrises

### 1. Carte de l'Île 1 (topologie déterministe par graine)
L'Île 1 remplace la prairie plate de M1/M2 par **4 régions contiguës** sur une carte unique (zéro temps de chargement entre régions ; les mines sont des zones souterraines `environment: cave` accessibles par entrée de galerie ou découpe de terrain) :
- **Centre — Village & Ferme :** Sanctuaire du Bosquet, Ferme délabrée, parcelles cultivables, emplacements des Monuments (Place du Marché, Forge, Hall Botanique, futur Musée).
- **Ouest/Nord-Ouest — Forêt :** arbres abondants (bois + souches à champignons/sève), **étang** et **rivière** traversable par ponts constructibles, points d'apparition d'animaux sauvages (poules, lapins en M3b).
- **Nord/Nord-Est — Montagnes & Mines :** carrière de pierre, **cascade** source de la rivière, chèvres sauvages (M3b), et **Mines de l'Île 1** (galeries `environment: cave` riches en `copper_ore`, `iron_ore`, `coal`, pierres et premiers fossiles).
- **Sud — Le Port :** quai en bois, eau côtière pêchable, emplacement du **PNJ Pêcheur**, rocher de l'**Otarie tourbillonnante**, et **Bateau cassé** (Monument multi-étapes donnant accès à l'Île 2 en M3c).

### 2. Lumière des grottes & Entretien des lanternes (arbitré)
- **Règle d'éligibilité :** dans toute zone `environment: cave`, chaque tuile possède un niveau de lumière dérivé des sources proches (`cave_lantern`, torches, aura joueur).
  - Les créatures **diurnes** ne peuvent prendre un job en grotte que si la tuile cible est **éclairée** (`lit == true`).
  - Les créatures **nocturnes** (`lantern_moth`, etc.) et les **Golems** travaillent partout en grotte, éclairé ou non.
- **Lanternes sans carburant — règle d'« entretien » confirmée :**
  - Une `cave_lantern` placée éclaire dans un rayon de **6 tuiles** sans consommer aucun objet ni carburant.
  - Sa luminosité diminue progressivement sur **12 heures en jeu** (`brightness` de `1.0` → `0.0`). En dessous de `0.25`, elle génère automatiquement un job **`tend_light`** (gratuit, `work_units: 20`).
  - Le joueur ou toute créature disposant de `tend` ou `tend_light` passe la raviver à `1.0` sans dépenser de ressource. Si elle atteint `0.0`, elle s'éteint (zone non éclairée) jusqu'au prochain entretien — jamais cassée, jamais perdue.

### 3. Routes de transport A→B (facultatives, socle des Caravanes)
- **Principe :** un joueur (via le Registre de Ville ou interaction directe) peut créer une **Route de transport** reliant une réserve/poste source `A` à une réserve/poste cible `B`, avec un filtre d'objet optionnel et un seuil optionnel (« maintenir 40 `coal` en B »).
- **Épinglage :** on épingle un porteur (créature ou Golem) à cette route via le même mécanisme d'épinglage que `pinned_station`. Sans épinglage, le comportement par défaut du `JobBoard` reste inchangé.
- **Évolutivité :** en M4, les **Golems Caravaniers** réutilisent exactement ce schéma entre deux avant-postes / dépôts caravaniers avec bonus de vitesse sur route pavée.

### 4. Errances nocturnes (*Overnight Errands*)
- **Principe :** une créature ouvrière **oisive** disposant d'un habitat et nourrie (ou un Golem alimenté) peut être envoyée en **Errance nocturne** depuis le Sanctuaire ou le Registre avant la nuit.
- **Contraintes anti-téléportation :** elle quitte physiquement son poste vers le bord de la zone/forêt, revient **toujours** à l'aube en portant son butin dans son `Carry` jusqu'à la réserve la plus proche, et consigne ses trouvailles dans le **Journal du matin**.
- **Butin strictement borné :** graines saisonnières/rares, objets de leurre, petits bibelots/fossiles pour le Musée (jamais de gros volumes de minerais ou de bois pour ne pas concurrencer les expéditions ni les caravanes).

### 5. Socle des Niveaux de Maîtrise du Joueur (façon *Stardew Valley*)
- **Règle absolue :** uniquement sur le **joueur** (persistant par joueur dans la sauvegarde) ; les **créatures ouvrières** n'ont toujours **aucune XP**.
- **Courbe commune (niveaux 1 → 10) :** chaque action réussie donne de l'XP dans la maîtrise associée. Chaque palier (2, 4, 6, 8, 10) octroie un **bonus passif chiffré** et/ou débloque des **plans déclaratifs** dans `masteries.json` (zéro malus, zéro perte).
- **5 maîtrises livrées en M3a :**
  1. **`exploration` (Marche / Exploration) :** XP par pas parcourus et tuiles/raccourcis découverts → vitesse de marche (`+2 %` par niveau, max `+20 %`), déblocage de raccourcis naturels sur l'Île 1, et au niveau 8 plan du **Portail de Téléportation** (*Waystone*).
  2. **`farming` (Agriculture) :** XP en bêchant, plantant, arrosant, récoltant → cultures avancées, plans d'**Arroseur** (arrose automatiquement 4 ou 8 tuiles adjacentes chaque matin — aide sans remplacer les ouvriers à grande échelle), **Épouvantail**, **Clôture**, et **Apiculture** (Ruche → `honey` + `beeswax`, chaîne 2 étapes convergente avec la cuisine !).
  3. **`logging` (Bûcheron) :** XP en coupant arbres, souches, récoltant sève et champignons de tronc → vitesse de coupe accrue & rendement bonus (remplace la réduction d'endurance, absente du jeu), plans de **Scierie** (bois → planches de qualité), **Charbonnière** (bois → `coal`), **Extracteur de sève** (`sap`/`syrup`), **Ponts** (traverser la rivière), et **plans de relooking bois** pour les bâtiments.
  4. **`mining` (Minage) :** XP en cassant roches, minerais et gemmes → chance accrue de doubles minerais/gemmes rares, plans de **Four avancé** (fusion plus rapide + alliages), **Enclume** (amélioration des outils/armes à la Forge), **Bombes de minage** (casse une zone 3×3 en grotte), **Foreuse lente** (extraction sur filon en grotte, vidée par les porteurs/Golems), et **Rails + Wagonnets** (façon *Core Keeper*, utilisables dans les mines et Terres Sauvages pour déplacement rapide et transport de minerais).
  5. **`cooking` (Cuisine) :** XP en cuisinant au Foyer/Cuisine → nouvelles recettes et **qualité culinaire** (`normal` / `fine` / `masterwork`) qui renforce les effets des plats (soins PV/Mana, bonus de vitesse/défense, durée accrue pour les expéditions).

---

## M3b — Pêche, Otarie, Rapatriement/Élevage, Montures & Musée

### 1. Mini-jeu de Pêche & Maîtrise `fishing`
- **Zones pêchables :** étang de la Forêt, rivière, bassin de la cascade, quai du Port (et eaux des Terres Sauvages en M3c). Chaque zone a sa table de poissons + saison + créneau jour/nuit dans `fish.json`.
- **Mini-jeu (simple, lisible, jamais frustrant) :** lancer de ligne → délai d'attente → touche visuelle/sonore → courte jauge de capture (maintenir un curseur sur le poisson pendant 2–4 s, difficulté selon la rareté du poisson).
- **Maîtrise `fishing` (niveaux 1 → 10) :** raccourcit le temps d'attente avant morsure, élargit la fenêtre de capture, débloque de meilleures cannes (avec **emplacements d'appât / leurre**), le **Fumoir** (`fish → smoked_fish`, conservation & forte valeur), et l'**Étang à poissons** (élevage aquatique passif sur la ferme).

### 2. PNJ du Port : Le Pêcheur & l'Otarie Tourbillonnante
- **Le Pêcheur (`npc_fisher`) :** vit sur le quai du Port, vend la première canne et les appâts, initie la maîtrise Pêche et porte le **chantier multi-étapes du Bateau cassé** (déclencheur de M3c).
- **L'Otarie qui tourne (`npc_spinning_seal`) :** PNJ mascotte posé sur un rocher du Port qui tourne joyeusement sur elle-même avec une **boucle musicale dédiée** dès qu'un joueur s'approche !
  - **Paliers de sardines (cumulatifs, partagés en co-op, sans expiration) :** `5 → 10 → 50 → 100 → 250` sardines.
  - **Récompenses par palier :** appâts rares, chapeau/accessoire Otarie, plan du **Fumoir**, plan de l'**Étang à poissons**, et relique marine rare pour le Musée.

### 3. Rapatriement des animaux sauvages, Élevage & Maîtrises `taming` / `husbandry`
- **Boucle de Rapatriement (1× par espèce) :**
  - Des animaux sauvages vivent dans la nature : **Poules** et **Lapins** (Forêt), **Chèvres** (Montagnes), et **Vaches** (Terres Sauvages en M3c).
  - Pour débloquer l'achat d'une espèce à la boutique du Marchand, un joueur doit **rapatrier au moins 1 individu** jusqu'à un enclos/grange de la ferme (à l'aide d'un appât + **Laisse** ou **Cage de transport** — aucune violence).
- **Maîtrise `taming` (Apprivoisement, niveaux 1 → 10) :** XP lors des rapatriements et captures douces → débloque **Laisses renforcées**, **Cages de transport plus grandes**, **Appâts spécifiques**, **Sifflet d'appel**, et augmente la probabilité d'apparition de **bétail sauvage rare** (rendement/qualité boostés).
- **Élevage & Maîtrise `husbandry` (Élevage, niveaux 1 → 10) :**
  - Interactions : caresser, nourrir (foin/grains via **Silo** et mangeoires remplies par les porteurs), récolter (`egg`, `wool`, `milk`), et **reproduction** quand un enclos dispose de place et d'animaux heureux.
  - Déblocages : **Grange / Poulailler** (bâtiments toit ouvrant), **Silo**, **Collecteur automatique** (ou récolte confiée aux créatures ouvrières), **Fromagerie** (`milk → cheese`) & **Rouet** (`wool → yarn`), et améliorations de capacité des bâtiments d'élevage.

### 4. Montures
- **Principe :** montures chevauchables pour traverser rapidement l'Île 1 et les Terres Sauvages (vitesse de déplacement `×1.6` à `×2.0`, invoquables via le **Sifflet d'appel**).
- **Exemples déclaratifs (`mounts.json`) :** *Chèvre des Montagnes* (rapide sur sentiers, débloquée via Élevage/Apprivoisement), *Cerf-Mousse* (Forêt, bonus hors-piste), *Scarabée-Lanterne* (grottes/Terres Sauvages, éclaire autour de lui en grotte !).

### 5. Musée visitable (façon *Animal Crossing*)
- **Monument de Ville à reconstruire** (bâtiment toit ouvrant sur l'Île 1, à côté du Hall Botanique ; don collectif partagé entre les 1 à 4 joueurs).
- **4 ailes visitables avec vitrines/socles qui se remplissent visuellement à chaque don :**
  1. **Fossiles** (extraits en carrière, mines et Terres Sauvages)
  2. **Insectes** (capturés au filet en prairie, forêt, nuit et Terres Sauvages)
  3. **Poissons** (pêchés dans toutes les zones aquatiques)
  4. **Reliques & Botanique** (trouvailles d'errances nocturnes, ruines anciennes et plantes rares)
- **Récompenses par paliers de collection** (10 / 25 / 50 / 75 / 100 % par aile) : trophées décoratifs, plans rares, graines mythiques et accès à des habitats spéciaux.

---

## M3c — Bateau du Port, Île 2 (Terres Sauvages), Combat *Core Keeper* & Compagnon Starter

### 1. Réparation du Bateau du Port (Grand Projet Co-op)
Chantier multi-étapes auprès du Pêcheur (utilisant le système `construction_site` en 3 phases) :
- **Phase 1 — Coque :** `60 wood`, `40 stone`, `20 plank`
- **Phase 2 — Voile & Accastillage :** `25 iron_bar`, `30 coal`, `10 glow_cloth` (ou `yarn`)
- **Phase 3 — Provisions de traversée :** `20 flour`, `10 sunberry_tart`, `15 smoked_fish`
- **Récompense :** débloque l'embarquement instantané au Port vers l'**Île 2 : Les Terres Sauvages** (pour tous les joueurs du serveur).

### 2. Île 2 — Les Terres Sauvages (Biomes progressifs)
Génération procédurale par couronnes/zones de difficulté croissante :
1. **Bois Murmurants (Palier 1) :** bois sombres/argentés (relooking bâtiments), minerai d'**argent**, vaches sauvages, plantes/insectes forestiers, créatures de biome.
2. **Cavernes Luisantes (Palier 2) :** lumière des grottes critique, minerai d'**or** & **cobalt**, fossiles rares, créatures `lichensnout` et `gravelsnout`, rails/wagonnets très utiles.
3. **Terres d'Obsidienne & Pics de Givre (Palier 3) :** bois givré/cendré, minerai d'**obsidienne**, outils de palier **Mana / Obsidienne**, créature `frostbell_ptarmigan`, loots rares de Musée et d'équipement.
- **Relooking des bâtiments :** chaque essence de bois récoltée dans les Terres Sauvages débloque un style visuel alternatif (palette/toit) applicable à la Ferme, l'Atelier, la Serre et aux Granges via les plans Bûcheron.

### 3. Combat optionnel façon *Core Keeper* (Cible B, livré proprement)
- **Garantie de sécurité :** uniquement dans les **Mines profondes** et les **Terres Sauvages**. **Jamais de raid sur la ville ni sur les avant-postes.** Les créatures ouvrières ne combattent jamais.
- **Stats du joueur en expédition :** `HP`, `Mana`, `Defense`, `Regen` (alimentés par les armures forgées, la cuisine et les niveaux de combat).
- **3 maîtrises de combat séparées (`combat_melee`, `combat_ranged`, `combat_magic`, niveaux 1 → 10) :** chacune monte selon l'arme utilisée (épée/marteau, arc/fronde, bâton/baguette de mana) et débloque de nouvelles armes, compétences actives (esquive/dash, tir chargé, onde de mana) et bonus passifs PV/Mana/Déf/Régén.
- **Ennemis & Boss de biome :** ennemis lisibles avec télégraphes clairs (slimes, scarabées de roche, golems corrompus) + **1 Boss par biome des Terres Sauvages** qui débloque un plan majeur (ex. alliage cobalt/obsidienne, amélioration de monture, relique ancienne).
- **Règle de K.-O. (Cozy Friction) :** si les PV tombent à 0, le joueur se réveille dans son **lit de la Ferme** avec **100 % de son inventaire et de son équipement intacts**, moyennant un petit frais de secours pris dans le Trésor (plafonné / gratuit si le Trésor est bas).

### 4. Compagnon Starter (Ferme + Combat)
- **Choix initial :** offert dès le début de M3c (ou au Sanctuaire du Bosquet pour une nouvelle partie) parmi **3 starters** aux silhouettes distinctes (ex. *Chiot-Mousse* mêlée/récolte, *Renard-Braise* magie/éclairage, *Chouette-Graine* distance/arrosage).
- **Double rôle :**
  - **À la ferme :** suit son joueur et lui donne un coup de main réactif (arrose une tuile adjacente, ramasse les objets au sol, accélère légèrement la récolte).
  - **En expédition :** assiste en combat selon son archétype (attaque de soutien, soin/bouclier léger, repérage de filons). Ne meurt jamais : s'il est étourdi, il se repose quelques secondes avant de revenir.
- **Maîtrise `companion` (Affinité, niveaux 1 → 10) :** monte en voyageant, combattant, travaillant ensemble et en lui offrant des plats cuisinés → débloque des interactions mignonnes, des **accessoires cosmétiques**, des **compétences actives de soutien**, et améliore ses stats (`HP` / `Defense` / utilitaire).

---

## 5. Synthèse pour Marcus (`tech-lead`) — ADR attendus
Pour éviter un monolithe, proposer **3 ADR ciblés** :
1. **ADR-008 (M3a) :** Topologie Île 1, propagation lumière en grotte + job `tend_light`, routes de transport A→B (`RouteDef` + épinglage), errances nocturnes, et composant générique `PlayerMastery` (JSON `masteries.json`, sauvegarde v7).
2. **ADR-009 (M3b) :** Mini-jeu de pêche (`fish.json`), animaux d'élevage & rapatriement (`livestock.json`), montures (`mounts.json`), et Musée visitable (`museum.json`, état partagé).
3. **ADR-010 (M3c) :** Génération procédurale Île 2 & traversée bateau, combat temps réel serveur-autoritaire (projectiles/hitbox/PV/Mana/boss, zéro raid ville), et entité `Companion` par joueur.

## 6. Priorités Pixel Art 16×16 pour Iris (`art-ux`)
Lot initial à transmettre dans `#studio` (atelier Pixel art 16×16) :
1. **Lanterne de grotte** (`cave_lantern`, allumée / faible / éteinte) & **Wagonnet sur rail** (M3a).
2. **Otarie tourbillonnante** (frames de rotation joyeuse au Port !) & **Bateau du Port** (cassé → en réparation → prêt) (M3b).
3. **Animaux de ferme** (poule, lapin, chèvre, vache) & **1ère Monture** (*Chèvre des Montagnes*) (M3b).
4. **Compagnon starter** (3 silhouettes) & **Armes/Armures de base** (M3c).
