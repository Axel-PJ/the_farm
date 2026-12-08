using Farm.Sim;

namespace Farm.Protocol.Client;

/// <summary>Peint une tuile de terrain 16x16 en pixels RGBA selon son type visuel, son masque et la saison.</summary>
public static class TerrainPainter
{
    public const int Size = 16;

    private const uint Indoor0 = 0xB98D5EFF;
    private const uint Indoor1 = 0xAD8356FF;
    private const uint IndoorGroove = 0x8A6142FF;
    private const uint WaterDeep = 0x3A6F8FFF;
    private const uint WaterMid = 0x6A9BB5FF;
    private const uint WaterFoam = 0xA9C9D8FF;
    private const uint RockBase = 0x8B8F99FF;
    private const uint RockDark = 0x5D6170FF;
    private const uint CaveDark = 0x3C3F4AFF;
    private const uint CaveShadow = 0x211C2BFF;
    private const uint DockBase = 0x8A6142FF;
    private const uint DockPlank = 0x5E4032FF;
    private const uint DockRim = 0x3B2A26FF;

    /// <summary>
    /// 256 pixels, ligne par ligne, 0xRRGGBBFF (tous opaques). <paramref name="variant"/> = (x + y) &amp; 1 en coordonnées monde.
    /// <see cref="Season"/> est celui de <see cref="Farm.Sim"/>.
    /// </summary>
    public static uint[] Paint(TerrainVisual visual, int mask, Season season, int variant)
    {
        int v = variant & 1;
        var (g0, g1, s0, s1) = Palette(season);
        uint g = v == 0 ? g0 : g1;
        uint s = v == 0 ? s0 : s1;

        var pixels = new uint[Size * Size];
        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                pixels[y * Size + x] = FillPixel(visual, x, y, v, g, s);
            }
        }

        bool openN = (mask & TerrainAutotile.North) == 0;
        bool openE = (mask & TerrainAutotile.East) == 0;
        bool openS = (mask & TerrainAutotile.South) == 0;
        bool openW = (mask & TerrainAutotile.West) == 0;

        switch (visual)
        {
            case TerrainVisual.Water or TerrainVisual.River or TerrainVisual.Waterfall:
                ApplyBevelBorders(pixels, fill: null, isWater: true, g0, openN, openE, openS, openW);
                break;
            case TerrainVisual.Tilled or TerrainVisual.TilledWet:
                ApplyBevelBorders(pixels, (uint[])pixels.Clone(), isWater: false, g0, openN, openE, openS, openW);
                break;
            case TerrainVisual.CaveWall:
                ApplyCaveWallBorders(pixels, openN, openE, openS, openW);
                break;
            case TerrainVisual.Dock:
                ApplyDockBorders(pixels, openN, openE, openS, openW);
                break;
            case TerrainVisual.Bridge:
                ApplyBridgeBorders(pixels, v, openN, openE, openS, openW);
                break;
        }

        return pixels;
    }

    private static (uint g0, uint g1, uint s0, uint s1) Palette(Season season) => season switch
    {
        Season.Spring => (0x78A64AFF, 0x6F9C44FF, 0x5E4032FF, 0x563A2EFF),
        Season.Summer => (0x62983FFF, 0x5A8E3AFF, 0x604230FF, 0x583C2CFF),
        Season.Autumn => (0xA3984CFF, 0x978D46FF, 0x563B2FFF, 0x4F362BFF),
        Season.Winter => (0xCDD3C4FF, 0xC2C9B8FF, 0x6A5A52FF, 0x615249FF),
        _ => throw new ArgumentOutOfRangeException(nameof(season), season, null),
    };

    private static uint FillPixel(TerrainVisual visual, int x, int y, int v, uint g, uint s) => visual switch
    {
        TerrainVisual.Grass => (x * 7 + y * 13 + v) % 11 == 0 ? Scale(g, 108) : g,
        TerrainVisual.Tilled => y % 4 == 2 ? Scale(s, 85) : s,
        TerrainVisual.TilledWet => y % 4 == 2 ? Scale(Scale(s, 75), 85) : Scale(s, 75),
        TerrainVisual.Indoor => y % 8 == 7 ? IndoorGroove : (v == 0 ? Indoor0 : Indoor1),
        TerrainVisual.Water => (x + y * 3 + v * 5) % 13 == 0 ? WaterMid : WaterDeep,
        TerrainVisual.River => x % 5 == 2 && (y + v * 4) % 8 < 4 ? WaterMid : WaterDeep,
        TerrainVisual.Waterfall => x % 3 == 0 ? WaterFoam : WaterMid,
        TerrainVisual.Rock => (x * 5 + y * 11) % 17 == 0 ? RockDark : (v == 1 ? Scale(RockBase, 94) : RockBase),
        TerrainVisual.CaveFloor => (x * 5 + y * 11) % 17 == 0 ? CaveDark : (v == 1 ? Scale(RockDark, 94) : RockDark),
        TerrainVisual.CaveWall => (x * 3 + y * 7 + v) % 13 == 0 ? RockDark : CaveDark,
        TerrainVisual.Dock => x % 4 == 3 ? DockPlank : DockBase,
        TerrainVisual.Bridge => x % 4 == 3 ? DockPlank : DockBase,
        _ => throw new ArgumentOutOfRangeException(nameof(visual), visual, null),
    };

    private static void ApplyBevelBorders(
        uint[] pixels,
        uint[]? fill,
        bool isWater,
        uint g0,
        bool openN,
        bool openE,
        bool openS,
        bool openW)
    {
        uint edge = isWater ? WaterFoam : g0;
        ApplySide(openN, static (x, y) => y);
        ApplySide(openE, static (x, y) => Size - 1 - x);
        ApplySide(openS, static (x, y) => Size - 1 - y);
        ApplySide(openW, static (x, y) => x);

        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                int dN = y, dE = Size - 1 - x, dS = Size - 1 - y, dW = x;
                if ((openN && openE && dN + dE < 3) ||
                    (openE && openS && dE + dS < 3) ||
                    (openS && openW && dS + dW < 3) ||
                    (openW && openN && dW + dN < 3))
                {
                    pixels[y * Size + x] = g0;
                }
            }
        }

        void ApplySide(bool open, Func<int, int, int> dist)
        {
            if (!open) return;
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    int d = dist(x, y);
                    int idx = y * Size + x;
                    if (d == 0) pixels[idx] = edge;
                    else if (d == 1) pixels[idx] = isWater ? WaterMid : Scale(fill![idx], 85);
                }
            }
        }
    }

    private static void ApplyCaveWallBorders(uint[] pixels, bool openN, bool openE, bool openS, bool openW)
    {
        if (openN)
            for (int x = 0; x < Size; x++) pixels[x] = RockBase;
        if (openE)
            for (int y = 0; y < Size; y++) pixels[y * Size + (Size - 1)] = CaveShadow;
        if (openW)
            for (int y = 0; y < Size; y++) pixels[y * Size] = RockBase;
        if (openS)
        {
            for (int x = 0; x < Size; x++) pixels[10 * Size + x] = RockBase;
            for (int y = 11; y < Size; y++)
                for (int x = 0; x < Size; x++) pixels[y * Size + x] = RockDark;
        }
    }

    private static void ApplyDockBorders(uint[] pixels, bool openN, bool openE, bool openS, bool openW)
    {
        if (openN)
            for (int x = 0; x < Size; x++) pixels[x] = DockRim;
        if (openE)
            for (int y = 0; y < Size; y++) pixels[y * Size + (Size - 1)] = DockRim;
        if (openS)
            for (int x = 0; x < Size; x++) pixels[(Size - 1) * Size + x] = DockRim;
        if (openW)
            for (int y = 0; y < Size; y++) pixels[y * Size] = DockRim;
    }

    private static void ApplyBridgeBorders(uint[] pixels, int v, bool openN, bool openE, bool openS, bool openW)
    {
        // Wooden planks over river water: show 1px of river along open N/S banks and DockRim railings inside.
        if (openN)
        {
            for (int x = 0; x < Size; x++)
            {
                pixels[x] = x % 5 == 2 && (v * 4) % 8 < 4 ? WaterMid : WaterDeep;
                pixels[Size + x] = DockRim;
            }
        }
        if (openS)
        {
            for (int x = 0; x < Size; x++)
            {
                pixels[(Size - 1) * Size + x] = x % 5 == 2 && ((Size - 1) + v * 4) % 8 < 4 ? WaterMid : WaterDeep;
                pixels[(Size - 2) * Size + x] = DockRim;
            }
        }
        if (openE)
            for (int y = openN ? 1 : 0; y < (openS ? Size - 1 : Size); y++) pixels[y * Size + (Size - 1)] = DockRim;
        if (openW)
            for (int y = openN ? 1 : 0; y < (openS ? Size - 1 : Size); y++) pixels[y * Size] = DockRim;
    }

    private static uint Scale(uint rgba, int percent)
    {
        int r = Math.Min(255, (int)((rgba >> 24) & 0xFF) * percent / 100);
        int g = Math.Min(255, (int)((rgba >> 16) & 0xFF) * percent / 100);
        int b = Math.Min(255, (int)((rgba >> 8) & 0xFF) * percent / 100);
        return ((uint)r << 24) | ((uint)g << 16) | ((uint)b << 8) | 0xFFu;
    }
}
