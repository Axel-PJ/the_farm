# Vision complète & Feuille de route multi-jalons — `the_farm` *(Titre provisoire)*

> **Statut :** Vision complète v2.0 verrouillée (traduite en français, intégrant les arbitrages M3 et l'ensemble du salon Discord `#idées`).  
> **Propriétaire :** `designer` (Theo)  
> **Références :** [GDD.md](./GDD.md) · [intent.md](./intent.md) · [M1-content-and-creatures.md](./M1-content-and-creatures.md) · [M2-seasonal-calendar.md](./M2-seasonal-calendar.md) · [M2-buildings-and-tools.md](./M2-buildings-and-tools.md) · [M2-creature-evolution.md](./M2-creature-evolution.md) · [M2.5-species-keepsakes.md](./M2.5-species-keepsakes.md) · [M3-spec-complete.md](./M3-spec-complete.md) · [M4-M7-endgame.md](./M4-M7-endgame.md)

---

## 1. Prémisse du monde & Ton
- **Prémisse — Charte de pionniers autour de ruines anciennes :** 1 à 4 amis pionniers reçoivent une charte pour fonder une ville vivante sur une île luxuriante parsemée de ruines anciennes (Sanctuaire du Bosquet, Pierres de Téléportation endormies, Port et bateau brisé, anciens ateliers de Golems), face aux mystérieuses **Terres Sauvages**.
- **Direction visuelle :** Pixel art 16×16 vue de dessus façon *Core Keeper* (voir [ART-BIBLE.md](../art/ART-BIBLE.md)).
- **Titre de travail :** `the_farm` (conservé pour l'instant).

---

## 2. Géographie du monde : les 2 Îles

### Île 1 — L'Île du Village & de la Ferme *(cœur 100 % sûr, aucun raid)*
- **Village & Ferme :** Sanctuaire du Bosquet (*Grove Shrine*), Ferme délabrée à restaurer, Serre, Atelier, Place du Marché, Forge, Hall Botanique et **Musée visitable** (toit ouvrant).
- **Forêt :** bois à gérer durablement (jeunes pousses + ouvriers bûcherons), champignons sur souches, sève, **poules et lapins sauvages** à rapatrier, ainsi qu'un **étang et une rivière** (pêche).
- **Montagnes :** carrière de pierres, **mines** (cuivre, fer, charbon + mécanique de lumière des grottes), **chèvres sauvages** à rapatrier et **cascade** qui alimente la rivière.
- **Port :** quai de pêche, **PNJ Pêcheur**, **PNJ Otarie qui tourne (en musique)** demandant des sardines par paliers, et un **bateau cassé à réparer en plusieurs étapes** (bois, pierres, fer, charbon, récoltes) qui ouvre l'accès à l'Île 2.

### Île 2 — Les Terres Sauvages *(exploration, avant-postes & combat optionnel)*
- Plusieurs biomes procéduraux à difficulté croissante (Bois Murmurants, Cavernes Luisantes, Carrière de Braise, Pics de Givre).
- **Ressources avancées :** essences de bois rares (pour le relooking des bâtiments), nouveaux minerais (**argent, or, cobalt, obsidienne**), plantes rares, insectes, fossiles, vaches sauvages, armes, armures, pièces de musée et créatures de biome (ex. *Lichensnout*, *Gravelsnout*, *Frostbell Ptarmigan*).
- **Garantie chaleureuse :** le combat reste **strictement facultatif et limité aux expéditions** (mines profondes & Terres Sauvages). La ville et les avant-postes ne sont jamais attaqués ; le K.-O. ramène au lit de la ferme **avec tout son inventaire** (petit frais de secours).

---

## 3. Piliers du jeu complet

1. **Bâtiments préfabriqués à toit ouvrant :** on pose un chantier (*Blueprint Site*), joueurs et ouvriers apportent les matériaux et construisent ; le toit reste visible dehors et s'efface en entrant ou en passant derrière (`environment: indoor` automatique).
2. **Métiers déclaratifs par fichiers plats :** Agriculture, Apiculture, Boulangerie, Cuisine, Foresterie/Scierie, Minage/Forge, Alchimie, Élevage/Fromagerie, Pêche/Fumoir tournent tous sur les schémas JSON (`content/*.json`).
3. **Logistique vivante & Routes de transport :** en ville, aucune bande transporteuse — uniquement des créatures, des Golems, des **routes A→B épinglées** et des **Golems Caravaniers** entre avant-postes. Les **rails et wagonnets** (façon *Core Keeper*) sont réservés aux mines et expéditions ; les **Pierres/Portails de Téléportation** assurent le voyage rapide des joueurs.
4. **Double progression complémentaire (Joueur vs Créatures) :**
   - **Créatures ouvrières :** zéro XP ; **Âge + Conditions** au Sanctuaire du Bosquet (3 stades, branchement du Treant par biome/intérieur, Golems améliorés par pièces, souvenirs d'espèces *keepsakes*).
   - **Joueur :** **niveaux de maîtrise façon *Stardew Valley*** (Marche/Exploration, Agriculture, Apprivoisement, Élevage, Pêche, Minage, Bûcheron, Cuisine, Combat Mêlée/Distance/Magie, Affinité Compagnon) débloquant plans, confort et équipements — sans aucune barre d'endurance punitive.
5. **Activités de vie & Collection (intégration `#idées`) :**
   - **Pêche** (mini-jeu, cannes, fumoir, étang à poissons) + **Otarie tourbillonnante** (paliers de sardines 5 / 10 / 50 / 100…).
   - **Rapatriement & Élevage** (ramener 1× chaque animal sauvage débloque son achat en boutique ; soins, caresses, lait→fromage, laine, œufs, silo, reproduction) + **Montures**.
   - **Musée visitable** façon *Animal Crossing* (4 ailes : Fossiles, Insectes, Poissons, Botanique/Reliques).
   - **Compagnon starter** (suit le joueur, aide à la ferme ET en combat, monte en affinité avec accessoires et compétences).
   - **Almanach des créatures**, variantes rares (+10–15 % bonus / aura), Œufs Mystère et **Errances nocturnes**.

---

## 4. Feuille de route complète (M1 → M7 + Exigence Fluidité & Rendu)

> **Exigence transversale dès M3a :** chaque jalon respecte la **Charte Fluidité & Rendu Visuel** ([M4-M7-endgame.md §1](./M4-M7-endgame.md)) — client 60 FPS avec interpolation 20 Hz, retours tactiles *Core Keeper*, vrais sprites 16×16 (`ART-BIBLE.md`), autotiling, lumières/toits fluides et HUD propre (plus de placeholders de debug).

| Jalon | Statut | Contenu principal |
|---|---|---|
| **M1 — Le Jouet** | ✅ Terminé | Co-op 1–4j client/serveur, 3 cultures, chaîne convergente Tarte + Mana Fuel, 3 ouvriers, réserves/ordres, Marchand & Registre de Ville, serveur dédié & simulation hors ligne. |
| **M2 — Saisons, Intérieurs & Évolution** | ✅ Terminé | Saisons 28j (grâce 1j + compost, hiver en intérieur), Ferme délabrée / Serre / Atelier en chantiers, outils Bois→Fer, évolution 3 stades + branchement Treant, pièces Golem, 3 Monuments & PNJ + faveurs. |
| **M2.5 — Souvenirs d'espèces (*Keepsakes*)** | ✅ Terminé | Objets souvenirs par espèce, job `TakeKeepsake`, sauvegarde v6, icônes & Journal du matin (ADR-007). |
| **M3a — Socle Visuel/Fluidité + Île 1, Grottes/Lumière, Routes & Métiers** | 🔜 Prochain | **Passe Fluidité 60 FPS & Sprites 16×16** (interpolation, autotiling, lumières, HUD propre) + Carte Île 1 (Village, Forêt + rivière/étang, Montagnes + mines cuivre/fer/charbon + cascade, Port + bateau cassé), **lumière des grottes** (entretien gratuit des lanternes), **routes A→B**, **errances nocturnes**, socle **Niveaux de maîtrise du joueur** (Marche, Agriculture, Bûcheron, Minage, Cuisine) + scierie, charbonnière, apiculture, fours avancés, bombes, rails/wagonnets miniers. |
| **M3b — Pêche, Rapatriement, Élevage, Montures & Musée** | 🔜 Ensuite | Mini-jeu de **pêche** + maîtrise Pêche (fumoir, étang), **PNJ Pêcheur** & **Otarie tourbillonnante** (sardines 5/10/50/100…), **rapatriement** des animaux sauvages (poules, lapins, chèvres) + **élevage** (fromagerie, silo, reproduction, maîtrises Apprivoisement & Élevage), **montures**, et **Musée visitable** (4 ailes). |
| **M3c — Combat *Core Keeper*, Compagnon & Terres Sauvages (Île 2)** | 🔜 Ensuite | Réparation multi-étapes du **Bateau du Port** → **Île 2 (Terres Sauvages)** avec biomes progressifs, bois de relooking, argent/or/cobalt/obsidienne, vaches sauvages, créatures de biome ; **combat optionnel façon *Core Keeper*** (PV/Mana/Déf, 3 maîtrises Mêlée/Distance/Magie, armures, boss par biome, K.-O. doux) ; **Compagnon starter** (ferme + combat + affinité). |
| **M4 — Ville Vivante 1.0** | 📋 Planifié | **Golems Caravaniers** + routes pavées, **Portails de Téléportation**, **météo bonus** (pluie arrose, neige décore), **Festivals saisonniers**, Almanach complet / variantes rares & Œufs Mystère, relais Steam/P2P. *(Le circuit casse-croûte du wombat reste en pause.)* |
| **M5 — L'Archipel, Taverne & Donjons Co-op** | 📋 Planifié | **Taverne/Auberge vivante** (visiteurs voyageurs du soir), amélioration du Bateau (argent/cobalt/obsidienne) vers des **îlots thématiques & donjons co-op**, et **Barges de Golems** inter-îles. |
| **M6 — Mégaprojets & Lignées Mythiques** | 📋 Planifié | **Mégaprojets co-op** (Phare, Observatoire, Grand Jardin, Hall des Guildes), évolutions finales de tous les biomes & créatures mythiques, **Golems Cobalt/Obsidienne** (3–4 slots de pièces), décoration & relooking poussé. |
| **M7 — Rejouabilité infinie & Packs Moddables** | 📋 Planifié | Support officiel des **packs de contenu `mods/`** (JSON + sprites 16×16 synchronisés par le serveur), **Événements d'Archipel** rares (pluies d'étoiles, grandes marées) et mode optionnel **« Nouvelle Charte »**. |
