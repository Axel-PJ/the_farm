using System.Text;
using Farm.Protocol;
using Farm.Protocol.Client;
using Farm.Sim.Economy;

namespace Farm.Client;

/// <summary>Economy panels: the always-available Merchant/Contract board and the Town Ledger (view-gated by the <c>town_ledger</c> tech).</summary>
public partial class Hud
{

    private static readonly string[] Modes = ["do_n", "until_stock", "forever"];

    private string ItemName(string id) => _s.Db.Items.GetValueOrDefault(id)?.Name ?? id;

    private string Wants(IEnumerable<Farm.Sim.Content.ItemStackDef> w) => string.Join(", ", w.Select(x => $"{x.N}x {ItemName(x.Item)}"));

    private string BuildMerchant(StringBuilder sb, List<(string Text, Func<Intent> Make, string What)> wanted)
    {
        var c = _s.Client;
        sb.AppendLine($"Traveling Merchant   Treasury: {c.Treasury}g");
        sb.AppendLine("— Contracts —");
        foreach (var snap in c.Contracts) // the server decides what is on the board (season pools)
        {
            if (!_s.Db.Contracts.TryGetValue(snap.Id, out var def)) continue;
            var st = snap.Status;
            var tag = st == (int)ContractStatus.Completed ? "[done]" : st == (int)ContractStatus.Expired ? "[expired]" : "";
            sb.AppendLine($"{def.Id}: {Wants(def.Wants)} -> {def.RewardGold}g {tag}");
            if (st != (int)ContractStatus.Active) continue;
            var id = def.Id;
            var have = def.Wants.All(w => c.Inventory.GetValueOrDefault(w.Item) >= w.N);
            wanted.Add(($"Deliver {id} ({def.RewardGold}g){(have ? "" : " - need items")}", () => new FulfillContractIntent { ContractId = id, UseStockpiles = true }, $"Deliver {id}"));
        }
        AddForSale(sb, wanted);
        if (c.HasTech(Farm.Sim.Economy.Tech.TownLedger)) sb.AppendLine("Town Ledger unlocked - press L.");
        return "M" + string.Join("|", wanted.Select(w => w.Text)) + c.Tech.Count;
    }

    /// <summary>Merchant stock as this town sees it: tech-gated entries hidden, items at this season's price.</summary>
    private void AddForSale(StringBuilder sb, List<(string Text, Func<Intent> Make, string What)> wanted)
    {
        var c = _s.Client;
        sb.AppendLine("— For sale —");
        var completed = Townsfolk.CompletedFavors(c.Favors);
        foreach (var sale in _s.Db.Merchant.Sells)
        {
            if (sale.RequiresTech is { } req && !c.HasTech(req)) continue;
            if (sale.Item is { } item)
                wanted.Add(($"Buy {ItemName(item)} ({Townsfolk.BuyPrice(_s.Db, completed, item, sale.Price, (Farm.Sim.Season)c.WorldSeason)}g)", () => new BuyItemIntent { Item = item, N = 1 }, $"Buy {item}"));
            else if (sale.Species is { } sp)
                wanted.Add(($"Hire {_s.Db.Species.GetValueOrDefault(sp)?.Name ?? sp} ({sale.Price}g)", () => new HireWorkerIntent { Species = sp }, $"Hire {sp}"));
            else if (sale.Tech is { } tech && !c.HasTech(tech))
                wanted.Add(($"Unlock {tech} ({sale.Price}g)", () => new BuyTechIntent { Tech = tech }, $"Unlock {tech}"));
        }
    }

    private string BuildLedger(StringBuilder sb, List<(string Text, Func<Intent> Make, string What)> wanted)
    {
        var c = _s.Client;
        // The [held] line is wider than the panel: grow it to the left, not off-screen.
        _panel.OffsetRight = -10; _panel.GrowHorizontal = Godot.Control.GrowDirection.Begin;
        sb.AppendLine("Town Ledger");
        sb.AppendLine("— Worker priorities (click to cycle 0 off..4 top) —");
        foreach (var w in c.Workers)
        {
            sb.AppendLine($"{w.Name} ({w.Species}) {w.Activity}");
            if (KeepsakeView.GuideLine(_s.Db, w.Species) is { } keepsake)
                sb.AppendLine($"  {keepsake}{(string.IsNullOrEmpty(w.KeepsakeItem) ? "" : " [held]")}");
            var wid = w.Id;
            foreach (var p in w.Priorities)
            {
                var type = p.Item; var next = (p.N + 1) % 5;
                wanted.Add(($"{w.Name}: {type} [{p.N}]", () => new SetWorkerPriorityIntent { WorkerId = wid, WorkType = type, Priority = next }, $"{w.Name} {type}->{next}"));
            }
        }
        sb.AppendLine("— Bills —");
        foreach (var st in c.Stations)
        {
            var def = _s.Db.Workstations[st.Def];
            sb.AppendLine($"{def.Name} ({st.X},{st.Y})");
            var sid = st.Id;
            foreach (var b in st.Bills)
            {
                var bid = b.Id; var paused = b.Paused;
                sb.AppendLine($"  {b.Recipe} {b.Mode} {b.Done}/{b.Target}{(paused ? " [paused]" : "")} block={(Farm.Sim.Logistics.BlockReason)b.Block}");
                wanted.Add(($"{(paused ? "Resume" : "Pause")} {b.Recipe}", () => new BillControlIntent { StationId = sid, BillId = bid, Paused = !paused }, "Bill pause"));
                wanted.Add(($"Remove {b.Recipe}", () => new BillControlIntent { StationId = sid, BillId = bid, Remove = true }, "Bill remove"));
            }
            foreach (var r in def.Recipes)
                foreach (var mode in Modes)
                {
                    var recipe = r; var m = mode;
                    wanted.Add(($"+ {r} {m}{(m == "forever" ? "" : " x5")}", () => new AddBillIntent { StationId = sid, Recipe = recipe, Mode = m, Target = m == "forever" ? 0 : 5 }, $"Add bill {recipe}"));
                }
        }
        sb.AppendLine("— Stockpiles (click to cycle priority) —");
        foreach (var z in c.Stockpiles)
        {
            sb.AppendLine($"#{z.Id} {z.W}x{z.H}: {Fmt(z.Items)}");
            var zid = z.Id; var next = (z.Priority + 1) % 5;
            wanted.Add(($"Stockpile #{z.Id} priority [{z.Priority}]", () => new SetStockpilePriorityIntent { StockpileId = zid, Priority = next }, "Stockpile priority"));
        }
        return "L" + string.Join("|", wanted.Select(x => x.Text));
    }
}
