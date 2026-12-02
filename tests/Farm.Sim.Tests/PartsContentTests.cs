using Farm.Sim.Content;

namespace Farm.Sim.Tests;

public class PartsContentTests
{
    /// <summary>The shipped content set as in-memory sources (file name → JSON text).</summary>
    private static Dictionary<string, string> RealSources()
    {
        var sources = new Dictionary<string, string>();
        foreach (var name in ContentLoader.KnownFiles)
        {
            var path = Path.Combine(TestPaths.ContentDir, name);
            if (File.Exists(path)) sources[name] = File.ReadAllText(path);
        }
        return sources;
    }

    private static Dictionary<string, string> WithParts(string json)
    {
        var s = RealSources();
        s[ContentLoader.PartsFile] = json;
        return s;
    }

    private static ContentValidationException Fails(Dictionary<string, string> src) =>
        Assert.Throws<ContentValidationException>(() => ContentLoader.Load(src));

    [Fact]
    public void ShippedParts_LoadWithExpectedStats()
    {
        var db = ContentLoader.LoadDirectory(TestPaths.ContentDir, strict: true);

        Assert.Equal(3, db.Parts.Count);
        Assert.All(db.Parts.Values, p => Assert.Equal("golem", p.SlotKind));
        Assert.Equal(0.85, db.Parts["brass_core"].StatMods["work_speed"]);
        Assert.Equal(2.6, db.Parts["moss_treads"].StatMods["move_speed"]);
        Assert.Equal(12, db.Parts["rune_tank"].StatMods["tank"]);
        Assert.Equal(0.4, db.Parts["rune_tank"].StatMods["burn_per_hour"]);
    }

    [Fact]
    public void MissingPartsFile_LoadsWithEmptyParts()
    {
        var src = RealSources();
        src.Remove(ContentLoader.PartsFile);

        var db = ContentLoader.Load(src);

        Assert.Empty(db.Parts);
    }

    [Fact]
    public void UnknownStatKey_FailsValidation()
    {
        var ex = Fails(WithParts("""[{"id":"brass_core","slot_kind":"golem","stat_mods":{"speed":0.85}}]"""));

        Assert.Contains(ex.Issues, i => i.File == ContentLoader.PartsFile && i.Message == "unknown stat 'speed'.");
    }

    [Fact]
    public void ZeroStatValue_FailsValidation()
    {
        var ex = Fails(WithParts("""[{"id":"brass_core","slot_kind":"golem","stat_mods":{"work_speed":0}}]"""));

        Assert.Contains(ex.Issues, i => i.File == ContentLoader.PartsFile && i.Message == "must be > 0.");
    }

    [Fact]
    public void EmptyStatMods_FailsValidation()
    {
        var ex = Fails(WithParts("""[{"id":"brass_core","slot_kind":"golem","stat_mods":{}}]"""));

        Assert.Contains(ex.Issues, i => i.File == ContentLoader.PartsFile && i.Message == "at least one stat mod required.");
    }

    [Fact]
    public void UnknownSlotKind_FailsValidation()
    {
        var ex = Fails(WithParts("""[{"id":"brass_core","slot_kind":"head","stat_mods":{"work_speed":0.85}}]"""));

        Assert.Contains(ex.Issues, i => i.File == ContentLoader.PartsFile && i.Path == "brass_core.slot_kind");
    }

    [Fact]
    public void PartWithoutMatchingItem_FailsValidation()
    {
        var ex = Fails(WithParts("""[{"id":"unknown_part","slot_kind":"golem","stat_mods":{"work_speed":0.85}}]"""));

        Assert.Contains(ex.Issues, i => i.File == ContentLoader.PartsFile && i.Message == "item with tag golem_part required.");
    }

    [Fact]
    public void DuplicatePartId_FailsValidation()
    {
        var ex = Fails(WithParts("""
            [{"id":"brass_core","slot_kind":"golem","stat_mods":{"work_speed":0.85}},
             {"id":"brass_core","slot_kind":"golem","stat_mods":{"work_speed":0.9}}]
            """));

        Assert.Contains(ex.Issues, i => i.File == ContentLoader.PartsFile && i.Message.StartsWith("Duplicate id 'brass_core'"));
    }
}
