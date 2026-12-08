using Farm.Sim.Content;
using Farm.Sim.Stations;

namespace Farm.Sim.Tools;

public enum BombError { None, OutOfBounds, NotInCave, NoBomb, NothingToBreak, InventoryFull }

public readonly record struct BombResult(
    BombError Error,
    int NodesBroken = 0,
    int WallsBroken = 0,
    IReadOnlyList<ItemStack>? Yield = null,
    IReadOnlyList<IReadOnlyList<ItemStack>>? VeinYields = null)
{
    public bool Ok => Error == BombError.None;
}

/// <summary>
/// Mining bombs (M3a mining mastery): breaks pickaxe veins (within the player's pickaxe tier) and cave walls in a 3x3
/// cave area in one atomic use. Never harms entities or placed objects.
/// </summary>
public static class MiningBombs
{
    public const string BombItem = "mining_bomb";

    public static BombResult Use(World world, ContentDatabase db, Entity player, Inventory inventory, int x, int y)
    {
        if (!World.InBounds(x, y)) return new(BombError.OutOfBounds);
        if (!world.GetTile(x, y).Cave) return new(BombError.NotInCave);
        if (inventory.Count(BombItem) < 1) return new(BombError.NoBomb);

        var pickaxeTier = PlayerTools.TierIndex(db, player, "pickaxe");
        db.Tools.TryGetValue("pickaxe", out var pickaxeDef);

        var nodes = new List<Entity>();
        var walls = new List<(int X, int Y)>();
        var rawYields = new List<ItemStack>();
        var veinYields = new List<IReadOnlyList<ItemStack>>();

        for (var dy = -1; dy <= 1; dy++)
        {
            for (var dx = -1; dx <= 1; dx++)
            {
                var tx = x + dx;
                var ty = y + dy;
                if (!World.InBounds(tx, ty)) continue;
                var tile = world.GetTile(tx, ty);
                if (!tile.Cave) continue;

                var node = ResourceNodes.At(world, tx, ty);
                if (node is not null
                    && ResourceNodes.IsReady(world, node)
                    && db.ResourceNodes.TryGetValue(node.Def!, out var nodeDef)
                    && nodeDef.Tool == "pickaxe"
                    && pickaxeDef is not null
                    && pickaxeTier >= pickaxeDef.Tiers.FindIndex(t => t.Id == nodeDef.MinTier))
                {
                    nodes.Add(node);
                    var ny = ResourceNodes.BreakYield(world, db, node);
                    veinYields.Add(ny);
                    rawYields.AddRange(ny);
                }

                if (tile.Kind == TerrainKinds.Wall)
                    walls.Add((tx, ty));
            }
        }

        if (nodes.Count == 0 && walls.Count == 0)
            return new(BombError.NothingToBreak);

        // Atomic inventory check: remove the bomb first (freeing a slot if it was the last bomb), then add all yields.
        var copy = new Inventory(inventory.MaxSlots) { Stacks = inventory.Stacks.ToList() };
        if (!copy.Remove(BombItem, 1)) return new(BombError.NoBomb);
        foreach (var stack in rawYields)
        {
            if (copy.Add(db, stack.Item, stack.N) != stack.N)
                return new(BombError.InventoryFull);
        }

        inventory.Remove(BombItem, 1);
        foreach (var stack in rawYields)
            inventory.Add(db, stack.Item, stack.N);

        foreach (var node in nodes)
            ResourceNodes.Deplete(world, db, node);

        foreach (var (wx, wy) in walls)
        {
            var t = world.GetTile(wx, wy);
            world.SetTile(wx, wy, new Tile(TerrainKinds.Rock, t.Flags));
        }

        var grouped = rawYields
            .GroupBy(s => s.Item, StringComparer.Ordinal)
            .Select(g => new ItemStack(g.Key, g.Sum(s => s.N)))
            .ToList();

        return new(BombError.None, nodes.Count, walls.Count, grouped, veinYields);
    }
}
