using Farm.Sim.Content;
using Farm.Sim.Tools;

namespace Farm.Sim.WorldGen;

/// <summary>
/// Seeds the starter Meadow's perimeter with resource nodes (M2 content spec §2): trees on the west/east/south rim and
/// rock nodes on the rocky north rim, iron outcrops outermost. Positions are a pure function of the meadow centre, so a new
/// world is identical every time. Kept on the outer ring (<see cref="TreeRing"/> / <see cref="NorthRim"/>) so interior plots
/// and landmarks near the centre are untouched.
/// </summary>
public static class ResourceNodeSeeder
{
    public const int MeadowCenter = WorldConstants.WorldSizeTiles / 2;
    /// <summary>Chebyshev distance from the centre of the tree ring (west, east and south sides).</summary>
    public const int TreeRing = 22;
    /// <summary>Distance north of the centre of the rocky rim's inner edge.</summary>
    public const int NorthRim = 22;

    /// <summary>Spawns the nodes once. Does nothing if the world already has resource nodes (re-entrant for loads).</summary>
    public static int Seed(World world, ContentDatabase db, int centerX = MeadowCenter, int centerY = MeadowCenter)
    {
        if (ResourceNodes.All(world).Any()) return 0;
        var n = 0;
        bool Place(string def, int x, int y) { var ok = db.ResourceNodes.ContainsKey(def) && World.InBounds(x, y) && ResourceNodes.At(world, x, y) is null && ResourceNodes.Spawn(world, db, def, x, y) is not null; if (ok) n++; return ok; }

        // Trees: every 3rd tile on the three non-rocky sides, with a small deterministic stagger.
        for (var i = -TreeRing; i <= TreeRing; i += 3)
        {
            var wob = (i * 7 % 3 + 3) % 3 - 1;
            Place("tree", centerX - TreeRing + wob, centerY + i);   // west
            Place("tree", centerX + TreeRing - wob, centerY + i);   // east
            if (i is > -TreeRing and < TreeRing) Place("tree", centerX + i, centerY + TreeRing + wob); // south
        }
        // Rocky north rim: stone boulders on the inner edge, copper veins behind them, iron outcrops on the outer edge.
        for (var i = -15; i <= 15; i += 4) Place("stone", centerX + i, centerY - NorthRim);
        for (var i = -12; i <= 12; i += 8) Place("copper_ore", centerX + i, centerY - NorthRim - 2);
        for (var i = -8; i <= 8; i += 8) Place("iron_ore", centerX + i, centerY - NorthRim - 4);
        return n;
    }
}
