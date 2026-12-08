using Farm.Protocol;
using Farm.Protocol.Client;
using Godot;

namespace Farm.Client;

/// <summary>
/// Everything drawn above entities: building roofs (lifted and faded while the local player is inside the footprint),
/// construction progress bars and the blueprint placement preview.
/// </summary>
public partial class RoofLayer : Node2D
{
    private static readonly Color Ink = new("211c2b");
    private readonly Dictionary<ulong, float> _openness = [];
    private List<RoofedStructure> _roofs = [];
    private object? _sites;
    private (Footprint Area, bool Valid)? _blueprint;

    public GameSession? Session { get; set; }
    public SpriteStore? Sprites { get; set; }

    public RoofLayer() => TextureFilter = TextureFilterEnum.Nearest;
    /// <summary>Blueprint under the cursor while the build tool is selected.</summary>
    public (Footprint Area, bool Valid)? Blueprint
    {
        get => _blueprint;
        set
        {
            if (Nullable.Equals(_blueprint, value)) return;
            _blueprint = value;
            QueueRedraw();
        }
    }

    /// <summary>0 (roof on) .. 1 (lifted) for a structure, or null when it has no roof.</summary>
    public float? Openness(ulong id) => _openness.TryGetValue(id, out var v) ? v : null;

    public override void _Process(double delta)
    {
        if (Session is not { Ready: true } s) return;
        var (lx, ly) = s.LocalPosition;
        var tx = (int)Math.Floor(lx / Farm.Sim.WorldConstants.SubTile);
        var ty = (int)Math.Floor(ly / Farm.Sim.WorldConstants.SubTile);
        var roofs = ConstructionView.Roofed(s.Client, s.Db).ToList();
        // Sites carry the progress bars and labels.
        var changed = !roofs.SequenceEqual(_roofs) || !ReferenceEquals(_sites, s.Client.Sites);
        _roofs = roofs;
        _sites = s.Client.Sites;
        foreach (var gone in _openness.Keys.Where(k => _roofs.All(r => r.Id != k)).ToList()) _openness.Remove(gone);
        foreach (var r in _roofs)
        {
            var inside = r.Area.Contains(tx, ty);
            // A roof seen for the first time starts in its resting state, so nothing animates on join.
            var known = _openness.TryGetValue(r.Id, out var v);
            var next = known ? RoofFade.Step(v, inside, delta) : inside ? 1f : 0f;
            changed |= !known || next != v;
            _openness[r.Id] = next;
        }
        if (changed) QueueRedraw();
    }

    public override void _Draw()
    {
        if (Session is not { Ready: true } s) return;
        var font = ThemeDB.FallbackFont;
        foreach (var roof in _roofs) DrawRoof(roof, _openness.GetValueOrDefault(roof.Id));

        foreach (var site in s.Client.Sites)
        {
            var r = StructureLayer.Pixels(ConstructionView.Area(site));
            var name = s.Db.Buildings.TryGetValue(site.Def, out var d) ? d.Name : site.Def;
            var label = site.Started ? name : $"Ruin: {name} ({site.CharterFee}g)";
            DrawString(font, r.Position + new Vector2(1, -10), label, HorizontalAlignment.Left, -1, 6, Colors.White);
            if (!site.Started) continue;
            var (mat, work) = ConstructionView.Progress(site, s.Db);
            Bar(r.Position + new Vector2(0, -8), r.Size.X, mat, new Color(0.95f, 0.75f, 0.25f));
            Bar(r.Position + new Vector2(0, -4), r.Size.X, work, Colors.LimeGreen);
        }

        if (Blueprint is { } b)
        {
            var col = b.Valid ? new Color(0.45f, 0.7f, 1f) : new Color(1f, 0.3f, 0.3f);
            DrawRect(StructureLayer.Pixels(b.Area), new Color(col, 0.3f));
        }
    }

    private void Bar(Vector2 at, float width, float fraction, Color fill)
    {
        DrawRect(new Rect2(at, new Vector2(width, 3)), new Color(Ink, 0.85f));
        DrawRect(new Rect2(at, new Vector2(width * fraction, 3)), fill);
    }

    private void DrawRoof(RoofedStructure roof, float openness)
    {
        const int T = Atlas.TilePx;
        var a = RoofFade.Alpha(openness);
        var lift = RoofFade.Lift(openness);
        var key = $"building/{roof.Def}";
        if (Sprites is not null && Sprites.Has(key, "roof"))
        {
            var mod = roof.RunDown ? new Color(0.68f, 0.65f, 0.62f, a) : new Color(1f, 1f, 1f, a);
            for (var y = roof.Area.Y; y < roof.Area.Y + roof.Area.H; y++)
                for (var x = roof.Area.X; x < roof.Area.X + roof.Area.W; x++)
                    Sprites.TryDraw(this, key, new Rect2(x * T, y * T - lift, T, T), "roof", mod);
            return;
        }
        var r = StructureLayer.Pixels(roof.Area);
        r.Position -= new Vector2(0, lift);
        r.Size -= new Vector2(0, T / 2); // leave the front wall visible (3/4 view)
        var baseCol = roof.Def switch
        {
            "greenhouse" or "landmark_botanical" => new Color(0.6f, 0.85f, 0.8f),
            "workshop_shed" => new Color(0.45f, 0.34f, 0.24f),
            _ => new Color(0.72f, 0.3f, 0.24f),
        };
        if (roof.RunDown) baseCol = baseCol.Lerp(new Color(0.42f, 0.4f, 0.38f), 0.6f);
        DrawRect(r, new Color(baseCol, a));
        DrawRect(new Rect2(r.Position, new Vector2(r.Size.X, r.Size.Y / 2)), new Color(baseCol.Lightened(0.12f), a));
        for (var y = 6f; y < r.Size.Y; y += 6f) DrawLine(r.Position + new Vector2(0, y), r.Position + new Vector2(r.Size.X, y), new Color(baseCol.Darkened(0.2f), a), 1f);
        if (roof.RunDown)
        {
            DrawRect(new Rect2(r.Position + new Vector2(r.Size.X * 0.18f, r.Size.Y * 0.28f), new Vector2(14, 10)), new Color(Ink, a)); // roof hole
            DrawRect(new Rect2(r.Position + new Vector2(r.Size.X - 10, r.Size.Y - 18), new Vector2(8, 18)), new Color(0.25f, 0.45f, 0.22f, a)); // ivy
        }
        DrawRect(r, new Color(Ink, Math.Max(a, 0.35f)), false, 1f);
        if (a > 0.05f) Sprites?.DrawMarker(this, r.Position);
    }
}
