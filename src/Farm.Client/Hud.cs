using System.Text;
using Farm.Protocol;
using Farm.Protocol.Client;
using Farm.Sim;
using Godot;

namespace Farm.Client;

public enum PanelKind { None, Station, Stockpile, Merchant, Ledger, Site, Bed, Npc, Shrine }

/// <summary>HUD: clock/coins/tool, inventory, help, and the station / stockpile interaction panel (crafting, transfer).</summary>
public partial class Hud : CanvasLayer
{
    private readonly GameSession _s;
    private readonly Label _info = new(), _inv = new(), _help = new(), _panelText = new();
    private readonly PanelContainer _panel = new();
    private readonly VBoxContainer _buttons = new();
    private PanelKind _kind;
    private ulong _targetId;
    private string _buttonSig = "";

    public Hud(GameSession s) { _s = s; }

    public string ToolText { get; set; } = "";
    public PanelKind OpenKind => _kind;
    public ulong OpenId => _targetId;

    public override void _Ready()
    {
        _info.Position = new Vector2(8, 6);
        _inv.Position = new Vector2(8, 110);
        _help.AnchorTop = 1; _help.AnchorBottom = 1; _help.Position = new Vector2(8, -86);
        _help.Text = "WASD move | 1 Till 2 Plant 3 Water 4 Harvest 5 Station 6 Stockpile 7 Build | Q/E cycle | click: use tool, chop/mine nodes | hold click: charge a copper/iron hoe or can (right-click cancels) | F/right-click: open station, stockpile, bed, site or landmark NPC (or click the NPC) | H return to bed | M merchant & contracts | G/right-click: Grove Shrine | L Town Ledger (unlock at merchant) | Esc close";
        foreach (var l in new[] { _info, _inv, _help }) { l.AddThemeColorOverride("font_shadow_color", Colors.Black); l.AddThemeConstantOverride("shadow_offset_x", 1); l.AddThemeConstantOverride("shadow_offset_y", 1); AddChild(l); }
        _help.AutowrapMode = TextServer.AutowrapMode.WordSmart; _help.CustomMinimumSize = new Vector2(900, 0);

        // 320 px against the right edge; a longer line widens the panel to the left, never off-screen.
        _panel.AnchorLeft = 1; _panel.AnchorRight = 1; _panel.OffsetLeft = -330; _panel.OffsetRight = -10; _panel.OffsetTop = 8; _panel.OffsetBottom = 8;
        _panel.GrowHorizontal = Control.GrowDirection.Begin;
        var box = new VBoxContainer();
        box.AddChild(_panelText); box.AddChild(_buttons);
        _panel.AddChild(box);
        _panel.Visible = false;
        AddChild(_panel);
        BuildCard();
    }

    public void Open(PanelKind kind, ulong id)
    {
        _kind = kind; _targetId = id; _buttonSig = ""; _npcTab = NpcTab.Shop;
        _panel.Visible = kind != PanelKind.None;
    }

    public void Close() => Open(PanelKind.None, 0);

    public override void _Process(double delta)
    {
        var c = _s.Client;
        if (!_s.Ready) { _info.Text = c.State == ClientState.Rejected ? $"Rejected: {c.Rejection?.Message}" : $"Connecting... ({c.State})"; return; }
        UpdateMerchantIndicator();
        var hour = c.ClockTickOfDay / WorldClock.TicksPerHour; var min = c.ClockTickOfDay % WorldClock.TicksPerHour * 60 / WorldClock.TicksPerHour;
        var band = WorldClock.BandAt(c.ClockTickOfDay) == TimeBand.Day ? "day" : "night";
        _info.Text = $"Day {c.ClockDay}  {hour:00}:{min:00} ({band})   Coins: {c.Treasury}   Tile {c.TileX},{c.TileY}\n{MerchantText}\nTool: {ToolText}\n{_s.LastMessage}";
        var sb = new StringBuilder("Inventory\n");
        foreach (var (item, n) in c.Inventory.OrderBy(k => k.Key)) if (n > 0) sb.Append($"  {_s.Db.Items.GetValueOrDefault(item)?.Name ?? item} x{n}\n");
        _inv.Text = sb.ToString();
        UpdateCards();
        UpdatePanel();
    }

    private void UpdatePanel()
    {
        if (_kind == PanelKind.None) return;
        var c = _s.Client;
        var sb = new StringBuilder();
        List<(string Text, Func<Intent> Make, string What)> wanted = [];
        string sig;
        if (_kind == PanelKind.Station)
        {
            var st = c.Stations.FirstOrDefault(x => x.Id == _targetId);
            if (st is null) { Close(); return; }
            var def = _s.Db.Workstations[st.Def];
            sb.AppendLine($"{def.Name}  ({st.X},{st.Y})");
            sb.AppendLine($"Input:  {Fmt(st.Input)}  (cap {def.InputBuffer})");
            sb.AppendLine($"Output: {Fmt(st.Output)}  (cap {def.OutputBuffer})");
            if (def.Power is not null) sb.AppendLine($"Fuel: {st.Fuel}/{def.Power.Tank}");
            sb.AppendLine(st.Run.Length > 0 ? $"Running: {st.Run} {st.RunPercent}%" : "Idle");
            if (st.Workers.Count > 0) sb.AppendLine($"Workers assigned: {st.Workers.Count}");
            foreach (var b in st.Bills) sb.AppendLine($"Bill: {b.Recipe} {b.Mode} {b.Done}/{b.Target}{(b.Paused ? " [paused]" : "")}");
            var id = st.Id;
            foreach (var item in def.Recipes.SelectMany(r => _s.Db.Recipes[r].Inputs.Select(i => i.Item)).Distinct())
                wanted.Add(($"Load {item} (all)", () => new StationLoadIntent { StationId = id, Item = item, N = Math.Max(1, c.Inventory.GetValueOrDefault(item)) }, $"Load {item}"));
            foreach (var r in def.Recipes)
                wanted.Add(($"Craft: {r}", () => new StationStartIntent { StationId = id, Recipe = r }, $"Craft {r}"));
            wanted.Add(("Collect output", () => new StationCollectIntent { StationId = id }, "Collect"));
            if (def.Power is not null) wanted.Add(($"Refuel ({def.Power.Item})", () => new StationRefuelIntent { StationId = id }, "Refuel"));
            if (def.WorkType == "tend") wanted.Add(("Fetch water", () => new FetchWaterIntent { StationId = id }, "Fetch water"));
            sig = $"S{st.Def}";
        }
        else if (_kind == PanelKind.Merchant) sig = BuildMerchant(sb, wanted);
        else if (_kind == PanelKind.Shrine)
        {
            if (!ShrineMenu.InRange(c.TileX, c.TileY)) { Close(); return; }
            sig = BuildShrine(sb, wanted);
        }
        else if (_kind == PanelKind.Npc)
        {
            var b = c.Buildings.FirstOrDefault(x => x.Id == _targetId);
            if (b is null || !_s.Db.Buildings.TryGetValue(b.Def, out var landmark) || landmark.Npc is null) { Close(); return; }
            sig = BuildNpc(landmark, sb, wanted);
        }
        else if (_kind == PanelKind.Ledger)
        {
            if (!c.HasTech(Farm.Sim.Economy.Tech.TownLedger)) { Close(); return; } // view gate
            sig = BuildLedger(sb, wanted);
        }
        else if (_kind is PanelKind.Site or PanelKind.Bed)
        {
            if ((_kind == PanelKind.Site ? BuildSitePanel(sb, wanted) : BuildBedPanel(sb, wanted)) is not { } built) { Close(); return; }
            sig = built;
        }
        else
        {
            var z = c.Stockpiles.FirstOrDefault(x => x.Id == _targetId);
            if (z is null) { Close(); return; }
            sb.AppendLine($"Stockpile {z.W}x{z.H} at ({z.X},{z.Y}), priority {z.Priority}");
            sb.AppendLine($"Stored: {Fmt(z.Items)}");
            var id = z.Id;
            foreach (var (item, n) in c.Inventory.Where(k => k.Value > 0).OrderBy(k => k.Key))
                wanted.Add(($"Deposit {item} (all {n})", () => new StockpileTransferIntent { StockpileId = id, Item = item, N = n, Deposit = true }, $"Deposit {item}"));
            foreach (var it in z.Items)
                wanted.Add(($"Withdraw {it.Item} (all {it.N})", () => new StockpileTransferIntent { StockpileId = id, Item = it.Item, N = it.N, Deposit = false }, $"Withdraw {it.Item}"));
            sig = "Z" + string.Join(",", wanted.Select(w => w.Text));
        }
        _panelText.Text = sb.ToString();
        if (sig == _buttonSig) return; // rebuild buttons only when their set changes (keeps clicks reliable)
        _buttonSig = sig;
        foreach (var ch in _buttons.GetChildren()) { _buttons.RemoveChild(ch); ch.QueueFree(); }
        foreach (var (text, make, what) in wanted)
        {
            var b = new Button { Text = text };
            b.Pressed += () => _s.Send(make(), what);
            _buttons.AddChild(b);
        }
        if (_kind == PanelKind.Npc) AddNpcButtons();
        var close = new Button { Text = "Close (Esc)" };
        close.Pressed += Close;
        _buttons.AddChild(close);
    }

    private static string Fmt(IEnumerable<ItemCount> items)
    {
        var s = string.Join(", ", items.Select(i => $"{i.Item} x{i.N}"));
        return s.Length == 0 ? "-" : s;
    }
}
