using Farm.Protocol.Client;

namespace Farm.Sim.Tests;

/// <summary>M3a 2d: impact micro-shake and tool-swing frames (Godot-free).</summary>
public sealed class ImpactMotionTests
{
    [Theory]
    [InlineData(0.0, 0)]
    [InlineData(0.01, 2)]
    [InlineData(0.034, -2)]
    [InlineData(0.1, 1)]
    [InlineData(0.17, 0)]
    [InlineData(0.18, 0)]
    public void Shake_offset_matches_documented_examples(double age, int expected)
    {
        Assert.Equal(expected, ImpactMotion.ShakeOffsetPx(age));
    }

    [Theory]
    [InlineData(-0.001)]
    [InlineData(-1.0)]
    public void Negative_age_has_no_shake_and_no_swing(double age)
    {
        Assert.Equal(0, ImpactMotion.ShakeOffsetPx(age));
        Assert.Null(ImpactMotion.SwingFrame(age));
    }

    [Theory]
    [InlineData(0.0, 0)]
    [InlineData(0.07, 1)]
    [InlineData(0.13, 2)]
    [InlineData(0.23, 3)]
    [InlineData(0.24, null)]
    public void Swing_frame_matches_documented_examples(double age, int? expected)
    {
        Assert.Equal(expected, ImpactMotion.SwingFrame(age));
    }
}
