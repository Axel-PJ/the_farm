using System.Text;
using Farm.Protocol;
using Farm.Protocol.Client;
using Farm.Sim.Content;
using Farm.Sim.Economy;
using Godot;

namespace Farm.Client;

/// <summary>Landmark NPC panels (a shop tab and a favor card) and the one-at-a-time cards: NPC arrival vignette and Morning Town Ledger.</summary>
public partial class Hud
{
    public enum NpcTab { Shop, Favor }

    private NpcTab _npcTab;
    private readonly ArrivalTracker _arrivals = new();
    private readonly Queue<(string Title, string Body)> _cards = new();
    private readonly PanelContainer _card = new();
    private readonly Label _cardTitle = new(), _cardBody = new();
    private readonly Button _cardOk = new() { Text = "Continue" };
    private MorningLedgerMsg? _shownLedger;
    private List<BuildingDef> _blueprints = [];

    /// <summary>Raised when the player picks a Botanist blueprint; the scene switches to placing it.</summary>
    public event Action<string>? BlueprintPicked;

    /// <summary>Title of the card on screen, or null.</summary>
    public string? CardTitle => _card.Visible ? _cardTitle.Text : null;
    public NpcTab Tab { get => _npcTab; set => _npcTab = value; }
    public IEnumerable<Button> PanelButtons => _buttons.GetChildren().OfType<Button>();

    private void BuildCard()
    {
        _card.AnchorLeft = 0.5f; _card.AnchorRight = 0.5f; _card.AnchorTop = 0.3f; _card.AnchorBottom = 0.3f;
        _card.GrowHorizontal = Control.GrowDirection.Both;
        _card.CustomMinimumSize = new Vector2(360, 0);
        _cardBody.AutowrapMode = TextServer.AutowrapMode.WordSmart; _cardBody.CustomMinimumSize = new Vector2(360, 0);
        _cardTitle.ThemeTypeVariation = HudTheme.CardTitle;
        var box = new VBoxContainer();
        box.AddChild(_cardTitle); box.AddChild(_cardBody); box.AddChild(_cardOk);
        _cardOk.Pressed += DismissCard;
        _card.AddChild(box);
        _card.Visible = false;
        _root.AddChild(_card);
    }

    public void DismissCard() => _card.Visible = false;

    private void UpdateCards()
    {
        var c = _s.Client;
        if (c.MorningLedger is { } ledger && !ReferenceEquals(ledger, _shownLedger))
        {
            _shownLedger = ledger;
            _cards.Enqueue(("While you were away", ledger.Text));
        }
        if (c.HasEconomy)
            foreach (var def in _arrivals.Observe(_s.Db, c.Tech))
            {
                var intro = _s.Db.Npcs.TryGetValue(def.Npc!, out var npc) ? npc.IntroLines : [];
                _cards.Enqueue(($"{Townsfolk.Name(def.Npc!)} has arrived", string.Join("\n\n", intro.Prepend(Townsfolk.ArrivalLine(def)))));
            }
        if (_card.Visible || !_cards.TryDequeue(out var next)) return;
        (_cardTitle.Text, _cardBody.Text) = next;
        _card.Visible = true;
    }

    private string BuildNpc(BuildingDef landmark, StringBuilder sb, List<(string Text, Func<Intent> Make, string What)> wanted)
    {
        sb.AppendLine($"{Townsfolk.Name(landmark.Npc!)} - {landmark.Name}   Treasury: {_s.Client.Treasury}g");
        _blueprints = [];
        if (_npcTab == NpcTab.Favor) BuildFavor(landmark.Npc!, sb, wanted);
        else
            switch (Townsfolk.ShopOf(landmark.Npc))
            {
                case ShopKind.Market: AddForSale(sb, wanted); break;
                case ShopKind.Smithy: AddUpgrades(sb, wanted); break;
                case ShopKind.Botanist: AddBotanist(sb); break;
            }
        return $"N{_targetId}{_npcTab}|" + string.Join("|", wanted.Select(w => w.Text).Concat(_blueprints.Select(b => b.Id)));
    }

    /// <summary>The favor card: the one open favor, what the town has handed over so far, and what it pays.</summary>
    private void BuildFavor(string npc, StringBuilder sb, List<(string Text, Func<Intent> Make, string What)> wanted)
    {
        var c = _s.Client;
        var chain = c.Favors.FirstOrDefault(f => f.Npc == npc);
        if (chain is null) { sb.AppendLine("No favors yet."); return; }
        var total = _s.Db.Contracts.Values.Count(d => d.Giver == npc);
        if (_s.Db.Contracts.TryGetValue(chain.OpenId, out var favor))
        {
            sb.AppendLine($"— Favor {favor.Order} of {total} —");
            foreach (var want in favor.Wants)
            {
                var given = chain.Delivered.FirstOrDefault(d => d.Item == want.Item)?.N ?? 0;
                sb.AppendLine($"{ItemName(want.Item)}: {given}/{want.N} (you carry {c.Inventory.GetValueOrDefault(want.Item)})");
            }
            sb.AppendLine($"Reward: {Townsfolk.Rewards(_s.Db, favor)}");
            sb.AppendLine("No time limit. Deliveries are kept; stand by the landmark.");
            var id = favor.Id;
            wanted.Add(("Deliver what you carry", () => new DeliverFavorIntent { FavorId = id }, "Deliver favor"));
            wanted.Add(("Deliver, topping up from stockpiles", () => new DeliverFavorIntent { FavorId = id, UseStockpiles = true }, "Deliver favor"));
        }
        else sb.AppendLine($"All {total} favors done. Thank you!");
        var stories = Favors.RevealedBackstory(chain.Completed.ToHashSet(), _s.Db, npc).ToList();
        if (stories.Count > 0) sb.AppendLine($"Stories heard: {string.Join(", ", stories.Select(Townsfolk.Name))}");
        var dressing = Townsfolk.Dressing(_s.Db, npc, c.Tech);
        if (dressing.Count > 0) sb.AppendLine($"Unlocked: {string.Join(", ", dressing.Select(Townsfolk.Name))}");
    }

    private void AddUpgrades(StringBuilder sb, List<(string Text, Func<Intent> Make, string What)> wanted)
    {
        sb.AppendLine("— Tool upgrades —");
        foreach (var tool in _s.Db.Tools.Values.OrderBy(t => t.Id, StringComparer.Ordinal))
        {
            var at = Math.Max(0, tool.Tiers.FindIndex(t => t.Id == _s.Client.ToolTiers.GetValueOrDefault(tool.Id)));
            sb.AppendLine($"{tool.Name}: {tool.Tiers[at].Id}");
            if (at + 1 >= tool.Tiers.Count) continue;
            var next = tool.Tiers[at + 1];
            var gate = MiningView.UpgradeGateLabel(next, _s.Client.HasTech);
            if (gate is not null)
            {
                sb.AppendLine($"  -> {next.Id}: {gate}");
                continue;
            }
            var cost = next.Upgrade ?? new ToolUpgradeDef();
            var id = tool.Id;
            var gold = Townsfolk.UpgradeGold(_s.Db, Townsfolk.CompletedFavors(_s.Client.Favors), cost.Gold);
            wanted.Add(($"{tool.Name} -> {next.Id} ({Wants(cost.Items)}, {gold}g)", () => new UpgradeToolIntent { Tool = id }, $"Upgrade {id}"));
        }
    }

    private void AddBotanist(StringBuilder sb)
    {
        sb.AppendLine("— Almanac —");
        foreach (var sp in _s.Db.Species.Values.Where(s => s.Stages.Any(st => st.IsEvolution)).OrderBy(s => s.Id, StringComparer.Ordinal))
        {
            sb.AppendLine(sp.Name);
            foreach (var st in sp.Stages.Where(st => st.IsEvolution))
            {
                var name = st.Branches.Count == 0 ? st.Id : string.Join(" / ", st.Branches.Select(b => $"{b.Id} ({b.When?.Environment})"));
                sb.AppendLine($"  {name}\n    {st.MinAgeSeasons} season(s), fed {st.FedRatio:P0}, housed {st.HabitatRatio:P0}, treat {ItemName(st.TreatItem ?? "")}");
            }
        }
        sb.AppendLine("— Blueprints —");
        _blueprints = _s.Db.Buildings.Values.Where(b => !b.IsLandmark && b.Unlock == Farm.Sim.Economy.Tech.BotanicalBuilt)
            .OrderBy(b => b.Id, StringComparer.Ordinal).ToList();
        foreach (var b in _blueprints)
            sb.AppendLine($"{b.Name}: {string.Join(", ", b.Materials.OrderBy(m => m.Key, StringComparer.Ordinal).Select(m => $"{m.Value}x {ItemName(m.Key)}"))}");
    }

    /// <summary>The NPC panel's local buttons (tabs, blueprint cursor): they send nothing by themselves.</summary>
    private void AddNpcButtons()
    {
        var tabs = new HBoxContainer();
        foreach (var tab in new[] { NpcTab.Shop, NpcTab.Favor })
        {
            var button = new Button { Text = tab.ToString(), Disabled = tab == _npcTab };
            button.Pressed += () => _npcTab = tab;
            tabs.AddChild(button);
        }
        _buttons.AddChild(tabs);
        _buttons.MoveChild(tabs, 0);
        foreach (var def in _blueprints)
        {
            var button = new Button { Text = $"Place {def.Name} blueprint" };
            var id = def.Id;
            button.Pressed += () => { BlueprintPicked?.Invoke(id); Close(); };
            _buttons.AddChild(button);
        }
    }
}
