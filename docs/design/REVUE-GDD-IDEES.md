# Revue du GDD à partir de `#idées`

**Brouillon de discussion · Camille**

L’auteur des idées Discord a imaginé le jeu sans avoir lu le GDD. Sa proposition donne une place centrale à l’exploration, aux métiers et aux découvertes. Le GDD met l’accent sur la transformation d’une ferme manuelle en village animé par ses créatures. Le port et le bateau peuvent donner un objectif commun à ces deux visions.

[GDD actuel](./GDD.md) · [Feuille de route actuelle](./VISION-AND-ROADMAP.md) · [Canal Discord `#idées`](https://discord.com/channels/1577622026162540574/1577671244592062525)

## 1. Pitch, piliers et ton

### Écriture actuelle

> **Pitch provisoire :** Un pont douillet entre *Stardew Valley* et des simulations de production plus poussées

Le GDD décrit ensuite cinq piliers : l’automatisation acquise par la progression, la logistique vivante, l’identité des créatures, la difficulté sans défaite et la coopération de 1 à 4 joueurs. [GDD, §1–2](./GDD.md#1-concept-général-et-fantasme-du-joueur)

### Réécriture proposée

> Seul ou jusqu’à quatre, faites revivre un village insulaire. Cultivez et fabriquez d’abord à la main, puis attirez des créatures qui prendront le relais aux champs, aux ateliers et sur les chemins. Ensemble, restaurez le port, traversez vers les Terres sauvages et rapportez de quoi faire grandir votre village.

#### Conséquence pour les piliers

L’exploration nourrit la ferme en habitats, matériaux et recettes. La ferme équipe les expéditions et finance les chantiers. Décrire le ton à travers ce que le joueur voit et entend : un village animé, des créatures étranges et expressives, une nuit aux lanternes. La lisibilité en vue de dessus, y compris à quatre joueurs, relève de la [bible artistique](../art/ART-BIBLE.md).

## 2. Carte et exploration

### Écriture actuelle

> 1–4 pioneer friends are chartered to settle an untamed valley teeming with quirky wild creatures and mysterious ancient ruins

La vision prévoit des biomes générés à partir d’une graine, des avant-postes, des pierres de voyage pour les joueurs et des caravanes qui transportent physiquement les marchandises. [Vision, §1–2](./VISION-AND-ROADMAP.md#1-world-premise--tone)

### Réécriture proposée

> L’île de départ rassemble la ferme, le village que les joueurs nomment, une forêt, un étang alimenté par une cascade, une carrière et des mines. Au port, un bateau à réparer ouvre l’accès aux Terres sauvages. Chaque biome de l’autre rive apporte des ressources et des découvertes propres, comme de nouvelles essences de bois, des minerais et des espèces à attirer.

#### Arbitrage proposé

Donner à la première île une géographie reconnaissable et tester la génération procédurale dans les Terres sauvages. Faire de la réparation du bateau un projet collectif auquel contribuent les métiers de l’île. Prototyper une traversée simple avant de choisir la place des montures, des points de pêche en mer, des pierres de voyage et des caravanes.

[Carte décrite dans Discord](https://discord.com/channels/1577622026162540574/1577671244592062525/1578503596712927364) · [Croquis original](https://discord.com/channels/1577622026162540574/1577671244592062525/1578509263830126693) · [Proposition visuelle](https://discord.com/channels/1577622026162540574/1577671244592062525/1578511302719176725)

## 3. Boucle de jeu et progression

### Écriture actuelle

> *Début de partie (à la main) :* Aller directement aux cultures, à l’artisanat et aux coffres/postes de travail

La suite de la progression est décrite par le Registre du village, puis par les outils de gestion à grande échelle. [GDD, §3](./GDD.md#3-boucle-de-jeu-principale)

### Réécriture proposée

> Au début, on cultive et transforme soi-même ses premières récoltes. Puis les créatures prennent en charge certains postes et transportent les produits entre les réserves et les ateliers. Le Registre permet de suivre le travail du village. Les matériaux et les recettes que l’on débloque servent à de nouveaux outils, des bâtiments et des chemins. Le jour et la nuit font alterner les travailleurs et les occasions de récolte. Les saisons donnent une raison de stocker, transformer et réorganiser la ferme.

#### Arbitrage proposé

Tester d’abord des jalons visibles. La forge ouvre de nouveaux gisements avec de meilleurs outils. La menuiserie produit de quoi construire des ponts et réparer le port. La cuisine transforme les récoltes et les prises en recettes pour les habitants et en appâts. L’apiculture, les arroseurs, les clôtures et les machines spécialisées s’évaluent selon les décisions qu’ils ajoutent à ces chaînes. L’XP par répétition, l’endurance et les bonus de rendement aléatoires demandent un arbitrage dédié. La spec M2 a acté la progression des outils par zone d’effet, vitesse et accès à certaines ressources.

[Niveaux et métiers proposés](https://discord.com/channels/1577622026162540574/1577671244592062525/1578486543839133818) · [Suite des métiers](https://discord.com/channels/1577622026162540574/1577671244592062525/1578489255901003976) · [Progression des outils M2](./M2-buildings-and-tools.md#3-tool-progression-locked-area--speed)

## 4. Créatures, élevage et compagnon

### Écriture actuelle

> La plupart des êtres fantasques sont attirés par certaines cultures, des gourmandises transformées et des habitats douillets

Le GDD prévoit aussi l’éclosion, la fabrication et l’achat de certains ouvriers. La spec M2 précise que l’éligibilité à l’évolution dépend de l’âge et des soins, puis que le joueur déclenche le rituel au sanctuaire. [GDD, §4](./GDD.md#4-systèmes-et-mécaniques-clés) · [Évolution M2](./M2-creature-evolution.md)

### Réécriture proposée

> Les créatures ouvrières s’installent à la ferme quand elles y trouvent un habitat et une gourmandise qui leur plaisent. Leur espèce et leurs horaires influencent les travaux qu’on leur confie. Certaines évoluent lors d’un rituel au sanctuaire. Les Golems se ravitaillent au mana et travaillent jour et nuit. Une autre activité, l’élevage, commence en ramenant un premier animal au village. Sa présence débloque son achat et ses produits alimentent de petites chaînes, comme le lait et le fromage.

#### Pistes à tester

Essayer le retour d’une seule espèce d’élevage en solo et en coopération avant de décliner la boucle. Essayer aussi une créature familière qui peut accompagner le joueur et rendre un petit service à la ferme ou en exploration. La capture, les cages, l’affinité à niveaux et les capacités de combat du compagnon demandent chacun des règles supplémentaires.

[Élevage proposé](https://discord.com/channels/1577622026162540574/1577671244592062525/1577810024145625150) · [Compagnon proposé](https://discord.com/channels/1577622026162540574/1577671244592062525/1578525859038502965)

## 5. Pêche, otarie et musée

### Écriture actuelle

> La rotation saisonnière des cultures, les visites de marchands et les contrats font progresser l’or et empêchent la monoculture.

La feuille de route prévoit un Almanach pour la découverte des créatures. Le système M2 des faveurs offre déjà des livraisons partielles, partagées et sans échéance. [GDD, §4](./GDD.md#4-systèmes-et-mécaniques-clés) · [Faveurs M2](./M2-npc-favors.md#2-favor-rules-locked)

### Réécriture proposée

> La pêche offre une activité manuelle et fournit des ingrédients, des appâts et des spécimens à exposer. Au port, une otarie qui tourne en musique accepte des livraisons de sardines par paliers et remercie le village par des récompenses. Plus tard, un musée visitable expose les poissons, insectes, fossiles et curiosités rapportés par tous les joueurs. L’Almanach conserve les observations sur les créatures vivantes et les indices pour les attirer.

#### Première version à tester

Relier un mini-jeu de pêche, une recette et quelques faveurs de l’otarie. Les gros paliers de sardines, la canne spécialisée, le fumoir, l’étang d’élevage et le musée peuvent ensuite s’appuyer sur une activité déjà variée. Le chantier du bateau peut mobiliser également les joueurs qui préfèrent cultiver, miner et fabriquer.

[Otarie et sardines](https://discord.com/channels/1577622026162540574/1577671244592062525/1577809398619701440) · [Mini-jeu de pêche](https://discord.com/channels/1577622026162540574/1577671244592062525/1577809588378673303) · [Musée](https://discord.com/channels/1577622026162540574/1577671244592062525/1577810324944453754)

## 6. Difficulté et combat

### Écriture actuelle

> **Pilier 4 — Une difficulté douillette, sans défaite :** Pas de partie perdue ni d’échec punitif.

La feuille de route réserve un combat léger et facultatif aux expéditions. Discord imagine des arbres de combat, des styles distincts, des armes, de l’équipement et un compagnon combattant. [GDD, §2](./GDD.md#2-piliers-du-jeu-et-ton) · [Combat proposé](https://discord.com/channels/1577622026162540574/1577671244592062525/1578489255901003976)

### Réécriture proposée

> Le village est un refuge. Les expéditions demandent de choisir un itinéraire, de préparer ses outils et de décider jusqu’où aller. Chaque excursion peut rapporter une découverte utile au village. Les saisons et les besoins des créatures invitent à ajuster la ferme au fil des jours.

#### Arbitrage proposé

Prototyper une grotte où la lumière, les outils et le trajet de retour créent des décisions. Évaluer ensuite le combat léger prévu par la feuille de route. Un système complet de progression martiale modifierait les équipements, la cuisine, la coopération et le rôle du compagnon. Sa place relève d’un choix de direction.

## 7. Périmètre, coopération et décisions

### Écriture actuelle

> **Statut :** Phase 1 verrouillée — prêt pour l’architecture du `tech-lead` et la planification du jalon 1 par le `pm`

Le GDD présente Godot comme une proposition et liste encore le contenu M2 et la bible artistique parmi les questions ouvertes. [GDD, §5–6](./GDD.md#5-périmètre-plateformes-et-première-tranche-verticale)

### Réécriture proposée

> M1 établit la boucle manuelle, la logistique vivante et la coopération de 1 à 4 joueurs. M2 ajoute les saisons, les bâtiments et leurs intérieurs, les outils améliorables, les faveurs et l’évolution des créatures. M2.5 introduit les souvenirs d’espèce. Pour M3, la proposition à valider est l’ouverture du monde par le port et les Terres sauvages.

#### Mise à jour éditoriale

Présenter dans le corps du GDD la carte partagée, la trésorerie commune, le sommeil coopératif et le journal au retour sur le serveur. Renvoyer les chiffres des premières tranches aux specs et aux ADR. La bible artistique approuvée et le choix acté de Godot deviennent des références du document. La chronologie du jeu, le statut des jalons et les questions de conception sont indiqués là où ils éclairent les décisions.

[Calendrier M2](./M2-seasonal-calendar.md) · [Bâtiments et outils M2](./M2-buildings-and-tools.md) · [Souvenirs M2.5](./M2.5-species-keepsakes.md) · [Choix du moteur](../architecture/ADR-001-engine-and-language.md)

## Premier arbitrage de la revue

**Quel rôle donner au bateau réparé ?** En faire le passage central vers les Terres sauvages donne à la ferme un premier objectif partagé et une ouverture du monde visible. Permettre une exploration terrestre plus large avant la traversée donne davantage de liberté au départ et fait du port un projet parmi plusieurs.
