namespace Farm.Sim;

/// <summary>Fixed-tick clock. Placeholder for the real sim loop (ADR-002: 20 Hz default).</summary>
public sealed class SimClock(int tickRateHz = SimClock.DefaultTickRateHz)
{
    public const int DefaultTickRateHz = 20;

    public int TickRateHz { get; } = tickRateHz > 0 ? tickRateHz : throw new ArgumentOutOfRangeException(nameof(tickRateHz));
    public long Tick { get; private set; }
    public TimeSpan TickInterval => TimeSpan.FromSeconds(1.0 / TickRateHz);

    public void Advance() => Tick++;
}
