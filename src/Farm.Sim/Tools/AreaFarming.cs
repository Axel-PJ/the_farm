using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Stations;

namespace Farm.Sim.Tools;

public enum AreaError { None, UnknownTool, NoTiles, TooManyTiles, DuplicateTile, BadShape, OutOfBounds, OutOfRange, MissingSeeds, TileRejected }

/// <summary>Outcome of an area command. <see cref="Applied"/> is 0 on any failure (all-or-nothing); <see cref="TileError"/>/<see cref="BadIndex"/> say which tile refused.</summary>
public readonly record struct AreaResult(AreaError Error, int Applied = 0, FarmError TileError = FarmError.None, int BadIndex = -1)
{
    public bool Ok => Error == AreaError.None;
    public override string ToString() => Error == AreaError.TileRejected ? $"TileRejected:{TileError}@{BadIndex}" : Error.ToString();
}

/// <summary>Area shapes from <c>tools.json</c>: the bounding box a tile list must fit inside.</summary>
public static class AreaShapes
{
    /// <summary>Hard cap on tiles per command, regardless of content, so a hostile list is rejected before any work.</summary>
    public const int AbsoluteMaxTiles = 25;

    public static int MaxTiles(string shape) => shape switch { "line3" => 3, "square3" => 9, "square5" => 25, _ => 1 };

    /// <summary>
    /// True when the tiles fit the shape's footprint. Any subset is allowed (a tap is always one tile), so charging a
    /// bigger tool never removes precision: line3 fits a 3x1 or 1x3 box, square3 a 3x3 box, square5 a 5x5 box.
    /// </summary>
    public static bool Fits(string shape, IReadOnlyList<(int X, int Y)> tiles)
    {
        if (tiles.Count == 0) return false;
        int w = tiles.Max(t => t.X) - tiles.Min(t => t.X) + 1, h = tiles.Max(t => t.Y) - tiles.Min(t => t.Y) + 1;
        return shape switch
        {
            "line3" => (w == 1 && h <= 3) || (h == 1 && w <= 3),
            "square3" => w <= 3 && h <= 3,
            "square5" => w <= 5 && h <= 5,
            _ => w == 1 && h == 1,
        };
    }
}

/// <summary>
/// Atomic multi-tile farming (ADR-006 "Tools"): the client sends the final tile list, the server checks the tool tier's
/// max area, range and every tile, and applies all tiles or none. Seeds are spent only after every tile succeeded.
/// </summary>
public static class AreaFarming
{
    public const string Hoe = "hoe";
    public const string WateringCan = "watering_can";

    public static AreaResult Till(World world, FarmingSystem farming, ContentDatabase db, Entity player, IReadOnlyList<(int X, int Y)> tiles, int range) =>
        Run(world, db, player, Hoe, tiles, range, (w, x, y) => farming.Till(w, x, y), null);

    public static AreaResult Water(World world, FarmingSystem farming, ContentDatabase db, Entity player, IReadOnlyList<(int X, int Y)> tiles, int range) =>
        Run(world, db, player, WateringCan, tiles, range, (w, x, y) => farming.Water(w, x, y), null);

    /// <summary>Plants one seed per tile (hoe area). The seeds are removed from <paramref name="inventory"/> only if every tile took.</summary>
    public static AreaResult Plant(World world, FarmingSystem farming, ContentDatabase db, Entity player, Inventory inventory, string cropId,
        IReadOnlyList<(int X, int Y)> tiles, int range)
    {
        if (!db.Crops.TryGetValue(cropId, out var crop) || crop.Seed is null) return new(AreaError.UnknownTool);
        if (inventory.Count(crop.Seed) < tiles.Count) return new(AreaError.MissingSeeds);
        return Run(world, db, player, Hoe, tiles, range, (w, x, y) => farming.Plant(w, x, y, cropId), () => inventory.Remove(crop.Seed, tiles.Count));
    }

    private static AreaResult Run(World world, ContentDatabase db, Entity player, string toolId, IReadOnlyList<(int X, int Y)> tiles, int range,
        Func<World, int, int, FarmResult> op, Action? commit)
    {
        if (PlayerTools.Tier(db, player, toolId) is not { } tier) return new(AreaError.UnknownTool);
        if (tiles.Count == 0) return new(AreaError.NoTiles);
        if (tiles.Count > AreaShapes.AbsoluteMaxTiles || tiles.Count > AreaShapes.MaxTiles(tier.Shape)) return new(AreaError.TooManyTiles);
        if (tiles.Distinct().Count() != tiles.Count) return new(AreaError.DuplicateTile);
        foreach (var (x, y) in tiles)
        {
            if (!World.InBounds(x, y)) return new(AreaError.OutOfBounds);
            if (Math.Max(Math.Abs(x - player.X), Math.Abs(y - player.Y)) > range) return new(AreaError.OutOfRange);
        }
        if (!AreaShapes.Fits(tier.Shape, tiles)) return new(AreaError.BadShape);

        // Apply tile by tile, remembering the prior state; the first refusal rolls everything back.
        var undo = new List<(int X, int Y, Tile Tile, CropState? Crop)>(tiles.Count);
        foreach (var (x, y) in tiles)
            undo.Add((x, y, world.GetTile(x, y), world.TryGetCrop(x, y, out var c) ? c : null));
        for (var i = 0; i < tiles.Count; i++)
        {
            var r = op(world, tiles[i].X, tiles[i].Y);
            if (r.Ok) continue;
            foreach (var (x, y, tile, crop) in undo)
            {
                world.SetTile(x, y, tile);
                if (crop is { } cs) world.SetCrop(x, y, cs); else world.RemoveCrop(x, y);
            }
            return new(AreaError.TileRejected, 0, r.Error, i);
        }
        commit?.Invoke();
        return new(AreaError.None, tiles.Count);
    }
}
