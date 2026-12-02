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
        Assert.Equal(["mana_bloom", "sunberry", "wheat"], db.Crops.Keys.Order().ToArray());
        Assert.Equal(5, db.Workstations.Count);
        Assert.Equal(4, db.Recipes.Count);
        Assert.Equal(2, db.Habitats.Count);
        Assert.Equal(2, db.LureRules.Count);
        Assert.Equal(3, db.Contracts.Count);
        Assert.Empty(db.Warnings);
        Assert.Equal(64, db.Hash.Length);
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
}
