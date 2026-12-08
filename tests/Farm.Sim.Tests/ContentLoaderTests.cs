using Farm.Sim.Content;

namespace Farm.Sim.Tests;

public class ContentLoaderTests
{
    /// <summary>Small, internally consistent content set that tests mutate.</summary>
    private static Dictionary<string, string> Valid() => new()
    {
        [ContentLoader.ItemsFile] = """
            [{"id":"wheat","name":"Wheat","stack":99,"tags":[],"value":4},
             {"id":"flour","name":"Flour","stack":99,"tags":[],"value":10},
             {"id":"mana_fuel","name":"Mana Fuel","stack":99,"tags":["fuel"],"value":8},
             {"id":"compost","name":"Compost","stack":99,"tags":["material"],"value":1}]
            """,
        [ContentLoader.CropsFile] = """
            [{"id":"wheat","growth_days":2,"stages":4,"water_need":"low","seasons":["spring"],
              "grow_band":"any","harvest_band":"any","yield":{"item":"wheat","min":2,"max":3}}]
            """,
        [ContentLoader.WorkstationsFile] = """
            [{"id":"mill","name":"Mill","size":[2,2],"work_type":"mill","worker_slots":1,"environment":"outdoor",
              "power":null,"input_buffer":20,"output_buffer":20,"recipes":["flour_from_wheat"]}]
            """,
        [ContentLoader.RecipesFile] = """
            [{"id":"flour_from_wheat","station":"mill","work_type":"mill",
              "inputs":[{"item":"wheat","n":2}],"outputs":[{"item":"flour","n":1}],"work_units":40}]
            """,
        [ContentLoader.HabitatsFile] = """
            [{"id":"nest","name":"Nest","size":[1,1],"environment":"outdoor","for_schedule":"day","capacity":1}]
            """,
        [ContentLoader.SpeciesFile] = """
            [{"id":"treant","name":"Treant","kind":"organic","capabilities":{"farm":1.2},"schedule":"day",
              "environments":["outdoor"],"stats":{"work_speed":1.0,"move_speed":3.0,"carry":4},
              "upkeep":{"food":["wheat"],"habitat":["nest"]},
              "stages":[{"id":"young","min_age_days":0}]},
             {"id":"golem","name":"Golem","kind":"construct","capabilities":{"haul":1.0},"schedule":"24_7",
              "environments":["outdoor"],"stats":{"work_speed":0.7,"move_speed":2.0,"carry":10},
              "upkeep":{"power":{"kind":"fuel","item":"mana_fuel","burn_per_hour":0.5,"tank":8}},
              "stages":[{"id":"standard","min_age_days":0}]}]
            """,
        [ContentLoader.LureRulesFile] = """
            [{"id":"lure_treant","species":"treant","requires_habitat":"nest",
              "requires_stocked":[{"item":"wheat","n":1}],"time_band":"day"}]
            """,
        [ContentLoader.ContractsFile] = """
            [{"id":"c1","wants":[{"item":"flour","n":5}],"reward_gold":80,"expires_day":7}]
            """,
        [ContentLoader.MerchantFile] = """
            {"sells":[{"item":"wheat","price":3},{"species":"golem","price":500},{"tech":"town_ledger","price":150}]}
            """,
    };

    [Fact]
    public void Config_DefaultsTo28_AndIsReadFromContent()
    {
        Assert.Equal(28, ContentLoader.Load(Valid()).Config.DaysPerSeason);
        var src = Valid();
        src[ContentLoader.ConfigFile] = "{\"days_per_season\":14}";
        var db = ContentLoader.Load(src);
        Assert.Equal(14, db.Config.DaysPerSeason);
        Assert.NotEqual(ContentLoader.Load(Valid()).Hash, db.Hash);
    }

    [Fact]
    public void Config_RejectsNonPositiveSeasonLength()
    {
        var src = Valid();
        src[ContentLoader.ConfigFile] = "{\"days_per_season\":0}";
        Assert.Contains(Fails(src).Issues, i => i.File == ContentLoader.ConfigFile);
    }

    private static ContentValidationException Fails(Dictionary<string, string> src, bool strict = true) =>
        Assert.Throws<ContentValidationException>(() => ContentLoader.Load(src, strict));

    private static Dictionary<string, string> With(string file, string from, string to)
    {
        var s = Valid();
        Assert.Contains(from, s[file]);
        s[file] = s[file].Replace(from, to);
        return s;
    }

    // ---- happy path ----

    [Fact]
    public void ValidContent_Loads_AndIndexesById()
    {
        var db = ContentLoader.Load(Valid());
        Assert.Equal(4, db.Items.Count);
        Assert.Equal(3, db.Crops["wheat"].Yield.Max);
        Assert.Equal(40, db.Recipes["flour_from_wheat"].WorkUnits);
        Assert.Equal(2, db.Species.Count);
        Assert.Equal(8, db.Species["golem"].Upkeep.Power!.Tank);
        Assert.Equal(3, db.Merchant.Sells.Count);
        Assert.Empty(db.Warnings);
    }

    [Fact]
    public void MissingFiles_AreTreatedAsEmpty()
    {
        var db = ContentLoader.Load(new Dictionary<string, string>());
        Assert.Empty(db.Items);
        Assert.Empty(db.Merchant.Sells);
    }

    [Fact]
    public void ShippedM1Content_LoadsInStrictMode()
    {
        var db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);
        Assert.Equal(["cobble_golem", "lantern_moth", "treant"], db.Species.Keys.Order().ToArray());
        Assert.Equal(["amber_pumpkin", "clover_herb", "frost_mint", "golden_melon", "mana_bloom", "snow_leek", "star_corn", "sunberry", "wheat"], db.Crops.Keys.Order().ToArray());
        Assert.Equal(18, db.Workstations.Count); // M1 (5) + M2 (3) + M3a (6) + M3b (4: smoker, fish_pond, cheese_press, spinning_wheel)
        Assert.Equal(36, db.Recipes.Count);      // M1 (4) + M2 (12) + M3a (9) + M3b (11: 5 smoke_* + press_cheese + spin_yarn + 4 M3b tools)
        Assert.Equal(2, db.Habitats.Count);
        Assert.Equal(2, db.LureRules.Count);
        Assert.Equal(21, db.Contracts.Count);   // 3 original + 9 seasonal pool contracts + 9 roster favors
        Assert.Empty(db.Warnings);
        Assert.Equal(64, db.Hash.Length);
    }

    // ---- M2 content validation tests (from docs/design/M2-content-and-materials.md) ----

    [Fact]
    public void ShippedM2Content_LoadsInStrictMode()
    {
        var db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);

        // Verify all M2 items loaded (compost, wood, sapling, stone, copper_ore, iron_ore,
        // copper_bar, iron_bar, clover_herb + seed, golden_melon + seed, amber_pumpkin + seed,
        // frost_mint + seed, clover_tea, frost_mint_tea, glow_cloth, rich_mulch, heartwood_mulch,
        // moon_nectar, starlight_nectar, brass_core, moss_treads, rune_tank)
        Assert.Contains("compost", db.Items.Keys);
        Assert.Contains("wood", db.Items.Keys);
        Assert.Contains("sapling", db.Items.Keys);
        Assert.Contains("stone", db.Items.Keys);
        Assert.Contains("copper_ore", db.Items.Keys);
        Assert.Contains("iron_ore", db.Items.Keys);
        Assert.Contains("copper_bar", db.Items.Keys);
        Assert.Contains("iron_bar", db.Items.Keys);
        Assert.Contains("clover_herb", db.Items.Keys);
        Assert.Contains("clover_herb_seed", db.Items.Keys);
        Assert.Contains("golden_melon", db.Items.Keys);
        Assert.Contains("golden_melon_seed", db.Items.Keys);
        Assert.Contains("amber_pumpkin", db.Items.Keys);
        Assert.Contains("amber_pumpkin_seed", db.Items.Keys);
        Assert.Contains("frost_mint", db.Items.Keys);
        Assert.Contains("frost_mint_seed", db.Items.Keys);
        Assert.Contains("clover_tea", db.Items.Keys);
        Assert.Contains("frost_mint_tea", db.Items.Keys);
        Assert.Contains("glow_cloth", db.Items.Keys);
        Assert.Contains("rich_mulch", db.Items.Keys);
        Assert.Contains("heartwood_mulch", db.Items.Keys);
        Assert.Contains("moon_nectar", db.Items.Keys);
        Assert.Contains("starlight_nectar", db.Items.Keys);
        Assert.Contains("brass_core", db.Items.Keys);
        Assert.Contains("moss_treads", db.Items.Keys);
        Assert.Contains("rune_tank", db.Items.Keys);

        // Verify M2 crops have correct seasons and environments
        var clover = db.Crops["clover_herb"];
        Assert.Equal(["spring"], clover.Seasons);  // spring-only crop
        Assert.Equal(["outdoor", "indoor"], clover.Environments);

        var melon = db.Crops["golden_melon"];
        Assert.Equal(["summer"], melon.Seasons);
        Assert.Equal(["outdoor", "indoor"], melon.Environments);

        var pumpkin = db.Crops["amber_pumpkin"];
        Assert.Equal(["autumn"], pumpkin.Seasons);
        Assert.Equal(["outdoor", "indoor"], pumpkin.Environments);

        var frost = db.Crops["frost_mint"];
        Assert.Equal(["winter"], frost.Seasons);
        Assert.Equal(["indoor"], frost.Environments);  // M2: indoor-only (Greenhouse)

        // Verify M2 workstations loaded with correct work types and environments
        var smelter = db.Workstations["smelter"];
        Assert.Equal("smelt", smelter.WorkType);
        Assert.Equal(9, smelter.Recipes.Count);  // 2 bars + 3 Golem parts + 4 M3b rods/taming tools
        Assert.Equal("outdoor", smelter.Environment);  // schema: single environment per station

        var brewer = db.Workstations["brewer"];
        Assert.Equal("brew", brewer.WorkType);
        Assert.Equal(2, brewer.Recipes.Count);  // clover_tea, frost_mint_tea
        Assert.Equal("outdoor", brewer.Environment);

        var loom = db.Workstations["loom"];
        Assert.Equal("weave", loom.WorkType);
        Assert.Single(loom.Recipes);  // glow_cloth
        Assert.Equal("indoor", loom.Environment);  // M2: indoor-only (Moon Loom)

        // Verify all 12 M2 recipes loaded with correct hands_on_only flags
        var m2Recipes = new[] {
            "smelt_copper_bar", "smelt_iron_bar",
            "brew_clover_tea", "brew_frost_tea",
            "weave_glow_cloth",
            "treat_rich_mulch", "treat_heartwood_mulch",
            "treat_moon_nectar", "treat_starlight_nectar",
            "part_brass_core", "part_moss_treads", "part_rune_tank"
        };
        foreach (var rid in m2Recipes)
        {
            Assert.Contains(rid, db.Recipes.Keys);
        }

        // Verify hands_on_only flags: 4 treats + 3 Golem parts + craft_mining_bomb + 4 M3b tool recipes = 12 recipes with hands_on_only=true
        var handsOnOnlyCount = db.Recipes.Values.Count(r => r.HandsOnOnly);
        Assert.Equal(12, handsOnOnlyCount);

        // Specifically verify the 4 treat recipes and 3 Golem part recipes have hands_on_only=true
        Assert.True(db.Recipes["treat_rich_mulch"].HandsOnOnly);
        Assert.True(db.Recipes["treat_heartwood_mulch"].HandsOnOnly);
        Assert.True(db.Recipes["treat_moon_nectar"].HandsOnOnly);
        Assert.True(db.Recipes["treat_starlight_nectar"].HandsOnOnly);
        Assert.True(db.Recipes["part_brass_core"].HandsOnOnly);
        Assert.True(db.Recipes["part_moss_treads"].HandsOnOnly);
        Assert.True(db.Recipes["part_rune_tank"].HandsOnOnly);

        // Verify M2 species: cobble_golem has smelt capability
        var cobble = db.Species["cobble_golem"];
        Assert.Contains("smelt", cobble.Capabilities.Keys);
        Assert.Equal(1.0, cobble.Capabilities["smelt"]);

        Assert.Empty(db.Warnings);
    }

    // ---- bad ID references ----

    [Theory]
    [InlineData(ContentLoader.CropsFile, "\"item\":\"wheat\",\"min\"", "\"item\":\"nope\",\"min\"", "unknown item 'nope'")]
    [InlineData(ContentLoader.RecipesFile, "\"station\":\"mill\"", "\"station\":\"ghost\"", "unknown workstation 'ghost'")]
    [InlineData(ContentLoader.RecipesFile, "{\"item\":\"flour\",\"n\":1}", "{\"item\":\"nope\",\"n\":1}", "unknown item 'nope'")]
    [InlineData(ContentLoader.WorkstationsFile, "\"recipes\":[\"flour_from_wheat\"]", "\"recipes\":[\"missing_recipe\"]", "unknown recipe 'missing_recipe'")]
    [InlineData(ContentLoader.SpeciesFile, "\"food\":[\"wheat\"]", "\"food\":[\"bogus\"]", "unknown item 'bogus'")]
    [InlineData(ContentLoader.SpeciesFile, "\"habitat\":[\"nest\"]", "\"habitat\":[\"no_such\"]", "unknown habitat 'no_such'")]
    [InlineData(ContentLoader.SpeciesFile, "\"item\":\"mana_fuel\"", "\"item\":\"coal\"", "unknown item 'coal'")]
    [InlineData(ContentLoader.LureRulesFile, "\"species\":\"treant\"", "\"species\":\"dragon\"", "unknown species 'dragon'")]
    [InlineData(ContentLoader.LureRulesFile, "\"requires_habitat\":\"nest\"", "\"requires_habitat\":\"cave\"", "unknown habitat 'cave'")]
    [InlineData(ContentLoader.LureRulesFile, "{\"item\":\"wheat\",\"n\":1}", "{\"item\":\"gold\",\"n\":1}", "unknown item 'gold'")]
    [InlineData(ContentLoader.ContractsFile, "\"item\":\"flour\"", "\"item\":\"unobtainium\"", "unknown item 'unobtainium'")]
    [InlineData(ContentLoader.MerchantFile, "{\"item\":\"wheat\",\"price\":3}", "{\"item\":\"nothing\",\"price\":3}", "unknown item 'nothing'")]
    [InlineData(ContentLoader.MerchantFile, "\"species\":\"golem\"", "\"species\":\"nobody\"", "unknown species 'nobody'")]
    public void BadIdReference_FailsStartupValidation(string file, string from, string to, string expected)
    {
        var ex = Fails(With(file, from, to));
        Assert.Contains(ex.Issues, i => i.File == file && i.Message.Contains(expected));
    }

    [Fact]
    public void Error_ReportsAllProblemsAtOnce()
    {
        var src = With(ContentLoader.CropsFile, "\"item\":\"wheat\",\"min\"", "\"item\":\"a\",\"min\"");
        src[ContentLoader.ContractsFile] = src[ContentLoader.ContractsFile].Replace("flour", "b");
        Assert.True(Fails(src).Issues.Count >= 2);
    }

    // ---- structural / enum / consistency rules ----

    [Fact]
    public void DuplicateIds_Fail() =>
        Assert.Contains(Fails(With(ContentLoader.ItemsFile, "{\"id\":\"flour\"", "{\"id\":\"wheat\"")).Issues, i => i.Message.Contains("Duplicate id 'wheat'"));

    [Theory]
    [InlineData("Wheat")]
    [InlineData("wheat-2")]
    [InlineData("2wheat")]
    [InlineData("")]
    public void MalformedIds_Fail(string id) =>
        Assert.NotEmpty(Fails(With(ContentLoader.ItemsFile, "\"id\":\"mana_fuel\"", $"\"id\":\"{id}\"")).Issues);

    [Fact]
    public void NamespacedIds_AreAccepted()
    {
        var src = With(ContentLoader.ItemsFile, "\"id\":\"mana_fuel\"", "\"id\":\"core:mana_fuel\"");
        src[ContentLoader.SpeciesFile] = src[ContentLoader.SpeciesFile].Replace("\"item\":\"mana_fuel\"", "\"item\":\"core:mana_fuel\"");
        Assert.Contains("core:mana_fuel", ContentLoader.Load(src).Items.Keys);
    }

    [Theory]
    [InlineData(ContentLoader.CropsFile, "\"water_need\":\"low\"", "\"water_need\":\"flood\"")]
    [InlineData(ContentLoader.CropsFile, "\"grow_band\":\"any\"", "\"grow_band\":\"dusk\"")]
    [InlineData(ContentLoader.CropsFile, "\"seasons\":[\"spring\"]", "\"seasons\":[\"monsoon\"]")]
    [InlineData(ContentLoader.CropsFile, "\"min\":2", "\"min\":9")]
    [InlineData(ContentLoader.WorkstationsFile, "\"environment\":\"outdoor\"", "\"environment\":\"orbit\"")]
    [InlineData(ContentLoader.WorkstationsFile, "\"size\":[2,2]", "\"size\":[0,2]")]
    [InlineData(ContentLoader.RecipesFile, "\"work_units\":40", "\"work_units\":0")]
    [InlineData(ContentLoader.RecipesFile, "\"work_type\":\"mill\"", "\"work_type\":\"press\"")]
    [InlineData(ContentLoader.SpeciesFile, "\"schedule\":\"day\"", "\"schedule\":\"dawn\"")]
    [InlineData(ContentLoader.SpeciesFile, "\"kind\":\"organic\"", "\"kind\":\"robot\"")]
    [InlineData(ContentLoader.SpeciesFile, "\"min_age_days\":0}]},", "\"min_age_days\":5}]},")]
    [InlineData(ContentLoader.HabitatsFile, "\"capacity\":1", "\"capacity\":0")]
    [InlineData(ContentLoader.LureRulesFile, "\"time_band\":\"day\"", "\"time_band\":\"dusk\"")]
    [InlineData(ContentLoader.ContractsFile, "\"reward_gold\":80", "\"reward_gold\":0")]
    public void InvalidValues_Fail(string file, string from, string to) => Assert.NotEmpty(Fails(With(file, from, to)).Issues);

    [Fact]
    public void ConstructWithoutPower_Fails() =>
        Assert.Contains(Fails(With(ContentLoader.SpeciesFile, "\"upkeep\":{\"power\":{\"kind\":\"fuel\",\"item\":\"mana_fuel\",\"burn_per_hour\":0.5,\"tank\":8}}", "\"upkeep\":{}")).Issues,
            i => i.Message.Contains("power upkeep"));

    [Fact]
    public void StationRecipeMismatch_Fails()
    {
        var src = With(ContentLoader.WorkstationsFile, "\"recipes\":[\"flour_from_wheat\"]", "\"recipes\":[]");
        Assert.Contains(Fails(src).Issues, i => i.Message.Contains("does not list recipe"));
    }

    [Fact]
    public void MerchantEntry_NeedsExactlyOneKind() =>
        Assert.Contains(Fails(With(ContentLoader.MerchantFile, "{\"item\":\"wheat\",\"price\":3}", "{\"item\":\"wheat\",\"tech\":\"x\",\"price\":3}")).Issues,
            i => i.Message.Contains("exactly one of"));

    // ---- seasonal merchant schema (visit schedule, price mods, tech-gated stock, contract pools) ----

    [Fact]
    public void ShippedSeasonalMerchant_LoadsWithExpectedShape()
    {
        var db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);
        Assert.Equal(3, db.Merchant.VisitEveryDays);
        Assert.Equal(new[] { 6, 20 }, db.Merchant.VisitHours.ToArray());
        Assert.Equal(2, db.Merchant.SeasonPriceMods.Count);
        Assert.Equal(4, db.Merchant.ContractPools.Count);
        Assert.Equal(3, db.Merchant.ContractPools["winter"].Count);
        Assert.Equal("market_built", db.Merchant.Sells.Single(s => s.Item == "stone").RequiresTech);
    }

    [Theory]
    [InlineData("\"visit_every_days\":0,\"sells\":[", "visit_every_days must be >= 1.")]
    [InlineData("\"visit_hours\":[20,6],\"sells\":[", "visit_hours must be [start, end) within 0..24.")]
    [InlineData("\"season_price_mods\":[{\"tag\":\"crop\",\"mult\":0}],\"sells\":[", "mult must be > 0.")]
    [InlineData("\"season_price_mods\":[{\"tag\":\"crop\",\"mult\":1,\"seasons\":[\"monsoon\"]}],\"sells\":[", "unknown season 'monsoon'.")]
    [InlineData("\"contract_pools\":{\"monsoon\":[\"c1\"]},\"sells\":[", "unknown season 'monsoon'.")]
    [InlineData("\"contract_pools\":{\"spring\":[\"nope\"]},\"sells\":[", "unknown contract 'nope'.")]
    public void SeasonalMerchantRules_RejectBadValues(string insert, string expected)
    {
        var ex = Fails(With(ContentLoader.MerchantFile, "\"sells\":[", insert));
        Assert.Contains(ex.Issues, i => i.File == ContentLoader.MerchantFile && i.Message.Contains(expected));
    }

    // ---- parse errors & unknown fields ----

    [Fact]
    public void MalformedJson_IsReportedWithFile()
    {
        var src = Valid();
        src[ContentLoader.ItemsFile] = "[{\"id\":";
        Assert.Contains(Fails(src).Issues, i => i.File == ContentLoader.ItemsFile);
    }

    [Fact]
    public void WrongTopLevelShape_Fails()
    {
        var src = Valid();
        src[ContentLoader.ItemsFile] = "{}";
        Assert.Contains(Fails(src).Issues, i => i.File == ContentLoader.ItemsFile);
    }

    [Fact]
    public void UnknownField_IsErrorInStrictMode_WithPath()
    {
        var src = With(ContentLoader.ItemsFile, "\"id\":\"flour\"", "\"id\":\"flour\",\"colour\":\"white\"");
        var ex = Fails(src, strict: true);
        Assert.Contains(ex.Issues, i => i.Path == "[1].colour" && i.Message.StartsWith("Unknown field"));
    }

    [Fact]
    public void UnknownNestedField_IsFound()
    {
        var src = With(ContentLoader.CropsFile, "\"yield\":{\"item\":\"wheat\"", "\"yield\":{\"bonus\":1,\"item\":\"wheat\"");
        Assert.Contains(Fails(src).Issues, i => i.Path == "[0].yield.bonus");
    }

    [Fact]
    public void UnknownField_IsWarningInReleaseMode()
    {
        var src = With(ContentLoader.ItemsFile, "\"id\":\"flour\"", "\"id\":\"flour\",\"colour\":\"white\"");
        var db = ContentLoader.Load(src, strict: false);
        Assert.Contains(db.Warnings, w => w.Path == "[1].colour");
        Assert.Contains("flour", db.Items.Keys);
    }

    // ---- hash ----

    [Fact]
    public void Hash_IsDeterministic() => Assert.Equal(ContentLoader.Load(Valid()).Hash, ContentLoader.Load(Valid()).Hash);

    [Fact]
    public void Hash_IgnoresFormattingAndKeyOrder()
    {
        var a = Valid();
        var b = Valid();
        b[ContentLoader.ItemsFile] = """
            [
              { "value": 4, "tags": [], "stack": 99, "name": "Wheat", "id": "wheat" },
              { "id": "flour", "name": "Flour", "stack": 99, "tags": [], "value": 10 },
              { "id": "mana_fuel", "name": "Mana Fuel", "stack": 99, "tags": ["fuel"], "value": 8 },
              { "id": "compost", "name": "Compost", "stack": 99, "tags": ["material"], "value": 1 }
            ]
            """.Replace("\n", "\r\n");
        Assert.Equal(ContentLoader.ComputeHash(a), ContentLoader.ComputeHash(b));
    }

    [Fact]
    public void Hash_ChangesWhenValueChanges() =>
        Assert.NotEqual(ContentLoader.Load(Valid()).Hash, ContentLoader.Load(With(ContentLoader.ItemsFile, "\"value\":10", "\"value\":11")).Hash);

    [Fact]
    public void Hash_ChangesWhenArrayOrderChanges()
    {
        var swapped = Valid();
        swapped[ContentLoader.ContractsFile] = """
            [{"id":"c2","wants":[{"item":"flour","n":1}],"reward_gold":1},{"id":"c1","wants":[{"item":"flour","n":5}],"reward_gold":80,"expires_day":7}]
            """;
        var plain = Valid();
        plain[ContentLoader.ContractsFile] = """
            [{"id":"c1","wants":[{"item":"flour","n":5}],"reward_gold":80,"expires_day":7},{"id":"c2","wants":[{"item":"flour","n":1}],"reward_gold":1}]
            """;
        Assert.NotEqual(ContentLoader.Load(swapped).Hash, ContentLoader.Load(plain).Hash);
    }

    // ---- NPCs & favors (M2 spec §4) ----

    /// <summary>Valid() plus one landmark NPC ("merchant") and a single contract JSON object supplied by the test.</summary>
    private static Dictionary<string, string> FavorFixture(string contractJson)
    {
        var s = Valid();
        s[ContentLoader.BuildingsFile] = """
            [{"id":"landmark_market","name":"Market","kind":"landmark","footprint":[6,5],"interior":[],
              "materials":{"flour":3},"build_work_units":180,"unlock":null,"charter_fee":100,
              "grants_tech":["market_built"],"npc":"merchant","spawns":[]}]
            """;
        s[ContentLoader.NpcsFile] = """
            [{"id":"merchant","landmark":"landmark_market","intro_lines":["Hello.","Goodbye."],"backstory_keys":["road_map"]}]
            """;
        s[ContentLoader.ContractsFile] = "[" + contractJson + "]";
        return s;
    }

    private const string FavorOne = "{\"id\":\"favor_a\",\"giver\":\"merchant\",\"order\":1,\"wants\":[{\"item\":\"flour\",\"n\":5}],\"reward_gold\":90}";

    [Fact]
    public void Favor_LoadsWithGiverOrderAndRewards()
    {
        var s = FavorFixture("""
            {"id":"favor_a","giver":"merchant","order":1,"wants":[{"item":"flour","n":5}],"reward_gold":90,
             "reward_items":[{"item":"flour","n":2}],"reward_unlock":"market_awning","reward_backstory":"road_map",
             "reward_modifier":{"kind":"price_mult","scope":"seeds","value":0.9}}
            """);
        var db = ContentLoader.Load(s);
        var f = db.Contracts["favor_a"];
        Assert.Equal("merchant", f.Giver);
        Assert.Equal(1, f.Order);
        Assert.Equal("market_awning", f.RewardUnlock);
        Assert.Equal("road_map", f.RewardBackstory);
        Assert.Equal(2, f.RewardItems[0].N);
        Assert.Equal("seeds", f.RewardModifier!.Scope);
        Assert.Equal(0.9, f.RewardModifier!.Value);
        Assert.Equal(["road_map"], db.Npcs["merchant"].BackstoryKeys);
        Assert.Equal("landmark_market", db.Npcs["merchant"].Landmark);
    }

    [Fact]
    public void Favor_IsNotRequiredForOrdinaryContracts() =>
        Assert.Null(ContentLoader.Load(Valid()).Contracts["c1"].Giver);

    [Fact]
    public void Favor_NeverExpires() =>
        Assert.Contains(Fails(FavorFixture(FavorOne.Replace("\"reward_gold\":90", "\"reward_gold\":90,\"expires_day\":9"))).Issues,
            i => i.Message.Contains("favors never expire"));

    [Fact]
    public void Favor_NeverInMerchantPool()
    {
        var s = FavorFixture(FavorOne);
        s[ContentLoader.MerchantFile] = """{"contract_pools":{"spring":["favor_a"]},"sells":[]}""";
        Assert.Contains(Fails(s).Issues, i => i.Message.Contains("never in a merchant contract pool"));
    }

    [Fact]
    public void Favor_UnknownGiver_Fails() =>
        Assert.Contains(Fails(FavorFixture(FavorOne.Replace("\"merchant\"", "\"nobody\""))).Issues,
            i => i.Message.Contains("unknown npc 'nobody'"));

    [Theory]
    [InlineData("0")]
    [InlineData("4")]
    public void Favor_OrderMustBeOneToThree(string order) =>
        Assert.Contains(Fails(FavorFixture(FavorOne.Replace("\"order\":1", $"\"order\":{order}"))).Issues,
            i => i.Message.Contains("order must be 1..3"));

    [Fact]
    public void Order_WithoutGiver_Fails()
    {
        var json = """{"id":"c2","order":1,"wants":[{"item":"flour","n":1}],"reward_gold":5}""";
        Assert.Contains(Fails(FavorFixture(json)).Issues, i => i.Message.Contains("order requires giver"));
    }

    [Fact]
    public void Favors_SharingAnOrder_Fail()
    {
        var two = FavorOne + "," + FavorOne.Replace("favor_a", "favor_b");
        Assert.Contains(Fails(FavorFixture(two)).Issues, i => i.Message.Contains("share order 1"));
    }

    [Theory]
    [InlineData("\"reward_backstory\":\"nope\"", "is not in merchant's backstory_keys")]
    [InlineData("\"reward_modifier\":{\"kind\":\"price_mult\",\"scope\":\"seeds\",\"value\":1.5}", "value must be within (0, 1]")]
    [InlineData("\"reward_modifier\":{\"kind\":\"price_add\",\"scope\":\"seeds\",\"value\":0.9}", "is not one of")]
    [InlineData("\"reward_modifier\":{\"kind\":\"price_mult\",\"scope\":\"fish\",\"value\":0.9}", "is not one of")]
    [InlineData("\"reward_items\":[{\"item\":\"unobtainium\",\"n\":1}]", "unknown item 'unobtainium'")]
    public void Favor_RewardRules_Fail(string reward, string expected) =>
        Assert.Contains(Fails(FavorFixture(FavorOne.Replace("\"reward_gold\":90", "\"reward_gold\":90," + reward))).Issues,
            i => i.Message.Contains(expected));

    [Theory]
    [InlineData("[\"Hello.\",\"Goodbye.\"]", "[\"Hello.\"]", "needs 2-3 intro lines")]
    [InlineData("[\"Hello.\",\"Goodbye.\"]", "[\"a\",\"b\",\"c\",\"d\"]", "needs 2-3 intro lines")]
    [InlineData("\"landmark_market\"", "\"landmark_ghost\"", "unknown building 'landmark_ghost'")]
    public void Npc_RejectsBadIntroOrLandmark(string from, string to, string expected)
    {
        var s = FavorFixture(FavorOne);
        s[ContentLoader.NpcsFile] = s[ContentLoader.NpcsFile].Replace(from, to);
        Assert.Contains(Fails(s).Issues, i => i.Message.Contains(expected));
    }

    [Fact]
    public void Building_NpcMustExist()
    {
        var s = FavorFixture(FavorOne);
        s[ContentLoader.BuildingsFile] = s[ContentLoader.BuildingsFile].Replace("\"npc\":\"merchant\"", "\"npc\":\"ghost\"");
        Assert.Contains(Fails(s).Issues, i => i.Message.Contains("unknown npc 'ghost'"));
    }

    [Fact]
    public void ShippedNpcFavorRoster_LoadsInStrictMode()
    {
        var db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);
        Assert.Equal(["eccentric_botanist", "npc_fisher", "npc_spinning_seal", "retired_blacksmith", "traveling_merchant"], db.Npcs.Keys.Order().ToArray());
        var landmarkNpcs = db.Npcs.Values.Where(n => !string.IsNullOrEmpty(n.Landmark)).ToList();
        Assert.Equal(["landmark_botanical", "landmark_market", "landmark_smithy"], landmarkNpcs.Select(n => n.Landmark).Order().ToArray());

        var favors = db.Contracts.Values.Where(c => c.Giver is not null).ToList();
        Assert.Equal(9, favors.Count);
        foreach (var npc in landmarkNpcs.Select(n => n.Id))
        {
            var chain = favors.Where(c => c.Giver == npc).OrderBy(c => c.Order).ToList();
            Assert.Equal([1, 2, 3], chain.Select(c => c.Order!.Value));
            Assert.All(chain, c => Assert.Null(c.ExpiresDay));
        }
        Assert.DoesNotContain(db.Merchant.ContractPools.Values.SelectMany(ids => ids), id => favors.Any(f => f.Id == id));
        Assert.Equal("moss_treads", favors.Single(c => c.Id == "favor_blacksmith_2").RewardItems[0].Item);
        Assert.Equal("market_awning", favors.Single(c => c.Id == "favor_merchant_2").RewardUnlock);
        Assert.Equal("bonsai_pot", favors.Single(c => c.Id == "favor_botanist_2").RewardUnlock);
        Assert.Equal(0.85, favors.Single(c => c.Id == "favor_blacksmith_3").RewardModifier!.Value);
        Assert.Empty(db.Warnings);
    }
}
