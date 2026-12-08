using Farm.Protocol.Client;

namespace Farm.Sim.Tests;

/// <summary>Tile-step glide and teleport snap rules of <see cref="EntityInterpolator{TKey}"/>.</summary>
public sealed class EntityInterpolatorTests
{
    private static EntityInterpolator<int> Make(double maxGlide = 0, double snap = double.PositiveInfinity) =>
        new() { DelayTicks = 0, MaxGlideTicks = maxGlide, SnapDistance = snap };

    [Fact]
    public void Glide_BridgesTileStepsAcrossTheHoldGap()
    {
        var i = Make(maxGlide: 10);
        i.Add(1, 0, 0, 0); i.Add(1, 2, 0, 0); i.Add(1, 4, 0, 0);
        i.Add(1, 6, 16, 0); i.Add(1, 8, 16, 0); i.Add(1, 12, 32, 0);
        Assert.Equal(8, i.Sample(1, 3)!.Value.X, 6);
        Assert.Equal(24, i.Sample(1, 9)!.Value.X, 6);
        Assert.Equal(32, i.Sample(1, 20)!.Value.X, 6);
    }

    [Fact]
    public void Glide_InsertsHoldSampleBeforeLongGapAfterStop()
    {
        var i = Make(maxGlide: 10);
        i.Add(1, 0, 0, 0); i.Add(1, 100, 16, 0);
        Assert.Equal(0, i.Sample(1, 50)!.Value.X, 6);
        Assert.Equal(8, i.Sample(1, 95)!.Value.X, 6);
    }

    [Fact]
    public void NoGlide_InterpolatesLinearlyAcrossGap()
    {
        var i = Make(maxGlide: 0);
        i.Add(1, 0, 0, 0); i.Add(1, 2, 0, 0); i.Add(1, 4, 16, 0);
        Assert.Equal(0, i.Sample(1, 1)!.Value.X, 6);
        Assert.Equal(8, i.Sample(1, 3)!.Value.X, 6);
    }

    [Fact]
    public void Snap_TeleportIsAHardCut()
    {
        var i = Make(snap: 48);
        i.Add(1, 0, 0, 0); i.Add(1, 2, 200, 0);
        Assert.Equal(200, i.Sample(1, 1)!.Value.X, 6);
    }

    [Fact]
    public void Snap_ExactlyAtThresholdIsInterpolated()
    {
        var i = Make(snap: 48);
        i.Add(1, 0, 0, 0); i.Add(1, 2, 48, 0);
        Assert.Equal(24, i.Sample(1, 1)!.Value.X, 6);
    }

    [Fact]
    public void OutOfOrderTick_AfterUnstoredSample_IsIgnored()
    {
        var i = Make(maxGlide: 10);
        i.Add(1, 0, 0, 0); i.Add(1, 2, 0, 0); i.Add(1, 4, 0, 0); // tick 4 received but not stored
        i.Add(1, 3, 99, 0);
        Assert.Equal(0, i.Sample(1, 10)!.Value.X, 6);
    }

    [Fact]
    public void Remove_ForgetsLastReceivedTick()
    {
        var i = Make(maxGlide: 10);
        i.Add(1, 10, 0, 0);
        i.Remove(1);
        i.Add(1, 5, 16, 0);
        Assert.Equal(16, i.Sample(1, 100)!.Value.X, 6);
    }

    [Fact]
    public void Retain_ForgetsLastReceivedTick()
    {
        var i = Make(maxGlide: 10);
        i.Add(1, 10, 0, 0);
        i.Retain(new HashSet<int>());
        i.Add(1, 5, 16, 0);
        Assert.Equal(16, i.Sample(1, 100)!.Value.X, 6);
    }

    [Fact]
    public void Trim_KeepsAtMostMaxSamples_WhenGlideAddsTwoPerAdd()
    {
        // Each step after the first produces a hold sample plus the new one (81 total); the buffer must keep the last 32.
        var i = Make(maxGlide: 10);
        for (var k = 0; k <= 40; k++) i.Add(1, k * 20, k * 16, 0);
        // Oldest kept sample is (490, 384): the 49 earliest samples were trimmed.
        Assert.Equal(384, i.Sample(1, 0)!.Value.X, 6);
    }
}
