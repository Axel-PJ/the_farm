namespace Farm.Sim.WorldGen;

/// <summary>Coarse region of Île 1 (ADR-008 §2). Checked in order: Port, Forest, Mountains, then Village.</summary>
public enum IslandRegion { Village, Forest, Mountains, Port }

/// <summary>The seed-driven placements of Île 1: mine entrance, river and fords, pond and dock.</summary>
public sealed record IslandLayout(int MineX, int EntranceOffset, int RiverX1, int RiverY, int RiverX2,
    int FordY1, int FordY2, int PondRadius, int PondY, int DockX);

/// <summary>
/// Deterministic generator for the 256×256 Île 1 map (M3a, ADR-008 §2). Every value comes from <see cref="SeedHash"/>;
/// no stateful RNG. Rectangles are inclusive. Each paint step overwrites the previous one.
/// </summary>
public static class IslandGenerator
{
    public const int MineY = 20, MineWidth = 48, MineHeight = 36, PondX = 26;

    private const int MineEntranceRow = MineHeight - 1;
    private const int MineLastColumn = MineWidth - 1;
    private const int MaxTile = WorldConstants.WorldSizeTiles - 1;

    /// <summary>Region of a tile, by the spec's order: Port (y ≥ 190), Forest (x &lt; 80), Mountains (y &lt; 80), else Village.</summary>
    public static IslandRegion RegionAt(int x, int y)
    {
        if (y >= 190) return IslandRegion.Port;
        if (x < 80) return IslandRegion.Forest;
        if (y < 80) return IslandRegion.Mountains;
        return IslandRegion.Village;
    }

    /// <summary>The placements for <paramref name="seed"/>. A pure function of the seed.</summary>
    public static IslandLayout Layout(ulong seed) => new(
        MineX: R(seed, 10, 0, 140, 180),
        EntranceOffset: R(seed, 11, 0, 4, 42),
        RiverX1: R(seed, 20, 0, 86, 92),
        RiverY: R(seed, 21, 0, 72, 78),
        RiverX2: R(seed, 22, 0, 40, 57),
        FordY1: R(seed, 23, 0, 40, 60),
        FordY2: R(seed, 24, 0, 120, 137),
        PondRadius: R(seed, 30, 0, 6, 9),
        PondY: R(seed, 31, 0, 100, 141),
        DockX: R(seed, 40, 0, 110, 147));

    /// <summary>Deterministic tile on the Port dock for <c>npc_fisher</c>, shared by server and client.</summary>
    public static (int X, int Y) FisherSpot(ulong seed) => (Layout(seed).DockX + 1, 240);

    /// <summary>Deterministic tile on the Port dock for <c>npc_spinning_seal</c>, shared by server and client.</summary>
    public static (int X, int Y) SpinningSealSpot(ulong seed) => (Layout(seed).DockX + 2, 248);

    /// <summary>Deterministic Port spot for region-based NPCs (<c>npc_fisher</c>, <c>npc_spinning_seal</c>).</summary>
    public static (int X, int Y)? PortNpcSpot(ulong seed, string npcId) => npcId switch
    {
        "npc_fisher" => FisherSpot(seed),
        "npc_spinning_seal" => SpinningSealSpot(seed),
        _ => null,
    };

    /// <summary>Paints the island into a fresh world (all grass). Grass is left as it is, so nothing is written for it.</summary>
    public static void Generate(World world, ulong seed)
    {
        var layout = Layout(seed);
        PaintSea(world, seed);
        PaintMine(world, seed, layout);
        PaintRiver(world, layout);
        Paint(world, layout.RiverX1, layout.RiverX1 + 2, 14, 16, TerrainKinds.Waterfall);
        Paint(world, layout.RiverX1, layout.RiverX1 + 2, layout.FordY1, layout.FordY1 + 2, TerrainKinds.Rock);
        Paint(world, layout.RiverX2, layout.RiverX2 + 2, layout.FordY2, layout.FordY2 + 2, TerrainKinds.Rock);
        PaintPond(world, layout);
        Paint(world, layout.DockX, layout.DockX + 3, 236, 251, TerrainKinds.Dock);
    }

    // ---- steps ----

    /// <summary>Sea on the four edges (width 8–12 each, varying along the coast), then the mountain rock.</summary>
    private static void PaintSea(World world, ulong seed)
    {
        for (var y = 0; y <= MaxTile; y++)
        for (var x = 0; x <= MaxTile; x++)
        {
            if (y < Band(seed, 1, x / 8) || MaxTile - y < Band(seed, 2, x / 8)
                || x < Band(seed, 3, y / 8) || MaxTile - x < Band(seed, 4, y / 8))
                world.SetTile(x, y, new Tile(TerrainKinds.Water, 0));
            else if (RegionAt(x, y) == IslandRegion.Mountains)
                world.SetTile(x, y, new Tile(TerrainKinds.Rock, 0));
        }
    }

    /// <summary>The mine: a 48×36 cave block with a wall border, a pillar grid and a rock entrance on its south side.</summary>
    private static void PaintMine(World world, ulong seed, IslandLayout layout)
    {
        for (var ly = 0; ly < MineHeight; ly++)
        for (var lx = 0; lx < MineWidth; lx++)
        {
            ushort kind;
            if (lx == 0 || lx == MineLastColumn || ly == 0 || ly == MineEntranceRow) kind = TerrainKinds.Wall;
            else if (lx % 6 is 3 or 4 && ly % 6 is 3 or 4
                     && R(seed, 12, (ulong)((ly / 6) * 8 + lx / 6), 0, 10) < 7) kind = TerrainKinds.Wall;
            else kind = TerrainKinds.Rock;
            world.SetTile(layout.MineX + lx, MineY + ly, new Tile(kind, Tile.CaveFlag));
        }
        for (var i = 0; i < 3; i++)
            world.SetTile(layout.MineX + layout.EntranceOffset + i, MineY + MineEntranceRow, new Tile(TerrainKinds.Rock, Tile.CaveFlag));
    }

    /// <summary>The river: a north-south reach, then a bend west, then a long run south to the sea.</summary>
    private static void PaintRiver(World world, IslandLayout layout)
    {
        Paint(world, layout.RiverX1, layout.RiverX1 + 2, 17, layout.RiverY + 2, TerrainKinds.River);
        Paint(world, layout.RiverX2, layout.RiverX1 + 2, layout.RiverY, layout.RiverY + 2, TerrainKinds.River);
        Paint(world, layout.RiverX2, layout.RiverX2 + 2, layout.RiverY, MaxTile, TerrainKinds.River);
    }

    /// <summary>The pond: every tile inside the circle around (<see cref="PondX"/>, PondY).</summary>
    private static void PaintPond(World world, IslandLayout layout)
    {
        var r = layout.PondRadius;
        for (var y = layout.PondY - r; y <= layout.PondY + r; y++)
        for (var x = PondX - r; x <= PondX + r; x++)
        {
            if (!World.InBounds(x, y)) continue;
            var dx = x - PondX;
            var dy = y - layout.PondY;
            if (dx * dx + dy * dy <= r * r) world.SetTile(x, y, new Tile(TerrainKinds.Water, 0));
        }
    }

    // ---- helpers ----

    /// <summary>Inclusive rectangle paint with a plain tile of <paramref name="kind"/>.</summary>
    private static void Paint(World world, int x1, int x2, int y1, int y2, ushort kind)
    {
        for (var y = y1; y <= y2; y++)
        for (var x = x1; x <= x2; x++)
            world.SetTile(x, y, new Tile(kind, 0));
    }

    private static int Band(ulong seed, ulong salt, int index) => R(seed, salt, (ulong)index, 8, 13);

    private static int R(ulong seed, ulong salt, ulong index, int min, int max) => SeedHash.Range(seed, salt, index, min, max);
}
