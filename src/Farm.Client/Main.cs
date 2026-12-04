using Farm.Protocol;
using Farm.Protocol.Client;
using Farm.Server;
using Farm.Sim;
using Farm.Sim.Content;
using Godot;

namespace Farm.Client;

public enum Tool { Till, Plant, Water, Harvest, PlaceStation, PlaceStockpile, Build }

/// <summary>
/// Client entry point (M1 Step 6). Solo: starts an integrated Farm.Server over the in-memory transport (same code path
/// as multiplayer). Network: <c>-- --connect host:port [--password pw]</c> via Godot ENet (direct IP / LAN).
/// Host-from-save: <c>-- --host [--host-save DIR] [--port N] [--max-players 1..4] [--password pw] [--server-config server.toml]</c>
/// runs the same integrated server plus an ENet listener so friends can <c>--connect</c> to you. Other flags:
/// <c>--content DIR</c>, <c>--name NAME</c>, <c>--dev</c> (extra starting goods), <c>--no-save</c>,
/// <c>--smoke</c> (headless CI check: see <see cref="Smoke"/>; combine with <c>--no-save</c>).
/// The Spike-0 interop check (<c>--spike-connect</c>) is preserved in <see cref="Spike"/>.
/// </summary>
public partial class Main : Node
{
    private GameSession? _s;
    private WorldView _world = null!;
    private EntityLayer _entities = null!;
    private Camera2D _camera = null!;
    private CanvasModulate _modulate = null!;
    private PointLight2D _lantern = null!;
    private Hud _hud = null!;
    private Tool _tool = Tool.Till;
    private RoofLayer _roofs = null!;
    private int _cropPick, _stationPick, _buildingPick;
    private string[] _buildings = [];
    private InteractTarget? _lastTarget;
    /// <summary>Plant-tool entry that plants a tree sapling instead of a crop.</summary>
    private const string Sapling = "sapling";
    private string[] _crops = [];
    private string[] _stations = [];
    private const int StockpileEdge = 3;
    private Smoke? _smoke;

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        if (args.Contains("--spike-connect")) { AddChild(new Spike()); return; }

        string? Opt(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        var db = ContentLoader.LoadDirectory(Opt("--content") ?? FindContentDir());
        _crops = db.Crops.Values.Where(c => c.Seed is not null).Select(c => c.Id).OrderBy(x => x, StringComparer.Ordinal).Append(Sapling).ToArray();
        _buildings = db.Buildings.Values.Where(b => !b.IsLandmark).Select(b => b.Id).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        _stations = db.Workstations.Keys.OrderBy(x => x, StringComparer.Ordinal).ToArray();

        var userDir = OS.GetUserDataDir();
        var secret = ClientIdentity.LoadOrCreate(userDir); // per-install secret; never logged or displayed
        var name = Opt("--name") ?? System.Environment.UserName;
        if (Opt("--connect") is { } addr)
        {
            var (host, port) = ParseEndpoint(addr);
            _s = GameSession.Network(db, secret, name, host, port, Opt("--password"));
        }
        else if (args.Contains("--host"))
        {
            var config = Opt("--server-config") is { } cfgPath ? ServerConfig.Load(cfgPath) : new ServerConfig();
            if (Opt("--port") is { } p) config = config with { Port = int.Parse(p) };
            if (Opt("--max-players") is { } mp) config = config with { MaxPlayers = Math.Clamp(int.Parse(mp), 1, 4) };
            if (Opt("--password") is { } pw) config = config with { Password = pw };
            var save = Opt("--host-save") ?? config.SavePath ?? Path.Combine(userDir, "saves", "hosted");
            _s = GameSession.Host(db, secret, name, save, config, args.Contains("--dev"));
            GD.Print($"hosting '{save}' on UDP {config.Port} for up to {config.MaxPlayers} players{(config.Password is null ? "" : " (password set)")}");
        }
        else
            _s = GameSession.Solo(db, secret, name, args.Contains("--no-save") ? null : Path.Combine(userDir, "saves", "solo"), args.Contains("--dev"));

        _modulate = new CanvasModulate();
        AddChild(_modulate);
        _world = new WorldView(); _world.Init(db);
        AddChild(_world);
        AddChild(new StructureLayer { Session = _s });
        _entities = new EntityLayer { Session = _s, ZIndex = 2 };
        AddChild(_entities);
        _roofs = new RoofLayer { Session = _s, ZIndex = 3 };
        AddChild(_roofs);
        AddChild(new NpcLayer { Session = _s, ZIndex = 3 }); // same layer as roofs, added later: NPCs stand in front
        _lantern = new PointLight2D { Texture = MakeLightTexture(), TextureScale = 1.6f, Energy = 0f, ZIndex = 3 };
        AddChild(_lantern);
        _camera = new Camera2D { Zoom = new Vector2(3, 3) };
        AddChild(_camera);
        _hud = new Hud(_s);
        AddChild(_hud);
        _hud.BlueprintPicked += id => { _buildingPick = Math.Max(0, Array.IndexOf(_buildings, id)); _tool = Tool.Build; UpdateToolText(); };
        UpdateToolText();
        if (args.Contains("--smoke")) _smoke = new Smoke(_s, _roofs, _hud);
    }

    /// <summary>"host", "host:port" or "[v6]:port"; port defaults to 7777.</summary>
    private static (string Host, int Port) ParseEndpoint(string s)
    {
        var i = s.LastIndexOf(':');
        if (i <= 0 || s.Count(c => c == ':') > 1 && !s.StartsWith('[')) return (s.Trim('[', ']'), 7777);
        return (s[..i].Trim('[', ']'), int.Parse(s[(i + 1)..]));
    }

    private static Texture2D MakeLightTexture()
    {
        var g = new Gradient { Colors = [new Color(1, 0.9f, 0.7f, 1), new Color(1, 0.9f, 0.7f, 0)], Offsets = [0f, 1f] };
        return new GradientTexture2D { Gradient = g, Fill = GradientTexture2D.FillEnum.Radial, FillFrom = new Vector2(0.5f, 0.5f), FillTo = new Vector2(1f, 0.5f), Width = 256, Height = 256 };
    }

    private static string FindContentDir()
    {
        for (var d = new DirectoryInfo(ProjectSettings.GlobalizePath("res://")); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "content", "items.json"))) return Path.Combine(d.FullName, "content");
        throw new DirectoryNotFoundException("content/ not found; pass -- --content DIR");
    }

    public override void _Process(double delta)
    {
        if (_s is null) return;
        var wish = (X: 0, Y: 0);
        if (Input.IsPhysicalKeyPressed(Key.D) || Input.IsPhysicalKeyPressed(Key.Right)) wish.X++;
        if (Input.IsPhysicalKeyPressed(Key.A) || Input.IsPhysicalKeyPressed(Key.Left)) wish.X--;
        if (Input.IsPhysicalKeyPressed(Key.S) || Input.IsPhysicalKeyPressed(Key.Down)) wish.Y++;
        if (Input.IsPhysicalKeyPressed(Key.W) || Input.IsPhysicalKeyPressed(Key.Up)) wish.Y--;
        if (_smoke is not null) wish = _smoke.Wish;
        _s.Wish = wish;
        _s.Frame(delta);
        if (_smoke?.Step(delta) is { } code) { GetTree().Quit(code); return; }
        if (!_s.Ready) return;

        _world.Sync(_s.Client);
        var (lx, ly) = _s.LocalPosition;
        var pos = new Vector2((float)(lx * GameSession.PxPerUnit), (float)(ly * GameSession.PxPerUnit));
        _camera.Position = pos;
        _lantern.Position = pos;

        // Day/night from the replicated world clock.
        var amb = DayNight.Ambient(_s.Client.ClockTickOfDay);
        _modulate.Color = new Color(amb.R, amb.G, amb.B);
        _lantern.Energy = 1f - DayNight.Daylight(_s.Client.ClockTickOfDay);

        var h = HoverTile();
        _entities.Hover = h;
        _entities.Ghost = _tool switch
        {
            Tool.PlaceStation => GhostFor(_stations[_stationPick], h),
            Tool.PlaceStockpile => (StockpileEdge, StockpileEdge, true),
            _ => (1, 1, true),
        };
        _roofs.Blueprint = _tool == Tool.Build && _buildings.Length > 0 ? BlueprintAt(h) : null;
    }

    private (Footprint, bool) BlueprintAt((int X, int Y) h)
    {
        var def = _buildings[_buildingPick];
        var size = _s!.Db.Buildings[def].Footprint;
        return (new Footprint(h.X, h.Y, size[0], size[1]), ConstructionView.BlueprintProblem(_s.Client, _s.Db, def, h.X, h.Y) is null);
    }

    private (int, int, bool) GhostFor(string def, (int X, int Y) h)
    {
        var size = _s!.Db.Workstations[def].Size;
        return (size[0], size[1], true);
    }

    private (int X, int Y) HoverTile()
    {
        var m = _entities.GetGlobalMousePosition();
        return ((int)Mathf.Floor(m.X / Atlas.TilePx), (int)Mathf.Floor(m.Y / Atlas.TilePx));
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (_s is not { Ready: true }) return;
        if (e is InputEventKey { Pressed: true, Echo: false } k)
        {
            switch (k.Keycode)
            {
                case Key.Key1: _tool = Tool.Till; break;
                case Key.Key2: _tool = Tool.Plant; break;
                case Key.Key3: _tool = Tool.Water; break;
                case Key.Key4: _tool = Tool.Harvest; break;
                case Key.Key5: _tool = Tool.PlaceStation; break;
                case Key.Key6: _tool = Tool.PlaceStockpile; break;
                case Key.Q: Cycle(-1); break;
                case Key.E: Cycle(+1); break;
                case Key.Key7: _tool = Tool.Build; break;
                case Key.F: OpenNearest(); break;
                case Key.H: _s.Send(new RespawnIntent(), "Return to bed"); break;
                case Key.M: _hud.Open(_hud.OpenKind == PanelKind.Merchant ? PanelKind.None : PanelKind.Merchant, 0); break;
                case Key.L: ToggleLedger(); break;
                case Key.Escape: _hud.Close(); break;
            }
            UpdateToolText();
        }
        else if (e is InputEventMouseButton { Pressed: true } mb)
        {
            var h = HoverTile();
            if (mb.ButtonIndex == MouseButton.Left) { if (Townsfolk.At(_s.Client, _s.Db, h.X, h.Y) is { } npc) Open(npc); else UseTool(h); }
            else if (mb.ButtonIndex == MouseButton.Right) OpenAt(h);
        }
    }

    /// <summary>Town Ledger is a view gate: only openable once <c>town_ledger</c> is unlocked (the systems it edits run from day 1).</summary>
    private void ToggleLedger()
    {
        if (!_s!.Client.HasTech(Farm.Sim.Economy.Tech.TownLedger)) { _s.LastMessage = "Town Ledger locked: buy it from the merchant (M)."; return; }
        _hud.Open(_hud.OpenKind == PanelKind.Ledger ? PanelKind.None : PanelKind.Ledger, 0);
    }

    private void Cycle(int dir)
    {
        if (_tool == Tool.Plant && _crops.Length > 0) _cropPick = (_cropPick + dir + _crops.Length) % _crops.Length;
        else if (_tool == Tool.PlaceStation && _stations.Length > 0) _stationPick = (_stationPick + dir + _stations.Length) % _stations.Length;
        else if (_tool == Tool.Build && _buildings.Length > 0) _buildingPick = (_buildingPick + dir + _buildings.Length) % _buildings.Length;
    }

    private void UpdateToolText() => _hud.ToolText = _tool switch
    {
        Tool.Till => "Till",
        Tool.Plant => $"Plant {(_crops.Length > 0 ? _crops[_cropPick] : "-")} (Q/E)",
        Tool.Water => "Water",
        Tool.Harvest => "Harvest",
        Tool.PlaceStation => $"Place {_stations[_stationPick]} (Q/E)",
        Tool.Build => $"Build {(_buildings.Length > 0 ? _s!.Db.Buildings[_buildings[_buildingPick]].Name : "-")} (Q/E)",
        _ => $"Place stockpile {StockpileEdge}x{StockpileEdge}",
    };

    private void UseTool((int X, int Y) h)
    {
        var s = _s!;
        // Clicking a tree or rock chops/mines it, whatever farming tool is selected.
        if (s.Client.ResourceNodes.FirstOrDefault(n => n.X == h.X && n.Y == h.Y) is { } node)
        {
            s.Send(new GatherNodeIntent { NodeId = node.Id }, "Gather");
            return;
        }
        switch (_tool)
        {
            case Tool.Till: s.Send(new TillIntent { X = h.X, Y = h.Y }, "Till"); break;
            case Tool.Plant when _crops[_cropPick] == Sapling: s.Send(new PlantSaplingIntent { X = h.X, Y = h.Y }, "Plant sapling"); break;
            case Tool.Plant: s.Send(new PlantIntent { X = h.X, Y = h.Y, CropId = _crops[_cropPick] }, "Plant"); break;
            case Tool.Build: if (_buildings.Length > 0) s.Send(new PlaceSiteIntent { Def = _buildings[_buildingPick], X = h.X, Y = h.Y }, "Place blueprint"); break;
            case Tool.Water: s.Send(new WaterIntent { X = h.X, Y = h.Y }, "Water"); break;
            case Tool.Harvest: s.Send(new HarvestIntent { X = h.X, Y = h.Y }, "Harvest"); break;
            case Tool.PlaceStation: s.Send(new PlaceStationIntent { Def = _stations[_stationPick], X = h.X, Y = h.Y }, "Place station"); break;
            case Tool.PlaceStockpile: s.Send(new PlaceStockpileIntent { X = h.X, Y = h.Y, W = StockpileEdge, H = StockpileEdge }, "Place stockpile"); break;
        }
    }

    private void OpenAt((int X, int Y) t)
    {
        if (Interaction.At(_s!.Client, _s.Db, t.X, t.Y) is { } target) Open(target);
    }

    /// <summary>Opens the closest thing in reach; pressing again moves on to the next one.</summary>
    private void OpenNearest()
    {
        var s = _s!;
        var current = _hud.OpenKind == PanelKind.None ? null : _lastTarget;
        if (Interaction.Next(Interaction.Reachable(s.Client, s.Db), current) is { } next) Open(next); else _hud.Close();
    }

    private void Open(InteractTarget t)
    {
        _lastTarget = t;
        _hud.Open(t.Kind switch
        {
            TargetKind.Station => PanelKind.Station,
            TargetKind.Stockpile => PanelKind.Stockpile,
            TargetKind.Bed => PanelKind.Bed,
            TargetKind.Npc => PanelKind.Npc,
            _ => PanelKind.Site,
        }, t.Id);
    }

    public override void _ExitTree() => _s?.Dispose();
}
