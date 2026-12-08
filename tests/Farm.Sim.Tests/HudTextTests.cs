using Farm.Protocol.Client;

namespace Farm.Sim.Tests;

public sealed class HudTextTests
{
    [Fact]
    public void Clock_SpringExample() => Assert.Equal("Spring · Day 1 · 06:00", HudText.Clock(1, 6000, 28));

    [Fact]
    public void Clock_SummerExample() => Assert.Equal("Summer · Day 29 · 14:30", HudText.Clock(29, 14500, 28));

    [Fact]
    public void Sleep_Example() => Assert.Equal("Sleeping 1/4 (25%)", HudText.Sleep(1, 4));

    [Fact]
    public void Sleep_OnlineOne() => Assert.Equal("", HudText.Sleep(0, 1));

    [Fact]
    public void Hotbar_SelectedIndex()
    {
        var bar = HudText.Hotbar(2);
        Assert.Equal(8, bar.Count);
        Assert.Equal("1 Till", bar[0].Label);
        Assert.Equal("2 Plant", bar[1].Label);
        Assert.Equal("3 Water", bar[2].Label);
        Assert.Equal("4 Harvest", bar[3].Label);
        Assert.Equal("5 Station", bar[4].Label);
        Assert.Equal("6 Stockpile", bar[5].Label);
        Assert.Equal("7 Build", bar[6].Label);
        Assert.Equal("8 Lantern", bar[7].Label);
        Assert.False(bar[0].Selected);
        Assert.False(bar[1].Selected);
        Assert.True(bar[2].Selected);
        Assert.False(bar[3].Selected);
        Assert.False(bar[4].Selected);
        Assert.False(bar[5].Selected);
        Assert.False(bar[6].Selected);
        Assert.False(bar[7].Selected);
    }

    [Fact]
    public void Hotbar_OutOfBounds()
    {
        var bar = HudText.Hotbar(-1);
        Assert.Equal(8, bar.Count);
        Assert.DoesNotContain(bar, b => b.Selected);
    }
}
