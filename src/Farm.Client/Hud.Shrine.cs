using System.Text;
using Farm.Protocol;
using Farm.Protocol.Client;
using Farm.Sim.Content;

namespace Farm.Client;

/// <summary>The Grove Shrine panel (M2 creature evolution §2 and §4): evolve an eligible worker, fit or swap Golem parts.</summary>
public partial class Hud
{
    private string BuildShrine(StringBuilder sb, List<(string Text, Func<Intent> Make, string What)> wanted)
    {
        var c = _s.Client;
        var evolutions = ShrineMenu.Evolutions(_s.Db, c.Workers, c.Inventory);
        var golems = ShrineMenu.Golems(_s.Db, c.Workers, c.Inventory);
        var errands = c.Workers.Where(w => w.CanErrand).ToList();
        sb.AppendLine("Grove Shrine");
        if (evolutions.Count > 0) sb.AppendLine("— Evolve —");
        foreach (var e in evolutions)
        {
            sb.AppendLine($"{e.Name} → {e.TargetStage}");
            if (!e.HasTreat) { sb.AppendLine($"  needs {ItemName(e.TreatItem)}"); continue; }
            var id = e.WorkerId;
            wanted.Add(($"Evolve {e.Name} (offer {ItemName(e.TreatItem)})", () => new EvolveIntent { WorkerId = id }, $"Evolve {e.Name}"));
        }
        if (golems.Count > 0) sb.AppendLine("— Golem parts —");
        foreach (var g in golems)
        {
            sb.AppendLine($"{g.Name}: {string.Join(", ", g.Slots.Select((p, i) => $"slot {i + 1} {(p.Length == 0 ? "empty" : ItemName(p))}"))}");
            var id = g.WorkerId;
            foreach (var part in g.CarriedParts)
                for (var i = 0; i < PartSlots.Count; i++)
                {
                    var slot = i;
                    wanted.Add(($"{g.Name}: fit {ItemName(part)} in slot {slot + 1}{(g.Slots[slot].Length == 0 ? "" : " (swap)")}",
                        () => new FitPartIntent { WorkerId = id, Part = part, Slot = slot }, $"Fit {ItemName(part)}"));
                }
        }
        if (errands.Count > 0) sb.AppendLine("— Night errands —");
        foreach (var w in errands)
        {
            var id = w.Id;
            wanted.Add(($"{w.Name}: night errand", () => new SendErrandIntent { WorkerId = id }, $"{w.Name}: night errand"));
        }
        if (evolutions.Count == 0 && golems.Count == 0 && errands.Count == 0) sb.AppendLine("The grove is quiet.");
        // Worker ids are part of the signature: two creatures can share a name, and the buttons capture the id.
        return "G" + string.Join(",", evolutions.Select(e => e.WorkerId)) + ";" + string.Join(",", golems.Select(g => g.WorkerId)) + ";" + string.Join(",", errands.Select(w => w.Id)) + ";" + string.Join("|", wanted.Select(w => w.Text));
    }
}
