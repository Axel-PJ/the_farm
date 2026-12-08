using Farm.Sim.Construction;
using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Logistics;
using Farm.Sim.Masteries;
using Farm.Sim.Stations;
using Farm.Sim.WorldGen;

namespace Farm.Sim.Livestock;

/// <summary>Persisted state of one livestock entity (<see cref="LivestockSystem.EntityKind"/> = <c>"livestock"</c>).</summary>
public sealed class LivestockState
{
    public string Species { get; set; } = "";
    public bool Wild { get; set; }
    public bool Rare { get; set; }
    public ulong LeashedToPlayerId { get; set; }
    public ulong PenId { get; set; }
    public int FedTicksRemaining { get; set; }
    public int Happiness { get; set; } = 50;
    public int LastPetDay { get; set; }
    public int ProduceProgressTicks { get; set; }
    public int StoredProduce { get; set; }
    public int BreedCooldownTicks { get; set; }
}

public readonly record struct LivestockActionResult(bool Ok, string Error, ulong EntityId = 0, string ItemId = "", int Amount = 0);

/// <summary>
/// Farm livestock rules (ADR-009):
/// <list type="bullet">
/// <item>Distinct entity (<c>Kind = "livestock"</c>): never takes a worker job, creates <c>feed</c>/<c>collect</c> jobs for workers.</item>
/// <item>Never dies or flees: without feed, production simply pauses.</item>
/// <item>Production is strictly capped per animal (<see cref="LivestockSpeciesDef.MaxStoredProduce"/>).</item>
/// <item>No offline breeding; live breeding is strictly capped by pen capacity.</item>
/// <item>Non-violent repatriation (leash or cage) unlocks purchasing the species via <see cref="World.UnlockedLivestock"/>.</item>
/// </list>
/// </summary>
public static class LivestockSystem
{
    public const string EntityKind = "livestock";
    public const int LowFeedThresholdTicks = 4000;
    public const int InteractReachTiles = 3;
    public const int BreedMinHappiness = 70;
    public const int AutoCollectorIntervalTicks = 200;

    public static bool IsLivestock(Entity? e) => e is not null && e.Kind == EntityKind;

    public static IEnumerable<Entity> All(World world) => world.Entities.Where(IsLivestock);

    public static LivestockState GetState(Entity e) => LogisticsJson.Read<LivestockState>(e);
    public static void SetState(Entity e, LivestockState s) => LogisticsJson.Write(e, s);

    public static Entity SpawnWild(World world, ContentDatabase db, string speciesId, int x, int y, bool rare = false)
    {
        if (!db.Livestock.ContainsKey(speciesId))
            throw new ArgumentException($"Unknown livestock species '{speciesId}'.", nameof(speciesId));
        var e = world.Spawn(EntityKind, speciesId, x, y);
        SetState(e, new LivestockState
        {
            Species = speciesId,
            Wild = true,
            Rare = rare,
            Happiness = 50,
        });
        return e;
    }

    public static Entity SpawnDomesticated(World world, ContentDatabase db, string speciesId, Entity pen, bool rare = false)
    {
        if (!db.Livestock.TryGetValue(speciesId, out var def))
            throw new ArgumentException($"Unknown livestock species '{speciesId}'.", nameof(speciesId));
        var e = world.Spawn(EntityKind, speciesId, pen.X + 1, pen.Y + 1);
        SetState(e, new LivestockState
        {
            Species = speciesId,
            Wild = false,
            Rare = rare,
            PenId = pen.Id.Value,
            FedTicksRemaining = def.FeedDurationTicks,
            Happiness = 60,
        });
        return e;
    }

    /// <summary>Returns the maximum number of animals a pen building (<c>coop</c>/<c>barn</c>) can hold.</summary>
    public static int GetPenCapacity(World world, ContentDatabase db, Entity pen)
    {
        if (pen.Kind != Construction.Construction.BuildingKind || pen.Def is null) return 0;
        if (!db.Buildings.TryGetValue(pen.Def, out var def) || def.LivestockCapacity <= 0) return 0;

        var bonus = 0;
        foreach (var e in world.Entities)
        {
            if (PlayerMasteries.IsPlayer(e))
                bonus = Math.Max(bonus, PlayerMasteries.ComputeBonuses(db, e).PenCapacityBonus);
        }
        return def.LivestockCapacity + bonus;
    }

    public static int CountInPen(World world, ulong penId) =>
        All(world).Count(e =>
        {
            var s = GetState(e);
            return !s.Wild && s.PenId == penId;
        });

    public static bool PenAcceptsSpecies(ContentDatabase db, Entity pen, string speciesId)
    {
        if (pen.Kind != Construction.Construction.BuildingKind || pen.Def is null) return false;
        if (!db.Buildings.TryGetValue(pen.Def, out var bDef) || string.IsNullOrEmpty(bDef.LivestockHousing)) return false;
        if (!db.Livestock.TryGetValue(speciesId, out var sDef)) return false;
        return bDef.LivestockHousing == sDef.Housing;
    }

    // ------------------------------------------------------------ repatriation (non-violent)

    /// <summary>
    /// Starts non-violent repatriation of a wild animal:
    /// <list type="bullet">
    /// <item>For <c>cage</c> species: consumes 1 bait, removes wild entity, adds <c>caged_&lt;species&gt;</c> to player inventory.</item>
    /// <item>For <c>leash</c> species: consumes 1 bait, attaches <see cref="LivestockState.LeashedToPlayerId"/> so the animal follows the player to a pen.</item>
    /// </list>
    /// </summary>
    public static LivestockActionResult TameWild(
        World world,
        ContentDatabase db,
        Entity player,
        Inventory inventory,
        int playerTileX,
        int playerTileY,
        Entity animal)
    {
        if (!IsLivestock(animal)) return new(false, "Target is not livestock.");
        var s = GetState(animal);
        if (!s.Wild) return new(false, "Animal is already domesticated.");
        if (s.LeashedToPlayerId == player.Id.Value)
            return new(false, "Animal is already leashed to you.");
        if (s.LeashedToPlayerId != 0)
            return new(false, "Animal is already leashed to another player.");
        if (!db.Livestock.TryGetValue(s.Species, out var def)) return new(false, $"Unknown species '{s.Species}'.");
        if (Math.Abs(playerTileX - animal.X) > InteractReachTiles || Math.Abs(playerTileY - animal.Y) > InteractReachTiles)
            return new(false, "Too far from the animal.");
        if (inventory.Count(def.TameBait) < 1)
            return new(false, $"Requires bait '{def.TameBait}'.");

        if (def.TameMethod == "cage")
        {
            if (inventory.Count("transport_cage") < 1 && inventory.Count("transport_cage_large") < 1)
                return new(false, "Requires a transport cage.");
            if (string.IsNullOrEmpty(def.CagedItem))
                return new(false, "Species has no caged item configured.");

            // Verify space for the caged animal (accounting for freeing the bait slot if it was the last unit) before mutating anything.
            var probe = new Inventory(inventory.MaxSlots) { Stacks = inventory.Stacks.ToList() };
            probe.Remove(def.TameBait, 1);
            if (probe.Room(db, def.CagedItem) < 1)
                return new(false, "Inventory is full.");

            inventory.Remove(def.TameBait, 1);
            world.RemoveEntity(animal.Id);
            inventory.Add(db, def.CagedItem, 1);
            PlayerMasteries.GrantAction(db, player, MasteryIds.Taming, "tame_step");
            return new(true, "", 0, def.CagedItem, 1);
        }

        // Leash method
        if (inventory.Count("leash") < 1 && inventory.Count("leash_reinforced") < 1)
            return new(false, "Requires a leash.");

        inventory.Remove(def.TameBait, 1);
        s.LeashedToPlayerId = player.Id.Value;
        SetState(animal, s);
        PlayerMasteries.GrantAction(db, player, MasteryIds.Taming, "tame_step");
        return new(true, "", animal.Id.Value);
    }

    /// <summary>Releases a caged animal into a matching pen (<c>coop</c>/<c>barn</c>), unlocking the species for the whole world.</summary>
    public static LivestockActionResult ReleaseCaged(
        World world,
        ContentDatabase db,
        Entity player,
        Inventory inventory,
        string cagedItemId,
        Entity pen)
    {
        var def = db.Livestock.Values.FirstOrDefault(l => l.CagedItem == cagedItemId);
        if (def is null) return new(false, $"'{cagedItemId}' is not a caged animal.");
        if (inventory.Count(cagedItemId) < 1) return new(false, $"Missing '{cagedItemId}' in inventory.");
        if (!PenAcceptsSpecies(db, pen, def.Id)) return new(false, $"Pen does not house '{def.Id}'.");

        var cap = GetPenCapacity(world, db, pen);
        if (CountInPen(world, pen.Id.Value) >= cap) return new(false, "Pen is at full capacity.");

        inventory.Remove(cagedItemId, 1);
        var rare = PlayerMasteries.RollChance(world, player, PlayerMasteries.ComputeBonuses(db, player).RareLivestockChance, MasteryRollSalts.RareLivestock);
        var spawned = SpawnDomesticated(world, db, def.Id, pen, rare);
        world.UnlockedLivestock.Add(def.Id);
        PlayerMasteries.GrantAction(db, player, MasteryIds.Taming, "repatriate");
        return new(true, "", spawned.Id.Value);
    }

    /// <summary>Completes repatriation of a leashed wild animal into a matching pen, unlocking the species for the whole world.</summary>
    public static LivestockActionResult CompleteLeashRepatriation(
        World world,
        ContentDatabase db,
        Entity player,
        Entity animal,
        Entity pen)
    {
        if (!IsLivestock(animal)) return new(false, "Target is not livestock.");
        var s = GetState(animal);
        if (!s.Wild || s.LeashedToPlayerId != player.Id.Value)
            return new(false, "Animal is not leashed to you.");
        if (!db.Livestock.TryGetValue(s.Species, out var def))
            return new(false, $"Unknown species '{s.Species}'.");
        if (!PenAcceptsSpecies(db, pen, s.Species))
            return new(false, $"Pen does not house '{s.Species}'.");

        var cap = GetPenCapacity(world, db, pen);
        if (CountInPen(world, pen.Id.Value) >= cap)
            return new(false, "Pen is at full capacity.");

        s.Wild = false;
        s.LeashedToPlayerId = 0;
        s.PenId = pen.Id.Value;
        s.FedTicksRemaining = def.FeedDurationTicks;
        s.Happiness = 60;
        animal.X = pen.X + 1;
        animal.Y = pen.Y + 1;
        SetState(animal, s);

        world.UnlockedLivestock.Add(s.Species);
        PlayerMasteries.GrantAction(db, player, MasteryIds.Taming, "repatriate");
        return new(true, "", animal.Id.Value);
    }

    /// <summary>Buys a livestock animal from the merchant once its species has been unlocked via repatriation.</summary>
    public static LivestockActionResult BuyLivestock(World world, ContentDatabase db, string speciesId, Entity pen)
    {
        if (!db.Livestock.TryGetValue(speciesId, out var def))
            return new(false, $"Unknown livestock species '{speciesId}'.");
        if (!world.UnlockedLivestock.Contains(speciesId))
            return new(false, $"Species '{speciesId}' must be repatriated once before buying.");
        if (!PenAcceptsSpecies(db, pen, speciesId))
            return new(false, $"Pen does not house '{speciesId}'.");
        if (CountInPen(world, pen.Id.Value) >= GetPenCapacity(world, db, pen))
            return new(false, "Pen is at full capacity.");
        if (world.Treasury < def.BuyPrice)
            return new(false, $"Not enough gold (need {def.BuyPrice}).");

        world.Treasury -= def.BuyPrice;
        var spawned = SpawnDomesticated(world, db, speciesId, pen, rare: false);
        return new(true, "", spawned.Id.Value);
    }

    // ------------------------------------------------------------ husbandry interactions

    public static LivestockActionResult Pet(World world, ContentDatabase db, Entity player, Entity animal)
    {
        if (!IsLivestock(animal)) return new(false, "Target is not livestock.");
        var s = GetState(animal);
        if (s.Wild) return new(false, "Cannot pet a wild animal; repatriate it first.");
        if (s.LastPetDay == world.Clock.Day) return new(false, "Already petted today.");

        s.LastPetDay = world.Clock.Day;
        s.Happiness = Math.Min(100, s.Happiness + 15);
        SetState(animal, s);
        PlayerMasteries.GrantAction(db, player, MasteryIds.Husbandry, "pet");
        return new(true, "", animal.Id.Value);
    }

    public static LivestockActionResult FeedByHand(World world, ContentDatabase db, Entity player, Inventory inventory, Entity animal)
    {
        if (!IsLivestock(animal)) return new(false, "Target is not livestock.");
        var s = GetState(animal);
        if (s.Wild) return new(false, "Cannot feed a wild animal as livestock.");
        if (!db.Livestock.TryGetValue(s.Species, out var def)) return new(false, "Unknown species.");
        if (inventory.Count(def.FeedItem) < 1) return new(false, $"Missing feed '{def.FeedItem}'.");

        inventory.Remove(def.FeedItem, 1);
        ApplyFeed(animal, def);
        PlayerMasteries.GrantAction(db, player, MasteryIds.Husbandry, "feed");
        return new(true, "", animal.Id.Value);
    }

    /// <summary>Feeds an animal (called by both hand-feeding and worker <c>feed</c> jobs).</summary>
    public static void ApplyFeed(Entity animal, LivestockSpeciesDef def)
    {
        var s = GetState(animal);
        s.FedTicksRemaining = Math.Min(def.FeedDurationTicks * 2, s.FedTicksRemaining + def.FeedDurationTicks);
        s.Happiness = Math.Min(100, s.Happiness + 5);
        SetState(animal, s);
    }

    public static LivestockActionResult CollectByHand(World world, ContentDatabase db, Entity player, Inventory inventory, Entity animal)
    {
        if (!IsLivestock(animal)) return new(false, "Target is not livestock.");
        var s = GetState(animal);
        if (s.Wild) return new(false, "Wild animals have no farm produce.");
        if (!db.Livestock.TryGetValue(s.Species, out var def)) return new(false, "Unknown species.");
        if (s.StoredProduce <= 0) return new(false, "Nothing ready to collect.");
        if (inventory.Room(db, def.ProduceItem) < s.StoredProduce)
            return new(false, "Inventory is full.");

        var amount = s.StoredProduce;
        s.StoredProduce = 0;
        SetState(animal, s);

        // Optional husbandry mastery bonus roll for +1 produce.
        if (PlayerMasteries.RollChance(world, player, PlayerMasteries.ComputeBonuses(db, player).LivestockYieldBonus, MasteryRollSalts.LivestockYield))
            amount++;

        inventory.Add(db, def.ProduceItem, amount);
        PlayerMasteries.GrantAction(db, player, MasteryIds.Husbandry, "collect");
        return new(true, "", animal.Id.Value, def.ProduceItem, amount);
    }

    /// <summary>Collects up to <paramref name="maxCount"/> stored produce for a worker <c>collect</c> job or auto-collector. Returns (item, count).</summary>
    public static (string Item, int Count) TakeStoredProduce(ContentDatabase db, Entity animal, int maxCount = int.MaxValue)
    {
        var s = GetState(animal);
        if (s.Wild || s.StoredProduce <= 0 || maxCount <= 0 || !db.Livestock.TryGetValue(s.Species, out var def))
            return ("", 0);
        var n = Math.Min(s.StoredProduce, maxCount);
        s.StoredProduce -= n;
        SetState(animal, s);
        return (def.ProduceItem, n);
    }

    // ------------------------------------------------------------ simulation tick

    /// <summary>
    /// Advances all livestock by <paramref name="steps"/> ticks:
    /// <list type="bullet">
    /// <item>Fed animals advance production up to <see cref="LivestockSpeciesDef.MaxStoredProduce"/>; unfed animals simply pause (never die or flee).</item>
    /// <item>Leashed wild animals follow their player.</item>
    /// <item>Auto-collectors collect stored produce into the nearest stockpile.</item>
    /// <item>Breeding runs ONLY when <paramref name="allowBreeding"/> is true (strictly disabled during offline/fast-forward simulation) and never exceeds pen capacity.</item>
    /// </list>
    /// </summary>
    public static void Tick(World world, ContentDatabase db, int steps = 1, bool allowBreeding = true)
    {
        if (steps <= 0) return;

        var animals = All(world).ToList();
        foreach (var e in animals)
        {
            var s = GetState(e);
            if (!db.Livestock.TryGetValue(s.Species, out var def)) continue;

            if (s.Wild)
            {
                // Leashed wild animal follows its player tile-by-tile.
                if (s.LeashedToPlayerId != 0 && world.TryGetEntity(new EntityId(s.LeashedToPlayerId), out var p))
                {
                    e.X = p.X;
                    e.Y = p.Y;
                }
                continue;
            }

            if (s.BreedCooldownTicks > 0)
                s.BreedCooldownTicks = Math.Max(0, s.BreedCooldownTicks - steps);

            // Never dies or flees: if FedTicksRemaining == 0, production simply stops.
            if (s.FedTicksRemaining > 0)
            {
                var fedSteps = Math.Min(steps, s.FedTicksRemaining);
                s.FedTicksRemaining -= fedSteps;

                if (s.StoredProduce < def.MaxStoredProduce)
                {
                    s.ProduceProgressTicks += fedSteps;
                    while (s.ProduceProgressTicks >= def.ProduceIntervalTicks && s.StoredProduce < def.MaxStoredProduce)
                    {
                        s.ProduceProgressTicks -= def.ProduceIntervalTicks;
                        var yield = 1 + (s.Rare ? def.RareProduceBonus : 0);
                        s.StoredProduce = Math.Min(def.MaxStoredProduce, s.StoredProduce + yield);
                    }
                    if (s.StoredProduce >= def.MaxStoredProduce)
                        s.ProduceProgressTicks = 0;
                }
            }

            SetState(e, s);
        }

        // Auto-collectors: periodically move stored produce to nearest stockpile.
        if (world.Clock.TickCount % AutoCollectorIntervalTicks == 0 || steps > 1)
            RunAutoCollectors(world, db, animals);

        // Breeding: online-only (never during offline sim / fast-forward), strictly capped by pen capacity.
        if (allowBreeding && steps == 1 && world.Clock.TickCount % 200 == 0)
            TryBreeding(world, db, animals);
    }

    private static void RunAutoCollectors(World world, ContentDatabase db, List<Entity> animals)
    {
        var collectors = world.Entities
            .Where(e => e.Kind == FarmObjects.EntityKind && e.Def == "auto_collector")
            .ToList();
        if (collectors.Count == 0) return;

        foreach (var animal in animals)
        {
            var s = GetState(animal);
            if (s.Wild || s.StoredProduce <= 0 || !db.Livestock.TryGetValue(s.Species, out var def)) continue;
            var hasCollector = collectors.Any(c => Math.Abs(c.X - animal.X) <= 6 && Math.Abs(c.Y - animal.Y) <= 6);
            if (!hasCollector) continue;

            var stored = Stockpiles.StoreNearest(world, db, animal.X, animal.Y, def.ProduceItem, s.StoredProduce);
            if (stored > 0)
                TakeStoredProduce(db, animal, stored);
        }
    }

    private static void TryBreeding(World world, ContentDatabase db, List<Entity> animals)
    {
        var byPenAndSpecies = animals
            .Select(e => (Entity: e, State: GetState(e)))
            .Where(x => !x.State.Wild && x.State.PenId != 0)
            .GroupBy(x => (x.State.PenId, x.State.Species));

        foreach (var group in byPenAndSpecies)
        {
            var penId = group.Key.PenId;
            var species = group.Key.Species;
            if (!world.TryGetEntity(new EntityId(penId), out var pen)) continue;
            if (!db.Livestock.TryGetValue(species, out var def)) continue;

            var cap = GetPenCapacity(world, db, pen);
            if (CountInPen(world, penId) >= cap) continue;

            var readyParents = group
                .Where(x => x.State.FedTicksRemaining > 0
                            && x.State.Happiness >= BreedMinHappiness
                            && x.State.BreedCooldownTicks == 0)
                .OrderBy(x => x.Entity.Id.Value)
                .Take(2)
                .ToList();

            if (readyParents.Count < 2) continue;

            var childRare = readyParents.Any(p => p.State.Rare);
            var child = SpawnDomesticated(world, db, species, pen, childRare);
            var childState = GetState(child);
            childState.BreedCooldownTicks = def.BreedCooldownTicks;
            SetState(child, childState);

            foreach (var parent in readyParents)
            {
                parent.State.BreedCooldownTicks = def.BreedCooldownTicks;
                SetState(parent.Entity, parent.State);
            }

            foreach (var player in world.Entities.Where(PlayerMasteries.IsPlayer))
                PlayerMasteries.GrantAction(db, player, MasteryIds.Husbandry, "breed");
        }
    }
}

/// <summary>TickLoop system adapter for livestock simulation (strictly disables breeding during offline/fast-forward steps).</summary>
public sealed class LivestockTickSystem(ContentDatabase db) : ISimSystem
{
    public SimPhase Phase => SimPhase.Stations;

    public void Update(World world, in TickContext ctx)
    {
        var allowBreeding = ctx.IsLive && ctx.Steps == 1;
        LivestockSystem.Tick(world, db, ctx.Steps, allowBreeding);
    }
}
