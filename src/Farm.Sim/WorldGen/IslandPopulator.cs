using Farm.Sim.Content;
using Farm.Sim.Tools;

namespace Farm.Sim.WorldGen;

/// <summary>
/// Places the resource nodes of Île 1's regions (M3a §1): trees in the forest, stone in the quarry and ore in the mine.
/// Complements the starter ring from <see cref="ResourceNodeSeeder"/>, which is left unchanged. Every decision is a
/// <see cref="SeedHash"/> draw keyed on a grid cell, so the same seed always gives the same nodes. Coal and fossils are not
/// placed: their content does not exist yet.
/// </summary>
public static class IslandPopulator
{
    /// <summary>Spawns the Île 1 nodes and wild livestock into <paramref name="world"/> and returns how many were created.</summary>
    public static int Populate(World world, ContentDatabase db, ulong seed)
    {
        var nodes = PopulateForest(world, db, seed) + PopulateQuarry(world, db, seed) + PopulateMine(world, db, seed);
        PopulateWildLivestock(world, db, seed);
        return nodes;
    }

    /// <summary>Spawns initial wild chickens &amp; rabbits in Forest and wild goats in Mountains (M3b, ADR-009).</summary>
    public static int PopulateWildLivestock(World world, ContentDatabase db, ulong seed)
    {
        var spawned = 0;
        if (db.Livestock.ContainsKey("chicken"))
        {
            for (var i = 0; i < 3; i++)
            {
                var x = 24 + R(seed, 90, (ulong)i, 0, 40);
                var y = 60 + R(seed, 91, (ulong)i, 0, 80);
                if (IsKind(world, x, y, TerrainKinds.Grass))
                {
                    Farm.Sim.Livestock.LivestockSystem.SpawnWild(world, db, "chicken", x, y);
                    spawned++;
                }
            }
        }
        if (db.Livestock.ContainsKey("rabbit"))
        {
            for (var i = 0; i < 3; i++)
            {
                var x = 24 + R(seed, 92, (ulong)i, 0, 40);
                var y = 80 + R(seed, 93, (ulong)i, 0, 80);
                if (IsKind(world, x, y, TerrainKinds.Grass))
                {
                    Farm.Sim.Livestock.LivestockSystem.SpawnWild(world, db, "rabbit", x, y);
                    spawned++;
                }
            }
        }
        if (db.Livestock.ContainsKey("goat"))
        {
            for (var i = 0; i < 2; i++)
            {
                var x = 110 + R(seed, 94, (ulong)i, 0, 90);
                var y = 62 + R(seed, 95, (ulong)i, 0, 8);
                if (IsSurfaceRock(world, x, y))
                {
                    Farm.Sim.Livestock.LivestockSystem.SpawnWild(world, db, "goat", x, y);
                    spawned++;
                }
            }
        }
        return spawned;
    }

    /// <summary>Forest: one draw per 8-tile grid cell; a hit places a tree a little off the cell, on grass only.</summary>
    private static int PopulateForest(World world, ContentDatabase db, ulong seed)
    {
        var n = 0;
        for (var x = 16; x <= 76; x += 8)
        for (var y = 20; y <= 180; y += 8)
        {
            var i = Cell(x, y);
            if (R(seed, 50, i, 0, 10) >= 6) continue;
            var px = x + R(seed, 51, i, 0, 4);
            var py = y + R(seed, 52, i, 0, 4);
            if (IsKind(world, px, py, TerrainKinds.Grass) && Place(world, db, "tree", px, py)) n++;
        }
        return n;
    }

    /// <summary>Quarry: stone on rock that is not cave floor.</summary>
    private static int PopulateQuarry(World world, ContentDatabase db, ulong seed)
    {
        var n = 0;
        for (var x = 100; x <= 230; x += 10)
        for (var y = 60; y <= 70; y += 5)
        {
            if (R(seed, 60, Cell(x, y), 0, 10) >= 5) continue;
            if (IsSurfaceRock(world, x, y) && Place(world, db, "stone", x, y)) n++;
        }
        return n;
    }

    /// <summary>
    /// Mine: a 8×6 grid of ore inside the cave block. The grid is offset from the mine origin, so every cell is cave rock
    /// (the pillars sit on other rows and columns). The draw is keyed on the cell's absolute tile position.
    /// </summary>
    private static int PopulateMine(World world, ContentDatabase db, ulong seed)
    {
        var layout = IslandGenerator.Layout(seed);
        var n = 0;
        for (var lx = 1; lx <= 43; lx += 6)
        for (var ly = 1; ly <= 31; ly += 6)
        {
            var x = layout.MineX + lx;
            var y = IslandGenerator.MineY + ly;
            var r = R(seed, 70, Cell(x, y), 0, 10);
            var def = r switch { <= 3 => "copper_ore", <= 5 => "iron_ore", _ => "stone" };
            if (Place(world, db, def, x, y)) n++;
        }
        return n;
    }

    /// <summary>Spawns <paramref name="def"/> at (x, y) only if the content defines it and the tile has no node yet.</summary>
    private static bool Place(World world, ContentDatabase db, string def, int x, int y) =>
        db.ResourceNodes.ContainsKey(def)
        && ResourceNodes.At(world, x, y) is null
        && ResourceNodes.Spawn(world, db, def, x, y) is not null;

    private static bool IsKind(World world, int x, int y, ushort kind) =>
        World.InBounds(x, y) && world.GetTile(x, y).Kind == kind;

    private static bool IsSurfaceRock(World world, int x, int y) =>
        World.InBounds(x, y) && world.GetTile(x, y) is { Kind: TerrainKinds.Rock, Cave: false };

    /// <summary>Draw index of a grid cell, as in the spec: <c>x * 256 + y</c>.</summary>
    private static ulong Cell(int x, int y) => (ulong)(x * WorldConstants.WorldSizeTiles + y);

    private static int R(ulong seed, ulong salt, ulong index, int min, int max) => SeedHash.Range(seed, salt, index, min, max);
}
