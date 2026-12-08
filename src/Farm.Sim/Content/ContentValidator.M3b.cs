namespace Farm.Sim.Content;

internal static partial class ContentValidator
{
    private static readonly HashSet<string> FishZones = ["pond", "river", "waterfall", "port"];
    private static readonly HashSet<string> MuseumWingIds = ["fossils", "insects", "fish", "relics_botanical"];
    private static readonly HashSet<int> MuseumMilestonePercents = [10, 25, 50, 75, 100];
    private static readonly HashSet<string> InsectRegions = ["village", "forest", "mountains", "port"];
    private static readonly HashSet<string> LivestockHousings = ["coop", "barn"];
    private static readonly HashSet<string> LivestockWildRegions = ["forest", "mountains", "wildlands"];
    private static readonly HashSet<string> TameMethods = ["leash", "cage"];

    private static void ValidateFish(ContentDatabase db, List<ContentIssue> e)
    {
        var f = ContentLoader.FishFile;
        foreach (var fish in db.Fish.Values)
        {
            var p = fish.Id;
            CheckId(f, fish.Id, e);
            Ref(f, p, "item", fish.Id, db.Items, e);
            if (string.IsNullOrWhiteSpace(fish.Name)) e.Add(new(f, $"{p}.name", "name must not be empty."));
            if (fish.Zones.Count == 0) e.Add(new(f, $"{p}.zones", "must declare at least one zone."));
            foreach (var z in fish.Zones) Enum(f, $"{p}.zones", z, FishZones, e);
            if (fish.Zones.Distinct().Count() != fish.Zones.Count) e.Add(new(f, $"{p}.zones", "duplicate zone."));
            foreach (var s in fish.Seasons) Enum(f, $"{p}.seasons", s, Seasons, e);
            if (fish.Seasons.Distinct().Count() != fish.Seasons.Count) e.Add(new(f, $"{p}.seasons", "duplicate season."));
            foreach (var b in fish.Bands) Enum(f, $"{p}.bands", b, Bands, e);
            if (fish.Bands.Distinct().Count() != fish.Bands.Count) e.Add(new(f, $"{p}.bands", "duplicate band."));
            if (fish.Difficulty is < 1 or > 100) e.Add(new(f, $"{p}.difficulty", "difficulty must be within 1..100."));
            if (fish.Weight < 1) e.Add(new(f, $"{p}.weight", "weight must be >= 1."));
            if (fish.PreferredBait is not null) Ref(f, $"{p}.preferred_bait", "item", fish.PreferredBait, db.Items, e);
        }
    }

    private static void ValidateMuseum(ContentDatabase db, List<ContentIssue> e)
    {
        var f = ContentLoader.MuseumFile;
        var seenWings = new HashSet<string>(StringComparer.Ordinal);
        var seenItems = new HashSet<string>(StringComparer.Ordinal);

        foreach (var wing in db.Museum.Wings)
        {
            var p = $"wings.{wing.Id}";
            CheckId(f, wing.Id, e, p);
            Enum(f, p, wing.Id, MuseumWingIds, e);
            if (!seenWings.Add(wing.Id)) e.Add(new(f, p, "duplicate museum wing."));
            if (string.IsNullOrWhiteSpace(wing.Name)) e.Add(new(f, $"{p}.name", "name must not be empty."));
            if (wing.Items.Count == 0) e.Add(new(f, $"{p}.items", "wing must declare at least one donatable item."));

            foreach (var itemId in wing.Items)
            {
                Ref(f, $"{p}.items", "item", itemId, db.Items, e);
                if (!seenItems.Add(itemId)) e.Add(new(f, $"{p}.items.{itemId}", "item appears in more than one museum slot."));
            }

            var seenPercents = new HashSet<int>();
            foreach (var ms in wing.Milestones)
            {
                var mp = $"{p}.milestones[{ms.Percent}]";
                if (!MuseumMilestonePercents.Contains(ms.Percent))
                    e.Add(new(f, mp, "percent must be one of 10, 25, 50, 75, 100."));
                if (!seenPercents.Add(ms.Percent))
                    e.Add(new(f, mp, "duplicate milestone percent."));
                Stacks(db, f, $"{mp}.reward_items", ms.RewardItems, e);
                foreach (var u in ms.Unlocks) CheckId(f, u, e, $"{mp}.unlocks");
                if (ms.TrophyId is not null) CheckId(f, ms.TrophyId, e, $"{mp}.trophy_id");
            }
        }

        var seenInsects = new HashSet<string>(StringComparer.Ordinal);
        foreach (var ins in db.Museum.Insects)
        {
            var p = $"insects.{ins.Id}";
            CheckId(f, ins.Id, e, p);
            if (!seenInsects.Add(ins.Id)) e.Add(new(f, p, "duplicate insect id."));
            Ref(f, p, "item", ins.Id, db.Items, e);
            if (string.IsNullOrWhiteSpace(ins.Name)) e.Add(new(f, $"{p}.name", "name must not be empty."));
            if (ins.Regions.Count == 0) e.Add(new(f, $"{p}.regions", "must declare at least one region."));
            foreach (var r in ins.Regions) Enum(f, $"{p}.regions", r, InsectRegions, e);
            foreach (var s in ins.Seasons) Enum(f, $"{p}.seasons", s, Seasons, e);
            foreach (var b in ins.Bands) Enum(f, $"{p}.bands", b, Bands, e);
            if (ins.Weight < 1) e.Add(new(f, $"{p}.weight", "weight must be >= 1."));
        }
    }

    private static void ValidateLivestock(ContentDatabase db, List<ContentIssue> e)
    {
        var f = ContentLoader.LivestockFile;
        foreach (var sp in db.Livestock.Values)
        {
            var p = sp.Id;
            CheckId(f, sp.Id, e);
            if (string.IsNullOrWhiteSpace(sp.Name)) e.Add(new(f, $"{p}.name", "name must not be empty."));
            Enum(f, $"{p}.housing", sp.Housing, LivestockHousings, e);
            foreach (var r in sp.WildRegions) Enum(f, $"{p}.wild_regions", r, LivestockWildRegions, e);
            Enum(f, $"{p}.tame_method", sp.TameMethod, TameMethods, e);
            Ref(f, $"{p}.tame_bait", "item", sp.TameBait, db.Items, e);
            if (sp.TameMethod == "cage")
            {
                if (string.IsNullOrEmpty(sp.CagedItem))
                    e.Add(new(f, $"{p}.caged_item", "cage tame method requires caged_item."));
                else
                    Ref(f, $"{p}.caged_item", "item", sp.CagedItem, db.Items, e);
            }
            else if (sp.CagedItem is not null)
            {
                Ref(f, $"{p}.caged_item", "item", sp.CagedItem, db.Items, e);
            }

            Ref(f, $"{p}.feed_item", "item", sp.FeedItem, db.Items, e);
            if (sp.FeedDurationTicks < 1) e.Add(new(f, $"{p}.feed_duration_ticks", "must be >= 1."));
            Ref(f, $"{p}.produce_item", "item", sp.ProduceItem, db.Items, e);
            if (sp.ProduceIntervalTicks < 1) e.Add(new(f, $"{p}.produce_interval_ticks", "must be >= 1."));
            if (sp.MaxStoredProduce < 1) e.Add(new(f, $"{p}.max_stored_produce", "must be >= 1."));
            if (sp.BuyPrice < 0) e.Add(new(f, $"{p}.buy_price", "must be >= 0."));
            if (sp.BreedCooldownTicks < 1) e.Add(new(f, $"{p}.breed_cooldown_ticks", "must be >= 1."));
            if (sp.RareProduceBonus < 0) e.Add(new(f, $"{p}.rare_produce_bonus", "must be >= 0."));
        }
    }

    private static void ValidateMounts(ContentDatabase db, List<ContentIssue> e)
    {
        var f = ContentLoader.MountsFile;
        foreach (var m in db.Mounts.Values)
        {
            var p = m.Id;
            CheckId(f, m.Id, e);
            if (string.IsNullOrWhiteSpace(m.Name)) e.Add(new(f, $"{p}.name", "name must not be empty."));
            if (m.SpeedMultiplier is < 1.6 or > 2.0)
                e.Add(new(f, $"{p}.speed_multiplier", "must be within [1.6, 2.0]."));
            if (m.TrailBonus < 0 || m.OffroadBonus < 0)
                e.Add(new(f, p, "terrain bonuses must be >= 0."));
            if (m.CaveLightRadius < 0)
                e.Add(new(f, $"{p}.cave_light_radius", "must be >= 0."));
            if (m.UnlockMastery is not null)
            {
                Ref(f, $"{p}.unlock_mastery", "mastery", m.UnlockMastery, db.Masteries, e);
                if (m.UnlockLevel is < 1 or > MasteryMaxLevel)
                    e.Add(new(f, $"{p}.unlock_level", $"must be within 1..{MasteryMaxLevel}."));
            }
            if (m.UnlockTech is not null) CheckId(f, m.UnlockTech, e, $"{p}.unlock_tech");
            if (m.BuyPrice < 0) e.Add(new(f, $"{p}.buy_price", "must be >= 0."));
        }
    }
}
