using System.Text;
using Farm.Protocol;
using Farm.Protocol.Client;

namespace Farm.Client;

/// <summary>Construction site and bed panels.</summary>
public partial class Hud
{
    /// <summary>Returns the button signature, or null when the site is gone (completed, cancelled or out of interest).</summary>
    private string? BuildSitePanel(StringBuilder sb, List<(string Text, Func<Intent> Make, string What)> wanted)
    {
        var c = _s.Client;
        var site = c.Sites.FirstOrDefault(x => x.Id == _targetId);
        if (site is null || !_s.Db.Buildings.TryGetValue(site.Def, out var def)) return null;
        var id = site.Id;
        var shell = ConstructionView.IsStandingShell(site, _s.Db, c.Chunks);
        sb.AppendLine($"{def.Name}  ({site.X},{site.Y})");
        if (!site.Started)
        {
            sb.AppendLine($"Ruin. Charter fee: {site.CharterFee}g (treasury {c.Treasury}g)");
            wanted.Add(($"Pay charter ({site.CharterFee}g)", () => new StartSiteIntent { SiteId = id }, "Charter"));
            return $"R{id}";
        }
        var (_, work) = ConstructionView.Progress(site, _s.Db);
        sb.AppendLine($"Needs: {(site.Missing.Count == 0 ? "all materials delivered" : string.Join(", ", site.Missing.Select(m => $"{m.N}x {ItemName(m.Item)} (you have {c.Inventory.GetValueOrDefault(m.Item)})")))}");
        sb.AppendLine($"Built: {(int)(work * 100)}%");
        if (site.Missing.Count > 0) wanted.Add(("Deliver materials", () => new SiteDeliverIntent { SiteId = id }, "Deliver"));
        else wanted.Add(("Build (one swing)", () => new SiteBuildIntent { SiteId = id }, "Build"));
        // Cancelling a standing shell would remove the building itself (the Farmhouse), so it is not offered.
        if (!shell) wanted.Add(("Cancel site (full refund)", () => new CancelSiteIntent { SiteId = id }, "Cancel site"));
        return "C" + id + string.Join("|", wanted.Select(w => w.Text));
    }

    private string? BuildBedPanel(StringBuilder sb, List<(string Text, Func<Intent> Make, string What)> wanted)
    {
        var c = _s.Client;
        if (c.Beds.All(x => x.Id != _targetId)) return null;
        var asleep = _s.Sleep.Sleeping;
        sb.AppendLine("Bed (your respawn point once you sleep in it)");
        sb.AppendLine(c.TimeSkipping ? "Sleeping through the night..." : asleep ? "You are in bed." : "You can sleep at night (20:00-06:00).");
        sb.AppendLine($"In bed: {c.SleepingPlayers}/{Math.Max(1, c.OnlinePlayers)} players");
        wanted.Add((asleep ? "Get up" : "Sleep", () => new SleepIntent { Sleeping = !asleep }, asleep ? "Get up" : "Sleep"));
        return $"B{_targetId}{asleep}";
    }
}
