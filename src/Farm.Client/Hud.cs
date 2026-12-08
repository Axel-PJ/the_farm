using System.Text;
using Farm.Protocol;
using Farm.Protocol.Client;
using Godot;

namespace Farm.Client;

public enum PanelKind { None, Station, Stockpile, Merchant, Ledger, Site, Bed, Npc, Shrine, Masteries, FarmObjects, FarmObject, Fishing, Seal, Fisher, Museum, Pen, Livestock, Mounts }

/// <summary>
/// HUD on parchment panels (<see cref="HudTheme"/>): coins, merchant and last message top left with the inventory under them;
/// clock top right with the station / stockpile interaction panel (crafting, transfer) below it; tool bar bottom centre;
/// key help bottom left (F1). It is a CanvasLayer, so day/night never tints it.
/// </summary>
public partial class Hud : CanvasLayer
{
    private readonly GameSession _s;
    private readonly Control _root = new();
    private readonly Label _coins = new(), _merchant = new(), _message = new(), _inv = new(), _clock = new(), _sleep = new(), _tool = new(), _panelText = new();
    private readonly PanelContainer _messageBox = new(), _invBox = new(), _clockBox = new(), _toolBox = new(), _helpBox = new();
    private readonly HBoxContainer _hotbar = new();
    private int _selectedTool;
    private readonly PanelContainer _panel = new();
    private readonly VBoxContainer _buttons = new();
    private readonly Button _farmObjectsBtn = new() { Text = "Objects (O)" };
    private PanelKind _kind;
    private ulong _targetId;
    private string _buttonSig = "";

    public Hud(GameSession s) { _s = s; }

    public string ToolText { get; set; } = "";
    public PanelKind OpenKind => _kind;
    public ulong OpenId => _targetId;

    /// <summary>The highlighted slot of the tool bar, as <c>(int)Tool</c>.</summary>
    public int SelectedTool
    {
        get => _selectedTool;
        set { _selectedTool = value; StyleHotbar(); }
    }

    private const string Keys = """
        WASD move · 1-9 tools · Q/E cycle
        Click: use tool, chop, mine
        Hold click: charge copper/iron tool
        Right-click: cancel charge
        F / right-click: open · click an NPC
        M merchant · G shrine · K masteries · O objects · V mounts · R dismount · H to bed
        L ledger (unlock at merchant)
        Esc close · F1 keys · F3 frame time
        """;

    public override void _Ready()
    {
        _root.Theme = HudTheme.Build();
        _root.TextureFilter = CanvasItem.TextureFilterEnum.Nearest;
        _root.MouseFilter = Control.MouseFilterEnum.Ignore;
        _root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AddChild(_root);
        BuildStatus();
        BuildToolBar();
        BuildHelp();
        BuildRightColumn();
        BuildCard();
    }

    private void BuildStatus()
    {
        foreach (var label in new[] { _coins, _merchant, _message }) Wrap(label, 250);
        _messageBox.ThemeTypeVariation = HudTheme.Warning;
        _messageBox.AddChild(_message);
        var status = new VBoxContainer();
        status.AddChild(_coins); status.AddChild(_merchant); status.AddChild(_messageBox);
        var statusBox = new PanelContainer();
        statusBox.AddChild(status);
        _invBox.AddChild(_inv);
        var column = new VBoxContainer { Position = new Vector2(8, 8) };
        foreach (var box in new[] { statusBox, _invBox })
        {
            box.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
            column.AddChild(box);
        }
        AddPassive(column);
    }

    private void BuildToolBar()
    {
        _toolBox.AddChild(_tool);
        ClickThrough(_toolBox);
        foreach (var (label, _) in HudText.Hotbar(-1))
        {
            var slot = new PanelContainer();
            slot.AddChild(new Label { Text = label, HorizontalAlignment = HorizontalAlignment.Center });
            _hotbar.AddChild(slot);
        }
        ClickThrough(_hotbar);
        _farmObjectsBtn.Pressed += () => Open(_kind == PanelKind.FarmObjects ? PanelKind.None : PanelKind.FarmObjects, 0);
        var topRow = new HBoxContainer
        {
            MouseFilter = Control.MouseFilterEnum.Ignore,
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
        };
        topRow.AddChild(_toolBox);
        topRow.AddChild(_farmObjectsBtn);
        var column = new VBoxContainer
        {
            AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 1, AnchorBottom = 1, OffsetTop = -8, OffsetBottom = -8,
            GrowHorizontal = Control.GrowDirection.Both, GrowVertical = Control.GrowDirection.Begin,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _hotbar.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
        column.AddChild(topRow); column.AddChild(_hotbar);
        _root.AddChild(column);
        StyleHotbar();
    }

    private void StyleHotbar()
    {
        var slots = HudText.Hotbar(_selectedTool);
        for (var i = 0; i < _hotbar.GetChildCount(); i++)
            _hotbar.GetChild<PanelContainer>(i).ThemeTypeVariation = slots[i].Selected ? HudTheme.HotbarSlotSelected : HudTheme.HotbarSlot;
    }

    private void BuildHelp()
    {
        var keys = new Label { Text = Keys };
        keys.AddThemeFontSizeOverride("font_size", 12);
        _helpBox.AddChild(keys);
        _helpBox.AnchorTop = _helpBox.AnchorBottom = 1;
        _helpBox.OffsetLeft = 8; _helpBox.OffsetTop = _helpBox.OffsetBottom = -8;
        _helpBox.GrowVertical = Control.GrowDirection.Begin;
        AddPassive(_helpBox);
    }

    /// <summary>The clock, and the interaction panel kept just below it so it never covers it.</summary>
    private void BuildRightColumn()
    {
        var time = new VBoxContainer();
        time.AddChild(_clock); time.AddChild(_sleep);
        _clock.HorizontalAlignment = _sleep.HorizontalAlignment = HorizontalAlignment.Right;
        _clockBox.AddChild(time);
        _clockBox.AnchorLeft = _clockBox.AnchorRight = 1;
        _clockBox.OffsetLeft = _clockBox.OffsetRight = -8; _clockBox.OffsetTop = _clockBox.OffsetBottom = 8;
        _clockBox.GrowHorizontal = Control.GrowDirection.Begin;
        _clockBox.Visible = false;
        AddPassive(_clockBox);

        // Anchored to the right edge and growing leftwards: a wide panel (Town Ledger) stays on screen.
        _panel.AnchorLeft = _panel.AnchorRight = 1;
        _panel.OffsetLeft = -328; _panel.OffsetRight = -8;
        _panel.GrowHorizontal = Control.GrowDirection.Begin;
        _panel.CustomMinimumSize = new Vector2(320, 0);
        var box = new VBoxContainer();
        box.AddChild(_panelText); box.AddChild(_buttons);
        _panel.AddChild(box);
        _panel.Visible = false;
        _root.AddChild(_panel);
        // The clock grows by one line in co-op (sleeping players): the panel follows.
        _clockBox.Resized += () => _panel.OffsetTop = _panel.OffsetBottom = _clockBox.OffsetTop + _clockBox.Size.Y + 4;
    }

    private static void Wrap(Label label, float width)
    {
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        label.CustomMinimumSize = new Vector2(width, 0);
    }

    /// <summary>Adds a display-only element: clicks on it still reach the world behind.</summary>
    private void AddPassive(Control control)
    {
        ClickThrough(control);
        _root.AddChild(control);
    }

    private static void ClickThrough(Control control)
    {
        control.MouseFilter = Control.MouseFilterEnum.Ignore;
        foreach (var child in control.GetChildren().OfType<Control>()) ClickThrough(child);
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.F1 }) _helpBox.Visible = !_helpBox.Visible;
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
        var ready = _s.Ready;
        _coins.Visible = _merchant.Visible = _invBox.Visible = _clockBox.Visible = _toolBox.Visible = _farmObjectsBtn.Visible = _hotbar.Visible = ready;
        var message = ready ? _s.LastMessage
            : c.State == ClientState.Rejected ? $"Rejected: {c.Rejection?.Message}" : $"Connecting... ({c.State})";
        _message.Text = message;
        _messageBox.Visible = message.Length > 0;
        if (!ready) return;
        UpdateMerchantIndicator();
        _coins.Text = $"Coins: {c.Treasury}";
        _merchant.Text = MerchantText;
        _clock.Text = HudText.Clock(c.ClockDay, c.ClockTickOfDay, _s.Db.Config.DaysPerSeason);
        _sleep.Text = HudText.Sleep(c.SleepingPlayers, c.OnlinePlayers);
        _sleep.Visible = _sleep.Text.Length > 0;
        _tool.Text = ToolText;
        var sb = new StringBuilder("Inventory");
        foreach (var (item, n) in c.Inventory.OrderBy(k => k.Key))
        {
            if (n <= 0) continue;
            var fine = c.QualityInventory.GetValueOrDefault((item, "fine"));
            var mw = c.QualityInventory.GetValueOrDefault((item, "masterwork"));
            var qText = (fine, mw) switch
            {
                (> 0, > 0) => $" [fine {fine}, masterwork {mw}]",
                (> 0, 0) => $" [fine {fine}]",
                (0, > 0) => $" [masterwork {mw}]",
                _ => "",
            };
            sb.Append($"\n  {ItemName(item)} x{n}{qText}");
        }
        _inv.Text = sb.ToString();
        UpdateCards();
        UpdateFishing(delta);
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
            if (_s.Db.FarmObjects.TryGetValue(st.Def, out var fo) && fo.Kind is "hive" or "tapper" or "drill" or "fish_pond")
                wanted.Add(($"Remove {fo.Name.ToLowerInvariant()}", () => new RemoveFarmObjectIntent { Id = id }, $"Remove {fo.Name.ToLowerInvariant()}"));
            sig = $"S{st.Def}";
        }
        else if (_kind == PanelKind.Merchant) sig = BuildMerchant(sb, wanted);
        else if (_kind == PanelKind.Masteries)
        {
            sb.Append(MasteryView.RenderPanel(_s.Db, c.MasteryXp));
            sig = "K";
        }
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
        else if (_kind == PanelKind.FarmObjects) sig = BuildFarmObjectsPanel(sb);
        else if (_kind == PanelKind.FarmObject)
        {
            if (BuildFarmObjectPanel(sb, wanted) is not { } built) { Close(); return; }
            sig = built;
        }
        else if (_kind == PanelKind.Fishing) sig = BuildFishingPanel(sb, wanted);
        else if (_kind == PanelKind.Seal) sig = BuildSealPanel(sb, wanted);
        else if (_kind == PanelKind.Fisher) sig = BuildFisherPanel(sb, wanted);
        else if (_kind == PanelKind.Museum) sig = BuildMuseumPanel(sb, wanted);
        else if (_kind == PanelKind.Pen)
        {
            if (BuildPenPanel(sb, wanted) is not { } built) { Close(); return; }
            sig = built;
        }
        else if (_kind == PanelKind.Livestock)
        {
            if (BuildLivestockPanel(sb, wanted) is not { } built) { Close(); return; }
            sig = built;
        }
        else if (_kind == PanelKind.Mounts) sig = BuildMountsPanel(sb, wanted);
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
        if (_kind == PanelKind.Fishing) AddFishingButtons();
        if (_kind == PanelKind.Npc) AddNpcButtons();
        if (_kind == PanelKind.Ledger) AddRouteDraftButtons();
        if (_kind == PanelKind.FarmObjects) AddFarmObjectsButtons();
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
