using Farm.Protocol.Client;
using Godot;

namespace Farm.Client;

/// <summary>Landmark NPCs and their landmark's favor dressing, drawn over the buildings and roofs.</summary>
public partial class NpcLayer : Node2D
{
    private readonly HashSet<string> _tech = [];
    private object? _buildings;
    private ulong _worldSeed;
    private double _spinTime;
    private bool _ready;

    public GameSession? Session { get; set; }
    public SpriteStore? Sprites { get; set; }

    public NpcLayer() => TextureFilter = TextureFilterEnum.Nearest;

    public override void _Process(double delta)
    {
        var ready = Session is { Ready: true };
        var changed = ready != _ready;
        _ready = ready;
        if (ready)
        {
            var c = Session!.Client;
            changed |= !ReferenceEquals(_buildings, c.Buildings) || _worldSeed != c.WorldSeed;
            _buildings = c.Buildings;
            _worldSeed = c.WorldSeed;
            // The client refills its tech set in place, so compare the contents.
            if (!_tech.SetEquals(c.Tech))
            {
                _tech.Clear();
                _tech.UnionWith(c.Tech);
                changed = true;
            }
            // Smooth spin animation for npc_spinning_seal at the Port.
            _spinTime += delta;
            changed = true;
        }
        if (changed) QueueRedraw();
    }

    public override void _Draw()
    {
        if (Session is not { Ready: true } s) return;
        var font = ThemeDB.FallbackFont;
        foreach (var (b, def) in Townsfolk.Present(s.Client, s.Db))
        {
            var r = StructureLayer.Pixels(new Footprint(b.X, b.Y, def.Footprint[0], def.Footprint[1]));
            DrawString(font, r.Position + new Vector2(1, -2), def.Name, HorizontalAlignment.Left, -1, 7, Colors.White);
            foreach (var unlock in Townsfolk.Dressing(s.Db, def.Npc!, s.Client.Tech)) DrawDressing(unlock, r);
            var (x, y) = Townsfolk.Spot(def, b.X, b.Y);
            DrawNpc(new Vector2((x + 0.5f) * Atlas.TilePx, (y + 1) * Atlas.TilePx), def.Npc!, font);
        }
        foreach (var (npcDef, nx, ny) in Townsfolk.PortNpcs(s.Client, s.Db))
        {
            var feet = new Vector2((nx + 0.5f) * Atlas.TilePx, (ny + 1) * Atlas.TilePx);
            var label = Townsfolk.Name(npcDef.Id);
            if (npcDef.Id == Farm.Sim.Fishing.SpinningSeal.NpcId)
                DrawSpinningSeal(feet, label, font);
            else
                DrawNpc(feet, npcDef.Id, font, label);
        }
    }

    private void DrawSpinningSeal(Vector2 feet, string label, Font font)
    {
        Sprites?.DrawShadow(this, feet);
        var center = new Vector2(feet.X, feet.Y - Atlas.TilePx / 2f);
        var angle = (float)((_spinTime * 3.5) % Mathf.Tau);
        var localRect = new Rect2(-Atlas.TilePx / 2f, -Atlas.TilePx / 2f, Atlas.TilePx, Atlas.TilePx);
        DrawSetTransform(center, angle);
        if (Sprites is null || !Sprites.TryDraw(this, "npc/npc_spinning_seal", localRect))
        {
            DrawCircle(Vector2.Zero, 6f, new Color(0.55f, 0.62f, 0.72f));
            DrawArc(Vector2.Zero, 6f, 0, Mathf.Tau, 12, Colors.Black, 1f);
            Sprites?.DrawMarker(this, localRect.Position);
        }
        DrawSetTransform(Vector2.Zero, 0f);
        DrawString(font, feet + new Vector2(-24, 8), label, HorizontalAlignment.Left, -1, 6, Colors.White);
    }

    /// <summary>Fixed landmark dressing for decor favor rewards (M2 spec §5): placeholder shapes at set spots on the footprint.</summary>
    private void DrawDressing(string unlock, Rect2 landmark)
    {
        if (unlock == "market_awning")
        {
            const int stripes = 8;
            var w = landmark.Size.X / stripes;
            for (var i = 0; i < stripes; i++)
                DrawRect(new Rect2(landmark.Position.X + i * w, landmark.Position.Y + 12, w, 8), i % 2 == 0 ? new Color(0.85f, 0.25f, 0.2f) : Colors.White);
        }
        else if (unlock == "bonsai_pot")
        {
            var foot = new Vector2(landmark.Position.X + 14, landmark.End.Y - 3);
            DrawRect(new Rect2(foot.X - 6, foot.Y - 6, 12, 6), new Color(0.65f, 0.35f, 0.2f));
            DrawRect(new Rect2(foot.X - 1, foot.Y - 12, 2, 6), new Color(0.35f, 0.22f, 0.12f));
            DrawCircle(foot - new Vector2(0, 15), 5f, new Color(0.2f, 0.5f, 0.25f));
        }
    }

    /// <summary>NPC sprite standing on <paramref name="feet"/>.</summary>
    private void DrawNpc(Vector2 feet, string npc, Font font, string? labelOverride = null)
    {
        Sprites?.DrawShadow(this, feet);
        var fp = new Rect2(feet.X - Atlas.TilePx / 2f, feet.Y - Atlas.TilePx, Atlas.TilePx, Atlas.TilePx);
        if (Sprites is null || !Sprites.TryDraw(this, $"npc/{npc}", fp))
        {
            var robe = Townsfolk.ShopOf(npc) switch
            {
                ShopKind.Market => new Color(0.75f, 0.3f, 0.2f), ShopKind.Smithy => new Color(0.3f, 0.3f, 0.35f),
                ShopKind.Botanist => new Color(0.2f, 0.55f, 0.35f), _ => Colors.Gray,
            };
            var body = new Rect2(feet.X - 5, feet.Y - 14, 10, 13);
            DrawRect(body, robe);
            DrawRect(body, Colors.Black, false, 1f);
            DrawCircle(feet - new Vector2(0, 19), 5f, new Color(0.93f, 0.76f, 0.6f));
            DrawArc(feet - new Vector2(0, 19), 5f, 0, Mathf.Tau, 12, Colors.Black, 1f);
            Sprites?.DrawMarker(this, fp.Position);
        }
        DrawString(font, feet + new Vector2(-24, 8), labelOverride ?? Townsfolk.Name(npc), HorizontalAlignment.Left, -1, 6, Colors.White);
    }
}
