using Farm.Protocol.Client;

namespace Farm.Sim.Tests;

public sealed class RenderSmoothingTests
{
    [Fact]
    public void Damp_NormalFrame_IsExponential()
    {
        var (x, y) = RenderSmoothing.Damp((0, 0), (10, 0), 1.0 / 60);
        Assert.Equal(1.8126924692, x, 6);
        Assert.Equal(0.0, y, 6);
    }

    [Fact]
    public void Damp_OverSnapDistance_Snaps()
    {
        var (x, y) = RenderSmoothing.Damp((0, 0), (100, 0), 1.0 / 60);
        Assert.Equal(100.0, x, 6);
        Assert.Equal(0.0, y, 6);
    }

    [Fact]
    public void BetweenTicks_MidTick_Blurs()
    {
        Assert.Equal(101.0, RenderSmoothing.BetweenTicks(104, 100, 104, 0.25), 6);
    }

    [Fact]
    public void BetweenTicks_EndOfTick_IsCurrent()
    {
        Assert.Equal(104.0, RenderSmoothing.BetweenTicks(104, 100, 104, 1.0), 6);
    }

    [Fact]
    public void BetweenTicks_LargeJump_KeepsRender()
    {
        Assert.Equal(500.0, RenderSmoothing.BetweenTicks(500, 100, 500, 0.0), 6);
    }

    [Fact]
    public void Damp_ZeroDt_KeepsCurrent()
    {
        var (x, y) = RenderSmoothing.Damp((3, 7), (10, 0), 0.0);
        Assert.Equal(3.0, x, 6);
        Assert.Equal(7.0, y, 6);
    }

    [Fact]
    public void Damp_NegativeDt_KeepsCurrent()
    {
        var (x, y) = RenderSmoothing.Damp((3, 7), (10, 0), -1.0);
        Assert.Equal(3.0, x, 6);
        Assert.Equal(7.0, y, 6);
    }

    [Fact]
    public void BetweenTicks_AlphaClamped_LowBound()
    {
        Assert.Equal(100.0, RenderSmoothing.BetweenTicks(104, 100, 104, -1.0), 6);
    }

    [Fact]
    public void BetweenTicks_AlphaClamped_HighBound()
    {
        Assert.Equal(104.0, RenderSmoothing.BetweenTicks(104, 100, 104, 2.0), 6);
    }

    [Fact]
    public void Damp_ExactlySnapDistance_NotSnapped()
    {
        var (x, y) = RenderSmoothing.Damp((0, 0), (64, 0), 1.0 / 60);
        Assert.True(x > 0.0 && x < 64.0);
        Assert.Equal(0.0, y, 6);
    }

    [Fact]
    public void Damp_ExactlySnapDistance_ValueMatchesFormula()
    {
        var (x, y) = RenderSmoothing.Damp((0, 0), (64, 0), 1.0 / 60);
        double expected = 64.0 * (1.0 - Math.Exp(-12.0 / 60.0));
        Assert.Equal(expected, x, 6);
    }

    [Fact]
    public void BetweenTicks_ExactlyMaxStep_Blends()
    {
        Assert.Equal(88.0, RenderSmoothing.BetweenTicks(104, 100, 116, 0.0, maxStep: 16), 6);
    }
}
