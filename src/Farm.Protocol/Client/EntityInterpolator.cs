namespace Farm.Protocol.Client;

/// <summary>
/// Snapshot interpolation for remote players and workers: positions are buffered with their arrival-independent
/// server tick and sampled <see cref="DelayTicks"/> behind the newest one so there is nearly always a segment to
/// blend across (10 Hz snapshots; the default 3 ticks = 150 ms covers one lost snapshot).
/// </summary>
public sealed class EntityInterpolator<TKey> where TKey : notnull
{
    private readonly Dictionary<TKey, List<(double Tick, double X, double Y)>> _buffers = [];
    private const int MaxSamples = 32;

    public double DelayTicks { get; set; } = 3;

    /// <summary>Records a position at a server tick; out-of-order/duplicate ticks are ignored.</summary>
    public void Add(TKey key, double tick, double x, double y)
    {
        if (!_buffers.TryGetValue(key, out var b)) _buffers[key] = b = [];
        if (b.Count > 0 && tick <= b[^1].Tick) return;
        b.Add((tick, x, y));
        if (b.Count > MaxSamples) b.RemoveAt(0);
    }

    public void Remove(TKey key) => _buffers.Remove(key);

    /// <summary>Drops every entity not in <paramref name="alive"/>.</summary>
    public void Retain(IReadOnlySet<TKey> alive)
    {
        foreach (var k in _buffers.Keys.Where(k => !alive.Contains(k)).ToList()) _buffers.Remove(k);
    }

    /// <summary>Position at <paramref name="renderTick"/> (fractional server ticks, already offset by the caller's clock), or null if unknown.</summary>
    public (double X, double Y)? Sample(TKey key, double renderTick)
    {
        if (!_buffers.TryGetValue(key, out var b) || b.Count == 0) return null;
        var t = renderTick - DelayTicks;
        if (t <= b[0].Tick) return (b[0].X, b[0].Y);
        for (var i = 1; i < b.Count; i++)
        {
            if (t > b[i].Tick) continue;
            var a = b[i - 1]; var c = b[i];
            var f = (t - a.Tick) / (c.Tick - a.Tick);
            return (a.X + (c.X - a.X) * f, a.Y + (c.Y - a.Y) * f);
        }
        return (b[^1].X, b[^1].Y); // starved: hold the last known position (no extrapolation overshoot)
    }
}
