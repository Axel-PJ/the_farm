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
    public (int X, int Y)? Hover { get; set; }
    public (int W, int H, bool Valid)? Ghost { get; set; }
    /// <summary>0..1 while an area tool is held, else null.</summary>
    public float? ChargeProgress { get; set; }
    /// <summary>The fully charged area; replaces the hover outline while set.</summary>
    public IReadOnlyList<AreaTile>? Area { get; set; }

    private static readonly Dictionary<string, Color> StationColors = new()
    {
        ["well"] = new(0.35f, 0.55f, 0.9f), ["mill"] = new(0.75f, 0.65f, 0.45f), ["press"] = new(0.7f, 0.25f, 0.45f),
        ["hearth"] = new(0.85f, 0.4f, 0.2f), ["infuser"] = new(0.5f, 0.35f, 0.9f),
    };

    private const double BurstSeconds = 3.0;
    private readonly Dictionary<ulong, string> _lastStage = [];
    private readonly Dictionary<ulong, double> _bursts = []; // worker id -> seconds left

    public override void _Process(double delta)
    {
        TrackEvolutions(delta);
        QueueRedraw();
    }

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
            DrawRect(r, StationColors.GetValueOrDefault(st.Def, Colors.Gray));
            DrawRect(r, Colors.Black, false, 1f);
            DrawString(font, r.Position + new Vector2(2, 9), st.Def, HorizontalAlignment.Left, -1, 7, Colors.White);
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
            if (s.Workers.Sample(w.Id, tick) is not { } p) continue;
            var pos = new Vector2((float)(p.X * GameSession.PxPerUnit), (float)(p.Y * GameSession.PxPerUnit));
            var col = w.Species switch { "treant" => new Color(0.3f, 0.7f, 0.3f), "lantern_moth" => new Color(0.95f, 0.85f, 0.4f), _ => new Color(0.55f, 0.55f, 0.6f) };
            DrawCircle(pos, 5f, col);
            DrawArc(pos, 5f, 0, Mathf.Tau, 12, Colors.Black, 1f);
            var tag = w.Activity == "working" ? "" : $" ({w.Activity})";
            DrawString(font, pos + new Vector2(-14, -8), w.Name + tag, HorizontalAlignment.Left, -1, 6, Colors.White);
            if (w.CarryN > 0) DrawString(font, pos + new Vector2(-6, 12), $"{w.CarryItem} x{w.CarryN}", HorizontalAlignment.Left, -1, 6, Colors.White);
            var icon = EvolutionIcons.For(w.EligibleStage, w.LeadingBranch);
            if (icon != EvolutionIcon.None) DrawEvolutionIcon(pos, icon);
            if (KeepsakeView.Tint(s.Db, w.KeepsakeItem) is { } keepsake) DrawKeepsakeIcon(pos, keepsake);
            if (_bursts.TryGetValue(w.Id, out var left)) DrawBurst(pos, left);
        }
        foreach (var pl in s.Client.Players)
        {
            if (pl.Slot == s.Client.Slot) continue;
            if (s.Players.Sample(pl.Slot, tick) is not { } p) continue;
            var pos = new Vector2((float)(p.X * GameSession.PxPerUnit), (float)(p.Y * GameSession.PxPerUnit));
            DrawCircle(pos, 5.5f, new Color(0.9f, 0.5f, 0.2f));
            DrawString(font, pos + new Vector2(-14, -8), pl.Name, HorizontalAlignment.Left, -1, 7, Colors.White);
        }
        var (lx, ly) = s.LocalPosition;
        var lp = new Vector2((float)(lx * GameSession.PxPerUnit), (float)(ly * GameSession.PxPerUnit));
        DrawCircle(lp, 5.5f, new Color(0.25f, 0.55f, 0.95f));
        DrawArc(lp, 5.5f, 0, Mathf.Tau, 12, Colors.White, 1f);

        if (Area is { } area)
        {
            foreach (var a in area)
            {
                var r = new Rect2(a.X * T, a.Y * T, T, T).Grow(-0.5f);
                var ok = a.State == AreaTileState.Ok;
                if (ok) DrawRect(r, new Color(1, 1, 1, 0.25f));
                DrawRect(r, ok ? new Color(1, 1, 1, 0.9f) : new Color(1, 0.3f, 0.3f, 0.55f), false, 1f);
            }
        }
        else if (Hover is { } h)
        {
            var (gw, gh, valid) = Ghost ?? (1, 1, true);
            DrawRect(new Rect2(h.X * T, h.Y * T, gw * T, gh * T), valid ? new Color(1, 1, 1, 0.9f) : new Color(1, 0.3f, 0.3f, 0.9f), false, 1f);
            if (ChargeProgress is { } charge) DrawRect(new Rect2(h.X * T, h.Y * T - 4, T * charge, 2), Colors.Yellow);
        }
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
            if (_lastStage.TryGetValue(w.Id, out var last) && last != w.Stage) _bursts[w.Id] = BurstSeconds;
            _lastStage[w.Id] = w.Stage;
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
        DrawRect(r, new Color(0.45f, 0.5f, 0.45f));
        DrawRect(r, Colors.Black, false, 1f);
        DrawColoredPolygon([c + new Vector2(0, -5), c + new Vector2(4, 0), c + new Vector2(0, 5), c + new Vector2(-4, 0)], new Color(0.55f, 0.85f, 0.55f));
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
}
