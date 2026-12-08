using Farm.Protocol;
using Farm.Protocol.Client;
using Farm.Sim;
using Farm.Sim.Logistics;
using Godot;

namespace Farm.Client;

/// <summary>
/// One custom-draw node for everything that is not a tile: workstations, stockpile zones, workers and players.
/// (A handful of entities per screen; tiles and crops never become Nodes.)
/// </summary>
public partial class EntityLayer : Node2D
{
    public GameSession? Session { get; set; }
    public SpriteStore? Sprites { get; set; }

    public EntityLayer() => TextureFilter = TextureFilterEnum.Nearest;
    public (int X, int Y)? Hover { get; set; }
    public (int W, int H, bool Valid)? Ghost { get; set; }
    /// <summary>0..1 while an area tool is held, else null.</summary>
    public float? ChargeProgress { get; set; }
    /// <summary>The fully charged area; replaces the hover outline while set.</summary>
    public IReadOnlyList<AreaTile>? Area { get; set; }
    /// <summary>0..3 while the local player swings a tool, else null.</summary>
    public int? SwingFrame { get; set; }
    /// <summary>Raised once per evolution burst, with the creature's position in pixels.</summary>
    public event Action<Vector2>? Evolved;

    private static readonly Color Amber = new("f2a83b");
    private static readonly Color Refused = new("d1586a");
    private static readonly Color Ink = new("211c2b");
    private static readonly Color Cream = new("fff4d6");
    private static readonly float[] SwingDegrees = [-60, -20, 20, 60];

    private static readonly Dictionary<string, Color> StationColors = new()
    {
        ["well"] = new(0.35f, 0.55f, 0.9f), ["mill"] = new(0.75f, 0.65f, 0.45f), ["press"] = new(0.7f, 0.25f, 0.45f),
        ["hearth"] = new(0.85f, 0.4f, 0.2f), ["infuser"] = new(0.5f, 0.35f, 0.9f),
    };

    private const double BurstSeconds = 3.0;
    private readonly Dictionary<ulong, string> _lastStage = [];
    private readonly Dictionary<ulong, double> _bursts = []; // worker id -> seconds left

    // What the last redraw request saw.
    private bool _ready, _glowing;
    private object? _stockpiles, _stations, _workers, _players, _livestock, _insects;
    private List<WorkerLook> _workerLooks = [];
    private List<(int Slot, string Name)> _playerLooks = [];
    private List<Vector2> _positions = [], _sampled = [];
    private ((int X, int Y)? Hover, (int W, int H, bool Valid)? Ghost, float? Charge, int? Swing) _inputs;
    private AreaTile[]? _area;

    /// <summary>The fields of a worker that <see cref="_Draw"/> shows, apart from its sampled position.</summary>
    private readonly record struct WorkerLook(
        ulong Id, string Species, string Stage, string Name, string Activity, string CarryItem, int CarryN,
        string EligibleStage, string LeadingBranch, string KeepsakeItem);

    public override void _Process(double delta)
    {
        var bursting = _bursts.Count > 0; // the frame a burst expires still has to erase it
        TrackEvolutions(delta);
        var changed = TrackChanges();
        if (changed || bursting || _bursts.Count > 0 || _glowing) QueueRedraw();
    }

    /// <summary>True when something drawn differs from the previous call. Runs after Main has set this frame's inputs.</summary>
    private bool TrackChanges()
    {
        var ready = Session is { Ready: true };
        var changed = ready != _ready;
        _ready = ready;
        if (Session is not { Ready: true } s) return changed;
        var c = s.Client;

        // A StructureSync is only sent on change, so a reference check is enough.
        changed |= !ReferenceEquals(_stockpiles, c.Stockpiles) || !ReferenceEquals(_stations, c.Stations);
        (_stockpiles, _stations) = (c.Stockpiles, c.Stations);

        // Entity snapshots bring new lists 10 times a second even when idle: compare what is shown.
        if (!ReferenceEquals(_workers, c.Workers))
        {
            _workers = c.Workers;
            var looks = c.Workers.Select(w => new WorkerLook(w.Id, w.Species, w.Stage, w.Name, w.Activity, w.CarryItem, w.CarryN, w.EligibleStage, w.LeadingBranch, w.KeepsakeItem)).ToList();
            changed |= !looks.SequenceEqual(_workerLooks);
            _workerLooks = looks;
            _glowing = looks.Any(w => !string.IsNullOrEmpty(w.EligibleStage));
        }
        if (!ReferenceEquals(_players, c.Players))
        {
            _players = c.Players;
            var looks = c.Players.Select(p => (p.Slot, p.Name)).ToList();
            changed |= !looks.SequenceEqual(_playerLooks);
            _playerLooks = looks;
        }
        changed |= !ReferenceEquals(_livestock, c.Livestock) || !ReferenceEquals(_insects, c.Insects);
        (_livestock, _insects) = (c.Livestock, c.Insects);

        var tick = s.Clock?.Tick ?? 0;
        _sampled.Clear();
        _sampled.Add(Pixels(s.LocalPosition));
        foreach (var w in c.Workers)
            if (w.Activity != Activities.ErrandAway && s.Workers.Sample(w.Id, tick) is { } p) _sampled.Add(Pixels(p));
        foreach (var pl in c.Players)
            if (pl.Slot != c.Slot && s.Players.Sample(pl.Slot, tick) is { } p) _sampled.Add(Pixels(p));
        changed |= !_sampled.SequenceEqual(_positions);
        (_positions, _sampled) = (_sampled, _positions);

        var inputs = (Hover, Ghost, ChargeProgress, SwingFrame);
        changed |= inputs != _inputs;
        _inputs = inputs;
        // Main rebuilds the area list every frame, so compare its content.
        if (Area is null ? _area is not null : _area is null || !Area.SequenceEqual(_area))
        {
            changed = true;
            _area = Area?.ToArray();
        }
        return changed;
    }

    private static Vector2 Pixels((double X, double Y) p) => new((float)(p.X * GameSession.PxPerUnit), (float)(p.Y * GameSession.PxPerUnit));

    public override void _Draw()
    {
        if (Session is not { Ready: true } s) return;
        var font = ThemeDB.FallbackFont;
        const int T = Atlas.TilePx;

        foreach (var z in s.Client.Stockpiles)
        {
            var r = new Rect2(z.X * T, z.Y * T, z.W * T, z.H * T);
            DrawRect(r, new Color(0.9f, 0.8f, 0.3f, 0.18f));
            DrawRect(r, new Color(0.9f, 0.8f, 0.3f, 0.8f), false, 1f);
            var n = z.Items.Sum(i => i.N);
            if (n > 0) DrawString(font, r.Position + new Vector2(2, 10), n.ToString(), HorizontalAlignment.Left, -1, 8, Colors.White);
        }
        foreach (var st in s.Client.Stations)
        {
            var size = s.Db.Workstations.TryGetValue(st.Def, out var d) ? d.Size : [2, 2];
            var r = new Rect2(st.X * T, st.Y * T, size[0] * T, size[1] * T);
            if (Sprites is null || !Sprites.TryDraw(this, $"station/{st.Def}", r))
            {
                DrawRect(r, StationColors.GetValueOrDefault(st.Def, Colors.Gray));
                DrawRect(r, Colors.Black, false, 1f);
                DrawString(font, r.Position + new Vector2(2, 9), st.Def, HorizontalAlignment.Left, -1, 7, Colors.White);
                Sprites?.DrawMarker(this, r.Position);
            }
            if (st.Run.Length > 0)
            {
                DrawRect(new Rect2(r.Position.X + 2, r.End.Y - 5, (r.Size.X - 4) * st.RunPercent / 100f, 3), Colors.LimeGreen);
            }
            if (st.Output.Count > 0) DrawCircle(r.End - new Vector2(4, r.Size.Y - 4), 2.5f, Colors.Yellow);
        }

        DrawShrine(s, s.Client.Workers.Any(w => !string.IsNullOrEmpty(w.EligibleStage)));

        var tick = s.Clock?.Tick ?? 0;
        foreach (var w in s.Client.Workers)
        {
            if (w.Activity == Activities.ErrandAway) continue;
            if (s.Workers.Sample(w.Id, tick) is not { } p) continue;
            var pos = Pixels(p);
            var fp = new Rect2(pos.X - T / 2f, pos.Y - T / 2f, T, T);
            Sprites?.DrawShadow(this, new Vector2(pos.X, fp.End.Y - 1f));
            var speciesKey = SpriteCatalog.SpeciesKey(s.Db, w.Species, w.Stage);
            if (Sprites is null || !Sprites.TryDraw(this, speciesKey, fp))
            {
                var col = w.Species switch { "treant" => new Color(0.3f, 0.7f, 0.3f), "lantern_moth" => new Color(0.95f, 0.85f, 0.4f), _ => new Color(0.55f, 0.55f, 0.6f) };
                DrawCircle(pos, 5f, col);
                DrawArc(pos, 5f, 0, Mathf.Tau, 12, Colors.Black, 1f);
                Sprites?.DrawMarker(this, fp.Position);
            }
            var tag = w.Activity == "working" ? "" : $" ({w.Activity})";
            DrawString(font, pos + new Vector2(-14, -8), w.Name + tag, HorizontalAlignment.Left, -1, 6, Colors.White);
            if (w.CarryN > 0)
            {
                var carryRect = new Rect2(pos.X - T / 2f, pos.Y + 4f, T, T);
                if (Sprites is not null && Sprites.TryDraw(this, $"item/{w.CarryItem}", carryRect))
                    DrawString(font, pos + new Vector2(6, 16), $"x{w.CarryN}", HorizontalAlignment.Left, -1, 6, Colors.White);
                else
                {
                    DrawString(font, pos + new Vector2(-6, 12), $"{w.CarryItem} x{w.CarryN}", HorizontalAlignment.Left, -1, 6, Colors.White);
                    Sprites?.DrawMarker(this, pos + new Vector2(-14, 5));
                }
            }
            var icon = EvolutionIcons.For(w.EligibleStage, w.LeadingBranch);
            if (icon != EvolutionIcon.None) DrawEvolutionIcon(pos, icon);
            if (!string.IsNullOrEmpty(w.KeepsakeItem))
            {
                var ksRect = new Rect2(pos.X + 4f, pos.Y - 7f, T, T);
                if (Sprites is null || !Sprites.TryDraw(this, $"item/{w.KeepsakeItem}", ksRect))
                {
                    if (KeepsakeView.Tint(s.Db, w.KeepsakeItem) is { } keepsake)
                    {
                        DrawKeepsakeIcon(pos, keepsake);
                        Sprites?.DrawMarker(this, pos + new Vector2(5, -3));
                    }
                }
            }
            if (_bursts.TryGetValue(w.Id, out var left)) DrawBurst(pos, left);
        }
        foreach (var lv in s.Client.Livestock)
        {
            var pos = new Vector2((lv.X + 0.5f) * T, (lv.Y + 0.5f) * T);
            var fp = new Rect2(pos.X - T / 2f, pos.Y - T / 2f, T, T);
            Sprites?.DrawShadow(this, new Vector2(pos.X, fp.End.Y - 1f));
            if (Sprites is null || !Sprites.TryDraw(this, $"livestock/{lv.Species}", fp))
                Sprites?.DrawMarker(this, fp.Position);
        }
        foreach (var ins in s.Client.Insects)
        {
            var pos = new Vector2((ins.X + 0.5f) * T, (ins.Y + 0.5f) * T);
            var fp = new Rect2(pos.X - T / 2f, pos.Y - T / 2f, T, T);
            if (Sprites is null || !Sprites.TryDraw(this, $"item/{ins.InsectId}", fp))
                Sprites?.DrawMarker(this, fp.Position);
        }
        foreach (var pl in s.Client.Players)
        {
            if (pl.Slot == s.Client.Slot) continue;
            if (s.Players.Sample(pl.Slot, tick) is not { } p) continue;
            var pos = Pixels(p);
            var fp = new Rect2(pos.X - T / 2f, pos.Y - T / 2f, T, T);
            DrawMountCaveHalo(s, pl.MountedId, (int)(p.X / WorldConstants.SubTile), (int)(p.Y / WorldConstants.SubTile), pos);
            Sprites?.DrawShadow(this, new Vector2(pos.X, fp.End.Y - 1f));
            if (!string.IsNullOrEmpty(pl.MountedId))
                Sprites?.TryDraw(this, $"mount/{pl.MountedId}", fp);
            if (Sprites is null || !Sprites.TryDraw(this, "player/farmer", fp))
            {
                DrawCircle(pos, 5.5f, new Color(0.9f, 0.5f, 0.2f));
                Sprites?.DrawMarker(this, fp.Position);
            }
            DrawString(font, pos + new Vector2(-14, -8), pl.Name, HorizontalAlignment.Left, -1, 7, Colors.White);
        }
        var lp = Pixels(s.LocalPosition);
        var lfp = new Rect2(lp.X - T / 2f, lp.Y - T / 2f, T, T);
        DrawMountCaveHalo(s, s.Client.MountedId, (int)(s.LocalPosition.X / WorldConstants.SubTile), (int)(s.LocalPosition.Y / WorldConstants.SubTile), lp);
        Sprites?.DrawShadow(this, new Vector2(lp.X, lfp.End.Y - 1f));
        if (!string.IsNullOrEmpty(s.Client.MountedId))
            Sprites?.TryDraw(this, $"mount/{s.Client.MountedId}", lfp);
        if (Sprites is null || !Sprites.TryDraw(this, "player/farmer", lfp))
        {
            DrawCircle(lp, 5.5f, new Color(0.25f, 0.55f, 0.95f));
            DrawArc(lp, 5.5f, 0, Mathf.Tau, 12, Colors.White, 1f);
            Sprites?.DrawMarker(this, lfp.Position);
        }
        if (SwingFrame is { } frame) DrawSwing(lp, frame);

        if (Area is { } area)
        {
            foreach (var a in area)
            {
                var r = new Rect2(a.X * T, a.Y * T, T, T).Grow(-0.5f);
                var ok = a.State == AreaTileState.Ok;
                if (ok) DrawRect(r, new Color(Amber, 0.25f));
                DrawRect(r, ok ? Amber : Refused, false, 1f);
            }
        }
        else if (Hover is { } h)
        {
            var (gw, gh, valid) = Ghost ?? (1, 1, true);
            DrawHighlight(new Rect2(h.X * T, h.Y * T, gw * T, gh * T), valid);
            if (ChargeProgress is { } charge) DrawRect(new Rect2(h.X * T, h.Y * T - 4, T * charge, 2), Colors.Yellow);
        }
    }

    /// <summary>A 1 px outline just inside the footprint, ringed by 1 px of ink just outside it.</summary>
    private void DrawHighlight(Rect2 footprint, bool valid)
    {
        DrawRect(footprint.Grow(0.5f), Ink, false, 1f);
        DrawRect(footprint.Grow(-0.5f), valid ? Amber : Refused, false, 1f);
    }

    /// <summary>A 6 px stroke beside the local player, sweeping across the direction of the hovered tile.</summary>
    private void DrawSwing(Vector2 playerPos, int frame)
    {
        var aim = Hover is { } h ? new Vector2(h.X + 0.5f, h.Y + 0.5f) * Atlas.TilePx - playerPos : Vector2.Down;
        var dir = Vector2.Right.Rotated(aim.Angle() + Mathf.DegToRad(SwingDegrees[Math.Clamp(frame, 0, SwingDegrees.Length - 1)]));
        DrawLine(playerPos + dir * 7, playerPos + dir * 13, Cream, 1.5f);
    }

    /// <summary>Starts a burst when a known worker reports a new stage; this also covers other players' rituals.</summary>
    private void TrackEvolutions(double delta)
    {
        if (Session is not { Ready: true } s) return;
        foreach (var (id, left) in _bursts.ToList())
        {
            if (left <= delta) _bursts.Remove(id);
            else _bursts[id] = left - delta;
        }
        var present = new HashSet<ulong>();
        foreach (var w in s.Client.Workers)
        {
            present.Add(w.Id);
            if (string.IsNullOrEmpty(w.Stage)) continue;
            // A first sighting has no previous stage, so it never bursts.
            var evolved = _lastStage.TryGetValue(w.Id, out var last) && last != w.Stage;
            _lastStage[w.Id] = w.Stage;
            if (!evolved) continue;
            _bursts[w.Id] = BurstSeconds;
            var at = s.Workers.Sample(w.Id, s.Clock?.Tick ?? 0)
                ?? ((w.X + 0.5) * WorldConstants.SubTile, (w.Y + 0.5) * WorldConstants.SubTile);
            Evolved?.Invoke(Pixels(at));
        }
        foreach (var id in _lastStage.Keys)
        {
            if (present.Contains(id)) continue;
            _lastStage.Remove(id);
            _bursts.Remove(id);
        }
    }

    /// <summary>The Grove Shrine is not replicated: its position is a world constant.</summary>
    private void DrawShrine(GameSession s, bool glowing)
    {
        const int T = Atlas.TilePx;
        var r = new Rect2(Landmarks.GroveShrineX * T, Landmarks.GroveShrineY * T, T, T);
        var c = r.GetCenter();
        if (glowing)
        {
            var pulse = 0.5f + 0.5f * Mathf.Sin(Time.GetTicksMsec() / 1000f * 3f);
            DrawCircle(c, T * (0.9f + 0.35f * pulse), new Color(0.6f, 1f, 0.7f, 0.15f + 0.2f * pulse));
        }
        if (Sprites is null || !Sprites.TryDraw(this, "landmark/grove_shrine", r))
        {
            DrawRect(r, new Color(0.45f, 0.5f, 0.45f));
            DrawRect(r, Colors.Black, false, 1f);
            DrawColoredPolygon([c + new Vector2(0, -5), c + new Vector2(4, 0), c + new Vector2(0, 5), c + new Vector2(-4, 0)], new Color(0.55f, 0.85f, 0.55f));
            Sprites?.DrawMarker(this, r.Position);
        }
        DrawString(ThemeDB.FallbackFont, new Vector2(c.X - 30, r.Position.Y - 3), "Grove Shrine", HorizontalAlignment.Center, 60, 6, Colors.White);
    }

    private void DrawEvolutionIcon(Vector2 workerPos, EvolutionIcon icon)
    {
        var rgb = EvolutionIcons.Tint(icon);
        var tint = new Color(rgb.R, rgb.G, rgb.B);
        var c = workerPos + new Vector2(0, -19); // clear of the name tag, whose baseline is at -8
        switch (icon)
        {
            case EvolutionIcon.Sparkle:
                DrawStar(c, 4.5f, tint);
                break;
            case EvolutionIcon.OakLeaf:
                DrawColoredPolygon(
                [
                    c + new Vector2(0, -4.5f), c + new Vector2(2, -3), c + new Vector2(1.5f, -1.5f), c + new Vector2(3.5f, -0.5f),
                    c + new Vector2(2, 1), c + new Vector2(2.5f, 2.5f), c + new Vector2(0, 3), c + new Vector2(-2.5f, 2.5f),
                    c + new Vector2(-2, 1), c + new Vector2(-3.5f, -0.5f), c + new Vector2(-1.5f, -1.5f), c + new Vector2(-2, -3),
                ], tint);
                DrawLine(c + new Vector2(0, -2.5f), c + new Vector2(0, 4.5f), tint.Darkened(0.4f), 0.75f);
                break;
            case EvolutionIcon.BonsaiBlossom:
                for (var i = 0; i < 5; i++) DrawCircle(c + Vector2.Up.Rotated(i * Mathf.Tau / 5) * 2.8f, 1.7f, tint);
                break;
        }
    }

    /// <summary>The held keepsake, against the right side of the body: clear of the name, load and evolution icon.</summary>
    private void DrawKeepsakeIcon(Vector2 workerPos, DayNight.Rgb tint)
    {
        var c = workerPos + new Vector2(8, 1);
        DrawCircle(c, 2.5f, new Color(tint.R, tint.G, tint.B));
        DrawArc(c, 2.5f, 0, Mathf.Tau, 12, Colors.Black, 0.5f);
    }

    private void DrawStar(Vector2 c, float radius, Color color)
    {
        var points = new Vector2[8];
        for (var i = 0; i < points.Length; i++) points[i] = c + Vector2.Up.Rotated(i * Mathf.Tau / 8) * (i % 2 == 0 ? radius : radius * 0.3f);
        DrawColoredPolygon(points, color);
    }

    /// <summary>An expanding, fading ring of sparkles around a creature that just evolved.</summary>
    private void DrawBurst(Vector2 workerPos, double secondsLeft)
    {
        var t = 1f - (float)(secondsLeft / BurstSeconds);
        var color = new Color(1f, 0.95f, 0.6f, 1f - t);
        var radius = 6f + 22f * t;
        DrawArc(workerPos, radius, 0, Mathf.Tau, 32, color, 1f);
        for (var i = 0; i < 8; i++) DrawStar(workerPos + Vector2.Up.Rotated(i * Mathf.Tau / 8 + t) * radius, 3f, color);
    }

    /// <summary>Draws the warm cave light halo around any player riding a light-emitting mount (e.g. Lantern Beetle) inside a cave.</summary>
    private void DrawMountCaveHalo(GameSession s, string? mountId, int tx, int ty, Vector2 center)
    {
        if (string.IsNullOrEmpty(mountId)) return;
        var inCave = s.Client.Chunks.TryGetValue(ChunkCoord.FromTile(tx, ty), out var ch)
            && ch.Cells[Math.Clamp(ty % WorldConstants.ChunkSize, 0, WorldConstants.ChunkSize - 1) * WorldConstants.ChunkSize
                        + Math.Clamp(tx % WorldConstants.ChunkSize, 0, WorldConstants.ChunkSize - 1)].Cave;
        var radius = Farm.Sim.Mounts.MountRules.ActiveCaveLightRadius(s.Db, mountId, inCave);
        if (radius <= 0) return;
        var px = radius * Atlas.TilePx;
        DrawCircle(center, px, new Color(1f, 0.92f, 0.45f, 0.18f));
        DrawCircle(center, px * 0.55f, new Color(1f, 0.96f, 0.65f, 0.24f));
    }
}
