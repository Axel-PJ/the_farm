using System.Text.Json.Nodes;
using Farm.Sim.Content;
using Farm.Sim.Logistics;

namespace Farm.Sim.Tests;

/// <summary>M2.5 ticket A: keepsake schema, validation, <see cref="Keepsakes.Matches"/> and the carry rounding budget.</summary>
public class KeepsakeContentTests
{
    private static readonly ContentDatabase Real = ContentLoader.LoadDirectory(TestPaths.ContentDir);

    /// <summary>The real content set, as file name to JSON text (the repo's content is never modified).</summary>
    private static Dictionary<string, string> RealSources()
    {
        var src = new Dictionary<string, string>();
        foreach (var f in ContentLoader.KnownFiles)
        {
            var p = Path.Combine(TestPaths.ContentDir, f);
            if (File.Exists(p)) src[f] = File.ReadAllText(p);
        }
        return src;
    }

    /// <summary>The real content with <paramref name="keepsakeJson"/> added to species <paramref name="speciesId"/>, in memory.</summary>
    private static ContentDatabase WithKeepsake(string speciesId, string keepsakeJson)
    {
        var src = RealSources();
        var species = JsonNode.Parse(src[ContentLoader.SpeciesFile])!.AsArray();
        var sp = species.Single(n => n!["id"]!.GetValue<string>() == speciesId)!.AsObject();
        sp["keepsake"] = JsonNode.Parse(keepsakeJson);
        src[ContentLoader.SpeciesFile] = species.ToJsonString();
        return ContentLoader.Load(src);
    }

    /// <summary>Loads the keepsake and returns the validation issues (fails the test if it is accepted).</summary>
    private static IReadOnlyList<ContentIssue> Refused(string speciesId, string keepsakeJson)
    {
        var ex = Assert.Throws<ContentValidationException>(() => WithKeepsake(speciesId, keepsakeJson));
        return ex.Issues;
    }

    [Fact]
    public void Absent_IsAccepted()
    {
        Assert.Null(Real.Species["treant"].Keepsake);
        Assert.Null(Real.Species["cobble_golem"].Keepsake);
    }

    [Theory]
    [InlineData("""{"item":"copper_bar","stat_mods":{"move_speed":1.1}}""")]
    [InlineData("""{"tag":"crop","stat_mods":{"move_speed":1.1}}""")]
    [InlineData("""{"item":"copper_bar","stat_mods":{"work_speed":1.15}}""")]
    public void ValidItemOrTag_IsAccepted(string json)
    {
        var db = WithKeepsake("treant", json);
        Assert.NotNull(db.Species["treant"].Keepsake);
    }

    [Theory]
    [InlineData("""{"item":"copper_bar","tag":"crop","stat_mods":{"move_speed":1.1}}""")] // both
    [InlineData("""{"stat_mods":{"move_speed":1.1}}""")] // neither
    [InlineData("""{"item":"no_such_item","stat_mods":{"move_speed":1.1}}""")] // unknown item
    [InlineData("""{"tag":"no_such_tag","stat_mods":{"move_speed":1.1}}""")] // no item carries it
    [InlineData("""{"item":"copper_bar","stat_mods":{}}""")] // zero stats
    [InlineData("""{"item":"copper_bar","stat_mods":{"move_speed":1.1,"work_speed":1.1}}""")] // two stats
    [InlineData("""{"item":"copper_bar","stat_mods":{"luck":1.1}}""")] // unknown stat
    [InlineData("""{"item":"copper_bar","stat_mods":{"move_speed":1.0}}""")]
    [InlineData("""{"item":"copper_bar","stat_mods":{"move_speed":0.9}}""")]
    [InlineData("""{"item":"copper_bar","stat_mods":{"move_speed":1.16}}""")]
    [InlineData("""{"item":"copper_bar","stat_mods":{"move_speed":6}}""")]
    public void Malformed_IsRefusedWithAKeepsakeIssue(string json)
    {
        var issues = Refused("treant", json);
        Assert.Contains(issues, i => i.File == ContentLoader.SpeciesFile && i.Path.StartsWith("treant.keepsake", StringComparison.Ordinal));
    }

    [Fact]
    public void Carry110_IsRefusedForTreant_AcceptedForGolem()
    {
        // Treant base carry 4: 4 * 1.1 = 4.4 rounds back to 4, so the bonus is lost.
        var issues = Refused("treant", """{"item":"copper_bar","stat_mods":{"carry":1.1}}""");
        Assert.Contains(issues, i => i.Path == "treant.keepsake.stat_mods.carry");

        // Golem base carry 10: 10 * 1.1 = 11.
        var golem = WithKeepsake("cobble_golem", """{"item":"copper_bar","stat_mods":{"carry":1.1}}""");
        Assert.NotNull(golem.Species["cobble_golem"].Keepsake);
    }

    [Fact]
    public void RoundedCarry_FloorsWithEpsilon()
    {
        Assert.Equal(11, Keepsakes.RoundedCarry(10, 1.1)); // 11.000000000000002 must not drop to 10
        Assert.Equal(4, Keepsakes.RoundedCarry(4, 1.1));
        Assert.Equal(6, Keepsakes.RoundedCarry(6, 1.15));
    }

    [Fact]
    public void Keepsake_SurvivesEvolution_InEffectiveSpecies()
    {
        var db = WithKeepsake("treant", """{"item":"copper_bar","stat_mods":{"move_speed":1.1}}""");
        foreach (var stage in new[] { "sproutling", "sapling", "treant_mature", "elder_oak_treant", "bonsai_treant" })
        {
            var kept = db.EffectiveSpecies("treant", stage).Keepsake;
            Assert.NotNull(kept);
            Assert.Equal("copper_bar", kept.Item);
            Assert.Equal(1.1, kept.StatMods["move_speed"]);
        }
    }

    [Fact]
    public void Matches_ItemTagAndUnknownCases()
    {
        var db = WithKeepsake("treant", """{"item":"copper_bar","stat_mods":{"move_speed":1.1}}""");
        var sp = db.Species["treant"];
        Assert.True(Keepsakes.Matches(db, sp, "copper_bar"));
        Assert.False(Keepsakes.Matches(db, sp, "wheat"));
        Assert.False(Keepsakes.Matches(db, sp, null));
        Assert.False(Keepsakes.Matches(db, sp, ""));
        Assert.False(Keepsakes.Matches(db, sp, "no_such_item"));

        var tagged = WithKeepsake("treant", """{"tag":"crop","stat_mods":{"move_speed":1.1}}""");
        Assert.True(Keepsakes.Matches(tagged, tagged.Species["treant"], "wheat"));
        Assert.False(Keepsakes.Matches(tagged, tagged.Species["treant"], "copper_bar"));

        Assert.False(Keepsakes.Matches(Real, Real.Species["treant"], "copper_bar")); // no keepsake in real content
    }
}
