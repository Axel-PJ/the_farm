using Farm.Protocol;
using Farm.Protocol.Client;
using Farm.Server;
using Farm.Sim;
using Farm.Sim.Content;
using Farm.Sim.Logistics;
using Farm.Sim.Save;
using Godot;

namespace Farm.Client;

public enum Tool { Till, Plant, Water, Harvest, PlaceStation, PlaceStockpile, Build, Lantern, FarmObject, Bomb, RemoveRail }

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
    /// <summary>Damped camera position in pixels; null until the first ready frame.</summary>
    private (double X, double Y)? _cameraAt;
    private CanvasModulate _modulate = null!;
    private PointLight2D _lantern = null!;
    private Hud _hud = null!;
    private Tool _tool = Tool.Till;
    private RoofLayer _roofs = null!;
    private int _cropPick, _stationPick, _buildingPick, _farmObjectPick;
    private ulong _cartLoadStopId;
    private string[] _buildings = [];
    private InteractTarget? _lastTarget;
    /// <summary>Plant-tool entry that plants a tree sapling instead of a crop.</summary>
    private const string Sapling = "sapling";
    private string[] _crops = [];
    private string[] _stations = [];
    private string[] _farmObjects = [];
    private const int StockpileEdge = 3;
    private Smoke? _smoke;
    private readonly AreaCharge _charge = new();
    private FxLayer _fx = null!;
    private SoundBank _sounds = null!;
    private StructureLayer _structures = null!;
    private SpriteStore _sprites = null!;
    /// <summary>Seconds since the last tool swing and since the last node impact; infinite until the first one.</summary>
    private double _swingAge = double.PositiveInfinity, _shakeAge = double.PositiveInfinity;
    private ulong _shakeNode;

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        if (args.Contains("--spike-connect")) { AddChild(new Spike()); return; }

        string? Opt(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        var db = ContentLoader.LoadDirectory(Opt("--content") ?? FindContentDir());
        _crops = db.Crops.Values.Where(c => c.Seed is not null).Select(c => c.Id).OrderBy(x => x, StringComparer.Ordinal).Append(Sapling).ToArray();
        _buildings = db.Buildings.Values.Where(b => !b.IsLandmark).Select(b => b.Id).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        _stations = db.Workstations.Keys
            .Where(k => !(db.FarmObjects.TryGetValue(k, out var fo) && fo.Kind is "hive" or "tapper" or "drill" or "fish_pond"))
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToArray();
        _farmObjects = db.FarmObjects.Keys.OrderBy(x => x, StringComparer.Ordinal).ToArray();

        var userDir = OS.GetUserDataDir();
        var secret = ClientIdentity.LoadOrCreate(userDir); // per-install secret; never logged or displayed
        var name = Opt("--name") ?? System.Environment.UserName;
        try
        {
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
                _s = GameSession.Solo(db, secret, name, args.Contains("--no-save") ? null : Path.Combine(userDir, "saves", "solo"), args.Contains("--dev"), args.Contains("--smoke"));
        }
        catch (SaveException e) // refused or unreadable save: say so on screen; _s stays null and nothing is written
        {
            ShowStartupError(e.Message);
            return;
        }

        _sprites = SpriteStore.Load(FindSpritesDir());
        _modulate = new CanvasModulate();
        AddChild(_modulate);
        _world = new WorldView(); _world.Init(db, _sprites);
        AddChild(_world);
        _structures = new StructureLayer { Session = _s, Sprites = _sprites, NodeShakePx = id => id == _shakeNode ? ImpactMotion.ShakeOffsetPx(_shakeAge) : 0 };
        AddChild(_structures);
        _entities = new EntityLayer { Session = _s, Sprites = _sprites, ZIndex = 2 };
        AddChild(_entities);
        _roofs = new RoofLayer { Session = _s, Sprites = _sprites, ZIndex = 3 };
        AddChild(_roofs);
        AddChild(new NpcLayer { Session = _s, Sprites = _sprites, ZIndex = 3 }); // same layer as roofs, added later: NPCs stand in front
        _fx = new FxLayer { ZIndex = 3 }; // added after roofs and NPCs: particles fly in front of both
        AddChild(_fx);
        _sounds = new SoundBank();
        AddChild(_sounds);
        _s.ToolUsed += () => _swingAge = 0;
        _s.Feedback += PlayFeedback;
        _entities.Evolved += at => _fx.Burst(ParticleKind.Confetti, at);
        _lantern = new PointLight2D { Texture = MakeLightTexture(), TextureScale = 1.6f, Energy = 0f, ZIndex = 3 };
        AddChild(_lantern);
        _camera = new Camera2D { Zoom = new Vector2(3, 3) };
        AddChild(_camera);
        _hud = new Hud(_s);
        AddChild(_hud);
        AddChild(new DebugOverlay());
        _hud.BlueprintPicked += id => { ResetPlacementState(); _buildingPick = Math.Max(0, Array.IndexOf(_buildings, id)); _tool = Tool.Build; UpdateToolText(); };
        _hud.FarmObjectPicked += id => { ResetPlacementState(); _farmObjectPick = Math.Max(0, Array.IndexOf(_farmObjects, id)); _tool = Tool.FarmObject; UpdateToolText(); };
        _hud.StationPicked += id => { ResetPlacementState(); _stationPick = Math.Max(0, Array.IndexOf(_stations, id)); _tool = Tool.PlaceStation; UpdateToolText(); };
        _hud.BombPicked += () => { ResetPlacementState(); _tool = Tool.Bomb; UpdateToolText(); };
        _hud.RemoveRailPicked += () => { ResetPlacementState(); _tool = Tool.RemoveRail; UpdateToolText(); };
        UpdateToolText();
        if (args.Contains("--smoke")) _smoke = new Smoke(_s, this, _world, _roofs, _hud, _sprites);
    }

    /// <summary>The server accepted a command: one sound, a burst on each tile and, for a tree or rock, the shake.</summary>
    private void PlayFeedback(FeedbackCue cue)
    {
        _sounds.Play(cue.Sound);
        foreach (var (x, y) in cue.Tiles)
            _fx.Burst(cue.Particles, new Vector2(x + 0.5f, y + 0.5f) * Atlas.TilePx);
        if (cue.ShakeNodeId is { } node) (_shakeNode, _shakeAge) = (node, 0);
    }

    private void ShowStartupError(string message)
    {
        GD.Print($"cannot start: {message}");
        var layer = new CanvasLayer();
        var label = new Label
        {
            Text = $"Cannot start.\n\n{message}",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        label.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect, margin: 32);
        layer.AddChild(label);
        AddChild(layer);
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

    private static string FindSpritesDir()
    {
        for (var d = new DirectoryInfo(ProjectSettings.GlobalizePath("res://")); d is not null; d = d.Parent)
        {
            var candidate = Path.Combine(d.FullName, "assets", "sprites");
            if (Directory.Exists(candidate)) return candidate;
        }
        return Path.Combine(ProjectSettings.GlobalizePath("res://"), "assets", "sprites");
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
        // Aged before the pump and the smoke step, so an effect they start is still at age 0 below.
        _swingAge += delta;
        _shakeAge += delta;
        _s.Frame(delta);
        if (_smoke?.Step(delta) is { } code) { GetTree().Quit(code); return; }
        if (!_s.Ready) { _charge.Cancel(); return; }

        _world.SetSeason(SeasonView.SeasonOfDay(_s.Client.ClockDay, _s.Db.Config.DaysPerSeason));
        _world.Sync(_s.Client);
        var (lx, ly) = _s.LocalPosition;
        var pos = new Vector2((float)(lx * GameSession.PxPerUnit), (float)(ly * GameSession.PxPerUnit));
        var cameraAt = _cameraAt is { } from ? RenderSmoothing.Damp(from, (pos.X, pos.Y), delta) : (pos.X, pos.Y);
        _cameraAt = cameraAt;
        _camera.Position = new Vector2((float)cameraAt.X, (float)cameraAt.Y);
        _lantern.Position = pos;

        // Day/night from the replicated world clock, plus Lantern Beetle cave halo when mounted in a cave.
        var amb = DayNight.Ambient(_s.Client.ClockTickOfDay);
        var (ptx, pty) = PredictedTile();
        var inCave = _s.Client.Chunks.TryGetValue(ChunkCoord.FromTile(ptx, pty), out var pChunk)
            && pChunk.Cells[Math.Clamp(pty % WorldConstants.ChunkSize, 0, WorldConstants.ChunkSize - 1) * WorldConstants.ChunkSize
                            + Math.Clamp(ptx % WorldConstants.ChunkSize, 0, WorldConstants.ChunkSize - 1)].Cave;
        var mountLightRadius = Farm.Sim.Mounts.MountRules.ActiveCaveLightRadius(_s.Db, _s.Client.MountedId, inCave);
        _modulate.Color = inCave ? new Color(amb.R * 0.45f, amb.G * 0.45f, amb.B * 0.52f) : new Color(amb.R, amb.G, amb.B);
        var baseEnergy = 1f - DayNight.Daylight(_s.Client.ClockTickOfDay);
        if (mountLightRadius > 0)
        {
            _lantern.Energy = MathF.Max(baseEnergy, 0.95f);
            _lantern.TextureScale = MathF.Max(1.6f, mountLightRadius * 0.5f);
        }
        else
        {
            _lantern.Energy = inCave ? MathF.Max(baseEnergy, 0.35f) : baseEnergy;
            _lantern.TextureScale = 1.6f;
        }

        // A release swallowed by the HUD or by losing window focus drops the charge rather than leaving it armed.
        if (_charge.Active && _smoke is null && !Input.IsMouseButtonPressed(MouseButton.Left)) _charge.Cancel();
        _charge.Advance(delta);

        var h = Aim();
        _entities.Hover = h;
        _entities.SwingFrame = ImpactMotion.SwingFrame(_swingAge);
        _structures.Shaking = _shakeAge < ImpactMotion.ShakeSeconds;
        _entities.ChargeProgress = _charge.Active ? (float)_charge.Progress : null;
        _entities.Area = _tool == Tool.Bomb
            ? BombPreviewAt(h)
            : _charge.Charged ? AreaTools.Preview(_s.Client, _s.Db, _charge.Action, _charge.CropId, h, PredictedTile()) : null;
        _entities.Ghost = _tool switch
        {
            Tool.PlaceStation when _stations.Length > 0 => GhostFor(_stations[_stationPick], h),
            Tool.PlaceStockpile => (StockpileEdge, StockpileEdge, true),
            Tool.FarmObject => (1, 1, true),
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

    /// <summary>The tile being aimed at: the one under the mouse (the smoke check has no mouse and picks its own).</summary>
    private (int X, int Y) Aim() => _smoke?.Aim ?? HoverTile();

    private (int X, int Y) PredictedTile() => _s!.Predictor is { } p
        ? (p.X / WorldConstants.SubTile, p.Y / WorldConstants.SubTile)
        : (_s.Client.TileX, _s.Client.TileY);

    public override void _UnhandledInput(InputEvent e)
    {
        if (_s is not { Ready: true }) return;
        if (e is InputEventKey { Pressed: true, Echo: false } k)
        {
            // Changing tool or opening something drops a held charge; movement keys keep it.
            if (k.Keycode is >= Key.Key1 and <= Key.Key9 or Key.B or Key.X or Key.Q or Key.E or Key.F or Key.G or Key.H or Key.K or Key.M or Key.L or Key.O or Key.Escape)
                ResetPlacementState();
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
                case Key.Key8: _tool = Tool.Lantern; break;
                case Key.Key9: _tool = Tool.FarmObject; break;
                case Key.B: _tool = Tool.Bomb; break;
                case Key.X: RemoveRailAt(Aim()); break;
                case Key.F: OpenNearest(); break;
                case Key.G: ToggleShrine(); break;
                case Key.K: _hud.Open(_hud.OpenKind == PanelKind.Masteries ? PanelKind.None : PanelKind.Masteries, 0); break;
                case Key.H: _s.Send(new RespawnIntent(), "Return to bed"); break;
                case Key.M: _hud.Open(_hud.OpenKind == PanelKind.Merchant ? PanelKind.None : PanelKind.Merchant, 0); break;
                case Key.L: ToggleLedger(); break;
                case Key.O: _hud.Open(_hud.OpenKind == PanelKind.FarmObjects ? PanelKind.None : PanelKind.FarmObjects, 0); break;
                case Key.V: _hud.Open(_hud.OpenKind == PanelKind.Mounts ? PanelKind.None : PanelKind.Mounts, 0); break;
                case Key.R: if (!string.IsNullOrEmpty(_s.Client.MountedId)) _s.Send(new DismountIntent(), "Dismount"); break;
                case Key.Escape:
                    if (_s.Client.FishingState is { Active: true }) _s.Send(new CancelFishingIntent(), "Cancel fishing");
                    _hud.Close();
                    break;
            }
            UpdateToolText();
        }
        else if (e is InputEventMouseButton mb)
        {
            var h = HoverTile();
            if (mb.ButtonIndex == MouseButton.Left)
            {
                if (!mb.Pressed) ReleaseTool();
                else if (Townsfolk.PortNpcAt(_s.Client, _s.Db, h.X, h.Y) is { } portNpc) OpenPortNpc(portNpc);
                else if (Townsfolk.At(_s.Client, _s.Db, h.X, h.Y) is { } npc) Open(npc);
                else if (TryM3bClick(h)) { }
                else PressTool(h);
            }
            else if (mb.ButtonIndex == MouseButton.Right && mb.Pressed)
            {
                if (_charge.Active) _charge.Cancel();
                else if (mb.ShiftPressed) RemoveRailAt(h);
                else OpenAt(h);
            }
        }
    }

    /// <summary>The area action of the selected tool, if it is a hoe or watering can action.</summary>
    private AreaAction? SelectedAreaAction() => _tool switch
    {
        Tool.Till => AreaAction.Till,
        Tool.Water => AreaAction.Water,
        Tool.Plant when _crops[_cropPick] != Sapling => AreaAction.Plant,
        _ => null,
    };

    /// <summary>
    /// Button down on a tile. A tool tier with an area starts a charge and sends nothing yet; everything else acts at once.
    /// Returns the seq of whatever was sent.
    /// </summary>
    internal uint? PressTool((int X, int Y) h)
    {
        var s = _s!;
        if (_tool is Tool.Bomb or Tool.RemoveRail) return UseTool(h);
        // Clicking a tree or rock chops/mines it, whatever farming tool is selected.
        if (s.Client.ResourceNodes.FirstOrDefault(n => n.X == h.X && n.Y == h.Y) is { } node)
            return s.Send(new GatherNodeIntent { NodeId = node.Id }, "Gather");
        if (SelectedAreaAction() is { } action && AreaTools.Tier(s.Client, s.Db, action) is { } tier && AreaTools.Charges(tier))
        {
            _charge.Press(action, action == AreaAction.Plant ? _crops[_cropPick] : null, h, tier);
            return null;
        }
        return UseTool(h);
    }

    /// <summary>Button up: ends a charge with its one intent (tap or area). Returns the seq of whatever was sent.</summary>
    internal uint? ReleaseTool()
    {
        var s = _s!;
        if (_charge.Release(s.Client, s.Db, Aim(), PredictedTile()) is not { } r) return null;
        if (r.Intent is { } intent) return s.Send(intent, r.What);
        s.LastMessage = r.Nothing ?? "";
        return null;
    }

    internal bool ChargeReady => _charge.Charged;

    internal void SelectTool(Tool tool, string? crop = null)
    {
        ResetPlacementState();
        _tool = tool;
        if (crop is not null) _cropPick = Math.Max(0, Array.IndexOf(_crops, crop));
        UpdateToolText();
    }

    private void ResetPlacementState()
    {
        _charge.Cancel();
        _cartLoadStopId = 0;
    }

    private bool IsCaveTile(int tx, int ty)
    {
        if (!World.InBounds(tx, ty)) return false;
        if (!_s!.Client.Chunks.TryGetValue(ChunkCoord.FromTile(tx, ty), out var chunk)) return false;
        var idx = (ty % WorldConstants.ChunkSize) * WorldConstants.ChunkSize + (tx % WorldConstants.ChunkSize);
        return chunk.Cells[idx].Cave;
    }

    private IReadOnlyList<AreaTile>? BombPreviewAt((int X, int Y) h)
    {
        var tiles = MiningView.BombPreviewTiles(h.X, h.Y, IsCaveTile);
        if (tiles.Count == 0) return null;
        return tiles.Select(t => new AreaTile(t.X, t.Y, AreaTileState.Ok)).ToList();
    }

    private uint? RemoveRailAt((int X, int Y) h)
    {
        var s = _s!;
        ulong id = 0;
        if (s.Client.Minecarts.FirstOrDefault(mc => mc.X == h.X && mc.Y == h.Y) is { } cart) id = cart.Id;
        else if (s.Client.RailStops.FirstOrDefault(rs => rs.X == h.X && rs.Y == h.Y) is { } stop) id = stop.Id;
        else if (s.Client.Rails.FirstOrDefault(r => r.X == h.X && r.Y == h.Y) is { } rail) id = rail.Id;
        if (id == 0) { s.LastMessage = "No rail, stop or minecart here."; return null; }
        return s.Send(new RemoveRailObjectIntent { Id = id }, "Remove rail object");
    }

    private uint? PlaceFarmObjectOrCart((int X, int Y) h)
    {
        var s = _s!;
        if (_farmObjects.Length == 0) return null;
        var defId = _farmObjects[_farmObjectPick];
        if (defId != Rails.CartKind)
            return s.Send(new PlaceFarmObjectIntent { Def = defId, X = h.X, Y = h.Y }, "Place farm object");

        var stop = s.Client.RailStops.FirstOrDefault(rs => rs.X == h.X && rs.Y == h.Y);
        if (stop is null) { s.LastMessage = "Click a rail stop."; return null; }
        if (_cartLoadStopId == 0)
        {
            _cartLoadStopId = stop.Id;
            s.LastMessage = $"Load stop selected ({stop.X},{stop.Y}). Click unload stop.";
            UpdateToolText();
            return null;
        }
        var loadId = _cartLoadStopId;
        _cartLoadStopId = 0;
        UpdateToolText();
        return s.Send(new PlaceMinecartIntent { LoadStopId = loadId, UnloadStopId = stop.Id }, "Place minecart");
    }

    /// <summary>Town Ledger is a view gate: only openable once <c>town_ledger</c> is unlocked (the systems it edits run from day 1).</summary>
    private void ToggleLedger()
    {
        if (!_s!.Client.HasTech(Farm.Sim.Economy.Tech.TownLedger)) { _s.LastMessage = "Town Ledger locked: buy it from the merchant (M)."; return; }
        _hud.Open(_hud.OpenKind == PanelKind.Ledger ? PanelKind.None : PanelKind.Ledger, 0);
    }

    private void ToggleShrine()
    {
        if (_hud.OpenKind == PanelKind.Shrine) _hud.Close(); else OpenShrine();
    }

    private void OpenShrine()
    {
        if (!ShrineMenu.InRange(_s!.Client.TileX, _s.Client.TileY)) { _s.LastMessage = "Walk to the Grove Shrine first."; return; }
        _hud.Open(PanelKind.Shrine, 0);
    }

    private void Cycle(int dir)
    {
        if (_tool == Tool.Plant && _crops.Length > 0) _cropPick = (_cropPick + dir + _crops.Length) % _crops.Length;
        else if (_tool == Tool.PlaceStation && _stations.Length > 0) _stationPick = (_stationPick + dir + _stations.Length) % _stations.Length;
        else if (_tool == Tool.Build && _buildings.Length > 0) _buildingPick = (_buildingPick + dir + _buildings.Length) % _buildings.Length;
        else if (_tool == Tool.FarmObject && _farmObjects.Length > 0) _farmObjectPick = (_farmObjectPick + dir + _farmObjects.Length) % _farmObjects.Length;
    }

    private void UpdateToolText()
    {
        _hud.SelectedTool = (int)_tool;
        _hud.ToolText = _tool switch
        {
            Tool.Till => "Till",
            Tool.Plant => $"Plant {(_crops.Length > 0 ? _crops[_cropPick] : "-")} (Q/E)",
            Tool.Water => "Water",
            Tool.Harvest => "Harvest",
            Tool.PlaceStation => $"Place {(_stations.Length > 0 ? _stations[_stationPick] : "-")} (Q/E)",
            Tool.Build => $"Build {(_buildings.Length > 0 ? _s!.Db.Buildings[_buildings[_buildingPick]].Name : "-")} (Q/E)",
            Tool.Lantern => "Lantern (place / tend)",
            Tool.FarmObject => _farmObjects.Length > 0 && _farmObjects[_farmObjectPick] == Rails.CartKind
                ? (_cartLoadStopId == 0 ? "Place Minecart: click load stop (1/2) (Q/E)" : "Place Minecart: click unload stop (2/2) (Q/E)")
                : $"Place {(_farmObjects.Length > 0 ? _s!.Db.FarmObjects[_farmObjects[_farmObjectPick]].Name : "-")} (Q/E)",
            Tool.Bomb => "Mining Bomb 3x3 (cave)",
            Tool.RemoveRail => "Remove Rail / Stop / Cart",
            _ => $"Place stockpile {StockpileEdge}x{StockpileEdge}",
        };
    }

    private uint? UseTool((int X, int Y) h)
    {
        var s = _s!;
        if (SelectedAreaAction() is { } action)
            return s.Send(AreaTools.Single(action, action == AreaAction.Plant ? _crops[_cropPick] : null, h), action.ToString());
        return _tool switch
        {
            Tool.Plant => s.Send(new PlantSaplingIntent { X = h.X, Y = h.Y }, "Plant sapling"),
            Tool.Build => _buildings.Length > 0 ? s.Send(new PlaceSiteIntent { Def = _buildings[_buildingPick], X = h.X, Y = h.Y }, "Place blueprint") : null,
            Tool.Harvest => s.Send(new HarvestIntent { X = h.X, Y = h.Y }, "Harvest"),
            Tool.PlaceStation => _stations.Length > 0 ? s.Send(new PlaceStationIntent { Def = _stations[_stationPick], X = h.X, Y = h.Y }, "Place station") : null,
            Tool.FarmObject => PlaceFarmObjectOrCart(h),
            Tool.Bomb => s.Send(new UseBombIntent { X = h.X, Y = h.Y }, "Use mining bomb"),
            Tool.RemoveRail => RemoveRailAt(h),
            Tool.PlaceStockpile => s.Send(new PlaceStockpileIntent { X = h.X, Y = h.Y, W = StockpileEdge, H = StockpileEdge }, "Place stockpile"),
            Tool.Lantern => s.Client.Lights.FirstOrDefault(l => l.X == h.X && l.Y == h.Y) is { } light
                ? s.Send(new TendLightIntent { LightId = light.Id }, "Tend lantern")
                : s.Send(new PlaceLightIntent { Def = "cave_lantern", X = h.X, Y = h.Y }, "Place lantern"),
            _ => null,
        };
    }

    private void OpenAt((int X, int Y) t)
    {
        if (_s!.Client.IsRidingCart) { _s.Send(new DismountCartIntent(), "Dismount minecart"); return; }
        if (t == (Landmarks.GroveShrineX, Landmarks.GroveShrineY)) { OpenShrine(); return; }
        if (Townsfolk.PortNpcAt(_s.Client, _s.Db, t.X, t.Y) is { } portNpc) { OpenPortNpc(portNpc); return; }
        if (_s.Client.Insects.FirstOrDefault(i => i.X == t.X && i.Y == t.Y) is { } insect)
        {
            _s.Send(new CatchInsectIntent { SpawnId = insect.SpawnId }, "Catch insect");
            return;
        }
        if (_s.Client.Livestock.FirstOrDefault(a => a.X == t.X && a.Y == t.Y) is { } animal)
        {
            _hud.Open(PanelKind.Livestock, animal.Id);
            return;
        }
        if (_s.Client.Buildings.FirstOrDefault(b =>
                _s.Db.Buildings.TryGetValue(b.Def, out var bd)
                && t.X >= b.X && t.X < b.X + bd.Footprint[0]
                && t.Y >= b.Y && t.Y < b.Y + bd.Footprint[1]
                && b.Def is "museum" or "coop" or "barn") is { } m3bBuilding)
        {
            _hud.Open(m3bBuilding.Def == "museum" ? PanelKind.Museum : PanelKind.Pen, m3bBuilding.Id);
            return;
        }
        if (ShortcutAt(_s.Client, t.X, t.Y) is { } sc) { _s.Send(new OpenShortcutIntent { Id = sc.Id }, "Open shortcut"); return; }
        if (_s.Client.Minecarts.FirstOrDefault(mc => mc.X == t.X && mc.Y == t.Y) is { } cart)
        {
            _s.Send(new BoardCartIntent { CartId = cart.Id }, "Board minecart");
            return;
        }
        if (_s.Client.RailStops.FirstOrDefault(rs => rs.X == t.X && rs.Y == t.Y) is { } stop)
        {
            var callable = _s.Client.Minecarts.FirstOrDefault(mc =>
                (mc.LoadStopId == stop.Id || mc.UnloadStopId == stop.Id)
                && mc.DestinationId == 0 && mc.RiderId == 0 && mc.Cargo.Count == 0
                && (mc.X != stop.X || mc.Y != stop.Y));
            if (callable is not null)
            {
                _s.Send(new CallCartIntent { CartId = callable.Id, StopId = stop.Id }, "Call minecart");
                return;
            }
        }
        if (Interaction.At(_s.Client, _s.Db, t.X, t.Y) is { } target) Open(target);
    }

    /// <summary>Opens the closest thing in reach; pressing again moves on to the next one.</summary>
    private void OpenNearest()
    {
        var s = _s!;
        if (s.Client.IsRidingCart) { s.Send(new DismountCartIntent(), "Dismount minecart"); return; }
        var current = _hud.OpenKind == PanelKind.None ? null : _lastTarget;
        if (Interaction.Next(Interaction.Reachable(s.Client, s.Db), current) is { } next) Open(next);
        else if (NearestClosedShortcut(s.Client) is { } sc) s.Send(new OpenShortcutIntent { Id = sc.Id }, "Open shortcut");
        else _hud.Close();
    }

    private static ShortcutSnapshot? ShortcutAt(GameClient c, int x, int y)
    {
        foreach (var sc in c.Shortcuts)
        {
            if (sc.Open) continue;
            var vertical = sc.Id == Farm.Sim.WorldGen.IslandShortcuts.MineGallery;
            for (var i = 0; i < 3; i++)
            {
                var sx = vertical ? sc.X : sc.X + i;
                var sy = vertical ? sc.Y + i : sc.Y;
                if (sx == x && sy == y) return sc;
            }
        }
        return null;
    }

    private static ShortcutSnapshot? NearestClosedShortcut(GameClient c)
    {
        foreach (var sc in c.Shortcuts)
        {
            if (sc.Open) continue;
            var vertical = sc.Id == Farm.Sim.WorldGen.IslandShortcuts.MineGallery;
            for (var i = 0; i < 3; i++)
            {
                var sx = vertical ? sc.X : sc.X + i;
                var sy = vertical ? sc.Y + i : sc.Y;
                if (Math.Max(Math.Abs(c.TileX - sx), Math.Abs(c.TileY - sy)) <= ConstructionView.InteractRange) return sc;
            }
        }
        return null;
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
            TargetKind.FarmObject => PanelKind.FarmObject,
            _ => PanelKind.Site,
        }, t.Id);
    }

    private void OpenPortNpc(NpcDef npc)
    {
        _hud.Open(npc.Id == Farm.Sim.Fishing.SpinningSeal.NpcId ? PanelKind.Seal : PanelKind.Fisher, 0);
    }

    /// <summary>Handles M3b left-click interactions: catching insects, taming wild livestock, or casting a fishing line into water.</summary>
    private bool TryM3bClick((int X, int Y) h)
    {
        var c = _s!.Client;
        if (c.FishingState is { Active: true }) return true;

        if (c.Insects.FirstOrDefault(i => i.X == h.X && i.Y == h.Y) is { } insect
            && c.Inventory.GetValueOrDefault(Farm.Sim.Museum.InsectSystem.BugNetItemId) > 0)
        {
            _s.Send(new CatchInsectIntent { SpawnId = insect.SpawnId }, "Catch insect");
            return true;
        }

        if (c.Livestock.FirstOrDefault(a => a.X == h.X && a.Y == h.Y) is { } animal)
        {
            if (animal.Wild && animal.LeashedToPlayerId == 0)
                _s.Send(new TameLivestockIntent { AnimalId = animal.Id }, "Tame animal");
            else
                _hud.Open(PanelKind.Livestock, animal.Id);
            return true;
        }

        // Cast fishing line if clicking water/waterfall while carrying a fishing rod.
        if (c.Chunks.TryGetValue(ChunkCoord.FromTile(h.X, h.Y), out var ch))
        {
            var kind = ch.Cells[Math.Clamp(h.Y % WorldConstants.ChunkSize, 0, WorldConstants.ChunkSize - 1) * WorldConstants.ChunkSize
                                + Math.Clamp(h.X % WorldConstants.ChunkSize, 0, WorldConstants.ChunkSize - 1)].Kind;
            if (kind is TerrainKinds.Water or TerrainKinds.Waterfall)
            {
                var rod = c.Inventory.GetValueOrDefault("fishing_rod_iron") > 0 ? "fishing_rod_iron"
                    : c.Inventory.GetValueOrDefault("fishing_rod_copper") > 0 ? "fishing_rod_copper"
                    : c.Inventory.GetValueOrDefault("fishing_rod_wood") > 0 ? "fishing_rod_wood"
                    : null;
                if (rod is not null)
                {
                    string? bait = null;
                    if (rod != "fishing_rod_wood")
                    {
                        if (c.Inventory.GetValueOrDefault("bait_rare") > 0) bait = "bait_rare";
                        else if (c.Inventory.GetValueOrDefault("bait_worm") > 0) bait = "bait_worm";
                    }
                    _s.Send(new CastLineIntent { WaterX = h.X, WaterY = h.Y, RodId = rod, BaitId = bait }, "Cast fishing line");
                    return true;
                }
            }
        }
        return false;
    }

    public override void _ExitTree() => _s?.Dispose();
}
