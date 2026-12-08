namespace Farm.Sim;

public static class PlayerMovement
{
    public static (int X, int Y) Step(int x, int y, int dx, int dy, Func<int, int, bool> passable)
    {
        var nx = Math.Clamp(x + dx, 0, WorldConstants.WorldSizeSubTiles - 1);
        var tx = x / WorldConstants.SubTile;
        var ty = y / WorldConstants.SubTile;
        var ntx = nx / WorldConstants.SubTile;
        if (ntx != tx && !passable(ntx, ty))
        {
            nx = dx > 0 ? ntx * WorldConstants.SubTile - 1 : (ntx + 1) * WorldConstants.SubTile;
        }
        x = nx;

        var ny = Math.Clamp(y + dy, 0, WorldConstants.WorldSizeSubTiles - 1);
        var nty = ny / WorldConstants.SubTile;
        if (nty != ty && !passable(x / WorldConstants.SubTile, nty))
        {
            ny = dy > 0 ? nty * WorldConstants.SubTile - 1 : (nty + 1) * WorldConstants.SubTile;
        }
        y = ny;

        return (x, y);
    }
}
