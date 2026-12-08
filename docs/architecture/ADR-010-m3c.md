# ADR-010 — M3c : Zones, Île 2, combat, compagnon

> **Statut :** Proposé · **Responsable :** `tech-lead` · **Spec :** [M3-spec-complete.md](../design/M3-spec-complete.md) · **Après :** [ADR-009](./ADR-009-m3b.md)

## Zones (changement structurant, à faire en premier)
- Le monde devient un ensemble de **zones** (`zone_id`), chacune avec ses chunks. Joueurs et entités portent leur `zone_id` ; la carte actuelle est la zone 0.
- Pathfinding, jobs, réservations et intérêt réseau sont **limités à une zone**. L'horloge, le Trésor et les déblocages restent globaux.
- Le bateau change la zone du joueur, qui reçoit les chunks comme à la connexion.
- Île 2 : générée depuis `hash(world_seed, "wildlands")`, persistante, en couronnes de difficulté.

## Combat (serveur autoritaire)
- PV, dégâts, projectiles et boss sont calculés par le serveur ; le client prédit seulement son geste et son esquive.
- Pas de compensation de latence (PvE) : les attaques ennemies ont un télégraphe long, réglé dans `content/`. Pas de dégâts entre joueurs.
- Ennemis simulés **uniquement dans les zones occupées**, non sauvegardés. Seuls les boss vaincus le sont.
- Snapshots à 20 Hz dans les zones de combat.
- K.-O. : retour au lit, inventaire intact, frais `min(Trésor, plafond)`.
- Interdit par construction : une zone `safe` ne peut pas contenir d'ennemi.

## Compagnon
- Entité liée à un joueur, **pas un ouvrier** (ni jobs, ni besoins). Ses aides sont des actions serveur à cooldown. Absent quand son joueur est déconnecté.

## Sauvegarde : v9 (zones, stats d'expédition, compagnon), sans migration (voir [README](./README.md)).

## Ordre de construction
1. Zones, sans nouveau contenu (tests existants verts).
2. Bateau et Île 2.
3. Combat : mêlée et un ennemi, puis distance et magie, puis boss.
4. Compagnon : ferme, puis combat.
