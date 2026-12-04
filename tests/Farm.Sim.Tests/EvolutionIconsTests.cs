using Farm.Protocol.Client;

namespace Farm.Sim.Tests;

/// <summary>M2 client 8d-2: evolution icon and branch tint choice (Godot-free).</summary>
public sealed class EvolutionIconsTests
{
    [Theory]
    [InlineData("", "bonsai_treant")]
    [InlineData(null, null)]
    [InlineData("", "elder_oak_treant")]
    [InlineData(null, "bonsai_treant")]
    public void No_icon_until_eligible(string? stage, string? branch)
    {
        Assert.Equal(EvolutionIcon.None, EvolutionIcons.For(stage, branch));
    }

    [Theory]
    [InlineData("sapling", "", EvolutionIcon.Sparkle)]
    [InlineData("treant_mature", "elder_oak_treant", EvolutionIcon.OakLeaf)]
    [InlineData("treant_mature", "bonsai_treant", EvolutionIcon.BonsaiBlossom)]
    [InlineData("lantern_moth", "xyz", EvolutionIcon.Sparkle)]
    [InlineData("sapling", null, EvolutionIcon.Sparkle)]
    public void Eligible_icon_follows_branch(string stage, string? branch, EvolutionIcon expected)
    {
        Assert.Equal(expected, EvolutionIcons.For(stage, branch));
    }

    [Fact]
    public void Tint_returns_the_documented_colours()
    {
        Assert.Equal(new DayNight.Rgb(1.0f, 0.85f, 0.3f), EvolutionIcons.Tint(EvolutionIcon.Sparkle));
        Assert.Equal(new DayNight.Rgb(0.35f, 0.8f, 0.3f), EvolutionIcons.Tint(EvolutionIcon.OakLeaf));
        Assert.Equal(new DayNight.Rgb(1.0f, 0.6f, 0.75f), EvolutionIcons.Tint(EvolutionIcon.BonsaiBlossom));
        Assert.Equal(new DayNight.Rgb(0f, 0f, 0f), EvolutionIcons.Tint(EvolutionIcon.None));
    }
}
