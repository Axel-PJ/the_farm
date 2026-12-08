using Farm.Protocol;
using Farm.Protocol.Client;
using Farm.Sim;
using Godot;

namespace Farm.Client;

/// <summary>
/// Ground-level structures, drawn under crops and entities: resource nodes, building walls, blueprint/ruin ghosts and beds.
/// Placeholder shapes until sprites exist (like <see cref="EntityLayer"/>).
/// </summary>
public partial class StructureLayer : Node2D
{
    private static readonly Color Ink = new("211c2b");

    private readonly Dictionary<ChunkCoord, (ReplicatedChunk Ref, uint Version)> _chunks = [];
    private object? _nodes, _buildings, _sites, _beds, _lights, _lastFarmObjects, _lastShortcuts, _lastRails, _lastRailStops, _lastMinecarts;
    private int _lastMuseumCount = -1;
    private bool _ready, _shaking;

    public GameSession? Session { get; set; }
    public SpriteStore? Sprites { get; set; }
    /// <summary>Horizontal offset in pixels of a resource node, by id.</summary>
    public Func<ulong, int>? NodeShakePx { get; set; }

    public StructureLayer() => TextureFilter = TextureFilterEnum.Nearest;

    /// <summary>True redraws every frame; going back to false redraws once more, to put the nodes back in place.</summary>
    public bool Shaking
    {
        get => _shaking;
        set
        {
            if (_shaking == value) return;
            _shaking = value;
            QueueRedraw();
        }
    }

    public override void _Process(double delta)
    {
        var ready = Session is { Ready: true };
        var changed = ready != _ready;
        _ready = ready;
        if (ready)
        {
            var c = Session!.Client;
            // Every StructureSync brings new lists, so a reference check is enough.
            changed |= !ReferenceEquals(_nodes, c.ResourceNodes) || !ReferenceEquals(_buildings, c.Buildings)
                || !ReferenceEquals(_sites, c.Sites) || !ReferenceEquals(_beds, c.Beds)
                || !ReferenceEquals(_lights, c.Lights) || !ReferenceEquals(c.FarmObjects, _lastFarmObjects)
                || !ReferenceEquals(c.Shortcuts, _lastShortcuts)
                || !ReferenceEquals(c.Rails, _lastRails) || !ReferenceEquals(c.RailStops, _lastRailStops)
                || !ReferenceEquals(c.Minecarts, _lastMinecarts)
                || c.Minecarts.Any(mc => mc.DestinationId != 0)
                || _lastMuseumCount != c.MuseumDonated.Count
                || ChunksChanged(c.Chunks);
            _lastMuseumCount = c.MuseumDonated.Count;
            (_nodes, _buildings, _sites, _beds, _lights, _lastFarmObjects, _lastShortcuts, _lastRails, _lastRailStops, _lastMinecarts) =
                (c.ResourceNodes, c.Buildings, c.Sites, c.Beds, c.Lights, c.FarmObjects, c.Shortcuts, c.Rails, c.RailStops, c.Minecarts);
        }
        if (changed || Shaking) QueueRedraw();
    }

    /// <summary>True when a chunk was loaded, unloaded, replaced or updated since the previous call.</summary>
    private bool ChunksChanged(Dictionary<ChunkCoord, ReplicatedChunk> chunks)
    {
        var same = chunks.Count == _chunks.Count;
        foreach (var (coord, chunk) in chunks)
        {
            if (!same) break;
            same = _chunks.TryGetValue(coord, out var seen) && ReferenceEquals(seen.Ref, chunk) && seen.Version == chunk.Version;
        }
        if (same) return false;
        _chunks.Clear();
        foreach (var (coord, chunk) in chunks) _chunks[coord] = (chunk, chunk.Version);
        return true;
    }

    public override void _Draw()
    {
        if (Session is not { Ready: true } s) return;
        var c = s.Client;
        const int T = Atlas.TilePx;

        foreach (var n in c.ResourceNodes) DrawResourceNode(s, n);

        foreach (var b in c.Buildings)
        {
            if (ConstructionView.Area(b, s.Db) is { } area)
            {
                DrawWalls(s, b.Def, area, runDown: false);
                if (b.Def == "museum") DrawMuseumShowcases(s, area);
            }
        }

        foreach (var site in c.Sites)
        {
            var area = ConstructionView.Area(site);
            if (ConstructionView.IsStandingShell(site, s.Db, c.Chunks)) { DrawWalls(s, site.Def, area, runDown: true); continue; }
            var r = Pixels(area);
            // Blueprint ghost (blue) for a live site; grey rubble for a landmark ruin whose charter is unpaid.
            var col = site.Started ? new Color(0.45f, 0.7f, 1f) : new Color(0.6f, 0.58f, 0.55f);
            DrawRect(r, new Color(col, 0.22f));
            DrawRect(r, new Color(col, 0.9f), false, 1f);
            for (var x = area.X + 1; x < area.X + area.W; x++) DrawLine(new Vector2(x * T, r.Position.Y), new Vector2(x * T, r.End.Y), new Color(col, 0.25f), 1f);
            for (var y = area.Y + 1; y < area.Y + area.H; y++) DrawLine(new Vector2(r.Position.X, y * T), new Vector2(r.End.X, y * T), new Color(col, 0.25f), 1f);
        }

        foreach (var bed in c.Beds)
        {
            var o = new Vector2(bed.X * T, bed.Y * T);
            var fp = new Rect2(o, new Vector2(T, T));
            if (Sprites is null || !Sprites.TryDraw(this, "object/bed", fp))
            {
                DrawRect(new Rect2(o + new Vector2(2, 1), new Vector2(12, 14)), new Color(0.5f, 0.32f, 0.2f));
                DrawRect(new Rect2(o + new Vector2(3, 2), new Vector2(10, 4)), Colors.White);
                DrawRect(new Rect2(o + new Vector2(3, 6), new Vector2(10, 8)), new Color(0.75f, 0.3f, 0.35f));
                DrawRect(new Rect2(o + new Vector2(2, 1), new Vector2(12, 14)), Ink, false, 1f);
                Sprites?.DrawMarker(this, o);
            }
        }

        foreach (var light in c.Lights) DrawLight(light);
        foreach (var fo in c.FarmObjects) DrawFarmObject(s, fo);
        foreach (var sc in c.Shortcuts) if (!sc.Open) DrawClosedShortcut(s, sc);
        HashSet<(int X, int Y)>? railSet = null;
        if (c.Rails.Count > 0)
        {
            railSet = new HashSet<(int X, int Y)>(c.Rails.Count);
            foreach (var r in c.Rails) railSet.Add((r.X, r.Y));
            foreach (var r in c.Rails) DrawRail(r, MiningView.RailMask(r.X, r.Y, railSet));
        }
        foreach (var rs in c.RailStops) DrawRailStop(rs, railSet is not null ? MiningView.RailMask(rs.X, rs.Y, railSet) : 0);
        foreach (var mc in c.Minecarts) DrawMinecart(s, mc);
    }

    private void DrawRail(RailSnapshot r, int mask)
    {
        const int T = Atlas.TilePx;
        var o = new Vector2(r.X * T, r.Y * T);
        var fp = new Rect2(o, new Vector2(T, T));
        var horiz = (mask & (MiningView.East | MiningView.West)) != 0 || mask == 0;
        var vert = (mask & (MiningView.North | MiningView.South)) != 0;

        var tieCol = new Color(0.42f, 0.28f, 0.16f);
        var steelCol = new Color(0.72f, 0.76f, 0.82f);
        var missingSprite = false;

        if (horiz && (Sprites is null || !Sprites.TryDraw(this, "object/rail", fp, "idle")))
        {
            for (var i = 2; i <= 12; i += 4)
                DrawLine(o + new Vector2(i, 4), o + new Vector2(i, 12), tieCol, 1.5f);
            DrawLine(o + new Vector2(0, 5), o + new Vector2(T, 5), steelCol, 1.5f);
            DrawLine(o + new Vector2(0, 11), o + new Vector2(T, 11), steelCol, 1.5f);
            missingSprite = true;
        }
        if (vert && (Sprites is null || !Sprites.TryDraw(this, "object/rail", fp, "vertical")))
        {
            for (var i = 2; i <= 12; i += 4)
                DrawLine(o + new Vector2(4, i), o + new Vector2(12, i), tieCol, 1.5f);
            DrawLine(o + new Vector2(5, 0), o + new Vector2(5, T), steelCol, 1.5f);
            DrawLine(o + new Vector2(11, 0), o + new Vector2(11, T), steelCol, 1.5f);
            missingSprite = true;
        }
        if (missingSprite) Sprites?.DrawMarker(this, o);
    }

    private void DrawRailStop(RailStopSnapshot rs, int mask)
    {
        const int T = Atlas.TilePx;
        var o = new Vector2(rs.X * T, rs.Y * T);
        var fp = new Rect2(o, new Vector2(T, T));
        var verticalOnly = (mask & (MiningView.North | MiningView.South)) != 0
            && (mask & (MiningView.East | MiningView.West)) == 0;
        var anim = verticalOnly ? "vertical" : "idle";
        if (Sprites is null || !Sprites.TryDraw(this, "object/rail_stop", fp, anim))
        {
            DrawRect(new Rect2(o + new Vector2(1, 1), new Vector2(T - 2, T - 2)), new Color(0.82f, 0.62f, 0.28f, 0.35f));
            DrawRect(new Rect2(o + new Vector2(1, 1), new Vector2(T - 2, T - 2)), new Color(0.88f, 0.70f, 0.30f), false, 1.5f);
            Sprites?.DrawMarker(this, o);
        }
        var total = rs.Items.Sum(i => i.N);
        if (total > 0 && ThemeDB.FallbackFont is { } font)
            DrawString(font, o + new Vector2(2, 12), total.ToString(), HorizontalAlignment.Left, -1, 7, Colors.White);
    }

    private void DrawMinecart(GameSession s, MinecartSnapshot mc)
    {
        const int T = Atlas.TilePx;
        double px = mc.X * T + T / 2.0, py = mc.Y * T + T / 2.0;
        if (s.Clock is not null && s.Minecarts.Sample(mc.Id, s.Clock.Tick) is { } pos)
        {
            px = pos.X / WorldConstants.SubTile * T;
            py = pos.Y / WorldConstants.SubTile * T;
        }
        var o = new Vector2((float)px - T / 2f, (float)py - T / 2f);
        var fp = new Rect2(o, new Vector2(T, T));
        Sprites?.DrawShadow(this, new Vector2((float)px, (float)py + T / 2f - 1f));
        if (Sprites is null || !Sprites.TryDraw(this, "object/minecart", fp))
        {
            DrawRect(new Rect2(o + new Vector2(2, 4), new Vector2(12, 9)), new Color(0.36f, 0.38f, 0.44f));
            DrawRect(new Rect2(o + new Vector2(2, 4), new Vector2(12, 9)), Ink, false, 1f);
            Sprites?.DrawMarker(this, o);
        }
        var cargoTotal = mc.Cargo.Sum(i => i.N);
        if (cargoTotal > 0 && ThemeDB.FallbackFont is { } font)
            DrawString(font, o + new Vector2(2, 12), cargoTotal.ToString(), HorizontalAlignment.Left, -1, 7, Colors.White);
        if (mc.RiderId != 0)
            DrawCircle(new Vector2((float)px, (float)py - 1f), 2.5f, new Color(0.95f, 0.85f, 0.45f));
    }

    private void DrawClosedShortcut(GameSession s, ShortcutSnapshot sc)
    {
        const int T = Atlas.TilePx;
        var vertical = sc.Id == Farm.Sim.WorldGen.IslandShortcuts.MineGallery;
        var r = vertical
            ? new Rect2(sc.X * T, sc.Y * T, T, T * 3)
            : new Rect2(sc.X * T, sc.Y * T, T * 3, T);
        var amber = new Color(0.95f, 0.78f, 0.30f);
        DrawRect(r, new Color(amber, 0.22f));
        DrawRect(r, new Color(amber, 0.90f), false, 1f);

        var reqLevel = 0;
        if (s.Db.Masteries.TryGetValue(Farm.Sim.Masteries.MasteryIds.Exploration, out var expDef))
        {
            foreach (var ms in expDef.Milestones)
                if (ms.Unlocks.Contains(sc.Id)) { reqLevel = ms.Level; break; }
        }
        var label = reqLevel > 0 ? $"Exp Lv.{reqLevel}" : "Shortcut";
        if (ThemeDB.FallbackFont is { } font)
            DrawString(font, r.Position + new Vector2(1, -2), label, HorizontalAlignment.Left, -1, 7, amber);
    }

    private void DrawFarmObject(GameSession s, FarmObjectSnapshot fo)
    {
        const int T = Atlas.TilePx;
        var o = new Vector2(fo.X * T, fo.Y * T);
        var fp = new Rect2(o, new Vector2(T, T));
        Sprites?.DrawShadow(this, new Vector2(o.X + T / 2f, o.Y + T - 1f));
        if (Sprites is not null && Sprites.TryDraw(this, $"object/{fo.Def}", fp)) return;

        var kind = s.Db.FarmObjects.TryGetValue(fo.Def, out var def) ? def.Kind : "";
        var mid = o + new Vector2(T / 2f, T / 2f);
        if (kind == "sprinkler")
        {
            var isAdv = fo.Def == "sprinkler_advanced";
            var baseCol = isAdv ? new Color(0.36f, 0.44f, 0.72f) : new Color(0.75f, 0.45f, 0.25f);
            DrawRect(new Rect2(o + new Vector2(4, 5), new Vector2(8, 8)), baseCol);
            DrawRect(new Rect2(o + new Vector2(4, 5), new Vector2(8, 8)), Ink, false, 1f);
            DrawCircle(mid, 2.5f, isAdv ? new Color(0.55f, 0.88f, 1f) : new Color(0.45f, 0.78f, 0.95f));
        }
        else if (fo.Def == "scarecrow")
        {
            DrawLine(o + new Vector2(8, 3), o + new Vector2(8, 14), new Color(0.45f, 0.30f, 0.16f), 2f);
            DrawLine(o + new Vector2(3, 8), o + new Vector2(13, 8), new Color(0.45f, 0.30f, 0.16f), 2f);
            DrawCircle(o + new Vector2(8, 4), 2.5f, new Color(0.88f, 0.72f, 0.32f));
            DrawArc(o + new Vector2(8, 4), 2.5f, 0, Mathf.Tau, 10, Ink, 1f);
        }
        else
        {
            DrawRect(new Rect2(o + new Vector2(2, 6), new Vector2(12, 6)), new Color(0.58f, 0.40f, 0.22f));
            DrawRect(new Rect2(o + new Vector2(2, 6), new Vector2(12, 6)), Ink, false, 1f);
        }
        Sprites?.DrawMarker(this, o);
    }

    private void DrawLight(LightSnapshot l)
    {
        const int T = Atlas.TilePx;
        var o = new Vector2(l.X * T, l.Y * T);
        var fp = new Rect2(o, new Vector2(T, T));
        var mid = o + new Vector2(T / 2f, T / 2f);
        var anim = l.Phase switch { 0 => "lit", 1 => "dim", _ => "out" };
        if (l.Phase == 0)
            DrawCircle(mid, 10f, new Color(1f, 0.92f, 0.45f, 0.24f));
        Sprites?.DrawShadow(this, new Vector2(o.X + T / 2f, o.Y + T - 1f));
        if (Sprites is not null && Sprites.TryDraw(this, $"light/{l.Def}", fp, anim)) return;

        if (l.Phase == 0)
        {
            // Lit: bright yellow flame (halo already drawn above)
            DrawRect(new Rect2(o + new Vector2(4, 3), new Vector2(8, 11)), new Color(0.38f, 0.36f, 0.40f));
            DrawRect(new Rect2(o + new Vector2(5, 5), new Vector2(6, 7)), new Color(1f, 0.9f, 0.32f));
            DrawCircle(mid + new Vector2(0, 0.5f), 2.5f, new Color(1f, 0.98f, 0.78f));
            DrawRect(new Rect2(o + new Vector2(4, 3), new Vector2(8, 11)), Ink, false, 1f);
        }
        else if (l.Phase == 1)
        {
            // Dim: no halo, small orange flame
            DrawRect(new Rect2(o + new Vector2(4, 3), new Vector2(8, 11)), new Color(0.38f, 0.36f, 0.40f));
            DrawRect(new Rect2(o + new Vector2(5, 5), new Vector2(6, 7)), new Color(0.32f, 0.24f, 0.20f));
            DrawCircle(mid + new Vector2(0, 1f), 2f, new Color(0.95f, 0.5f, 0.14f));
            DrawRect(new Rect2(o + new Vector2(4, 3), new Vector2(8, 11)), Ink, false, 1f);
        }
        else
        {
            // Out: grey body, no flame
            DrawRect(new Rect2(o + new Vector2(4, 3), new Vector2(8, 11)), new Color(0.45f, 0.46f, 0.50f));
            DrawRect(new Rect2(o + new Vector2(5, 5), new Vector2(6, 7)), new Color(0.26f, 0.27f, 0.31f));
            DrawRect(new Rect2(o + new Vector2(4, 3), new Vector2(8, 11)), Ink, false, 1f);
        }
        Sprites?.DrawMarker(this, o);
    }

    public static Rect2 Pixels(Footprint a) => new(a.X * Atlas.TilePx, a.Y * Atlas.TilePx, a.W * Atlas.TilePx, a.H * Atlas.TilePx);

    /// <summary>Wall tiles are the footprint minus the interior; a building without an interior is a solid block.</summary>
    private void DrawWalls(GameSession s, string def, Footprint area, bool runDown)
    {
        const int T = Atlas.TilePx;
        var interior = s.Db.Buildings.TryGetValue(def, out var d) && d.Interior.Length == 4
            ? new Footprint(area.X + d.Interior[0], area.Y + d.Interior[1], d.Interior[2], d.Interior[3])
            : default;
        var key = $"building/{def}";
        if (Sprites is not null && Sprites.Has(key, "wall"))
        {
            var mod = runDown ? new Color(0.68f, 0.65f, 0.62f, 1f) : Colors.White;
            for (var y = area.Y; y < area.Y + area.H; y++)
                for (var x = area.X; x < area.X + area.W; x++)
                {
                    if (interior.Contains(x, y)) continue;
                    Sprites.TryDraw(this, key, new Rect2(x * T, y * T, T, T), "wall", mod);
                }
            return;
        }
        var wall = runDown ? new Color(0.46f, 0.40f, 0.34f) : new Color(0.66f, 0.48f, 0.30f);
        for (var y = area.Y; y < area.Y + area.H; y++)
            for (var x = area.X; x < area.X + area.W; x++)
            {
                if (interior.Contains(x, y)) continue;
                var r = new Rect2(x * T, y * T, T, T);
                DrawRect(r, wall);
                DrawLine(r.Position + new Vector2(0, T / 2), r.Position + new Vector2(T, T / 2), wall.Darkened(0.25f), 1f);
            }
        DrawRect(Pixels(area), Ink, false, 1f);
        Sprites?.DrawMarker(this, Pixels(area).Position);
    }

    private void DrawResourceNode(GameSession s, ResourceNodeSnapshot n)
    {
        const int T = Atlas.TilePx;
        var o = new Vector2(n.X * T + (NodeShakePx?.Invoke(n.Id) ?? 0), n.Y * T);
        var mid = o + new Vector2(T / 2, T / 2);
        if (!n.Ready)
        {
            if (n.Def == "tree") // growing sapling
            {
                DrawLine(o + new Vector2(8, 14), o + new Vector2(8, 8), new Color(0.4f, 0.28f, 0.16f), 1f);
                DrawCircle(o + new Vector2(8, 7), 3f, new Color(0.5f, 0.8f, 0.35f));
            }
            else // depleted: low rubble until it regrows
            {
                var rock = new Color(0.58f, 0.58f, 0.6f);
                DrawCircle(mid + new Vector2(-3, 4), 2f, rock.Darkened(0.35f));
                DrawCircle(mid + new Vector2(3, 5), 1.5f, rock.Darkened(0.35f));
            }
            return;
        }

        var fp = new Rect2(o, new Vector2(T, T));
        Sprites?.DrawShadow(this, new Vector2(o.X + T / 2f, o.Y + T - 1f));
        if (Sprites is null || !Sprites.TryDraw(this, $"node/{n.Def}", fp))
        {
            if (n.Def == "tree")
            {
                DrawRect(new Rect2(o + new Vector2(6, 8), new Vector2(4, 7)), new Color(0.42f, 0.28f, 0.16f));
                DrawCircle(o + new Vector2(8, 4), 8f, new Color(0.16f, 0.42f, 0.2f));
                DrawArc(o + new Vector2(8, 4), 8f, 0, Mathf.Tau, 14, Ink, 1f);
            }
            else
            {
                var rock = new Color(0.58f, 0.58f, 0.6f);
                DrawCircle(mid + new Vector2(0, 1), 6.5f, rock);
                DrawArc(mid + new Vector2(0, 1), 6.5f, 0, Mathf.Tau, 10, Ink, 1f);
                Color? vein = n.Def switch { "copper_ore" => new Color(0.9f, 0.52f, 0.25f), "iron_ore" => new Color(0.55f, 0.3f, 0.28f), _ => null };
                if (vein is { } v)
                    foreach (var off in new Vector2[] { new(-3, -1), new(2, -2), new(1, 3) }) DrawRect(new Rect2(mid + off, new Vector2(2, 2)), v);
            }
            Sprites?.DrawMarker(this, o);
        }
        // Damage pips once a node has been hit.
        if (s.Db.ResourceNodes.TryGetValue(n.Def, out var def) && n.Hp > 0 && n.Hp < def.Hp)
            DrawRect(new Rect2(o + new Vector2(2, 14), new Vector2(12f * n.Hp / def.Hp, 2)), Colors.Orange);
    }

    /// <summary>Draws the 4 Museum wing showcases derived from <see cref="Farm.Sim.Museum.MuseumSystem.DeriveWings"/> inside the built Museum.</summary>
    private void DrawMuseumShowcases(GameSession s, Footprint area)
    {
        const int T = Atlas.TilePx;
        var ms = new Farm.Sim.Museum.MuseumState();
        ms.DonatedIds.UnionWith(s.Client.MuseumDonated);
        ms.ClaimedRewards.UnionWith(s.Client.MuseumClaimed);
        var wings = Farm.Sim.Museum.MuseumSystem.DeriveWings(s.Db, ms);
        var innerX = area.X + 1;
        var innerY = area.Y + 1;
        var halfW = Math.Max(1, (area.W - 2) / 2);
        var halfH = Math.Max(1, (area.H - 2) / 2);
        var font = ThemeDB.FallbackFont;

        for (var w = 0; w < wings.Count && w < 4; w++)
        {
            var wing = wings[w];
            var col = w % 2;
            var row = w / 2;
            var wx = innerX + col * halfW;
            var wy = innerY + row * halfH;
            var wingRect = new Rect2(wx * T, wy * T, halfW * T, halfH * T);
            DrawRect(wingRect.Grow(-1f), new Color(0.86f, 0.78f, 0.62f, 0.25f));
            DrawRect(wingRect.Grow(-1f), new Color(0.55f, 0.42f, 0.25f, 0.7f), false, 1f);
            if (font is not null)
                DrawString(font, wingRect.Position + new Vector2(2, 7), $"{wing.Percent}%", HorizontalAlignment.Left, -1, 6, Colors.White);

            var filled = wing.Vitrines.Where(v => v.Filled).ToList();
            for (var i = 0; i < filled.Count; i++)
            {
                var itemId = filled[i].ItemId;
                var sx = wx * T + 2 + (i % Math.Max(1, halfW)) * T;
                var sy = wy * T + 8 + (i / Math.Max(1, halfW)) * T;
                var caseRect = new Rect2(sx, sy, T - 4, T - 4);
                DrawRect(caseRect, new Color(0.28f, 0.22f, 0.16f, 0.65f));
                if (Sprites is null || !Sprites.TryDraw(this, $"item/{itemId}", caseRect))
                    DrawCircle(caseRect.GetCenter(), 3.5f, new Color(0.95f, 0.85f, 0.35f));
            }
        }
    }
}
