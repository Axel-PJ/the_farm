using Farm.Protocol.Client;

namespace Farm.Sim.Tests;

public sealed class FrameTimeStatsTests
{
    [Fact]
    public void Empty_window_reports_zero_and_dash()
    {
        var stats = new FrameTimeStats();
        Assert.Equal(0, stats.Count);
        Assert.Equal(0.0, stats.AverageMs);
        Assert.Equal(0.0, stats.MaxMs);
        Assert.Equal(0, stats.OverBudget);
        Assert.Equal("frame -", stats.Text());
    }

    [Fact]
    public void Documented_example_matches()
    {
        var stats = new FrameTimeStats();
        stats.Add(0.010);
        stats.Add(0.030);
        Assert.Equal("frame 20.0 ms (max 30.0) | 50 fps | slow 1/2", stats.Text());
    }

    [Fact]
    public void Sliding_window_respects_capacity()
    {
        var stats = new FrameTimeStats(capacity: 2);
        stats.Add(0.050);
        stats.Add(0.010);
        stats.Add(0.010);
        Assert.Equal(2, stats.Count);
        Assert.Equal(10.0, stats.MaxMs, precision: 9);
        Assert.Equal(0, stats.OverBudget);
    }

    [Fact]
    public void Non_positive_and_non_finite_values_are_ignored()
    {
        var stats = new FrameTimeStats();
        stats.Add(0.0);
        stats.Add(-1.0);
        stats.Add(double.NaN);
        stats.Add(double.PositiveInfinity);
        stats.Add(double.NegativeInfinity);
        Assert.Equal(0, stats.Count);
        Assert.Equal(0.0, stats.AverageMs);
        Assert.Equal("frame -", stats.Text());
    }
}
