# Budgets d'équilibrage du contenu — BROUILLON (Theo à confirmer, puis le validateur peut l'appliquer)

Dérivé du `content/` actuel (3 espèces, 37 objets, 16 recettes, 8 postes de travail). Ce sont des garde-fous pour le contenu généré, pas un équilibrage définitif.

## Créatures
| | Organique | Golem / construct |
|---|---|---|
| work_speed | 1.0-1.3 (stade 3 : jusqu'à 1.4) | 0.6-0.8 |
| move_speed | 3.2-3.8 (évoluée : jusqu'à 4.3) | 2.0-2.4 |
| carry | 3-5 (évoluée : 6-8) | 8-12 |
| horaire | jour ou nuit | 24_7 |
| entretien | nourriture + habitat | carburant (`mana_fuel`) |
- **Capacités :** 2 à 4 types de travail par espèce. Une capacité principale à 1.1-1.5, les autres à 0.75-1.1. Jamais au-dessus de 1.5 avant le stade 3, jamais les quatre fortes.
- **Règle de compromis :** les organiques sont plus rapides et meilleures, mais elles dorment et ont besoin de soins ; les golems sont plus lents, travaillent la nuit et consomment du carburant. Une nouvelle espèce doit être clairement meilleure dans un domaine et clairement moins bonne dans un autre.
- **Évolution :** les stades exigent `min_age_seasons`, `fed_ratio` et `habitat_ratio` (environ 0.8), un `treat_item`, et au plus deux branches conditionnelles (`environment` : outdoor / indoor / cave). Un `stat_mod` d'évolution s'ajoute à une stat, il ne la double jamais.
- **Rareté :** commune = espèce du biome de départ, accessible avec un appât de base ; peu commune = exige un appât saisonnier ou transformé ; rare = un biome au-delà du premier, ou une friandise en plusieurs étapes.

## Keepsakes (objets fétiches)
- Une espèce peut avoir **un seul** `keepsake` : un objet (`item`) ou une étiquette (`tag`), et **une seule** stat boostée (`work_speed`, `move_speed` ou `carry`).
- Le multiplicateur est strictement supérieur à 1 et au plus **1.15** (+15 % au maximum). Une valeur de 1.0 ou moins n'apporte rien, une valeur au-delà de 1.15 est trop forte.
- Pour `carry`, le résultat arrondi (`floor(carry × mult)`) doit dépasser la capacité du stade lui-même (stade 0, chaque stade d'évolution et chaque branche) : sinon l'arrondi annule le bonus à ce stade.
- Exemple : un golem `carry` 10 avec 1.1 gagne 1 unité (accepté) ; un treant `carry` 4 avec 1.1 n'en gagne aucune (refusé).

## Objets et recettes (valeurs en or)
- Cultures brutes : 3-8 ; cultures premium ou saisonnières : 12-22. Les graines coûtent 50-60 % de la culture.
- Un objet transformé vaut **1,1x à 1,6x** la valeur totale de ses ingrédients ; un objet de deuxième étape jusqu'à **2,0x** ; le meilleur produit en 3 étapes plafonne vers 40-60.
- Les chaînes comptent 2 à 4 étapes et doivent converger avec au moins une autre chaîne.
- `work_units` des recettes : 20-40 simple, 40-80 moyen, 80-120 lourd. Sortie n de 1 à 3.

## Postes et tâches
- Une **tâche** est un `work_type` en texte libre (le validateur vérifie seulement qu'il s'agit d'un identifiant valide, et que le `work_type` d'une recette correspond à celui de son poste) plus un poste de travail (taille, `worker_slots` 1-2, environnement, énergie optionnelle) plus 3 à 6 recettes.
- Une nouvelle tâche doit être utile à au moins une capacité d'une créature existante, ou arriver avec une créature qui lui convient.

## Événements et contrats
- Récompenses de contrats saisonniers : 100-350 or pour 3 à 6 objets du niveau correspondant ; ne jamais bloquer la progression derrière un seul événement ; jamais d'échec punitif.
