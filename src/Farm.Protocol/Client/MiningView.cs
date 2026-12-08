using Farm.Sim;
using Farm.Sim.Content;

namespace Farm.Protocol.Client;

/// <summary>Pure, Godot-free view helpers for M3a mining mastery: rail connections, 3x3 cave bomb preview, anvil tool gate.</summary>
public static class MiningView
{
    public const int North = 1;
    public const int East = 2;
    public const int South = 4;
    public const int West = 8;

    /// <summary>4-bit neighbor bitmask (N=1, E=2, S=4, W=8) for drawing connected rail segments.</summary>
    public static int RailMask(int x, int y, IReadOnlySet<(int X, int Y)> rails)
    {
        var mask = 0;
        if (rails.Contains((x, y - 1))) mask |= North;
        if (rails.Contains((x + 1, y))) mask |= East;
        if (rails.Contains((x, y + 1))) mask |= South;
        if (rails.Contains((x - 1, y))) mask |= West;
        return mask;
    }

    /// <summary>3x3 cave tiles affected by a mining bomb centered on (cx, cy); empty outside caves.</summary>
    public static IReadOnlyList<(int X, int Y)> BombPreviewTiles(int cx, int cy, Func<int, int, bool> isCave)
    {
        if (!World.InBounds(cx, cy) || !isCave(cx, cy)) return [];
        var list = new List<(int X, int Y)>(9);
        for (var dy = -1; dy <= 1; dy++)
        {
            for (var dx = -1; dx <= 1; dx++)
            {
                var tx = cx + dx;
                var ty = cy + dy;
                if (World.InBounds(tx, ty) && isCave(tx, ty))
                    list.Add((tx, ty));
            }
        }
        return list;
    }

    /// <summary>Returns a clear French gate label (e.g. "Enclume requise") when a tool tier requires a missing tech, else null.</summary>
    public static string? UpgradeGateLabel(ToolTierDef next, Func<string, bool> hasTech)
    {
        if (string.IsNullOrEmpty(next.RequiresTech) || hasTech(next.RequiresTech)) return null;
        return next.RequiresTech == "anvil_installed" ? "Enclume requise" : $"Technologie requise : {next.RequiresTech}";
    }
}
