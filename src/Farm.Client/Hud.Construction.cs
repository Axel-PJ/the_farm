using System.Text;
using Farm.Protocol;
using Farm.Protocol.Client;
using Farm.Sim.Masteries;
using Godot;

namespace Farm.Client;

/// <summary>Construction site, bed and farm object panels.</summary>
public partial class Hud
{
    /// <summary>Raised when the player picks a farm object from the placement menu; the scene switches to placing it.</summary>
    public event Action<string>? FarmObjectPicked;
    /// <summary>Raised when the player picks a station from the placement menu; the scene switches to placing it.</summary>
    public event Action<string>? StationPicked;
    /// <summary>Raised when the player picks the mining bomb action from the placement menu.</summary>
    public event Action? BombPicked;
    /// <summary>Raised when the player picks the rail/stop/cart removal tool from the placement menu.</summary>
    public event Action? RemoveRailPicked;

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

    private string BuildFarmObjectsPanel(StringBuilder sb)
    {
        sb.AppendLine("Farm Objects & Mastery Stations");
        sb.AppendLine("Pick an item to place (left-click in world).");
        var sigParts = new List<string>();
        foreach (var fo in _s.Db.FarmObjects.Values.OrderBy(f => f.Id, StringComparer.Ordinal))
        {
            var cost = FormatMaterials(fo.Materials);
            var (unlocked, req) = FarmObjectUnlockStatus(fo.Id);
            var line = unlocked ? $"{fo.Name} ({cost})" : $"{fo.Name} ({cost}) {req}";
            sb.AppendLine($"  {line}");
            sigParts.Add($"{fo.Id}:{(unlocked ? "1" : "0")}:{line}");
        }
        foreach (var ws in MasteryGatedStations())
        {
            var (unlocked, req) = FarmObjectUnlockStatus(ws.Id);
            var line = unlocked ? $"{ws.Name} (station)" : $"{ws.Name} (station) {req}";
            sb.AppendLine($"  {line}");
            sigParts.Add($"st:{ws.Id}:{(unlocked ? "1" : "0")}:{line}");
        }
        var (bombUnlocked, bombReq) = FarmObjectUnlockStatus("mining_bomb");
        var bombLine = bombUnlocked ? "Mining Bomb (3x3 cave)" : $"Mining Bomb (3x3 cave) {bombReq}";
        sb.AppendLine($"  {bombLine}");
        sigParts.Add($"bomb:{(bombUnlocked ? "1" : "0")}:{bombLine}");
        return "FOList|" + string.Join("|", sigParts);
    }

    private void AddFarmObjectsButtons()
    {
        foreach (var fo in _s.Db.FarmObjects.Values.OrderBy(f => f.Id, StringComparer.Ordinal))
        {
            var cost = FormatMaterials(fo.Materials);
            var (unlocked, req) = FarmObjectUnlockStatus(fo.Id);
            var text = unlocked ? $"{fo.Name} ({cost})" : $"{fo.Name} ({cost}) {req}";
            var button = new Button { Text = text, Disabled = !unlocked };
            if (!unlocked) button.Modulate = new Color(0.65f, 0.65f, 0.65f, 0.85f);
            var id = fo.Id;
            button.Pressed += () => { FarmObjectPicked?.Invoke(id); Close(); };
            _buttons.AddChild(button);
        }
        foreach (var ws in MasteryGatedStations())
        {
            var (unlocked, req) = FarmObjectUnlockStatus(ws.Id);
            var text = unlocked ? $"{ws.Name} (station)" : $"{ws.Name} (station) {req}";
            var button = new Button { Text = text, Disabled = !unlocked };
            if (!unlocked) button.Modulate = new Color(0.65f, 0.65f, 0.65f, 0.85f);
            var id = ws.Id;
            button.Pressed += () => { StationPicked?.Invoke(id); Close(); };
            _buttons.AddChild(button);
        }
        var (bombUnlocked, bombReq) = FarmObjectUnlockStatus("mining_bomb");
        var bombBtn = new Button
        {
            Text = bombUnlocked ? "Mining Bomb (3x3 cave)" : $"Mining Bomb (3x3 cave) {bombReq}",
            Disabled = !bombUnlocked,
        };
        if (!bombUnlocked) bombBtn.Modulate = new Color(0.65f, 0.65f, 0.65f, 0.85f);
        bombBtn.Pressed += () => { BombPicked?.Invoke(); Close(); };
        _buttons.AddChild(bombBtn);

        var removeRailBtn = new Button { Text = "Remove Rail / Stop / Cart (X)" };
        removeRailBtn.Pressed += () => { RemoveRailPicked?.Invoke(); Close(); };
        _buttons.AddChild(removeRailBtn);
    }

    private IEnumerable<Farm.Sim.Content.WorkstationDef> MasteryGatedStations()
    {
        var unlockedPlanIds = _s.Db.Masteries.Values
            .SelectMany(m => m.Milestones)
            .SelectMany(ms => ms.Unlocks)
            .ToHashSet(StringComparer.Ordinal);
        return _s.Db.Workstations.Values
            .Where(ws => unlockedPlanIds.Contains(ws.Id) && !_s.Db.FarmObjects.ContainsKey(ws.Id))
            .OrderBy(ws => ws.Id, StringComparer.Ordinal);
    }

    private string? BuildFarmObjectPanel(StringBuilder sb, List<(string Text, Func<Intent> Make, string What)> wanted)
    {
        var c = _s.Client;
        var obj = c.FarmObjects.FirstOrDefault(x => x.Id == _targetId);
        if (obj is null) return null;
        var hasDef = _s.Db.FarmObjects.TryGetValue(obj.Def, out var def);
        sb.AppendLine($"{def?.Name ?? obj.Def}  ({obj.X},{obj.Y})");
        if (hasDef && def!.Kind == "sprinkler")
            sb.AppendLine($"Waters {(def.Pattern == "ring8" ? "8 surrounding tiles" : "4 adjacent tiles")} each morning.");
        if (hasDef && def!.Materials.Count > 0)
            sb.AppendLine($"Refund on remove: {FormatMaterials(def.Materials)}");
        var id = obj.Id;
        wanted.Add(("Remove", () => new RemoveFarmObjectIntent { Id = id }, "Remove farm object"));
        return $"FO{id}";
    }

    private static string FormatMaterials(IReadOnlyList<Farm.Sim.Content.ItemStackDef> materials) =>
        materials.Count == 0 ? "free" : string.Join(", ", materials.Select(m => $"{m.N} {m.Item}"));

    private (bool Unlocked, string? RequirementLabel) FarmObjectUnlockStatus(string planId)
    {
        var c = _s.Client;
        foreach (var id in PlayerMasteries.OrderedIds(_s.Db))
        {
            var def = _s.Db.Masteries[id];
            var xp = c.MasteryXp.TryGetValue(id, out var v) ? Math.Max(0, v) : 0;
            var level = PlayerMasteries.LevelForXp(def, xp);
            var unlocked = PlayerMasteries.UnlockedPlansFor(def, xp);
            foreach (var ms in def.Milestones.OrderBy(m => m.Level))
            {
                if (!ms.Unlocks.Contains(planId)) continue;
                if (level >= ms.Level || unlocked.Contains(planId))
                    return (true, null);
                var name = string.IsNullOrEmpty(def.Name) ? id : def.Name;
                return (false, $"({name} Lv.{ms.Level})");
            }
        }
        return (true, null);
    }
}
