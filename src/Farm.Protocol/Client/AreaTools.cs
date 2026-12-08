using Farm.Sim;
using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Tools;

namespace Farm.Protocol.Client;

public enum AreaAction { Till, Plant, Water }

public enum AreaTileState { Ok, OutOfRange, Unsuitable, NoSeed }

public readonly record struct AreaTile(int X, int Y, AreaTileState State);

/// <summary>
/// Client side of the area tools (M2 spec §3, ADR-006 "Tools"): which tiles a charged hoe or watering can covers, which of
/// them look workable from the replicated state, and the intent to send. The server applies a tile list all-or-nothing, so
/// only workable tiles are submitted. Preview and filtering only: the server still decides.
/// </summary>
public static class AreaTools
{
    /// <summary>Hold time for a <c>use_speed</c> 1.0 tool; a shorter press is a one-tile tap.</summary>
    public const double BaseChargeSeconds = 0.4;

    public static string ToolId(AreaAction action) => action == AreaAction.Water ? AreaFarming.WateringCan : AreaFarming.Hoe;

    /// <summary>The local player's replicated tier of the tool behind <paramref name="action"/> (the starter tier when unlisted).</summary>
    public static ToolTierDef? Tier(GameClient c, ContentDatabase db, AreaAction action)
    {
        var tool = ToolId(action);
        if (!db.Tools.TryGetValue(tool, out var def) || def.Tiers.Count == 0) return null;
        var id = c.ToolTiers.GetValueOrDefault(tool);
        return def.Tiers.FirstOrDefault(t => t.Id == id) ?? def.Tiers[0];
    }

    /// <summary>True when holding the button gets this tier more than the one tile a tap does.</summary>
    public static bool Charges(ToolTierDef? tier) => tier is not null && AreaShapes.MaxTiles(tier.Shape) > 1;

    public static double ChargeSeconds(ToolTierDef tier) => BaseChargeSeconds / Math.Max(tier.UseSpeed, 0.1);

    /// <summary>
    /// The tiles a shape covers when aimed at <paramref name="aim"/>, centred on it. A line runs along the axis from the
    /// player to the aimed tile (a furrow pointing ahead); a tie, including aiming at your own tile, is horizontal.
    /// </summary>
    public static List<(int X, int Y)> Shape(string shape, (int X, int Y) aim, (int X, int Y) player)
    {
        var vertical = Math.Abs(aim.Y - player.Y) > Math.Abs(aim.X - player.X);
        var (rx, ry) = shape switch
        {
            "line3" => vertical ? (0, 1) : (1, 0),
            "square3" => (1, 1),
            "square5" => (2, 2),
            _ => (0, 0),
        };
        var tiles = new List<(int X, int Y)>();
        for (var dy = -ry; dy <= ry; dy++)
            for (var dx = -rx; dx <= rx; dx++)
                tiles.Add((aim.X + dx, aim.Y + dy));
        return tiles;
    }

    /// <summary>
    /// Every in-world tile of the charged area with its verdict. <paramref name="predicted"/> is the tile the local player is
    /// drawn on; a tile must be in reach of both it and the last server-confirmed tile, so a command sent while walking is
    /// not sunk by one tile that is already out of range on the server.
    /// </summary>
    public static List<AreaTile> Preview(GameClient c, ContentDatabase db, AreaAction action, string? cropId, (int X, int Y) aim, (int X, int Y) predicted)
    {
        if (Tier(c, db, action) is not { } tier) return [];
        var tiles = Shape(tier.Shape, aim, predicted).Where(t => World.InBounds(t.X, t.Y))
            .Select(t => new AreaTile(t.X, t.Y,
                !InReach(t, (c.TileX, c.TileY)) || !InReach(t, predicted) ? AreaTileState.OutOfRange
                : Suits(c, db, action, cropId, t.X, t.Y) ? AreaTileState.Ok : AreaTileState.Unsuitable))
            .ToList();
        if (action == AreaAction.Plant) LimitToSeeds(c, db, cropId, aim, tiles);
        return tiles;
    }

    /// <summary>The one-tile intent a tap sends.</summary>
    public static Intent Single(AreaAction action, string? cropId, (int X, int Y) t) => action switch
    {
        AreaAction.Till => new TillIntent { X = t.X, Y = t.Y },
        AreaAction.Water => new WaterIntent { X = t.X, Y = t.Y },
        _ => new PlantIntent { X = t.X, Y = t.Y, CropId = cropId ?? "" },
    };

    /// <summary>The single atomic command for the workable tiles of a preview, or null when there are none.</summary>
    public static Intent? Command(AreaAction action, string? cropId, IEnumerable<AreaTile> preview)
    {
        var ok = preview.Where(t => t.State == AreaTileState.Ok).ToList();
        if (ok.Count == 0) return null;
        var xs = ok.Select(t => t.X).ToList();
        var ys = ok.Select(t => t.Y).ToList();
        return action switch
        {
            AreaAction.Till => new AreaTillIntent { Xs = xs, Ys = ys },
            AreaAction.Water => new AreaWaterIntent { Xs = xs, Ys = ys },
            _ => new AreaPlantIntent { Xs = xs, Ys = ys, CropId = cropId ?? "" },
        };
    }

    private static bool InReach((int X, int Y) t, (int X, int Y) from) =>
        Math.Max(Math.Abs(t.X - from.X), Math.Abs(t.Y - from.Y)) <= ConstructionView.InteractRange;

    /// <summary>Mirrors the <see cref="FarmingSystem"/> refusals using the replicated chunk; unloaded chunks are unsuitable.</summary>
    private static bool Suits(GameClient c, ContentDatabase db, AreaAction action, string? cropId, int x, int y)
    {
        if (!c.Chunks.TryGetValue(ChunkCoord.FromTile(x, y), out var chunk)) return false;
        var i = y % WorldConstants.ChunkSize * WorldConstants.ChunkSize + x % WorldConstants.ChunkSize;
        var tile = chunk.Cells[i];
        var planted = chunk.Crops.ContainsKey(i);
        switch (action)
        {
            case AreaAction.Water: return planted;
            // A click on a tree or rock chops it, so a charged hoe leaves the ground under it alone too.
            case AreaAction.Till: return !tile.Tilled && !tile.Indoor && !tile.Cave && db.IsBuildable(tile.Kind) && !c.ResourceNodes.Any(n => n.X == x && n.Y == y);
            default:
                if (cropId is null || !db.Crops.TryGetValue(cropId, out var crop) || !tile.Tilled || planted) return false;
                if (crop.Environments.Count > 0 && !crop.Environments.Contains(tile.Indoor ? "indoor" : "outdoor")) return false;
                return tile.Indoor || FarmingSystem.InSeason(crop, (Season)c.WorldSeason);
        }
    }

    /// <summary>Planting needs a seed per tile: the tiles nearest the aim get the seeds there are.</summary>
    private static void LimitToSeeds(GameClient c, ContentDatabase db, string? cropId, (int X, int Y) aim, List<AreaTile> tiles)
    {
        var seed = cropId is not null && db.Crops.TryGetValue(cropId, out var crop) ? crop.Seed : null;
        var left = seed is null ? 0 : c.Inventory.GetValueOrDefault(seed);
        foreach (var i in Enumerable.Range(0, tiles.Count).Where(i => tiles[i].State == AreaTileState.Ok)
                     .OrderBy(i => Math.Abs(tiles[i].X - aim.X) + Math.Abs(tiles[i].Y - aim.Y)).ThenBy(i => i).ToList())
        {
            if (left > 0) left--;
            else tiles[i] = tiles[i] with { State = AreaTileState.NoSeed };
        }
    }
}

/// <summary>What letting go of the button should do: send <see cref="Intent"/>, or show <see cref="Nothing"/> when there is nothing to send.</summary>
public readonly record struct AreaRelease(Intent? Intent, string What, string? Nothing = null);

/// <summary>
/// Hold-to-charge state, entirely client-side (ADR-006): nothing reaches the server until release, and then exactly one
/// intent. Released early it is a tap on the pressed tile; released charged it is the area around the current aim.
/// </summary>
public sealed class AreaCharge
{
    private double _held, _needed;
    private AreaAction _action;
    private string? _cropId;
    private (int X, int Y) _pressed;

    public bool Active { get; private set; }
    public AreaAction Action => _action;
    public string? CropId => _cropId;
    /// <summary>0..1 toward a full charge.</summary>
    public double Progress => Active ? Math.Min(1, _held / _needed) : 0;
    public bool Charged => Active && _held >= _needed;

    public void Press(AreaAction action, string? cropId, (int X, int Y) tile, ToolTierDef tier)
    {
        _action = action; _cropId = cropId; _pressed = tile;
        _held = 0; _needed = AreaTools.ChargeSeconds(tier);
        Active = true;
    }

    public void Advance(double dt)
    {
        if (Active) _held += Math.Max(0, dt);
    }

    public void Cancel() => Active = false;

    /// <summary>Ends the hold; null when nothing was being held (cancelled, or the press never started a charge).</summary>
    public AreaRelease? Release(GameClient c, ContentDatabase db, (int X, int Y) aim, (int X, int Y) predicted)
    {
        if (!Active) return null;
        var charged = Charged;
        Active = false;
        var what = _action.ToString();
        if (!charged) return new(AreaTools.Single(_action, _cropId, _pressed), what);
        var preview = AreaTools.Preview(c, db, _action, _cropId, aim, predicted);
        if (AreaTools.Command(_action, _cropId, preview) is { } command) return new(command, $"{what} area");
        var why = preview.Any(t => t.State == AreaTileState.NoSeed) ? "no seeds left"
            : preview.Any(t => t.State == AreaTileState.Unsuitable) ? "no suitable tile here" : "too far away";
        return new(null, what, $"{what} area: {why}.");
    }
}
