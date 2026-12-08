# ADR-007 — Souvenirs d'espèce (M2.5)

> **Statut :** contrat technique du lot `m2.5-keepsakes` · **Responsable :** `tech-lead` (Marcus)
> **Spec :** [M2.5-species-keepsakes.md](../design/M2.5-species-keepsakes.md), verrouillée par le Studio Director.
> **S'appuie sur :** [ADR-003](./ADR-003-workstation-bill-worker-schema.md), [ADR-004](./ADR-004-simulation-and-logistics.md), [ADR-006](./ADR-006-m2-schema-and-build-order.md).
> **Base de code :** `origin/main` à `f5e590d` (favors, sauvegarde v5 et client M2 inclus). Partir d'une base plus ancienne donnerait un mauvais numéro de migration.

## 1. Résumé

Une créature oisive, dont l'espèce a un `keepsake`, va prendre une unité de son objet favori dans une réserve. Elle la garde à vie et gagne un petit bonus sur une stat. Le trajet est un job normal, avec réservation, proposé seulement si le job board n'a rien d'autre pour elle.

## 2. Écarts entre la spec et le code

| Sujet | État du code | Décision |
|---|---|---|
| `stat_mods` | Pour les stades et les pièces, ce sont des valeurs **absolues**. | La clé de la spec est conservée, mais dans `keepsake` c'est un **multiplicateur**. Le chargeur refuse toute valeur hors de `]1 ; 1.15]`, donc une valeur absolue saisie par erreur (`carry: 6`) est rejetée. |
| Bonus sur `carry` | `carry` est un entier : 4 × 1.1 donne 4 (aucun effet) ou 5 (+25 %, hors budget). | Arrondi **à l'inférieur**. Le chargeur refuse un bonus `carry` sans effet à l'un des stades de l'espèce. |
| `tag` | La spec ne dit pas quel objet choisir. | Réserve admissible la plus proche, puis plus petit id d'objet (ordre ordinal). |
| « Réservé par un contrat » | Les contrats et les favors ne réservent rien. | On protège leur **demande ouverte** (§5). |
| Départ ou libération | Aucune mécanique de ce type. Le seul retrait de créature est l'échec d'arrivée dans `ClaimHabitat`. | Un point de sortie unique rend le souvenir (§6). Aucune commande de libération dans ce lot. |
| Fiche du guide | Le client n'a pas de guide de terrain. | Le texte de la fiche est une fonction pure, affichée pour l'instant dans la liste des créatures du Town Ledger. |
| Espèces citées | Coppercuddle et Ladlehorn n'existent pas dans `content/`. | Le lot livre la mécanique, **sans modifier `content/species.json`**. Les espèces à souvenir arriveront comme données. |

Ces décisions remplacent le mémo `#prep` du 12-04 sur trois points : nom `stat_mult`, arrondi supérieur de `carry`, abandon de `tag`.

## 3. Invariants

1. **Conservation.** La prise retire exactement 1 unité d'une réserve et renseigne `KeepsakeItem` dans la même action. Aucune unité n'est créée, perdue ou mangée.
2. **Un seul, à vie.** Une créature dont `KeepsakeItem` n'est pas `null` ne reçoit plus jamais de job `TakeKeepsake`.
3. **Jamais la dernière unité.** Après la prise, la réserve contient encore au moins 1 unité non réservée de l'objet.
4. **Les chaînes et livraisons passent avant.** La règle du §5 est vérifiée à la réservation **et** à la prise.
5. **Priorité la plus basse.** Aucun job `TakeKeepsake` si `JobBoard.Pick` renvoie un job, ni pendant une sieste, un repos, une panne, une arrivée ou hors horaire.
6. **Jamais de malus.** Sans souvenir, les stats sont identiques à celles d'aujourd'hui.
7. **Séparé du chargement.** `KeepsakeItem` ne compte pas dans `Carry`. `EndJob` et `DropCarried` n'y touchent pas. L'évolution et le changement de pièce non plus.
8. **Réservations saines.** `CheckInvariants` reste vide à chaque tick, y compris après échec ou rechargement en plein trajet.
9. **Déterminisme.** Pas de RNG. Les parties live et accélérées donnent le même résultat.

## 4. Données et stats

### Contenu

```json
"keepsake": { "item": "copper_bar", "stat_mods": { "move_speed": 1.1 } }
```

```csharp
public sealed class KeepsakeDef : ContentObject
{
    public const double MaxStatMult = 1.15;
    public string? Item { get; set; }
    public string? Tag { get; set; }
    /// <summary>Multiplicateur, contrairement aux StatMods des stades et des pièces.</summary>
    public Dictionary<string, double> StatMods { get; set; } = [];
}
// SpeciesDef
public KeepsakeDef? Keepsake { get; set; }
```

Validation, dans `ContentValidator.Keepsakes.cs`, appelée depuis `ValidateSpecies` :
- exactement un de `item` ou `tag` ; `item` existe, ou au moins un objet porte `tag` ;
- exactement une stat, parmi `work_speed`, `move_speed`, `carry` ;
- `1 < valeur <= MaxStatMult` ;
- pour `carry`, le résultat arrondi dépasse la valeur de base au stade 0, à chaque stade d'évolution et à chaque branche.

**Piège :** `SpeciesEvolution.Effective` et `WorkerStatsCalc.EffectiveSpecies` recopient `SpeciesDef` champ par champ. Ajouter `Keepsake` aux deux copies.

### Calcul

```csharp
public static WorkerStats Compute(ContentDatabase db, string speciesId, string stageId,
    IReadOnlyList<string>? parts, string? keepsakeItem = null);
```

- Ordre : base, stade, pièces, puis souvenir.
- Le retour anticipé des espèces non `construct` ne doit plus sauter l'étape du souvenir.
- Le bonus s'applique seulement si `Keepsakes.Matches(db, species, keepsakeItem)` est vrai. Si le contenu change, la créature garde son ancien objet, sans bonus.
- `carry` : `(int)Math.Floor(carry * mult + 1e-9)`. L'epsilon évite que 20 × 1.15 donne 22.
- `EffectiveSpecies` transmet `s.KeepsakeItem`. Elle renvoie toujours l'instance partagée en cache s'il n'y a ni pièce ni bonus actif (des tests `Assert.Same` en dépendent).

### État et sauvegarde

- `WorkerState` gagne `public string? KeepsakeItem { get; set; }`, soit `keepsake_item` en JSON.
- `JobKind.TakeKeepsake` et `StopAction.TakeKeepsake` sont ajoutés **en fin** d'enum.
- `SaveFormat.CurrentVersion` passe à **6**. `KeepsakesV5ToV6` a un corps vide, car l'absence du champ se lit `null`. Le changement de version empêche un ancien build d'ouvrir une sauvegarde contenant un job `take_keepsake`.

## 5. Règle de prise

Pour un objet `i` et une réserve `z` :

```text
libre(z, i) = stock(z, i) - Reservations.Get(Keys.Src(z, i))
libre(i)    = somme des max(0, libre(z, i)) sur toutes les réserves
autorisé    = libre(z, i) >= 2  ET  libre(i) >= 2 + demande(i)
```

`demande(i)` additionne :

| Source | Quantité protégée |
|---|---|
| Bills | Par station, somme sur ses bills de `min(2, RemainingRuns) × N`. On en retire une seule fois le tampon d'entrée et `Keys.In`, avec un minimum de 0. Bills en pause, recettes inconnues et `HandsOnOnly` exclus. |
| Chantiers démarrés | `Construction.Missing` moins `Keys.Site`, minimum 0. |
| Contrats | Somme des `Wants` de `Contracts.Active`. |
| Favors | Somme de `Favors.Missing` pour `Favors.Open`. |

Un bill protège deux lancements, car `JobBoard` remplit le tampon pour deux. L'inventaire des joueurs est ignoré. Les bills bloqués faute d'ingrédients ou de carburant comptent aussi.

**Conséquence de jeu :** un contrat ouvert de 5 tartes impose au moins 7 tartes libres avant qu'une créature se serve. Elle peut donc attendre longtemps, sans malus.

**Au moment de la prise**, la règle est recalculée en ignorant la réservation de 1 de la créature elle-même. Si elle ne passe plus (retrait par un joueur, nouveau bill), le job échoue et le délai `FailCooldownTicks` s'applique.

## 6. Interfaces du moteur

Nouveau fichier `src/Farm.Sim/Logistics/Keepsakes.cs` :

```csharp
public static class Keepsakes
{
    /// <summary>L'objet satisfait le keepsake actuel de l'espèce. Faux si null, vide ou inconnu.</summary>
    public static bool Matches(ContentDatabase db, SpeciesDef species, string? item);

    /// <summary>Rend le souvenir à une réserve, puis retire la créature. Seul chemin autorisé pour retirer une créature.</summary>
    public static void Despawn(World world, ContentDatabase db, Entity worker, WorkerState state);

    /// <summary>Choisit l'objet et la réserve, puis réserve 1 unité. Null si rien n'est autorisé.</summary>
    internal static JobState? TryClaim(Snapshot snap, WorkerInfo w);

    /// <summary>Règle du §5. ownClaim = 1 au moment de la prise, 0 sinon.</summary>
    internal static bool CanTake(Snapshot snap, StockInfo zone, string item, int ownClaim);

    internal static int Demand(Snapshot snap, string item);
}
```

### Attribution (`AssignPhase`)

Si `JobBoard.Pick` renvoie `null`, appeler `TryClaim` quand toutes ces conditions sont vraies :
- `Tick % KeepsakeScanTicks == 0`, avec `KeepsakeScanTicks = 100`. C'est un multiple de `AssignIntervalTicks` et du pas accéléré de 20 ticks, et le coût reste faible ;
- l'espèce a un `Keepsake` et `KeepsakeItem` est `null` ;
- `Activity == Idle`, `Napping` est faux et l'espèce est dans son horaire (`OnShift`) ;
- le réservoir n'est pas vide, si l'espèce en a un ;
- `_failUntil` autorise la clé `keepsake:{workerId}`.

La réserve doit se trouver dans un environnement permis à l'espèce. Aucune capacité `haul` ni priorité n'est requise. Ordre de choix : distance de Manhattan, id de réserve, id d'objet.

Le job a un seul arrêt (`TakeKeepsake`, réserve, objet, `N = 1`), `WorkType = ""` et une réservation `(Keys.Src(z, i), 1, stock(z, i) - 1)`.

Une fois lancé, le trajet n'est pas interrompu par un nouveau travail. `HasRunnableWork` ne change pas : un souvenir ne relance jamais la simulation hors ligne, mais un trajet en cours peut se terminer.

### Prise (`Act`)

Dans l'ordre : vérifier que la réserve existe et que `KeepsakeItem` est `null`, appeler `CanTake(..., ownClaim: 1)` sur un `Snapshot` neuf, retirer 1 unité, enregistrer la réserve, renseigner `s.KeepsakeItem`, écrire au Ledger. Tout échec renvoie `Outcome.Fail` avant la moindre modification.

### Sortie (`Despawn`)

- `ClaimHabitat` appelle `Despawn` à la place de `world.RemoveEntity`.
- La boucle de dépôt de `DropCarried` devient `Stockpiles.StoreNearest(World, ContentDatabase, int x, int y, string item, int n)`, qui renvoie la quantité déposée. Les deux chemins l'utilisent.
- Sans place disponible, ou si l'objet n'existe plus dans le contenu, écrire une entrée `ItemLost`, sans exception.
- `Despawn` ne libère pas les réservations. Dans `ClaimHabitat`, `EndJob` s'en charge ensuite, comme aujourd'hui.

## 7. Ledger, réseau et client

**Ledger.** `LedgerKinds.Keepsake = "keepsake"`, `Subject` = id de l'objet, `Amount` = 1. Message, avec le nom de l'objet en minuscules et `an` devant une voyelle :

```text
Pip helped itself to a copper bar. It looks very pleased.
```

`MorningLedger` gagne `List<string> Keepsakes`, pris en compte par `IsEmpty`. La section `Keepsakes` s'affiche après `Favors done` et avant `Season Turned`, seulement si elle n'est pas vide. Comme les autres lignes, elle couvre ce qui s'est passé depuis le dernier curseur.

**Réseau.** `WorkerSnapshot` gagne `[Key(13)] public string KeepsakeItem { get; set; } = "";`, rempli dans `GameServer.cs`. `ProtocolInfo.Version` reste à 6 : le champ est additif, comme `Parts` (#110).

**Client.** `src/Farm.Protocol/Client/KeepsakeView.cs`, pur et sans Godot :

```csharp
public static class KeepsakeView
{
    /// <summary>Null si rien n'est tenu. Teinte selon les tags : métal, nourriture, autre.</summary>
    public static DayNight.Rgb? Tint(ContentDatabase db, string? heldItem);

    /// <summary>"Keepsake: Copper Bar (+10% move speed)", ou null si l'espèce n'en a pas.</summary>
    public static string? GuideLine(ContentDatabase db, string species);
}
```

- Pour un `tag`, `GuideLine` affiche `any <tag>`, avec des espaces à la place des `_`.
- `Tint` renvoie la teinte métal pour `material` ou `ore`, nourriture pour `food`, `food_ingredient` ou `crop`, et la teinte neutre sinon, y compris pour un objet inconnu.
- `EntityLayer` dessine une petite icône teintée contre le corps, sans recouvrir le nom, le chargement ni l'icône d'évolution.
- `Hud.Economy.cs` affiche `GuideLine` sous chaque créature du Town Ledger, avec la mention `held` si elle tient son souvenir.

## 8. Découpage et fichiers

| # | Tier | Contenu | Fichiers | Dépend de |
|---|---|---|---|---|
| A | T2 | Schéma, validation, `Matches`, budget | `ContentModels.cs`, `SpeciesEvolution.cs` (copie), `ContentValidator.cs`, `ContentValidator.Keepsakes.cs`, `Keepsakes.cs`, `tools/check_content_budgets.py`, `docs/design/content-budgets.md` (à traduire en français, car modifié) | — |
| B | T2 | `KeepsakeItem`, calcul des stats, sauvegarde v6 | `WorkerState.cs` (champ), `WorkerStats.cs`, `KeepsakesV5ToV6.cs`, `SaveMigration.cs` | A |
| C | T3 | Job, règle de prise, sortie, entrée de Ledger | `Keepsakes.cs`, `WorkerState.cs` (enums), `LogisticsEngine.cs`, `Stockpiles.cs`, `World.cs` (`LedgerKinds`) | B |
| D | T2 | Section du Morning Ledger | `MorningLedger.cs` | C |
| E | T2 | Réplication et `KeepsakeView` | `Messages.cs`, `GameServer.cs`, `KeepsakeView.cs` | B |
| F | T3 | Icône et ligne du Town Ledger | `EntityLayer.cs`, `Hud.Economy.cs` | E |

Les enums persistés (C) et la sauvegarde v6 (B) doivent sortir dans la même version du jeu. C et E peuvent avancer en parallèle.

`check_content_budgets.py` signale en erreur plus d'une stat ou une valeur hors de `]1 ; 1.15]`.

## 9. Tests requis

Les tests chargent le vrai contenu, puis ajoutent un `keepsake` en mémoire via `ContentLoader.Load(sources)`. `Town_.Db` étant statique, `KeepsakeTests.cs` a son propre montage. Vérifier `CheckInvariants` à chaque tick.

**A — `KeepsakeContentTests.cs`**
- `keepsake` absent, `item` valide et `tag` valide sont acceptés.
- Sont refusés : `item` et `tag` ensemble, aucun des deux, référence inconnue, zéro ou deux stats, stat inconnue, valeurs 1.0, 0.9, 1.16 et 6.
- `carry` 1.1 est refusé pour le treant (4) et accepté pour le golem (10).
- `Keepsake` est conservé par `db.EffectiveSpecies` après évolution.

**B — `WorkerStatsTests.cs`, `SaveStoreTests.cs`**
- Sans souvenir, toutes les espèces et tous les stades gardent leurs stats, avec la même instance en cache.
- Le bonus s'applique à une créature organique, à un stade évolué et après une pièce de golem. Seule la stat visée change.
- Cas d'arrondi : 10 × 1.1 = 11 et 20 × 1.15 = 23.
- Un objet qui ne correspond plus ne donne aucun bonus.
- Une sauvegarde v5 se charge avec `KeepsakeItem` à `null`. Un souvenir tenu survit à un aller-retour.

**C — `KeepsakeTests.cs`**
- Une créature oisive prend 1 unité. Le total réserves + souvenirs reste constant et aucune deuxième prise n'a lieu.
- Avec 1 unité par réserve dans deux réserves, rien n'est pris. Avec 2 dans une seule, 1 est prise.
- Deux créatures et 3 unités : les deux sont servies, il en reste 1. Avec 2 unités : une seule est servie.
- Pour chaque source de demande (bill, chantier, contrat, favor) : rien à `demande + 1`, prise à `demande + 2`. Un bill en pause ne protège rien.
- Du travail disponible passe avant. Sieste, repos, panne, arrivée et hors horaire bloquent la prise.
- Un retrait par un joueur ou un nouveau bill pendant le trajet fait échouer la prise, sans perte ni réservation orpheline.
- Réserve inaccessible : échec, délai respecté, pas de boucle.
- Avec un `tag`, le choix suit l'ordre du §6.
- Sauvegarde et rechargement en plein trajet : une seule unité est prise.
- L'évolution, un changement de pièce et un job interrompu conservent le souvenir.
- `Despawn` rend l'objet. Réserves pleines ou objet inconnu : entrée `ItemLost`, sans exception.
- Même `Fingerprint` après deux exécutions live. En live et en accéléré, même créature, même objet et même stock final.

**D — `MorningLedgerKeepsakeTests.cs`**
- Texte exact et position de la section. Sans souvenir, le fichier golden existant ne change pas.

**E — `KeepsakeNetTests.cs`, `KeepsakeViewTests.cs`**
- `KeepsakeItem` est répliqué, vide puis renseigné.
- `GuideLine` : objet, tag, espèce sans souvenir, espèce inconnue. `Tint` : rien, métal, nourriture, autre, objet inconnu.

**F — client**
- `tools/godot-client-smoke.sh` passe.
- La PR contient une capture faite avec un `keepsake` ajouté localement, non commité.

**Commandes communes :** `dotnet build -c Release`, `dotnet test -c Release`, `python3 tools/check_content_budgets.py`.

## 10. Hors lot

- Nouvelles espèces et choix des souvenirs des trois espèces actuelles.
- Commande de départ ou de libération.
- Guide de terrain complet.
- `avoids_stockpile`, auras et errances nocturnes.
- Protection des leurres demandant plusieurs unités. Les deux leurres actuels en demandent une seule, que la règle du §5 laisse toujours en réserve.
