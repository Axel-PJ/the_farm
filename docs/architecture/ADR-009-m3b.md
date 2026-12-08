# ADR-009 — M3b : Pêche, élevage, montures, Musée

> **Statut :** Proposé · **Responsable :** `tech-lead` · **Spec :** [M3-spec-complete.md](../design/M3-spec-complete.md) · **Après :** [ADR-008](./ADR-008-m3a.md)

## Pêche (`fish.json`)
- Le serveur choisit le poisson et le tick de morsure (tirage déterministe, ADR-008 §6).
- **Le serveur décide de la réussite.** La jauge est une fonction pure et déterministe de `Farm.Sim` (entiers, pas de 20 Hz) : `(graine, difficulté, appuis par pas) → réussite`. Le client la joue en local (aucune latence ressentie), envoie ses appuis à la fin, et le serveur la rejoue. Il vérifie aussi la distance à l'eau, la canne, l'appât, et qu'au moins la durée de la partie s'est écoulée depuis la morsure. Pas d'anti-bot.
- Paliers de l'Otarie : un compteur partagé dans le monde ; récompenses marquées réclamées une seule fois.

## Animaux (`livestock.json`)
- Entité **distincte des ouvriers** : ne prend aucun job, mais en crée (`feed`, `collect`) que les créatures exécutent. Les mangeoires et le Silo sont des réserves normales.
- Jamais de mort ni de fuite : sans nourriture, la production s'arrête. Production plafonnée par animal ; pas de reproduction hors ligne.
- Rapatriement : l'animal suit le joueur (laisse) ou devient un objet (cage). L'espèce débloquée est un drapeau partagé du monde.
- Reproduction plafonnée par la capacité de l'enclos (borne aussi la charge du serveur).

## Montures (`mounts.json`)
- Un état du joueur (`mounted`), pas une entité qui simule. Le multiplicateur de vitesse est appliqué par la **même fonction** côté serveur et prédiction.

## Musée (`museum.json`)
- Sauvegarde : l'ensemble des ids donnés et les récompenses réclamées. Vitrines et pourcentages sont dérivés.
- Les insectes sont des points d'apparition temporaires, non sauvegardés.

## Sauvegarde : v8, sans migration (voir [README](./README.md)).

## Ordre de construction
1. Pêche + Pêcheur + maîtrise `fishing`.
2. Otarie.
3. Musée (poissons, fossiles, reliques), puis filet et insectes.
4. Animaux : rapatriement, puis production et jobs, puis reproduction.
5. Montures.
