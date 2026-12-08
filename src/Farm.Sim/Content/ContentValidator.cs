using System.Text.RegularExpressions;

namespace Farm.Sim.Content;

/// <summary>Cross-reference and enum validation for a loaded <see cref="ContentDatabase"/> (ADR-003 "Validation").</summary>
internal static partial class ContentValidator
{
    // snake_case, optionally namespaced for mods (core:wheat).
    [GeneratedRegex(@"^([a-z][a-z0-9_]*:)?[a-z][a-z0-9_]*$")]
    private static partial Regex IdPattern();

    private static readonly HashSet<string> WaterNeeds = ["low", "normal", "high"];
    private static readonly HashSet<string> Bands = ["day", "night", "any"];
    private static readonly string[] SeasonNames = ["spring", "summer", "autumn", "winter"];
    private static readonly HashSet<string> Seasons = [.. SeasonNames];
    private static readonly HashSet<string> CropEnvironments = ["outdoor", "indoor"];
    private static readonly HashSet<string> Environments = ["outdoor", "indoor", "cave"];
    private static readonly HashSet<string> Schedules = ["day", "night", "24_7"];
    private static readonly HashSet<string> SpeciesKinds = ["organic", "construct"];
    private static readonly HashSet<string> PowerKinds = ["food", "fuel"];
    private static readonly HashSet<string> ModifierKinds = ["price_mult"];
    private static readonly HashSet<string> ModifierScopes = ["seeds", "tool_upgrades"];

    public static void Validate(ContentDatabase db, List<ContentIssue> errors)
    {
        foreach (var i in db.Items.Values) ValidateItem(i, errors);
        foreach (var c in db.Crops.Values) ValidateCrop(db, c, errors);
        foreach (var s in db.Workstations.Values) ValidateStation(db, s, errors);
        foreach (var r in db.Recipes.Values) ValidateRecipe(db, r, errors);
        foreach (var s in db.Species.Values) ValidateSpecies(db, s, errors);
        foreach (var h in db.Habitats.Values) ValidateHabitat(h, errors);
        foreach (var l in db.LureRules.Values) ValidateLure(db, l, errors);
        foreach (var c in db.Contracts.Values) ValidateContract(db, c, errors);
        foreach (var b in db.Buildings.Values) ValidateBuilding(db, b, errors);
        foreach (var n in db.Npcs.Values) ValidateNpc(db, n, errors);
        ValidateFavorChains(db, errors);
        ValidateMerchant(db, errors);
        ValidateTools(db, errors);
        ValidateParts(db, errors);
        ValidateTerrain(db, errors);
        ValidateLights(db, errors);
        ValidateErrandLoot(db, errors);
        ValidateMasteries(db, errors);
        ValidateFarmObjects(db, errors);
        ValidateFish(db, errors);
        ValidateMuseum(db, errors);
        ValidateLivestock(db, errors);
        ValidateMounts(db, errors);
        if (db.Config.DaysPerSeason < 1)
            errors.Add(new(ContentLoader.ConfigFile, "days_per_season", "Must be at least 1."));
        var cfg = db.Config;
        if (cfg.SeasonGraceDays < 0) errors.Add(new(ContentLoader.ConfigFile, "season_grace_days", "Must be >= 0."));
        if (!cfg.SeasonOrder.SequenceEqual(SeasonNames))
            errors.Add(new(ContentLoader.ConfigFile, "season_order", $"Must be exactly [{string.Join(", ", SeasonNames)}] (the clock's calendar order)."));
        if (db.Crops.Values.Any(c => c.Seasons.Count > 0) && !db.Items.ContainsKey(ContentDatabase.CompostItem))
            errors.Add(new(ContentLoader.ItemsFile, ContentDatabase.CompostItem, "item required: season-limited crops wither into compost."));
        if (cfg.FoodDecayPerHour < 0) errors.Add(new(ContentLoader.ConfigFile, "food_decay_per_hour", "Must be >= 0."));
        if (cfg.EatThreshold is < 0 or > 1) errors.Add(new(ContentLoader.ConfigFile, "eat_threshold", "Must be within 0..1."));
        if (cfg.RefuelThreshold is < 0 or > 1) errors.Add(new(ContentLoader.ConfigFile, "refuel_threshold", "Must be within 0..1."));
        if (cfg.NappingSpeedMult is <= 0 or > 1) errors.Add(new(ContentLoader.ConfigFile, "napping_speed_mult", "Must be within (0, 1]."));
        if (cfg.LureDwellHours < 0) errors.Add(new(ContentLoader.ConfigFile, "lure_dwell_hours", "Must be >= 0."));
        if (cfg.PathRequestsPerTick < 1) errors.Add(new(ContentLoader.ConfigFile, "path_requests_per_tick", "Must be >= 1."));
    }

    private static void ValidateItem(ItemDef i, List<ContentIssue> e)
    {
        var f = ContentLoader.ItemsFile; var p = $"{i.Id}";
        CheckId(f, i.Id, e);
        if (i.Stack < 1) e.Add(new(f, p, "stack must be >= 1."));
        if (i.Value < 0) e.Add(new(f, p, "value must be >= 0."));
    }

    private static void ValidateCrop(ContentDatabase db, CropDef c, List<ContentIssue> e)
    {
        var f = ContentLoader.CropsFile; var p = c.Id;
        CheckId(f, c.Id, e);
        if (c.GrowthDays < 1) e.Add(new(f, p, "growth_days must be >= 1."));
        if (c.Stages < 1) e.Add(new(f, p, "stages must be >= 1."));
        Enum(f, $"{p}.water_need", c.WaterNeed, WaterNeeds, e);
        Enum(f, $"{p}.grow_band", c.GrowBand, Bands, e);
        Enum(f, $"{p}.harvest_band", c.HarvestBand, Bands, e);
        foreach (var s in c.Seasons) Enum(f, $"{p}.seasons", s, Seasons, e);
        if (c.Seasons.Distinct().Count() != c.Seasons.Count) e.Add(new(f, $"{p}.seasons", "duplicate season."));
        foreach (var env in c.Environments) Enum(f, $"{p}.environments", env, CropEnvironments, e);
        if (c.Environments.Distinct().Count() != c.Environments.Count) e.Add(new(f, $"{p}.environments", "duplicate environment."));
        if (c.Seed is not null) Ref(f, $"{p}.seed", "item", c.Seed, db.Items, e);
        Ref(f, $"{p}.yield.item", "item", c.Yield.Item, db.Items, e);
        if (c.Yield.Min < 1 || c.Yield.Max < c.Yield.Min) e.Add(new(f, $"{p}.yield", "yield requires 1 <= min <= max."));
    }

    private static void ValidateStation(ContentDatabase db, WorkstationDef s, List<ContentIssue> e)
    {
        var f = ContentLoader.WorkstationsFile; var p = s.Id;
        CheckId(f, s.Id, e);
        CheckSize(f, p, s.Size, e);
        CheckId(f, s.WorkType, e, $"{p}.work_type");
        if (s.WorkerSlots < 0) e.Add(new(f, p, "worker_slots must be >= 0."));
        if (s.InputBuffer < 0 || s.OutputBuffer < 0) e.Add(new(f, p, "buffers must be >= 0."));
        Enum(f, $"{p}.environment", s.Environment, Environments, e);
        foreach (var env in s.Environments) Enum(f, $"{p}.environments", env, Environments, e);
        if (s.Environments.Count > 0 && !s.Environments.Contains(s.Environment))
            e.Add(new(f, $"{p}.environments", "must include the primary 'environment'."));
        if (s.Environments.Distinct().Count() != s.Environments.Count) e.Add(new(f, $"{p}.environments", "duplicate environment."));
        if (s.Power is { } pw) ValidatePower(db, f, $"{p}.power", pw, requireItem: false, e);
        foreach (var rid in s.Recipes)
        {
            if (!db.Recipes.TryGetValue(rid, out var r)) Ref(f, $"{p}.recipes", "recipe", rid, db.Recipes, e);
            else if (r.Station != s.Id) e.Add(new(f, $"{p}.recipes", $"recipe '{rid}' belongs to station '{r.Station}', not '{s.Id}'."));
        }
    }

    private static readonly HashSet<string> BuildingKinds = ["building", "landmark"];
    private static readonly HashSet<string> SpawnKinds = ["stockpile", "bed"];

    private static void ValidateBuilding(ContentDatabase db, BuildingDef b, List<ContentIssue> e)
    {
        var f = ContentLoader.BuildingsFile; var p = b.Id;
        CheckId(f, b.Id, e);
        Enum(f, $"{p}.kind", b.Kind, BuildingKinds, e);
        CheckSize(f, p, b.Footprint, e);
        if (b.Interior.Length != 0)
        {
            if (b.Interior.Length != 4 || b.Interior[2] < 1 || b.Interior[3] < 1 || b.Interior[0] < 0 || b.Interior[1] < 0)
                e.Add(new(f, $"{p}.interior", "must be [x, y, w, h] with w,h >= 1 and x,y >= 0."));
            else if (b.Footprint.Length == 2 && (b.Interior[0] + b.Interior[2] > b.Footprint[0] || b.Interior[1] + b.Interior[3] > b.Footprint[1]))
                e.Add(new(f, $"{p}.interior", "must lie inside the footprint."));
        }
        if (b.Materials.Count == 0) e.Add(new(f, $"{p}.materials", "needs at least one material."));
        foreach (var (item, n) in b.Materials)
        {
            Ref(f, $"{p}.materials", "item", item, db.Items, e);
            if (n < 1) e.Add(new(f, $"{p}.materials.{item}", "amount must be >= 1."));
        }
        if (b.BuildWorkUnits < 1) e.Add(new(f, p, "build_work_units must be >= 1."));
        if (b.CharterFee < 0) e.Add(new(f, p, "charter_fee must be >= 0."));
        if (b.CharterFee > 0 && !b.IsLandmark) e.Add(new(f, p, "charter_fee only applies to landmarks."));
        if (b.Npc is not null && !b.IsLandmark) e.Add(new(f, p, "npc only applies to landmarks."));
        if (b.IsLandmark && b.Npc is null) e.Add(new(f, p, "landmarks must name the npc they settle."));
        if (b.Npc is not null) Ref(f, $"{p}.npc", "npc", b.Npc, db.Npcs, e);
        foreach (var t in b.GrantsTech) CheckId(f, t, e, $"{p}.grants_tech");
        if (b.Unlock is not null) CheckId(f, b.Unlock, e, $"{p}.unlock");
        foreach (var s in b.Spawns)
        {
            Enum(f, $"{p}.spawns.kind", s.Kind, SpawnKinds, e);
            if (s.W < 1 || s.H < 1) e.Add(new(f, $"{p}.spawns", "w and h must be >= 1."));
            if (b.Footprint.Length == 2 && (s.X < 0 || s.Y < 0 || s.X + s.W > b.Footprint[0] || s.Y + s.H > b.Footprint[1]))
                e.Add(new(f, $"{p}.spawns", "spawn must lie inside the footprint."));
        }
    }

    private static void ValidateRecipe(ContentDatabase db, RecipeDef r, List<ContentIssue> e)
    {
        var f = ContentLoader.RecipesFile; var p = r.Id;
        CheckId(f, r.Id, e);
        if (Ref(f, $"{p}.station", "workstation", r.Station, db.Workstations, e)
            && db.Workstations[r.Station].WorkType != r.WorkType)
            e.Add(new(f, $"{p}.work_type", $"'{r.WorkType}' does not match station '{r.Station}' work_type '{db.Workstations[r.Station].WorkType}'."));
        if (r.Station.Length > 0 && db.Workstations.TryGetValue(r.Station, out var st) && !st.Recipes.Contains(r.Id))
            e.Add(new(f, $"{p}.station", $"station '{r.Station}' does not list recipe '{r.Id}'."));
        if (r.Inputs.Count == 0) e.Add(new(f, $"{p}.inputs", "recipe needs at least one input."));
        if (r.Outputs.Count == 0) e.Add(new(f, $"{p}.outputs", "recipe needs at least one output."));
        Stacks(db, f, $"{p}.inputs", r.Inputs, e);
        Stacks(db, f, $"{p}.outputs", r.Outputs, e);
        if (r.WorkUnits < 1) e.Add(new(f, p, "work_units must be >= 1."));
    }

    private static void ValidateSpecies(ContentDatabase db, SpeciesDef s, List<ContentIssue> e)
    {
        var f = ContentLoader.SpeciesFile; var p = s.Id;
        CheckId(f, s.Id, e);
        Enum(f, $"{p}.kind", s.Kind, SpeciesKinds, e);
        Enum(f, $"{p}.schedule", s.Schedule, Schedules, e);
        foreach (var env in s.Environments) Enum(f, $"{p}.environments", env, Environments, e);
        if (s.Environments.Count == 0) e.Add(new(f, $"{p}.environments", "at least one environment required."));
        foreach (var (work, mult) in s.Capabilities)
        {
            CheckId(f, work, e, $"{p}.capabilities");
            if (mult <= 0) e.Add(new(f, $"{p}.capabilities.{work}", "multiplier must be > 0 (omit the key to forbid)."));
        }
        if (s.Stats.WorkSpeed <= 0 || s.Stats.MoveSpeed <= 0 || s.Stats.Carry < 1) e.Add(new(f, $"{p}.stats", "work_speed, move_speed > 0 and carry >= 1 required."));
        foreach (var item in s.Upkeep.Food) Ref(f, $"{p}.upkeep.food", "item", item, db.Items, e);
        foreach (var h in s.Upkeep.Habitat) Ref(f, $"{p}.upkeep.habitat", "habitat", h, db.Habitats, e);
        if (s.Upkeep.Power is { } pw) ValidatePower(db, f, $"{p}.upkeep.power", pw, requireItem: true, e);
        if (s.Kind == "construct" && s.Upkeep.Power is null) e.Add(new(f, $"{p}.upkeep.power", "construct species require power upkeep."));
        if (s.Stages.Count == 0) e.Add(new(f, $"{p}.stages", "at least one stage required."));
        else if (s.Stages[0].MinAgeDays != 0) e.Add(new(f, $"{p}.stages[0]", "first stage must have min_age_days 0."));
        var seen = new HashSet<string>();
        for (var i = 0; i < s.Stages.Count; i++)
        {
            var st = s.Stages[i];
            CheckId(f, st.Id, e, $"{p}.stages[{i}].id");
            if (!seen.Add(st.Id)) e.Add(new(f, $"{p}.stages[{i}]", $"duplicate stage id '{st.Id}'."));
            var sp = $"{p}.stages[{i}]";
            if (!st.IsEvolution)
            {
                if (i > 0 && st.MinAgeDays <= s.Stages[i - 1].MinAgeDays) e.Add(new(f, sp, "min_age_days must increase."));
                if (i > 0 && s.Stages[i - 1].IsEvolution) e.Add(new(f, sp, "legacy day-based stages cannot follow evolution stages."));
                continue;
            }
            if (i == 0) e.Add(new(f, sp, "stage 0 is the starting stage and cannot be an evolution stage."));
            if (st.MinAgeSeasons < 1) e.Add(new(f, sp, "min_age_seasons must be >= 1."));
            if (i > 1 && s.Stages[i - 1].MinAgeSeasons is { } prev && st.MinAgeSeasons <= prev) e.Add(new(f, sp, "min_age_seasons must increase."));
            if (st.FedRatio is < 0 or > 1) e.Add(new(f, sp, "fed_ratio must be within 0..1."));
            if (st.HabitatRatio is < 0 or > 1) e.Add(new(f, sp, "habitat_ratio must be within 0..1."));
            if (st.TreatItem is null) e.Add(new(f, sp, "treat_item required."));
            else Ref(f, $"{sp}.treat_item", "item", st.TreatItem, db.Items, e);
            if (st.Branches.Count > 0)
            {
                if (st.AddCapabilities.Count + st.StatMods.Count + st.AddEnvironments.Count > 0)
                    e.Add(new(f, sp, "a stage with branches carries its effects in the branches."));
                if (i != s.Stages.Count - 1) e.Add(new(f, sp, "a branching stage must be the last stage."));
                foreach (var b in st.Branches) ValidateEffects(f, $"{sp}.branches[{b.Id}]", b, seen, e);
                foreach (var b in st.Branches)
                    Enum(f, $"{sp}.branches[{b.Id}].when.environment", b.When.Environment, CropEnvironments, e);
                if (st.Branches.Select(b => b.When.Environment).Distinct().Count() != st.Branches.Count)
                    e.Add(new(f, sp, "branch environments must be unique."));
            }
            else ValidateEffects(f, sp, st, null, e);
        }
        ValidateKeepsake(db, s, e);
    }

    private static readonly HashSet<string> StatKeys = ["work_speed", "move_speed", "carry"];

    private static void ValidateEffects(string f, string p, StageEffectsDef fx, HashSet<string>? seen, List<ContentIssue> e)
    {
        if (seen is not null)
        {
            CheckId(f, fx.Id, e, $"{p}.id");
            if (!seen.Add(fx.Id)) e.Add(new(f, p, $"duplicate stage id '{fx.Id}'."));
        }
        foreach (var (work, mult) in fx.AddCapabilities)
        {
            CheckId(f, work, e, $"{p}.add_capabilities");
            if (mult <= 0) e.Add(new(f, $"{p}.add_capabilities.{work}", "multiplier must be > 0."));
        }
        foreach (var env in fx.AddEnvironments) Enum(f, $"{p}.add_environments", env, Environments, e);
        foreach (var (k, v) in fx.StatMods)
            if (!StatKeys.Contains(k) || v <= 0) e.Add(new(f, $"{p}.stat_mods.{k}", "must be work_speed, move_speed or carry with a value > 0."));
    }

    private static void ValidateHabitat(HabitatDef h, List<ContentIssue> e)
    {
        var f = ContentLoader.HabitatsFile; var p = h.Id;
        CheckId(f, h.Id, e);
        CheckSize(f, p, h.Size, e);
        Enum(f, $"{p}.environment", h.Environment, Environments, e);
        Enum(f, $"{p}.for_schedule", h.ForSchedule, Schedules, e);
        if (h.Capacity < 1) e.Add(new(f, p, "capacity must be >= 1."));
    }

    private static void ValidateLure(ContentDatabase db, LureRuleDef l, List<ContentIssue> e)
    {
        var f = ContentLoader.LureRulesFile; var p = l.Id;
        CheckId(f, l.Id, e);
        Ref(f, $"{p}.species", "species", l.Species, db.Species, e);
        Ref(f, $"{p}.requires_habitat", "habitat", l.RequiresHabitat, db.Habitats, e);
        Stacks(db, f, $"{p}.requires_stocked", l.RequiresStocked, e);
        Enum(f, $"{p}.time_band", l.TimeBand, Bands, e);
    }

    private static void ValidateContract(ContentDatabase db, ContractDef c, List<ContentIssue> e)
    {
        var f = ContentLoader.ContractsFile; var p = c.Id;
        CheckId(f, c.Id, e);
        if (c.Wants.Count == 0) e.Add(new(f, $"{p}.wants", "contract needs at least one wanted stack."));
        Stacks(db, f, $"{p}.wants", c.Wants, e);
        if (c.RewardGold < 1) e.Add(new(f, p, "reward_gold must be >= 1."));
        if (c.ExpiresDay is < 1) e.Add(new(f, p, "expires_day must be >= 1."));

        if (c.Giver is null)
        {
            if (c.Order is not null) e.Add(new(f, $"{p}.order", "order requires giver."));
        }
        else
        {
            Ref(f, $"{p}.giver", "npc", c.Giver, db.Npcs, e);
            if (c.ExpiresDay is not null) e.Add(new(f, $"{p}.expires_day", "favors never expire: giver contracts must not set expires_day."));
            if (c.Order is not (>= 1 and <= 3)) e.Add(new(f, $"{p}.order", "order must be 1..3 when giver is set."));
            if (db.Merchant.ContractPools.Values.Any(ids => ids.Contains(c.Id)))
                e.Add(new(f, p, "favors are never in a merchant contract pool."));
        }

        Stacks(db, f, $"{p}.reward_items", c.RewardItems, e);
        if (c.RewardUnlock is not null) CheckId(f, c.RewardUnlock, e, $"{p}.reward_unlock");
        if (c.RewardBackstory is not null)
        {
            CheckId(f, c.RewardBackstory, e, $"{p}.reward_backstory");
            if (c.Giver is null) e.Add(new(f, $"{p}.reward_backstory", "reward_backstory requires giver."));
            else if (db.Npcs.TryGetValue(c.Giver, out var npc) && !npc.BackstoryKeys.Contains(c.RewardBackstory))
                e.Add(new(f, $"{p}.reward_backstory", $"'{c.RewardBackstory}' is not in {c.Giver}'s backstory_keys."));
        }
        if (c.RewardModifier is { } mod)
        {
            Enum(f, $"{p}.reward_modifier.kind", mod.Kind, ModifierKinds, e);
            Enum(f, $"{p}.reward_modifier.scope", mod.Scope, ModifierScopes, e);
            if (mod.Value is <= 0 or > 1) e.Add(new(f, $"{p}.reward_modifier.value", "value must be within (0, 1]."));
        }
    }

    /// <summary>Each NPC's favors must have distinct orders (the chain is sequential; see M2 spec §2).</summary>
    private static void ValidateFavorChains(ContentDatabase db, List<ContentIssue> e)
    {
        var f = ContentLoader.ContractsFile;
        foreach (var giver in db.Contracts.Values.Where(c => c.Giver is not null).GroupBy(c => c.Giver!))
            foreach (var dup in giver.GroupBy(c => c.Order).Where(g => g.Count() > 1))
                e.Add(new(f, giver.Key, $"favors share order {dup.Key?.ToString() ?? "null"}."));
    }

    private static void ValidateNpc(ContentDatabase db, NpcDef n, List<ContentIssue> e)
    {
        var f = ContentLoader.NpcsFile; var p = n.Id;
        CheckId(f, n.Id, e);
        if (!string.IsNullOrEmpty(n.Landmark))
        {
            if (Ref(f, $"{p}.landmark", "building", n.Landmark, db.Buildings, e))
            {
                var b = db.Buildings[n.Landmark];
                if (!b.IsLandmark) e.Add(new(f, $"{p}.landmark", "must name a landmark building."));
                else if (b.Npc != n.Id) e.Add(new(f, $"{p}.landmark", $"landmark '{n.Landmark}' does not settle '{n.Id}'."));
            }
        }
        else if (string.IsNullOrEmpty(n.Region))
        {
            e.Add(new(f, $"{p}.landmark", "must set either landmark or native region."));
        }
        if (n.IntroLines.Count is < 2 or > 3) e.Add(new(f, $"{p}.intro_lines", "needs 2-3 intro lines."));
        if (n.IntroLines.Any(string.IsNullOrWhiteSpace)) e.Add(new(f, $"{p}.intro_lines", "lines must be non-empty."));
        foreach (var k in n.BackstoryKeys) CheckId(f, k, e, $"{p}.backstory_keys");
        if (n.BackstoryKeys.Distinct().Count() != n.BackstoryKeys.Count) e.Add(new(f, $"{p}.backstory_keys", "keys must be unique."));
    }

    private static void ValidateMerchant(ContentDatabase db, List<ContentIssue> e)
    {
        var f = ContentLoader.MerchantFile;
        for (var i = 0; i < db.Merchant.Sells.Count; i++)
        {
            var s = db.Merchant.Sells[i]; var p = $"sells[{i}]";
            var kinds = (s.Item is null ? 0 : 1) + (s.Species is null ? 0 : 1) + (s.Tech is null ? 0 : 1);
            if (kinds != 1) e.Add(new(f, p, "exactly one of item, species, tech is required."));
            if (s.Item is not null) Ref(f, $"{p}.item", "item", s.Item, db.Items, e);
            if (s.Species is not null) Ref(f, $"{p}.species", "species", s.Species, db.Species, e);
            if (s.Tech is not null) CheckId(f, s.Tech, e, $"{p}.tech");
            if (s.Price < 0) e.Add(new(f, p, "price must be >= 0."));
            if (s.RequiresTech is not null) CheckId(f, s.RequiresTech, e, $"{p}.requires_tech");
        }

        var m = db.Merchant;
        if (m.VisitEveryDays < 1) e.Add(new(f, "visit_every_days", "visit_every_days must be >= 1."));
        if (m.VisitHours.Count != 2 || m.VisitHours[0] < 0 || m.VisitHours[0] >= m.VisitHours[1] || m.VisitHours[1] > 24)
            e.Add(new(f, "visit_hours", "visit_hours must be [start, end) within 0..24."));

        for (var i = 0; i < m.SeasonPriceMods.Count; i++)
        {
            var mod = m.SeasonPriceMods[i]; var p = $"season_price_mods[{i}]";
            if (mod.Mult <= 0) e.Add(new(f, $"{p}.mult", "mult must be > 0."));
            if (string.IsNullOrWhiteSpace(mod.Tag)) e.Add(new(f, $"{p}.tag", "tag is required."));
            foreach (var season in mod.Seasons)
                if (!Seasons.Contains(season)) e.Add(new(f, $"{p}.seasons", $"unknown season '{season}'."));
        }

        foreach (var (season, ids) in m.ContractPools)
        {
            var p = $"contract_pools.{season}";
            if (!Seasons.Contains(season)) e.Add(new(f, p, $"unknown season '{season}'."));
            foreach (var id in ids) Ref(f, p, "contract", id, db.Contracts, e);
        }
    }

    // ---- helpers ----

    private static void ValidatePower(ContentDatabase db, string f, string p, PowerDef pw, bool requireItem, List<ContentIssue> e)
    {
        Enum(f, $"{p}.kind", pw.Kind, PowerKinds, e);
        if (pw.Item is not null) Ref(f, $"{p}.item", "item", pw.Item, db.Items, e);
        else if (requireItem) e.Add(new(f, $"{p}.item", "power item required."));
        if (requireItem && (pw.BurnPerHour < 0 || pw.Tank <= 0)) e.Add(new(f, p, "burn_per_hour >= 0 and tank > 0 required."));
    }

    private static void Stacks(ContentDatabase db, string f, string p, List<ItemStackDef> stacks, List<ContentIssue> e)
    {
        for (var i = 0; i < stacks.Count; i++)
        {
            Ref(f, $"{p}[{i}].item", "item", stacks[i].Item, db.Items, e);
            if (stacks[i].N < 1) e.Add(new(f, $"{p}[{i}].n", "n must be >= 1."));
        }
    }

    private static void CheckSize(string f, string p, int[] size, List<ContentIssue> e)
    {
        if (size.Length != 2 || size[0] < 1 || size[1] < 1) e.Add(new(f, $"{p}.size", "size must be [w, h] with both >= 1."));
    }

    private static void CheckId(string f, string id, List<ContentIssue> e, string path = "")
    {
        if (string.IsNullOrEmpty(id)) e.Add(new(f, path, "id is required."));
        else if (!IdPattern().IsMatch(id)) e.Add(new(f, path.Length > 0 ? path : id, $"'{id}' is not a valid snake_case id."));
    }

    private static void Enum(string f, string p, string value, HashSet<string> allowed, List<ContentIssue> e)
    {
        if (!allowed.Contains(value)) e.Add(new(f, p, $"'{value}' is not one of: {string.Join(", ", allowed)}."));
    }

    /// <summary>Checks an ID reference; returns true when it resolves.</summary>
    private static bool Ref<T>(string f, string p, string what, string id, IReadOnlyDictionary<string, T> table, List<ContentIssue> e)
    {
        if (table.ContainsKey(id)) return true;
        e.Add(new(f, p, $"unknown {what} '{id}'."));
        return false;
    }
}
