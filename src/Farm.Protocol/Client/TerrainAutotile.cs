using Farm.Sim;

namespace Farm.Protocol.Client;

/// <summary>Type visuel d'une tuile, déduit côté client. La sim ne connaît pas les variantes.</summary>
public enum TerrainVisual { Grass, Tilled, TilledWet, Indoor, Water, River, Waterfall, Rock, CaveFloor, CaveWall, Dock, Bridge }

/// <summary>Autotiling client : type visuel d'une tuile et masque de ses 4 voisins (bits N=1, E=2, S=4, O=8).</summary>
public static class TerrainAutotile
{
    public const int North = 1, East = 2, South = 4, West = 8, All = 15;

    /// <summary>Première règle qui s'applique. <paramref name="wet"/> : tuile labourée portant une culture qui n'a pas soif.</summary>
    public static TerrainVisual Classify(Tile tile, bool wet)
    {
        switch (tile.Kind)
        {
            case TerrainKinds.Wall: return TerrainVisual.CaveWall;
            case TerrainKinds.Water: return TerrainVisual.Water;
            case TerrainKinds.River: return TerrainVisual.River;
            case TerrainKinds.Waterfall: return TerrainVisual.Waterfall;
            case TerrainKinds.Dock: return TerrainVisual.Dock;
            case TerrainKinds.Bridge: return TerrainVisual.Bridge;
        }
        if (tile.Tilled) return wet ? TerrainVisual.TilledWet : TerrainVisual.Tilled;
        if (tile.Indoor) return TerrainVisual.Indoor;
        if (tile.Cave) return TerrainVisual.CaveFloor;
        if (tile.Kind == TerrainKinds.Rock) return TerrainVisual.Rock;
        return TerrainVisual.Grass;
    }

    /// <summary>Relation non symétrique : <paramref name="self"/> se raccorde-t-il visuellement à <paramref name="neighbour"/> ?</summary>
    public static bool Connects(TerrainVisual self, TerrainVisual neighbour) => self switch
    {
        TerrainVisual.Water or TerrainVisual.River or TerrainVisual.Waterfall =>
            neighbour is TerrainVisual.Water or TerrainVisual.River or TerrainVisual.Waterfall or TerrainVisual.Dock or TerrainVisual.Bridge,
        TerrainVisual.Tilled or TerrainVisual.TilledWet =>
            neighbour is TerrainVisual.Tilled or TerrainVisual.TilledWet,
        TerrainVisual.CaveWall => neighbour == TerrainVisual.CaveWall,
        TerrainVisual.Dock => neighbour == TerrainVisual.Dock,
        TerrainVisual.Bridge => neighbour == TerrainVisual.Bridge,
        // Grass, Indoor, Rock, CaveFloor : aucune bordure.
        _ => true,
    };

    /// <summary>Masque des côtés connectés. Un voisin <c>null</c> (chunk non chargé) compte comme connecté.</summary>
    public static int Mask(TerrainVisual self, TerrainVisual? north, TerrainVisual? east, TerrainVisual? south, TerrainVisual? west)
    {
        int mask = 0;
        if (Side(self, north)) mask |= North;
        if (Side(self, east)) mask |= East;
        if (Side(self, south)) mask |= South;
        if (Side(self, west)) mask |= West;
        return mask;
    }

    private static bool Side(TerrainVisual self, TerrainVisual? neighbour) =>
        neighbour is not { } n || Connects(self, n);
}
