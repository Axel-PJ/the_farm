using Farm.Sim.Content;
using Farm.Sim.Logistics;
using Farm.Sim.Stations;
using Farm.Sim.Tools;

namespace Farm.Sim.Farming;

public enum FarmObjectError
{
    None,
    Unknown,
    OutOfBounds,
    BadTerrain,
    Occupied,
    MissingMaterials,
    InventoryFull,
    NotEmpty,
    NotAFarmObject,
    NoTree,
    NoVein,
}

public readonly record struct FarmObjectResult(FarmObjectError Error, Entity? Entity = null)
{
    public bool Ok => Error == FarmObjectError.None;
}

/// <summary>
/// Placeable farm objects (sprinklers, decor, and beehives). Sprinklers and decor are <see cref="EntityKind"/> entities;
/// beehives are placed as <see cref="Workstations.EntityKind"/> stations so their output buffer works with existing station/logistics code.
/// </summary>
public static class FarmObjects
{
    public const string EntityKind = "farm_object";
    public const int DrillOrePerMorning = 2;

    public static bool IsFarmObject(Entity e) => e.Kind == EntityKind && e.Def is not null;

    /// <summary>Ore item produced by a slow drill at (x, y), or null when there is no pickaxe ore vein on the tile.</summary>
    public static string? DrillOutput(World world, ContentDatabase db, int x, int y)
    {
        var node = ResourceNodes.At(world, x, y);
        if (node is null || !db.ResourceNodes.TryGetValue(node.Def!, out var def)) return null;
        if (def.Tool != "pickaxe" || def.Yields.Count == 0) return null;
        var item = def.Yields[0].Item;
        if (!db.Items.TryGetValue(item, out var itemDef) || !itemDef.Tags.Contains("ore")) return null;
        return item;
    }

    public static bool Blocks(World world, int x, int y, int w, int h) =>
        world.Entities.Any(e => e.Kind == EntityKind && e.X >= x && e.X < x + w && e.Y >= y && e.Y < y + h);

    public static IReadOnlyList<(int X, int Y)> WateredTiles(FarmObjectDef def, int x, int y)
    {
        if (def.Pattern == "cross4")
        {
            var result = new List<(int X, int Y)>(4);
            AddInBounds(result, x, y - 1);
            AddInBounds(result, x - 1, y);
            AddInBounds(result, x + 1, y);
            AddInBounds(result, x, y + 1);
            return result;
        }
        if (def.Pattern == "ring8")
        {
            var result = new List<(int X, int Y)>(8);
            for (var dy = -1; dy <= 1; dy++)
                for (var dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    AddInBounds(result, x + dx, y + dy);
                }
            return result;
        }
        return [];
    }

    private static void AddInBounds(List<(int X, int Y)> list, int x, int y)
    {
        if (World.InBounds(x, y)) list.Add((x, y));
    }

    public static bool HasAdjacentTree(World world, int x, int y)
    {
        ReadOnlySpan<(int Dx, int Dy)> dirs = [(0, -1), (1, 0), (0, 1), (-1, 0)];
        foreach (var (dx, dy) in dirs)
        {
            var nx = x + dx;
            var ny = y + dy;
            if (!World.InBounds(nx, ny)) continue;
            var node = ResourceNodes.At(world, nx, ny);
            if (node is not null && node.Def == "tree" && ResourceNodes.IsReady(world, node))
                return true;
        }
        return false;
    }

    public static FarmObjectResult Place(World world, ContentDatabase db, Inventory inventory, string defId, int x, int y)
    {
        if (!db.FarmObjects.TryGetValue(defId, out var def)) return new(FarmObjectError.Unknown);
        if (def.Kind is "rail" or "rail_stop" or "minecart") return new(FarmObjectError.Unknown);
        if (!World.InBounds(x, y)) return new(FarmObjectError.OutOfBounds);

        if (def.Kind == "drill")
        {
            var tile = world.GetTile(x, y);
            if (!tile.Cave || !db.IsWalkable(tile.Kind)) return new(FarmObjectError.BadTerrain);
            if (IsDrillTileOccupied(world, db, x, y)) return new(FarmObjectError.Occupied);
            if (DrillOutput(world, db, x, y) is null) return new(FarmObjectError.NoVein);
            if (!inventory.Has(def.Materials)) return new(FarmObjectError.MissingMaterials);

            var drill = Workstations.Place(world, db, defId, x, y);
            if (drill is null) return new(FarmObjectError.Occupied);
            foreach (var m in def.Materials)
                inventory.Remove(m.Item, m.N);
            return new(FarmObjectError.None, drill);
        }

        if (def.Kind == "bridge")
        {
            var tile = world.GetTile(x, y);
            if (tile.Kind != TerrainKinds.River) return new(FarmObjectError.BadTerrain);
            if (!inventory.Has(def.Materials)) return new(FarmObjectError.MissingMaterials);

            world.SetTile(x, y, new Tile(TerrainKinds.Bridge, tile.Flags));
            foreach (var m in def.Materials)
                inventory.Remove(m.Item, m.N);
            return new(FarmObjectError.None);
        }

        if (world.GetTile(x, y).Cave || !db.CanBuildOn(world, x, y, 1, 1)) return new(FarmObjectError.BadTerrain);
        if (IsTileOccupied(world, db, x, y)) return new(FarmObjectError.Occupied);
        if (def.Kind == "tapper" && !HasAdjacentTree(world, x, y)) return new(FarmObjectError.NoTree);
        if (!inventory.Has(def.Materials)) return new(FarmObjectError.MissingMaterials);

        Entity? entity;
        if (def.Kind is "hive" or "tapper" or "fish_pond")
        {
            entity = Workstations.Place(world, db, defId, x, y);
            if (entity is null) return new(FarmObjectError.Occupied);
        }
        else
        {
            entity = world.Spawn(EntityKind, defId, x, y);
        }

        foreach (var m in def.Materials)
            inventory.Remove(m.Item, m.N);

        return new(FarmObjectError.None, entity);
    }

    private static bool IsTileOccupied(World world, ContentDatabase db, int x, int y)
    {
        if (world.TryGetCrop(x, y, out _)) return true;
        if (Blocks(world, x, y, 1, 1)) return true;
        if (Workstations.All(world).Any(st => Workstations.Covers(db, st, x, y))) return true;
        if (Stockpiles.All(world).Any(s =>
            {
                var st = Stockpiles.GetState(s);
                return Stockpiles.Overlaps(x, y, 1, 1, s.X, s.Y, st.W, st.H);
            })) return true;
        if (Habitats.All(world).Any(h =>
            {
                var hd = db.Habitats[h.Def!];
                return Stockpiles.Overlaps(x, y, 1, 1, h.X, h.Y, hd.Size[0], hd.Size[1]);
            })) return true;
        if (Construction.Construction.BlocksFootprint(world, x, y, 1, 1)) return true;
        if (Landmarks.Blocks(world, x, y, 1, 1)) return true;
        if (ResourceNodes.At(world, x, y) is not null) return true;
        if (world.Entities.Any(e => e.X == x && e.Y == y && e.Kind is "rail" or "rail_stop" or "minecart")) return true;
        return false;
    }

    private static bool IsDrillTileOccupied(World world, ContentDatabase db, int x, int y)
    {
        if (Blocks(world, x, y, 1, 1)) return true;
        if (Workstations.All(world).Any(st => Workstations.Covers(db, st, x, y))) return true;
        if (Stockpiles.All(world).Any(s =>
            {
                var st = Stockpiles.GetState(s);
                return Stockpiles.Overlaps(x, y, 1, 1, s.X, s.Y, st.W, st.H);
            })) return true;
        if (Habitats.All(world).Any(h =>
            {
                var hd = db.Habitats[h.Def!];
                return Stockpiles.Overlaps(x, y, 1, 1, h.X, h.Y, hd.Size[0], hd.Size[1]);
            })) return true;
        if (world.Entities.Any(e => e.X == x && e.Y == y && e.Kind is "light" or "rail" or "rail_stop" or "minecart")) return true;
        return false;
    }

    public static FarmObjectResult Remove(World world, ContentDatabase db, Inventory inventory, Entity entity)
    {
        FarmObjectDef? def = null;
        if (IsFarmObject(entity) && db.FarmObjects.TryGetValue(entity.Def!, out var d))
            def = d;
        else if (entity.Kind == Workstations.EntityKind && entity.Def is not null
                 && db.FarmObjects.TryGetValue(entity.Def, out var d2) && d2.Kind is "hive" or "tapper" or "drill" or "fish_pond")
            def = d2;

        if (def is null) return new(FarmObjectError.NotAFarmObject);

        if (def.Kind is "hive" or "tapper" or "drill" or "fish_pond")
        {
            var st = Workstations.GetState(entity);
            if (st.Output.Total > 0) return new(FarmObjectError.NotEmpty);
        }

        var copy = new Inventory(inventory.MaxSlots) { Stacks = inventory.Stacks.ToList() };
        foreach (var m in def.Materials)
        {
            if (copy.Add(db, m.Item, m.N) != m.N)
                return new(FarmObjectError.InventoryFull);
        }

        foreach (var m in def.Materials)
            inventory.Add(db, m.Item, m.N);

        world.RemoveEntity(entity.Id);
        return new(FarmObjectError.None, entity);
    }

    public static void ApplyMorning(World world, ContentDatabase db, FarmingSystem farming)
    {
        var season = world.Clock.Season.ToString().ToLowerInvariant();
        foreach (var e in world.Entities)
        {
            if (IsFarmObject(e) && db.FarmObjects.TryGetValue(e.Def!, out var def) && def.Kind == "sprinkler")
            {
                foreach (var (tx, ty) in WateredTiles(def, e.X, e.Y))
                    farming.Water(world, tx, ty);
            }
            else if (e.Kind == Workstations.EntityKind && e.Def is not null
                     && db.FarmObjects.TryGetValue(e.Def, out var hdef) && hdef.Kind is "hive" or "tapper" or "fish_pond")
            {
                if (hdef.Seasons.Count > 0 && !hdef.Seasons.Contains(season)) continue;
                if (hdef.Kind == "tapper" && !HasAdjacentTree(world, e.X, e.Y)) continue;
                if (!db.Workstations.TryGetValue(e.Def, out var wsDef)) continue;
                var st = Workstations.GetState(e);
                var addTotal = hdef.Outputs.Sum(o => o.N);
                if (st.Output.Total + addTotal > wsDef.OutputBuffer) continue;
                foreach (var o in hdef.Outputs)
                    st.Output.Add(db, o.Item, o.N);
                Workstations.SetState(e, st);
            }
            else if (e.Kind == Workstations.EntityKind && e.Def is not null
                     && db.FarmObjects.TryGetValue(e.Def, out var ddef) && ddef.Kind == "drill")
            {
                var item = DrillOutput(world, db, e.X, e.Y);
                if (item is null || !db.Workstations.TryGetValue(e.Def, out var wsDef)) continue;
                var st = Workstations.GetState(e);
                if (st.Output.Total + DrillOrePerMorning > wsDef.OutputBuffer) continue;
                st.Output.Add(db, item, DrillOrePerMorning);
                Workstations.SetState(e, st);
            }
        }
    }
}
