using System.Text;
using Farm.Protocol;
using Farm.Sim.Fishing;
using Farm.Sim.Mounts;
using Farm.Sim.Museum;
using Godot;

namespace Farm.Client;

public partial class Hud
{
    private long _fishingCastTick = -1;
    private FishingGaugeState _fishingGauge;
    private readonly List<bool> _fishingInputs = [];
    private double _fishingAccum;
    private bool _fishingReeled;

    /// <summary>Advances the local 20 Hz fishing gauge when a server bite is active and sends <see cref="ReelFishIntent"/> on completion.</summary>
    private void UpdateFishing(double delta)
    {
        var fs = _s.Client.FishingState;
        if (fs is null || !fs.Active)
        {
            if (_fishingCastTick >= 0)
            {
                _fishingCastTick = -1;
                _fishingInputs.Clear();
                _fishingAccum = 0;
                _fishingReeled = false;
                if (_kind == PanelKind.Fishing) Close();
            }
            return;
        }

        if (_fishingCastTick != fs.CastTick)
        {
            _fishingCastTick = fs.CastTick;
            _fishingGauge = FishingGaugeState.Create(fs.GaugeSeed, fs.Difficulty, fs.CaptureWindowBonus);
            _fishingInputs.Clear();
            _fishingAccum = 0;
            _fishingReeled = false;
            Open(PanelKind.Fishing, 0);
        }

        var currentTick = _s.Clock is not null ? (long)Math.Floor(_s.Clock.Tick) : fs.CastTick;
        if (currentTick < fs.BiteTick || _fishingReeled) return;

        const double step = 1.0 / 20.0;
        _fishingAccum = Math.Min(_fishingAccum + delta, step * 5);
        var held = Input.IsKeyPressed(Key.Space) || Input.IsMouseButtonPressed(MouseButton.Left);
        while (_fishingAccum >= step && !_fishingGauge.Finished)
        {
            _fishingAccum -= step;
            _fishingInputs.Add(held);
            FishingGauge.Advance(ref _fishingGauge, fs.GaugeSeed, fs.Difficulty, held);
        }

        if (_fishingGauge.Finished && !_fishingReeled)
        {
            _fishingReeled = true;
            _s.Send(new ReelFishIntent { Inputs = _fishingInputs.ToList() }, "Reel fish");
        }
    }

    private string BuildFishingPanel(StringBuilder sb, List<(string Text, Func<Intent> Make, string What)> wanted)
    {
        var fs = _s.Client.FishingState;
        if (fs is null || !fs.Active)
        {
            sb.AppendLine("Not fishing.");
            return "F0";
        }

        var currentTick = _s.Clock is not null ? (long)Math.Floor(_s.Clock.Tick) : fs.CastTick;
        sb.AppendLine($"Fishing at ({fs.WaterX}, {fs.WaterY})");
        if (currentTick < fs.BiteTick)
        {
            var waitSec = Math.Max(0, (fs.BiteTick - currentTick) / 20.0);
            sb.AppendLine($"Waiting for a bite... ({waitSec:F1}s)");
        }
        else
        {
            sb.AppendLine("! BITE ! Hold Space or Left-Click to keep the fish in the zone!");
            var barLo = Math.Max(0, _fishingGauge.CursorPos - _fishingGauge.HalfWindow);
            var barHi = Math.Min(FishingGaugeState.TrackMax, _fishingGauge.CursorPos + _fishingGauge.HalfWindow);
            const int slots = 20;
            var gaugeBar = new char[slots];
            for (var i = 0; i < slots; i++)
            {
                var pos = i * FishingGaugeState.TrackMax / slots;
                var inBar = pos >= barLo && pos <= barHi;
                var isFish = Math.Abs(pos - _fishingGauge.FishPos) < FishingGaugeState.TrackMax / slots;
                gaugeBar[i] = isFish ? 'F' : inBar ? '=' : '.';
            }
            sb.AppendLine($"[{new string(gaugeBar)}]");
            sb.AppendLine($"Progress: {_fishingGauge.Progress / 10}%  (step {_fishingGauge.Step})");
        }

        wanted.Add(("Cancel fishing", () => new CancelFishingIntent(), "Cancel fishing"));
        return "F1";
    }

    private string BuildSealPanel(StringBuilder sb, List<(string Text, Func<Intent> Make, string What)> wanted)
    {
        var c = _s.Client;
        sb.AppendLine("Spinning Seal (Port)");
        sb.AppendLine($"Shared sardines given: {c.SealSardines}");
        sb.AppendLine("Milestones:");
        foreach (var ms in SpinningSeal.Milestones)
        {
            var done = c.SealClaimed.Contains(ms.Threshold) ? "[claimed]" : $"{Math.Min(c.SealSardines, ms.Threshold)}/{ms.Threshold}";
            var reward = !string.IsNullOrEmpty(ms.RewardItem)
                ? $"{ms.RewardCount}x {ItemName(ms.RewardItem)}"
                : ms.UnlockTech ?? "";
            sb.AppendLine($"  {ms.Threshold} sardines: {reward} {done}");
        }

        var have = c.Inventory.GetValueOrDefault(SpinningSeal.SardineItemId);
        sb.AppendLine($"Your sardines: {have}");
        if (have >= 1)
            wanted.Add(("Feed 1 sardine", () => new FeedSealIntent { Count = 1 }, "Feed seal"));
        if (have >= 5)
            wanted.Add(("Feed 5 sardines", () => new FeedSealIntent { Count = 5 }, "Feed seal x5"));
        if (have > 1)
            wanted.Add(($"Feed all ({have})", () => new FeedSealIntent { Count = have }, "Feed all sardines"));
        return $"SEAL:{have}:{c.SealSardines}";
    }

    private string BuildFisherPanel(StringBuilder sb, List<(string Text, Func<Intent> Make, string What)> wanted)
    {
        var c = _s.Client;
        sb.AppendLine("Old Fisher (Port)");
        sb.AppendLine("Click any nearby water tile with a fishing rod in your inventory to cast a line.");
        sb.AppendLine("Hold Space or Left-Click when a fish bites to reel it in!");
        var hasWood = c.Inventory.GetValueOrDefault("fishing_rod_wood") > 0;
        var hasCopper = c.Inventory.GetValueOrDefault("fishing_rod_copper") > 0;
        var hasIron = c.Inventory.GetValueOrDefault("fishing_rod_iron") > 0;
        sb.AppendLine($"Your rods: {(hasIron ? "Iron " : "")}{(hasCopper ? "Copper " : "")}{(hasWood ? "Wood" : (hasCopper || hasIron ? "" : "none (buy at Merchant)"))}");
        return "FISHER";
    }

    private string BuildMuseumPanel(StringBuilder sb, List<(string Text, Func<Intent> Make, string What)> wanted)
    {
        var c = _s.Client;
        var ms = new MuseumState();
        ms.DonatedIds.UnionWith(c.MuseumDonated);
        ms.ClaimedRewards.UnionWith(c.MuseumClaimed);
        var wings = MuseumSystem.DeriveWings(_s.Db, ms);
        sb.AppendLine("Island Museum — 4 Wings");
        foreach (var w in wings)
        {
            sb.AppendLine($"  {w.Name}: {w.DonatedCount}/{w.TotalCount} ({w.Percent}%)");
            var filled = w.Vitrines.Where(v => v.Filled).Select(v => ItemName(v.ItemId)).ToList();
            if (filled.Count > 0)
                sb.AppendLine($"    On display: {string.Join(", ", filled)}");
        }

        foreach (var wing in _s.Db.Museum.Wings)
        {
            foreach (var itemId in wing.Items)
            {
                if (c.MuseumDonated.Contains(itemId)) continue;
                if (c.Inventory.GetValueOrDefault(itemId) <= 0) continue;
                var id = itemId;
                wanted.Add(($"Donate {ItemName(id)} ({wing.Name})", () => new DonateMuseumIntent { ItemId = id }, $"Donate {id}"));
            }
        }
        return "MUS:" + string.Join(",", wanted.Select(w => w.Text));
    }

    private string? BuildPenPanel(StringBuilder sb, List<(string Text, Func<Intent> Make, string What)> wanted)
    {
        var c = _s.Client;
        var pen = c.Buildings.FirstOrDefault(b => b.Id == _targetId);
        if (pen is null || !_s.Db.Buildings.TryGetValue(pen.Def, out var bdef)) return null;

        var penId = pen.Id;
        var animalsInPen = c.Livestock.Where(a => !a.Wild && a.PenId == penId).ToList();
        sb.AppendLine($"{bdef.Name} ({pen.X},{pen.Y})");
        sb.AppendLine($"Animals housed: {animalsInPen.Count}");
        foreach (var a in animalsInPen)
        {
            var sName = _s.Db.Livestock.TryGetValue(a.Species, out var sdef) ? sdef.Name : a.Species;
            sb.AppendLine($"  #{a.Id} {sName} — {(a.Fed ? "Fed" : "Hungry")}, Produce {a.StoredProduce}");
        }

        foreach (var def in _s.Db.Livestock.Values.OrderBy(d => d.Id, StringComparer.Ordinal))
        {
            if (def.Housing != pen.Def) continue;
            if (!string.IsNullOrEmpty(def.CagedItem) && c.Inventory.GetValueOrDefault(def.CagedItem) > 0)
            {
                var caged = def.CagedItem;
                wanted.Add(($"Release {ItemName(caged)}", () => new ReleaseCagedLivestockIntent { CagedItem = caged, PenId = penId }, $"Release {def.Name}"));
            }
            if (c.UnlockedLivestock.Contains(def.Id))
            {
                var sp = def.Id;
                wanted.Add(($"Buy {def.Name} ({def.BuyPrice}g)", () => new BuyLivestockIntent { Species = sp, PenId = penId }, $"Buy {def.Name}"));
            }
        }

        foreach (var wild in c.Livestock.Where(a => a.Wild && a.LeashedToPlayerId != 0))
        {
            if (!_s.Db.Livestock.TryGetValue(wild.Species, out var sdef) || sdef.Housing != pen.Def) continue;
            var aid = wild.Id;
            wanted.Add(($"House leashed {sdef.Name} (#{aid})", () => new CompleteLeashIntent { AnimalId = aid, PenId = penId }, $"Repatriate {sdef.Name}"));
        }

        return $"PEN:{penId}:" + string.Join(",", wanted.Select(w => w.Text));
    }

    private string? BuildLivestockPanel(StringBuilder sb, List<(string Text, Func<Intent> Make, string What)> wanted)
    {
        var c = _s.Client;
        var animal = c.Livestock.FirstOrDefault(a => a.Id == _targetId);
        if (animal is null) return null;

        var def = _s.Db.Livestock.GetValueOrDefault(animal.Species);
        var name = def?.Name ?? animal.Species;
        sb.AppendLine($"{name} (#{animal.Id}){(animal.Rare ? " [Rare]" : "")}");
        if (animal.Wild)
        {
            sb.AppendLine(animal.LeashedToPlayerId != 0
                ? "Status: Wild (following on leash — lead to a matching pen!)"
                : $"Status: Wild (use {(def?.TameMethod ?? "leash")} + {ItemName(def?.TameBait ?? "")})");
            var aid = animal.Id;
            if (animal.LeashedToPlayerId == 0)
                wanted.Add(($"Tame / Repatriate {name}", () => new TameLivestockIntent { AnimalId = aid }, $"Tame {name}"));
            return $"ANW:{aid}:{animal.LeashedToPlayerId}";
        }

        sb.AppendLine($"Feed: {(animal.Fed ? "Fed" : "Hungry")}");
        sb.AppendLine($"Stored produce: {animal.StoredProduce}");
        var id = animal.Id;
        wanted.Add(("Pet", () => new PetLivestockIntent { AnimalId = id }, $"Pet {name}"));
        wanted.Add(($"Feed ({ItemName(def?.FeedItem ?? "hay")})", () => new FeedLivestockIntent { AnimalId = id }, $"Feed {name}"));
        if (animal.StoredProduce > 0)
            wanted.Add(($"Collect {ItemName(def?.ProduceItem ?? "produce")} ({animal.StoredProduce})", () => new CollectLivestockIntent { AnimalId = id }, $"Collect {name}"));
        return $"AND:{id}:{animal.StoredProduce}";
    }

    private string BuildMountsPanel(StringBuilder sb, List<(string Text, Func<Intent> Make, string What)> wanted)
    {
        var c = _s.Client;
        sb.AppendLine("Mounts (V)");
        sb.AppendLine(string.IsNullOrEmpty(c.MountedId)
            ? "Currently: On foot"
            : $"Mounted: {_s.Db.Mounts.GetValueOrDefault(c.MountedId)?.Name ?? c.MountedId}");
        var hasWhistle = c.Inventory.GetValueOrDefault(MountRules.CallWhistleItemId) > 0;
        sb.AppendLine($"Call Whistle: {(hasWhistle ? "owned" : "not owned (buy at Merchant)")}");

        if (!string.IsNullOrEmpty(c.MountedId))
            wanted.Add(("Dismount", () => new DismountIntent(), "Dismount"));

        foreach (var def in _s.Db.Mounts.Values.OrderBy(m => m.BuyPrice))
        {
            var unlocked = c.UnlockedMounts.Contains(def.Id);
            var lightNote = def.CaveLightRadius > 0 ? $" · cave light r={def.CaveLightRadius}" : "";
            sb.AppendLine($"  {def.Name} (x{def.SpeedMultiplier:0.0}{lightNote}) — {(unlocked ? "Owned" : $"{def.BuyPrice}g")}");
            var mid = def.Id;
            if (!unlocked)
                wanted.Add(($"Buy {def.Name} ({def.BuyPrice}g)", () => new BuyMountIntent { MountId = mid }, $"Buy {def.Name}"));
            else if (c.MountedId != mid)
                wanted.Add(($"Mount {def.Name}", () => new MountIntent { MountId = mid }, $"Mount {def.Name}"));
        }
        return $"MNT:{c.MountedId}:{string.Join(",", c.UnlockedMounts.OrderBy(x => x))}";
    }
}
