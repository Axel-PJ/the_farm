using System.Text.Json.Nodes;
using Farm.Protocol.Client;
using Farm.Sim.Content;

namespace Farm.Sim.Tests;

/// <summary>M2.5 ticket E: <see cref="KeepsakeView"/> held-item tint and field-guide line (Godot-free).</summary>
public sealed class KeepsakeViewTests
{
    private static readonly ContentDatabase Real = ContentLoader.LoadDirectory(TestPaths.ContentDir);

    /// <summary>The real content with <paramref name="keepsakeJson"/> added to species <paramref name="speciesId"/>, in memory.</summary>
    private static ContentDatabase WithKeepsake(string speciesId, string keepsakeJson)
    {
        var src = new Dictionary<string, string>();
        foreach (var f in ContentLoader.KnownFiles)
        {
            var p = Path.Combine(TestPaths.ContentDir, f);
            if (File.Exists(p)) src[f] = File.ReadAllText(p);
        }
        var species = JsonNode.Parse(src[ContentLoader.SpeciesFile])!.AsArray();
        var sp = species.Single(n => n!["id"]!.GetValue<string>() == speciesId)!.AsObject();
        sp["keepsake"] = JsonNode.Parse(keepsakeJson);
        src[ContentLoader.SpeciesFile] = species.ToJsonString();
        return ContentLoader.Load(src);
    }

    private static readonly DayNight.Rgb MetalTint = KeepsakeView.Tint(Real, "copper_bar")!.Value;
    private static readonly DayNight.Rgb FoodTint = KeepsakeView.Tint(Real, "sunberry_tart")!.Value;
    private static readonly DayNight.Rgb NeutralTint = KeepsakeView.Tint(Real, "wheat_seed")!.Value;

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Tint_NothingHeld_IsNull(string? held)
    {
        Assert.Null(KeepsakeView.Tint(Real, held));
    }

    [Fact]
    public void Tint_MetalFoodAndOther_HaveDistinctColours()
    {
        Assert.NotEqual(MetalTint, FoodTint);
        Assert.NotEqual(MetalTint, NeutralTint);
        Assert.NotEqual(FoodTint, NeutralTint);
    }

    [Theory]
    [InlineData("copper_bar")]   // material
    [InlineData("copper_ore")]   // ore
    [InlineData("glow_cloth")]   // material and preserve: metal wins
    public void Tint_MetalTags_UseTheMetalTint(string item)
    {
        Assert.Equal(MetalTint, KeepsakeView.Tint(Real, item));
    }

    [Theory]
    [InlineData("sunberry_tart")]  // food
    [InlineData("flour")]          // food_ingredient
    [InlineData("wheat")]          // crop
    public void Tint_FoodTags_UseTheFoodTint(string item)
    {
        Assert.Equal(FoodTint, KeepsakeView.Tint(Real, item));
    }

    [Fact]
    public void Tint_OtherItem_IsNeutral()
    {
        Assert.Equal(NeutralTint, KeepsakeView.Tint(Real, "wheat_seed"));
    }

    [Fact]
    public void Tint_UnknownItem_IsNeutral()
    {
        Assert.Equal(NeutralTint, KeepsakeView.Tint(Real, "no_such_item"));
    }

    [Fact]
    public void GuideLine_ItemKeepsake_NamesTheItemAndStat()
    {
        var db = WithKeepsake("treant", """{"item":"copper_bar","stat_mods":{"move_speed":1.1}}""");
        Assert.Equal("Keepsake: Copper Bar (+10% move speed)", KeepsakeView.GuideLine(db, "treant"));
    }

    [Fact]
    public void GuideLine_TagKeepsake_SaysAnyTagWithSpaces()
    {
        var db = WithKeepsake("treant", """{"tag":"food_ingredient","stat_mods":{"work_speed":1.1}}""");
        Assert.Equal("Keepsake: any food ingredient (+10% work speed)", KeepsakeView.GuideLine(db, "treant"));
    }

    [Fact]
    public void GuideLine_SpeciesWithoutKeepsake_IsNull()
    {
        Assert.Null(KeepsakeView.GuideLine(Real, "treant"));
    }

    [Fact]
    public void GuideLine_UnknownSpecies_IsNull()
    {
        Assert.Null(KeepsakeView.GuideLine(Real, "no_such_species"));
    }
}
