namespace Farm.Protocol.Client;

/// <summary>
/// Maps frame time to a smooth fractional server tick so interpolation does not stutter on 10 Hz snapshots.
/// Free-runs at the tick rate and is steered gently toward the newest snapshot tick plus the snapshot interval.
/// </summary>
public sealed class ServerClock(int tickRateHz, int snapshotIntervalTicks = 2)
{
    public double Tick { get; private set; }
    private bool _init;

    public void Update(double dt, long latestSnapshotTick)
    {
        if (latestSnapshotTick < 0) return;
        var target = latestSnapshotTick + snapshotIntervalTicks;
        if (!_init || Math.Abs(target - Tick) > tickRateHz) { Tick = target; _init = true; return; }
        Tick += dt * tickRateHz;
        Tick += (target - Tick) * Math.Min(1.0, dt * 2.0);
    }
}
