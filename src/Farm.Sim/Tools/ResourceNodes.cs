using System.Text.Json.Nodes;
using Farm.Sim.Content;
using Farm.Sim.Masteries;
using Farm.Sim.Stations;

namespace Farm.Sim.Tools;

public enum NodeError { None, NotANode, NotReady, WrongTool, TierTooLow, InventoryFull, CannotPlant, NoSapling }

/// <summary>Result of one hit. <see cref="Broke"/> is true when the node gave up its yield on this hit.</summary>
public readonly record struct NodeResult(NodeError Error, bool Broke = false, IReadOnlyList<ItemStack>? Yield = null)
{
    public bool Ok => Error == NodeError.None;
}

/// <summary>
/// Gatherable world nodes (ADR-006 "Resource nodes"): entities of kind <c>resource_node</c> with data
/// <c>{ hp, regen_at_tick? }</c>. A node is <i>ready</i> unless <c>regen_at_tick</c> is set in the future. Depleted rock nodes keep
/// <c>hp 0</c> and a fixed <c>regen_at_tick</c> and come back lazily once the clock reaches it (no RNG, nothing to simulate per tick,
/// and the timer is saved with the entity, so save/load cannot change the outcome). Trees are removed when chopped and only come
/// back when somebody plants a sapling, which grows for <c>grow_days</c> using the same timer.
/// </summary>
public static class ResourceNodes
{
    public const string EntityKind = "resource_node";
    public static readonly string[] QuarryFinds = ["ammonite_fossil", "trilobite_fossil", "fern_fossil", "amber_fossil", "ancient_compass"];
    public static readonly string[] ForestBotanicalFinds = ["sun_orchid", "moon_petal"];
    public static readonly string[] RareMuseumFinds = [.. QuarryFinds, .. ForestBotanicalFinds];

    public static bool IsNode(Entity e) => e.Kind == EntityKind && e.Def is not null;
    public static IEnumerable<Entity> All(World world) => world.Entities.Where(IsNode);

    public static int Hp(Entity e) => e.Data?["hp"]?.GetValue<int>() ?? 0;
    public static long? RegenAt(Entity e) => e.Data?["regen_at_tick"]?.GetValue<long>();

    /// <summary>True when the node can be hit now (not depleted and not still growing).</summary>
    public static bool IsReady(World world, Entity e) => RegenAt(e) is not { } at || world.Clock.TickCount >= at;

    public static Entity? Spawn(World world, ContentDatabase db, string defId, int x, int y)
    {
        if (!db.ResourceNodes.TryGetValue(defId, out var def) || !World.InBounds(x, y)) return null;
        var e = world.Spawn(EntityKind, defId, x, y);
        e.Data = new JsonObject { ["hp"] = def.Hp };
        return e;
    }

    public static Entity? At(World world, int x, int y) => All(world).FirstOrDefault(e => e.X == x && e.Y == y);

    /// <summary>One use of the player's axe/pickaxe on a node. Hits chip <c>power</c> hp; the breaking hit pays out atomically.</summary>
    public static NodeResult Hit(World world, ContentDatabase db, Entity player, Inventory inventory, Entity node)
    {
        if (!IsNode(node) || !db.ResourceNodes.TryGetValue(node.Def!, out var def)) return new(NodeError.NotANode);
        if (!IsReady(world, node)) return new(NodeError.NotReady);
        if (!db.Tools.TryGetValue(def.Tool, out var tool)) return new(NodeError.WrongTool);
        var have = PlayerTools.TierIndex(db, player, def.Tool);
        if (have < tool.Tiers.FindIndex(t => t.Id == def.MinTier)) return new(NodeError.TierTooLow);
        var bonuses = PlayerMasteries.ComputeBonuses(db, player);
        var power = tool.Tiers[have].Power + (def.Tool == "axe" ? bonuses.ChopPowerBonus : 0);

        // Normalise a node whose regen timer has elapsed (back to full hp, timer cleared).
        var hp = RegenAt(node) is not null ? def.Hp : Hp(node);
        if (hp - power > 0)
        {
            node.Data = new JsonObject { ["hp"] = hp - power };
            return new(NodeError.None);
        }

        // Breaking hit: every base yield must fit together before anything is granted or the node changes.
        var yield = BreakYield(world, db, node);
        if (!inventory.FitsAll(db, yield)) return new(NodeError.InventoryFull);

        // Deterministic mastery bonus roll (zero malus: only doubles when all doubled items fit together).
        var bonusChance = def.Tool switch
        {
            "axe" => bonuses.DoubleWoodChance,
            "pickaxe" => bonuses.DoubleOreChance,
            _ => 0,
        };
        var salt = def.Tool == "axe" ? MasteryRollSalts.DoubleWood : MasteryRollSalts.DoubleOre;
        if (bonusChance > 0 && PlayerMasteries.RollChance(world, player, bonusChance, salt))
        {
            var doubled = yield.Select(y => y with { N = y.N * 2 }).ToList();
            if (inventory.FitsAll(db, doubled))
                yield = doubled;
        }

        foreach (var y in yield) inventory.Add(db, y.Item, y.N);
        if (TryRollMuseumFind(world, db, node, out var bonusFind) && inventory.FitsAll(db, [new ItemStack(bonusFind, 1)]))
        {
            inventory.Add(db, bonusFind, 1);
            yield = [.. yield, new ItemStack(bonusFind, 1)];
        }
        Deplete(world, db, node);
        return new(NodeError.None, true, yield);
    }

    /// <summary>Deterministic rare museum find roll when breaking quarry/mine rock or forest trees.</summary>
    public static bool TryRollMuseumFind(World world, ContentDatabase db, Entity node, out string itemId)
    {
        itemId = "";
        if (!IsNode(node) || !db.ResourceNodes.TryGetValue(node.Def!, out var def))
            return false;

        string candidate;
        if (def.Tool == "pickaxe")
        {
            if (Hash(world.Clock.TickCount, node.X, node.Y, 31) % 100 >= 15)
                return false;
            candidate = QuarryFinds[(int)(Hash(world.Clock.TickCount, node.X, node.Y, 37) % (ulong)QuarryFinds.Length)];
        }
        else if (def.Tool == "axe")
        {
            if (Hash(world.Clock.TickCount, node.X, node.Y, 41) % 100 >= 10)
                return false;
            candidate = world.Clock.Season is Season.Spring or Season.Summer ? "sun_orchid" : "moon_petal";
        }
        else
        {
            return false;
        }

        if (!db.Items.ContainsKey(candidate))
            return false;
        itemId = candidate;
        return true;
    }

    /// <summary>Deterministic base yield roll for breaking <paramref name="node"/> at the current tick, without modifying world state.</summary>
    public static IReadOnlyList<ItemStack> BreakYield(World world, ContentDatabase db, Entity node)
    {
        if (!IsNode(node) || !db.ResourceNodes.TryGetValue(node.Def!, out var def)) return [];
        return Roll(def, world.Clock.TickCount, node.X, node.Y);
    }

    /// <summary>Applies node depletion: removes non-regenerating nodes or sets the deterministic regeneration timer.</summary>
    public static void Deplete(World world, ContentDatabase db, Entity node)
    {
        if (!IsNode(node) || !db.ResourceNodes.TryGetValue(node.Def!, out var def)) return;
        if (def.RegenDaysMax <= 0) world.RemoveEntity(node.Id); // trees: gone until replanted
        else
        {
            var span = def.RegenDaysMax - def.RegenDaysMin + 1;
            var days = def.RegenDaysMin + (int)(Hash(world.Clock.TickCount, node.X, node.Y, 7) % (ulong)span);
            node.Data = new JsonObject { ["hp"] = 0, ["regen_at_tick"] = world.Clock.TickCount + (long)days * WorldClock.TicksPerDay };
        }
    }

    /// <summary>
    /// Plants a sapling: spends 1 of the node def's replant item and spawns a growing node. Needs a free, untilled outdoor tile.
    /// Players and (later) hauling workers use the same call.
    /// </summary>
    public static NodeResult Plant(World world, ContentDatabase db, Inventory inventory, string defId, int x, int y)
    {
        if (!db.ResourceNodes.TryGetValue(defId, out var def) || def.ReplantItem is null) return new(NodeError.CannotPlant);
        if (!World.InBounds(x, y)) return new(NodeError.CannotPlant);
        if (inventory.Count(def.ReplantItem) < 1) return new(NodeError.NoSapling);
        var tile = world.GetTile(x, y);
        if (tile.Indoor || tile.Cave || !db.IsBuildable(tile.Kind) || tile.Tilled || world.TryGetCrop(x, y, out _) || At(world, x, y) is not null || Farming.FarmObjects.Blocks(world, x, y, 1, 1) || Logistics.Rails.Blocks(world, x, y, 1, 1)) return new(NodeError.CannotPlant);
        inventory.Remove(def.ReplantItem, 1);
        var e = Spawn(world, db, defId, x, y)!;
        if (def.GrowDays > 0) e.Data!["regen_at_tick"] = world.Clock.TickCount + (long)def.GrowDays * WorldClock.TicksPerDay;
        return new(NodeError.None);
    }

    private static List<ItemStack> Roll(ResourceNodeDef def, long tick, int x, int y) =>
        def.Yields.Select((y0, i) => new ItemStack(y0.Item, y0.Min + (int)(Hash(tick, x, y, (ulong)i) % (ulong)(y0.Max - y0.Min + 1)))).ToList();

    // Deterministic roll (no RNG state to persist): a hash of when and where it happened.
    private static ulong Hash(long tick, int x, int y, ulong salt)
    {
        var h = unchecked((ulong)tick * 0x9E3779B97F4A7C15UL ^ (ulong)x * 0xC2B2AE3D27D4EB4FUL ^ (ulong)y * 0x165667B19E3779F9UL ^ salt * 0xD6E8FEB86659FD93UL);
        h ^= h >> 29; h *= 0xBF58476D1CE4E5B9UL; h ^= h >> 32;
        return h;
    }
}
