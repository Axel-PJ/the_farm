# Spécification Long Terme (M4 → M7) & Charte Fluidité / Rendu Visuel — `the_farm`

> **Statut :** Verrouillé v1.0 (Theo / `designer`, validé par le Studio Director).  
> **Ancrages :** [VISION-AND-ROADMAP.md](./VISION-AND-ROADMAP.md) · [M3-spec-complete.md](./M3-spec-complete.md) · [ART-BIBLE.md](../art/ART-BIBLE.md)

---

## 1. Exigence transversale dès M3a — Fluidité de jeu & Rendu visuel (« Barre de qualité jouable »)

Le prototype ne doit pas empiler des fonctionnalités sur des carrés de debug ni des mouvements saccadés. **Avant de clôturer M3a, puis à chaque jalon jusqu'à M7**, le client Godot doit respecter cette barre de qualité obligatoire :

### 1.1 Fluidité & Game Feel (*Core Keeper* feel)
- **60 FPS stables côté client + interpolation 20 Hz → rendu :** les joueurs distants, les créatures ouvrières, les animaux et les projectiles sont interpolés de manière fluide entre ticks serveur (zéro téléportation ni saccade visuelle).
- **Prédiction locale & caméra douce :** déplacement du joueur local ultra-réactif avec léger lissage de caméra (`camera damping`) et surbrillance nette de la tuile ciblée (bêche, arrosoir, hache, pioche, pose de bâtiment).
- **Retours tactiles (*game juice*) :** courte animation de geste d'outil, micro-secousse ou rebond d'impact sur les roches/arbres, petites particules lisibles (terre labourée, gouttes d'eau, éclats de bois/pierre, étincelles de forge, confettis d'évolution), et bruitages/foley de base.
- **Budget performance :** tick serveur p99 `< 25 ms` en co-op 4 joueurs maintenu par test de charge à chaque jalon.

### 1.2 Rendu visuel 16×16 cohérent (avec Iris / `art-ux`)
- **Zéro placeholder géométrique sur la boucle principale :** chaque élément visible du prototype (joueur, 3 espèces M1/M2 + évolutions, 3 animaux de ferme, Otarie, cultures par stade, postes de travail, bâtiments toit ON/OFF, eau/rivière, parois de grotte, lanternes) dispose d'un vrai sprite 16×16 conforme à `ART-BIBLE.md` (produit et vérifié via l'atelier Pixel art).
- **Lisibilité du terrain :** autotiling propre pour l'herbe, la terre labourée/arrosée, les chemins, l'eau/rivages et les murs de grotte + ombres douces au sol sous les entités.
- **Éclairage & ambiances :** transition fluide jour/crépuscule/nuit, halos chauds autour des lanternes/foyers/toits ouverts, lueur cyan réservée au mana, et fondu progressif des toits lorsqu'on entre ou passe derrière un bâtiment.
- **HUD propre et chaleureux :** barre d'outils rapide, horloge/saison lisible, panneau Marchand / Registre de Ville / Maîtrises et Journal du matin stylisés (plus de texte brut non formaté).

---

## 2. M4 — Ville Vivante 1.0 : Caravanes, Portails, Météo, Festivals & Almanach

- **Golems Caravaniers & Routes pavées :** extension des routes A→B de M3a aux **Dépôts Caravaniers** entre avant-postes d'une même île ; les routes pavées (terre/pavés posés par les joueurs) accordent un bonus de vitesse de `+25 %` à `+40 %` aux porteurs et caravaniers.
- **Portails / Pierres de Téléportation :** craftés via la maîtrise `exploration` (niveau 8) pour le voyage rapide instantané des **joueurs uniquement** (les marchandises continuent de circuler de façon vivante).
- **Météo saisonnière (bonus uniquement, jamais punitive) :**
  - *Pluie (printemps/automne) :* arrose automatiquement toutes les cultures extérieures de la journée et favorise certains poissons/insectes.
  - *Neige (hiver) :* ambiance cosmétique chaleureuse + apparition de créatures hivernales rares.
  - *Brise dorée / Nuit claire :* léger bonus de vitesse de poussée ou de trouvailles en errance nocturne.
  - Affichée dans le Journal du matin (prévision du lendemain).
- **Festivals saisonniers (4 événements datés, jour 28 de chaque saison) :** objectif collectif décoratif et culinaire partagé en co-op (ex. *Parade des Lanternes*, *Fête des Moissons*, *Banquet du Foyer*) avec contributions créditées dans le Journal et récompenses cosmétiques/plans.
- **Almanach complet, Variantes rares & Œufs Mystère :** suivi 100 % des espèces, branches d'évolution, variantes rares (+10–15 % bonus ou aura cosmétique) et Œufs/Gousses Mystère (trouvés en expédition ou au Marché).
- **Co-op & Réseau 1.0 :** intégration relais / Steam P2P derrière `ITransport` pour jouer entre amis sans configuration NAT.

---

## 3. M5 — L'Archipel, la Taverne Vivante & les Donjons Co-op

- **La Taverne & l'Auberge du Village (endgame social & débouché culinaire) :**
  - Monument majeur toit ouvrant alimenté par les chaînes avancées (plats cuisinés de qualité, fromages, poissons fumés, thés, hydromel d'apiculture).
  - Chaque soir, des **voyageurs de l'Archipel** viennent dîner : ils passent des commandes variées, paient généreusement, et partagent des **cartes maritimes / rumeurs d'îlots** ainsi que des plans de décoration.
- **Amélioration du Bateau & Navigation dans l'Archipel :**
  - Renforcer le bateau du Port (coque en argent → cobalt → obsidienne) débloque des **îlots procéduraux thématiques** renouvelables (Atoll de Corail, Volcan de Braise, Île des Brumes, Ruines Englouties).
  - **Donjons co-op multi-salles :** conçus pour 1 à 4 joueurs avec énigmes simples de lumière/leviers, vagues lisibles façon *Core Keeper*, et boss d'archipel rapportant des reliques uniques et plans mythiques.
- **Barges de Golems (Logistique inter-îles vivante) :**
  - Construction de quais sur l'Île 2 et les îlots permanents pour faire circuler des **Golems Marins / Barges** reliant automatiquement les réserves d'une île à l'autre sur le modèle des routes A→B.

---

## 4. M6 — Mégaprojets de Ville, Lignées Mythiques & Atelier Arcanique

- **Mégaprojets co-op (grands puits de ressources endgame sur plusieurs saisons) :**
  - **Phare de l'Archipel :** révèle davantage d'îlots rares et accélère les barges.
  - **Observatoire Astronomique :** permet de prévoir et d'influencer légèrement les nuits spéciales (pluies d'étoiles, nuits de mana) et d'attirer des espèces nocturnes mythiques.
  - **Grand Jardin Botanique :** agrandit les synergies d'évolution et offre un espace de démonstration pour toutes les cultures rares.
  - **Hall des Guildes :** centralise les défis co-op hebdomadaires et l'historique du serveur.
- **Lignées Mythiques & Évolutions de tous les biomes :**
  - Tous les embranchements du Treant disponibles (*Chêne Ancien*, *Bonsaï*, *Fongique/Cristal*, *Écorce-Creuse*, *Bois-Cendre*, *Pin-Givre*), plus des espèces mythiques rares d'archipel et de donjons.
  - **Atelier Arcanique pour Golems :** Golems de palier **Cobalt** et **Obsidienne** dotés de **3 à 4 emplacements de pièces** et de synergies d'ensemble (ex. Golem Mineur-Porteur, Golem Fermier-Lanterne).
- **Personnalisation poussée de la Ville :** mobilier intérieur/extérieur, éclairages publics, panneaux directionnels, quartiers thématiques et variantes de relooking de bâtiments par essence de bois.

---

## 5. M7 — Rejouabilité infinie, Saisons Spéciales & Packs Moddables

- **Packs de contenu moddables officiels :** puisque tout le contenu est déclaratif (`content/*.json` + sprites 16×16), prise en charge propre d'un dossier `mods/` chargé et validé au démarrage du serveur (et synchronisé proprement avec les clients connectés), permettant à la communauté d'ajouter espèces, cultures, poissons, recettes, PNJ et îlots sans écrire de C#.
- **Événements d'Archipel & Saisons Spéciales :** cycles rares sur serveur dédié (*Pluie d'Étoiles*, *Grande Marée de Sardines*, *Floraison d'Or*) apportant des défis ponctuels sans jamais casser la boucle cozy.
- **Mode « Nouvelle Charte » (optionnel) :** possibilité pour un groupe de fonder un nouvel archipel (nouvelle graine) tout en conservant son Almanach, ses cosmétiques et ses titres de maîtrise débloqués, ou en repartant de zéro avec des préréglages de serveur (durée des jours, cadence de saison, rythme hors ligne).
