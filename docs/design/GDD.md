# Document de conception du jeu — `the_farm` *(titre provisoire)*

> **Statut :** Phase 1 verrouillée — prêt pour l’architecture du `tech-lead` et la planification du jalon 1 par le `pm`
> **Responsable :** `designer` (avec le directeur du studio)

---

## 1. Concept général et fantasme du joueur
**Pitch provisoire :** Un pont douillet entre *Stardew Valley* et des simulations de production plus poussées : le travail manuel et tangible de *Stardew*, la boucle « faire à la main, puis confier à un ouvrier le poste de travail » de *Graveyard Keeper*, la logistique lisible d’une colonie façon *RimWorld* et la montée en puissance satisfaisante de la production de *Satisfactory* — le tout propulsé par une **logistique entièrement vivante** (sans convoyeurs), assurée par des créatures fantasques (une ambiance de ferme de créatures à la *Aniimo*, **pas** de capture ni de combat de monstres façon Pokémon).

- **Public cible et positionnement :** Le jeu doit séduire les joueurs de *Stardew Valley* tout en les initiant en douceur à des chaînes logistiques et de production plus riches : une expérience douillette et lisible, **pas** une complexité de tableur à la *Factorio*.
- **Fantasme central :** Faire d’une parcelle un **village foisonnant et vivant** — seul ou avec **3 à 4 amis en coopération dès le premier jour** — où de petites créatures étranges et de solides Golems transportent des caisses, font tourner les moulins, entretiennent les cultures et préparent les commandes des marchands.
- **Coopération dès le premier jour et économie généralisable :** Le jeu est conçu pour de petites communautés de **1 à 4 joueurs sur la même carte partagée**, afin que les amis puissent naturellement se répartir les rôles dans une économie commune. Le cœur du système — **poste de travail + réserve + ordre de fabrication + ouvrier vivant** — doit pouvoir s’appliquer à d’autres métiers que l’agriculture (boulangerie, menuiserie, alchimie, forge, etc.).
- **Identité des ouvriers (ciblée et expressive) :** Chaque créature a une histoire fantasque (sans modificateur qui bouleverse le jeu), des **aptitudes professionnelles propres à son espèce** (par exemple, les fées entretiennent les cultures et pratiquent l’alchimie, mais ne manient pas les lourdes forges ; les Golems transportent et forgent), des caractéristiques de base simples (`Vitesse de travail`, `Vitesse de déplacement`, `Capacité de transport`), et une **croissance/évolution selon l’âge et les conditions** au fil des saisons (par exemple, jeune Tréant → Tréant adulte → Tréant ancien). **Hors périmètre explicite :** progression d’XP façon RPG, arbres de compétences, passions et simulation de santé/blessures façon *RimWorld*.

## 2. Piliers du jeu et ton
- **Pilier 1 — Une automatisation qui se mérite (*Graveyard Keeper* × *Satisfactory* léger) :** Ressentir la satisfaction tangible de cultiver et fabriquer à la main au début, puis déléguer ces tâches à des postes dédiés et à des transporteurs vivants à mesure que la ferme devient un petit village. Même les **interfaces de gestion se débloquent par la progression**, au lieu d’être imposées dès la première minute.
- **Pilier 2 — Logistique entièrement vivante (*RimWorld* léger, zéro convoyeur) :** Des zones de stockage, des ordres et seuils de fabrication (par exemple : « moudre le blé jusqu’à obtenir 50 farines »), des priorités de travail et des transporteurs créatures/Golems qui déplacent les marchandises à pied — pour donner vie à une ferme animée.
- **Pilier 3 — Une main-d’œuvre de créatures fantasques :** Des êtres expressifs et étranges, dotés d’une personnalité, de spécialités et de petites histoires, plutôt que des machines impersonnelles ou des monstres de combat.
- **Pilier 4 — Une difficulté douillette, sans défaite :** Pas de partie perdue ni d’échec punitif. L’engagement vient de l’adaptation — saisons changeantes, contrats marchands et équilibre des besoins des ouvriers — afin que les goulots d’étranglement incitent à réorganiser la ferme plutôt qu’à punir le joueur.
- **Pilier 5 — Coopération en petit groupe (1 à 4 joueurs dès le premier jour) :** Le jeu est conçu dès le départ pour 1 à 4 joueurs partageant une carte vivante et l’économie d’un village. Des chaînes modulaires qui s’imbriquent encouragent la répartition naturelle des tâches.
- **Ton et direction visuelle :** Un village vivant, animé, douillet et fantasque, dans une **esthétique pixel art en vue de dessus à la *Core Keeper*** *(bible visuelle et palette à définir avec `art-ux`)*.

## 3. Boucle de jeu principale
- **À la minute :** Incarner un fermier en vue de dessus, avec des déplacements et des interactions tactiles sur les cases à la *Core Keeper* : labourer, planter, récolter, construire des postes de travail, placer des réserves et régler les ordres et affectations à mesure que l’automatisation se développe.
- **Au fil des jours et des sessions (jour/nuit significatif et sommeil facultatif) :** Les jours passent doucement aux nuits, **sans pénalité d’évanouissement à 2 h**. La nuit doit avoir un vrai intérêt douillet pour que les joueurs ne cherchent pas à dormir automatiquement dès le crépuscule :
  - *Systèmes nocturnes :* Certaines créatures fantasques sont **nocturnes** (elles n’apparaissent que la nuit et travaillent pendant que les êtres diurnes dorment), tout comme certaines activités (récolte de la *Fleur-de-mana* nocturne, visiteurs et événements nocturnes, ambiance du village éclairé aux lanternes) ; les Golems alimentés travaillent 24 h/24.
  - *Sommeil en coopération :* La nuit peut être passée dès qu’un pourcentage configurable des joueurs en ligne se repose dans un lit (comme `playersSleepingPercentage` dans Minecraft).
  - *Serveur dédié et « travail de nuit » (simulation hors ligne) :* Le jeu reste vif et dynamique lorsque les joueurs sont présents. Quand **aucun joueur n’est connecté**, les saisons et les minuteries des marchands s’arrêtent (pas de saisons manquées ni de spirale de famine), tandis que les postes de travail, les transporteurs et les grands **projets du village** continuent à vitesse réduite, uniquement jusqu’à ce que les ordres *RimWorld* en attente ou les plafonds de stock soient atteints (ou jusqu’à une limite hors ligne sûre). Au retour, les joueurs reçoivent un récapitulatif **« Journal du village du matin — pendant votre absence »**. La configuration du serveur expose `offline_sim_mode` (`paused` / `bills_and_projects` [par défaut] / `slow_continuous`).
- **Progression à long terme et interfaces déblocables :**
  - *Début de partie (à la main) :* Aller directement aux cultures, à l’artisanat et aux coffres/postes de travail — une prise en main douillette et concrète pour les joueurs de *Stardew*.
  - *Milieu de partie (déblocage du registre de la colonie / bureau de supervision) :* Débloquer une technologie ou un meuble qui donne accès à une interface logistique de niveau supérieur (dessin des zones, ordres de fabrication, priorités des tâches, affectation des ouvriers).
  - *Fin de partie (vue d’ensemble du village) :* Débloquer des outils de gestion à grande échelle et des surcouches pour orchestrer plusieurs chaînes imbriquées de métiers dans tout le village.

## 4. Systèmes et mécaniques clés
- **Postes de travail et chaînes de production (moteur généralisable) :**
  - Une architecture unifiée et pilotée par les données — **poste de travail + recette/ordre de fabrication + emplacement d’ouvrier** — qui commence par l’agriculture et la transformation alimentaire et s’étend facilement à d’autres métiers du village (menuiserie, alchimie, maçonnerie, etc.).
  - **Chaînes modulaires qui s’imbriquent :** Chaque chaîne reste courte et lisible (**2 à 4 étapes**), tandis que la profondeur vient de la convergence de plusieurs chaînes en produits plus élaborés (par exemple, *Blé → Farine* + *Baie-soleil → Confiture* → **Tarte aux baies-soleil** pour les contrats ou attirer des créatures plus rares ; *Herbe-de-mana → Essence* + *Argile → Récipient* → **Cœur de combustible de Golem**). Le jeu reste ainsi douillet en solo et propose des spécialisations naturelles en coopération à 3 ou 4.
- **Logistique entièrement vivante (réserves, ordres, priorités et transporteurs) :**
  - Aucun convoyeur ni tuyau mécanique : les marchandises sont transportées à pied entre champs, réserves et postes par des créatures et des Golems porteurs.
  - Des filtres de réserve, des ordres de fabrication/plafonds de stock inspirés de *RimWorld* et de simples priorités de tâches, débloqués progressivement avec le niveau technologique de la colonie afin de ne pas encombrer le début de partie.
- **Ouvriers créatures (obtention, archétypes, caractéristiques et entretien) :**
  - **Obtention (sources variées selon le type) :** Pas de capture de monstres.
    - *Principale — Attirés par la ferme :* La plupart des êtres fantasques sont attirés par certaines cultures, des gourmandises transformées et des habitats douillets (boucle fermée à la *Viva Piñata*).
    - *Secondaire — Élevés, éclos ou fabriqués :* Certains êtres étranges peuvent être cultivés ou éclos directement dans des postes/recettes de la ferme.
    - *Spéciale — Marchands et constructions achetées :* Des ouvriers spécialisés (comme les **Golems**) peuvent être achetés auprès de marchands itinérants, ce qui donne à l’économie de l’or un débouché important pour l’automatisation.
  - **Fiche de caractéristiques et identité de l’espèce :**
    - *Histoire :* Une phrase fantasque pour le plaisir, sans effet mécanique.
    - *Aptitudes professionnelles (propres à l’espèce/au type) :* Déterminent les tâches et postes qu’une créature peut occuper et ceux où elle excelle (types de travail à la *Aniimo* — par exemple, une fée ne travaille pas à une forge lourde ; un Golem est un excellent transporteur).
    - *Horaire et environnement :* `Day` / `Night` / `24/7`, ainsi qu’une affinité environnementale (`Outdoor` / `Indoor` / `Cave`) à mesure que de nouvelles zones sont débloquées.
    - *Caractéristiques de base :* `Vitesse de travail`, `Vitesse de déplacement`, `Capacité de transport`.
    - *Croissance/évolution (âge et conditions, sans progression d’XP) :* Les créatures organiques passent par plusieurs stades de vie au fil des saisons lorsque leur âge, leurs soins et leur habitat le permettent (par exemple, *Jeune Tréant* → *Tréant adulte* → *Tréant ancien*, avec de nouveaux rôles ou des rôles renforcés).
  - **Entretien asymétrique et compromis :**
    - *Créatures organiques :* **Production plus rapide/plus élevée**, meilleur potentiel, rythme de sommeil diurne *ou* **nocturne**, et besoins d’entretien en **habitat/environnement et nourriture**. En cas de négligence, elles somnolent ou ralentissent au lieu de mourir.
    - *Golems (constructions) :* **Plus lents**, infatigables (travaillent 24 h/24, jour et nuit), simples à entretenir — alimentés par un **système de combustible/mana** (ils s’arrêtent sans énergie). Les deux archétypes restent utiles selon que la tâche privilégie la vitesse/qualité, le travail en équipes ou une fiabilité continue sans surveillance.
- **Agriculture, saisons et économie :**
  - **Agriculture simple et tactile :** Un cœur de jeu accessible à la *Stardew* (labourer, planter, arroser, récolter), avec des caractéristiques de cultures légères et lisibles (par exemple, besoins en eau ou fenêtres saisonnières) — sans tableur agronomique complexe.
  - **Boucle de difficulté douillette :** La rotation saisonnière des cultures, les visites de marchands et les contrats font progresser l’or et empêchent la monoculture. Pas d’écran de défaite.
- **Multijoueur coopératif (1 à 4 joueurs dès le premier jour — modèle client/serveur) :**
  - **Modèle d’architecture :** Un modèle **client/serveur faisant autorité**, avec une sauvegarde de monde partagée (modèle Minecraft / *Core Keeper*) : en solo, le jeu lance un serveur intégré local sans couture ; en multijoueur, on peut héberger depuis une sauvegarde ou utiliser un serveur dédié autonome pour la sauvegarde commune du village.
  - **Économie de la colonie partagée :** Une **trésorerie commune au village** (pas de ressentiment quand les joueurs se spécialisent dans des tâches de soutien comme ravitailler les Golems ou cultiver les matières premières), des réserves partagées, une main-d’œuvre créature commune et des contrats collaboratifs.
  - **Règles du temps et du hors ligne :** Pourcentage de sommeil configurable en coopération (`playersSleepingPercentage`) ; simulation hors ligne configurable sur le serveur (`bills_and_projects` par défaut, saisons suspendues et récapitulatif du journal du village au matin).

## 5. Périmètre, plateformes et première tranche verticale
- **Plateformes cibles :** Principale = **Windows** ; secondaires = **Linux et macOS** (ordinateur de bureau multiplateforme).
- **Moteur proposé (à évaluer par le `tech-lead`) :** **Godot** (préférence du directeur du studio — à valider par le `tech-lead` pour le rendu 2D en vue de dessus à la *Core Keeper*, le réseau coopératif à 1–4 joueurs et une séparation propre de la simulation).
- **Style visuel :** Pixel art en vue de dessus à la *Core Keeper* *(à préciser avec `art-ux` une fois activé)*.
- **Première tranche verticale (« Jalon 1 — Le test jouet ») [VERROUILLÉE] :**
  - **Multijoueur et monde :** Jeu Godot client/serveur faisant autorité pour 1 à 4 joueurs (serveur intégré local + serveur dédié autonome) sur une carte partagée en cases, en vue de dessus à la *Core Keeper*, avec un cycle jour/nuit significatif et un pourcentage de sommeil configurable en coopération.
  - **3 cultures de départ :** *Blé* (résistant), *Baie-soleil* (gourmande en eau), *Fleur-de-mana* (culture arcanique qui fleurit la nuit).
  - **1 chaîne imbriquée et boucle de combustible :**
    - `Wheat → Mill → Flour` + `Sunberry → Press → Jam` → `Hearth → Sunberry Tart`
    - `Mana-Bloom → Infuser → Mana Fuel` *(alimente les Golems)*
  - **Logistique entièrement vivante et 3 ouvriers de départ :** Zones de réserve + ordres de fabrication simples ; **1 créature organique diurne** (agriculteur/soigneur rapide le jour), **1 créature organique nocturne** (artisan/infuseur de nuit) et **1 Golem marchand** (transporteur/ouvrier plus lent, disponible 24 h/24 et alimenté au mana). *(Inclure les données `age/stage` dès M1 ; l’évolution complète à plusieurs stades selon l’âge et les conditions arrive en M2.)*
  - **Économie et interfaces progressives :** 1 marchand itinérant avec contrats renouvelables, ventes de Golems et de graines, trésorerie commune au village et déblocage technologique du **Registre du village** (premier niveau de l’interface logistique améliorée inspirée de *RimWorld*).

### Spécification de conception du jalon 1 pour l’ADR-003 (ticket #1 — défini)
1. **Durée des journées et plages horaires :**
   - **20 minutes réelles par cycle de 24 h** = **24 000 ticks à 20 Hz** (**50 secondes réelles / 1 000 ticks par heure de jeu**).
   - **Jour (plage `day`) :** `06:00–20:00` (14 heures de jeu = **11 min 40 s** = 14 000 ticks).
   - **Nuit (plage `night`) :** `20:00–06:00` (10 heures de jeu = **8 min 20 s** = 10 000 ticks).
   - *(Une option de configuration de la durée du jour pour le serveur est prévue dans un jalon ultérieur.)*
2. **Entretien des ouvriers (organismes et Golems) :**
   - **Logement des organiques :** Le joueur construit un **habitat** adapté (par exemple, *Parcelle de terreau* pour un Tréant Pousse, *Perchoir-lanterne* pour un Phalène-lanterne ; 1 créature par habitat en M1, attribué automatiquement quand une créature s’installe). À la fin de son service, la créature rentre se reposer. Sans habitat, elle devient groggy et subit la pénalité `napping` ; elle ne meurt pas et ne part pas.
   - **Nourriture des organiques (service autonome) :** Les transporteurs approvisionnent les réserves de nourriture/abreuvoirs au moyen des filtres de réserve normaux (pas de tâche spéciale de nourrissage). Quand `food < 0.3` (environ 2 repas par cycle de 24 h), une créature organique interrompt son activité entre deux tâches, rejoint l’objet disponible le plus proche correspondant à `upkeep.food`, en mange 1 (`food = 1.0`), puis reprend le travail. *(Le joueur peut également la nourrir directement à tout moment.)* Si aucune nourriture n’est disponible, elle passe en `napping` (vitesse réduite de 50 % / pauses intermittentes) jusqu’à ce que de la nourriture soit stockée ; elle ne meurt jamais.
   - **Combustible des Golems :** Ils ne consomment du `mana_fuel` que lorsqu’ils travaillent activement (aucune consommation à l’arrêt). Quand le combustible passe sous `25 %`, le Golem se ravitaille lui-même dans la réserve la plus proche qui contient du `mana_fuel` ; s’il atteint `0 %`, il passe à l’état `idle_unpowered` (il s’arrête proprement jusqu’à ce qu’un joueur ou un ouvrier capable de `refuel` le ravitaille).
3. **Obtention des ouvriers de départ en M1 (commencer avec 0 ouvrier) :**
   - Les joueurs commencent le premier jour avec **0 ouvrier** afin de découvrir d’abord la prise en main manuelle façon *Graveyard Keeper*.
   - **Tréant Pousse** (`treant`, `schedule: day`, `farm` + `tend`) : **attiré** dès qu’une *Parcelle de terreau* inoccupée est installée et que du `wheat` est stocké à la ferme.
   - **Phalène-lanterne** (`lantern_moth`, `schedule: night`, `farm` + `infuse` + `cook`) : **attiré pendant la nuit** dès qu’un *Perchoir-lanterne* inoccupé est installé et que de la `sunberry_jam` est stockée à la ferme.
   - **Golem de mousse et de galets** (`cobble_golem`, `kind: construct`, `schedule: 24_7`, `haul` + `mill` + `press` + `refuel`) : **acheté** au marchand itinérant avec l’or de la trésorerie commune, gagné grâce aux contrats.
   - *Les spécifications complètes des créatures, les banques d’histoires, les habitats, les recettes et les contrats de départ se trouvent dans [M1-content-and-creatures.md](./M1-content-and-creatures.md).*
4. **Valeurs de référence ajustables en M1 (v0.1 — pilotées par JSON et rééquilibrables librement pendant les tests de jeu) :**
   - **Granularité du transport (M1) :** Un seul type d’objet par trajet (simplifie les réservations et le pathfinding).
   - **Croissance des cultures :** `wheat` = 2 jours (`water_need: low`, plage `any`) ; `sunberry` = 3 jours (`water_need: high`, plage `day`) ; `mana_bloom` = 3 jours (`water_need: low`, `grow_band: night`, `harvest_band: night`).
   - **Unités de travail (avec `work_speed = 1.0`, environ 10 unités de travail/s en temps réel) :** `flour_from_wheat` = 40 (environ 4 s), `jam_from_sunberry` = 60 (environ 6 s), `sunberry_tart` = 80 (environ 8 s), `mana_fuel` = 60 (environ 6 s).
   - **Valeurs de référence des ouvriers :** Organique diurne (`work_speed: 1.2`, `move_speed: 3.5`, `carry: 4`, 2 repas/jour) ; organique nocturne (`work_speed: 1.2`, `move_speed: 3.5`, `carry: 4`, 2 repas/jour) ; Golem marchand (`work_speed: 0.7`, `move_speed: 2.2`, `carry: 10`, `burn_per_hour: 0.5` pendant l’activité, capacité du réservoir : 8 combustibles).
   - **Valeurs de référence économiques :** `wheat` 4 pièces d’or, `flour` 10 pièces d’or, `sunberry` 6 pièces d’or, `sunberry_jam` 16 pièces d’or, `sunberry_tart` 40 pièces d’or ; contrat de départ (5 tartes) = 250 pièces d’or ; Golem marchand = 500 pièces d’or ; déblocage du Registre du village = 150 pièces d’or.

## 6. Questions en suspens et journal des décisions de conception
### Décisions actées
- [x] **Positionnement :** Un pont douillet entre *Stardew Valley* et des simulations plus poussées — PAS *Factorio*.
- [x] **Mélange des genres :** *Stardew Valley* × *Satisfactory* léger × *Graveyard Keeper* (automatisation des postes de travail) × *RimWorld* (logistique et caractéristiques légères des ouvriers).
- [x] **Multijoueur dès le premier jour :** Coopération à 1–4 joueurs sur une carte et dans une économie de village communes, selon un **modèle client/serveur faisant autorité** (serveur intégré local en solo, hébergement depuis une sauvegarde ou serveur dédié autonome pour une sauvegarde commune — modèle Minecraft / *Core Keeper*).
- [x] **Modèle logistique :** **Logistique entièrement vivante** (pas de convoyeurs) — des créatures transportent les marchandises et des Golems les portent, pour donner une impression de « village vivant ».
- [x] **Interfaces de gestion progressives :** Commencer par des interactions directes ; débloquer les interfaces logistiques et de planification de niveau supérieur grâce à la progression technologique.
- [x] **Modèle jour/nuit et hors ligne :** Cycle jour/nuit significatif (créatures nocturnes et activités réservées à la nuit, pour éviter de vouloir passer chaque nuit automatiquement ; pourcentage de sommeil configurable en coopération ; pas d’évanouissement à 2 h). Par défaut, les serveurs dédiés utilisent une **simulation hors ligne plafonnée par les ordres et les projets**, avec saisons suspendues et récapitulatif du journal du village au matin.
- [x] **Économie coopérative :** Une **trésorerie commune au village** pour la spécialisation des rôles entre 1 et 4 joueurs.
- [x] **Identité et croissance des ouvriers :** Histoire fantasque sans effet mécanique, types de travail et aptitudes propres à chaque espèce, `Work Speed` / `Move Speed` / `Carry Capacity`, affinité jour/nuit et extérieur/intérieur/grotte, et évolution selon l’âge et les conditions au fil des saisons (sans progression d’XP façon RPG, passions ni simulation de santé).
- [x] **Thème des ouvriers :** Des êtres étranges et fantasques (ambiance de ferme à la *Aniimo*, explicitement pas Pokémon).
- [x] **Obtention des créatures :** Principalement attirées par la ferme (cultures, gourmandises et habitats), mais certaines sont aussi élevées/écloses sur place ; les constructions spécialisées (comme les Golems) s’achètent aux marchands.
- [x] **Compromis entre organiques et Golems :** Les organiques produisent plus vite et mieux, dorment le jour ou la nuit et demandent nourriture et habitat ; les Golems sont plus lents, travaillent la nuit et ont besoin de combustible/mana. Chaque type reste avantageux dans certaines situations.
- [x] **Incarner le joueur et sensations :** Un fermier incarné, avec déplacements en vue de dessus et interactions sur les cases à la *Core Keeper*.
- [x] **Enjeux et tension :** Une « difficulté douillette », sans état de défaite ; l’adaptation vient des saisons, contrats marchands et besoins des ouvriers.
- [x] **Profondeur agricole :** Simple et lisible (socle *Stardew*, besoins légers comme l’eau et fenêtres saisonnières).
- [x] **Chaînes de production :** Des chaînes modulaires et rapides de **2 à 4 étapes** qui **s’imbriquent et convergent** vers des produits plus élaborés.
- [x] **Direction visuelle :** Pixel art en vue de dessus à la *Core Keeper* (à préciser avec `art-ux`).
- [x] **Plateformes et moteur proposés :** Windows en priorité (Linux/macOS en complément) ; **Godot** proposé au `tech-lead`.

- [x] **Première tranche verticale (« Jalon 1 — Le test jouet ») :** Verrouillée (jeu Godot client/serveur à 1–4 joueurs, 3 cultures, chaîne imbriquée blé + baie-soleil → tarte, fleur-de-mana → combustible, 2 organiques + 1 Golem, réserves/ordres, 1 marchand et déblocage du Registre du village).
- [x] **Spécification du ticket #1 / ADR-003 :** Verrouillée — **20 min/jour** (24 000 ticks à 20 Hz ; jour 06:00–20:00, nuit 20:00–06:00) ; **entretien autonome des organiques** (les transporteurs approvisionnent réserves de nourriture/abreuvoirs, habitats attribués automatiquement, état `napping` en cas de négligence ; les Golems se ravitaillent eux-mêmes en `mana_fuel`) ; **obtention en M1** : départ à 0 ouvrier → attirer l’organique diurne (nid + blé), attirer l’organique nocturne la nuit (perchoir-lanterne + confiture de baie-soleil), acheter un Golem au marchand.

### Questions ouvertes (sans impact bloquant sur le jalon 1)
- [ ] **Titre du jeu :** Le titre provisoire est `the_farm` — à finaliser plus tard ou à choisir lors d’une séance d’idées.
- [ ] **Bible artistique et palette :** Développer la direction pixel art à la *Core Keeper* avec `art-ux` une fois activé.
- [ ] **Lits et lieu de sommeil (M2) :** En M1, le joueur peut dormir n’importe où la nuit (pas encore de lits). En M2, une première maison de ferme ajoute un lit obligatoire pour dormir en coopération et sert aussi de point de réapparition.
- [ ] **Contenu du jalon 2 :** Calendrier saisonnier complet, évolution à plusieurs stades selon l’âge et les conditions (par exemple, les Tréants), et environnements intérieurs/de grotte.
