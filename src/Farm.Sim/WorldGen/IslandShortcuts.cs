namespace Farm.Sim.WorldGen;

public sealed record Shortcut(string Id, ushort ClosedKind, ushort OpenKind, IReadOnlyList<(int X, int Y)> Tiles);

public enum ShortcutError { None, Unknown, AlreadyOpen, NotFound }

/// <summary>
/// Pure logic for Island 1 natural shortcuts (fallen log across the river, collapsed west mine gallery).
/// Positions are derived deterministically from the world seed and state is derived directly from tiles.
/// </summary>
public static class IslandShortcuts
{
    public const string FallenLog = "shortcut_fallen_log";
    public const string MineGallery = "shortcut_mine_gallery";
    public const int FallenLogY = 170, GalleryOffsetY = 17;

    public static IReadOnlyList<Shortcut> For(ulong seed)
    {
        var layout = IslandGenerator.Layout(seed);
        return
        [
            new Shortcut(
                FallenLog,
                TerrainKinds.River,
                TerrainKinds.Bridge,
                [(layout.RiverX2, FallenLogY), (layout.RiverX2 + 1, FallenLogY), (layout.RiverX2 + 2, FallenLogY)]),
            new Shortcut(
                MineGallery,
                TerrainKinds.Wall,
                TerrainKinds.Rock,
                [
                    (layout.MineX, IslandGenerator.MineY + GalleryOffsetY),
                    (layout.MineX, IslandGenerator.MineY + GalleryOffsetY + 1),
                    (layout.MineX, IslandGenerator.MineY + GalleryOffsetY + 2),
                ]),
        ];
    }

    public static bool IsOpen(World world, Shortcut shortcut)
    {
        foreach (var (x, y) in shortcut.Tiles)
        {
            if (!World.InBounds(x, y)) return false;
            if (world.GetTile(x, y).Kind != shortcut.OpenKind) return false;
        }
        return true;
    }

    public static ShortcutError Open(World world, string id)
    {
        Shortcut? target = null;
        foreach (var s in For(world.Seed))
        {
            if (s.Id == id)
            {
                target = s;
                break;
            }
        }
        if (target is null) return ShortcutError.Unknown;
        if (IsOpen(world, target)) return ShortcutError.AlreadyOpen;

        foreach (var (x, y) in target.Tiles)
        {
            if (!World.InBounds(x, y)) return ShortcutError.NotFound;
            var kind = world.GetTile(x, y).Kind;
            if (kind != target.ClosedKind && kind != target.OpenKind)
                return ShortcutError.NotFound;
        }

        foreach (var (x, y) in target.Tiles)
        {
            var tile = world.GetTile(x, y);
            world.SetTile(x, y, new Tile(target.OpenKind, tile.Flags));
        }

        return ShortcutError.None;
    }
}
