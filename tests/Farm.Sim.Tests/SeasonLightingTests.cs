using Farm.Protocol.Client;
using Farm.Sim;
using Xunit;

namespace Farm.Sim.Tests;

public class SeasonLightingTests
{
    [Theory]
    [InlineData(1, Season.Spring)]
    [InlineData(28, Season.Spring)]
    [InlineData(29, Season.Summer)]
    [InlineData(57, Season.Autumn)]
    [InlineData(85, Season.Winter)]
    [InlineData(113, Season.Spring)]
    public void SeasonOfDay_CyclesThroughTheYear(int day, Season expected) =>
        Assert.Equal(expected, SeasonView.SeasonOfDay(day, 28));

    [Theory]
    [InlineData(0, 0x4a5890)]
    [InlineData(6_000, 0x4a5890)]
    [InlineData(6_250, 0xb8b0d0)]
    [InlineData(6_750, 0xffe8d0)]
    [InlineData(7_000, 0xffffff)]
    [InlineData(12_000, 0xffffff)]
    [InlineData(19_000, 0xffffff)]
    [InlineData(19_250, 0xf0c8a8)]
    [InlineData(19_750, 0xa08ab8)]
    [InlineData(20_000, 0x4a5890)]
    public void Ambient_HitsTheArtBibleStops(int tick, int rgb) => AssertColour(Channels(rgb), DayNight.Ambient(tick));

    [Fact]
    public void Ambient_BlendsLinearlyBetweenStops()
    {
        var (a, b) = (Channels(0x4a5890), Channels(0xb8b0d0));
        AssertColour(new((a.R + b.R) / 2, (a.G + b.G) / 2, (a.B + b.B) / 2), DayNight.Ambient(6_125));
    }

    private static DayNight.Rgb Channels(int rgb) => new((rgb >> 16 & 0xff) / 255f, (rgb >> 8 & 0xff) / 255f, (rgb & 0xff) / 255f);

    private static void AssertColour(DayNight.Rgb expected, DayNight.Rgb actual)
    {
        Assert.Equal(expected.R, actual.R, 0.005f);
        Assert.Equal(expected.G, actual.G, 0.005f);
        Assert.Equal(expected.B, actual.B, 0.005f);
    }
}
