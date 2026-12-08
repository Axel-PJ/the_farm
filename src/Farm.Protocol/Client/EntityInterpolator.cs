namespace Farm.Protocol.Client;

/// <summary>
/// Snapshot interpolation for remote players and workers: positions are buffered with their arrival-independent
/// server tick and sampled <see cref="DelayTicks"/> behind the newest one so there is nearly always a segment to
/// blend across (10 Hz snapshots; the default 3 ticks = 150 ms covers one lost snapshot).
/// </summary>
public sealed class EntityInterpolator<TKey> where TKey : notnull
{
    private sealed class Track
    {
        public readonly List<(double Tick, double X, double Y)> Samples = [];
        /// <summary>Last tick received, stored or not (a sample dropped by the glide rule still advances it).</summary>
        public double LastReceivedTick = double.NegativeInfinity;
    }

    private readonly Dictionary<TKey, Track> _tracks = [];
    private const int MaxSamples = 32;

    public double DelayTicks { get; set; } = 3;

    /// <summary>
    /// Tile-step glide: when &gt; 0, a position identical to the last stored one is not stored, and a gap longer than
    /// this many ticks is bridged by a hold sample just before the new one, so a worker whose tile changes every
    /// 6–10 ticks glides between steps instead of sliding over the whole gap. 0 = current behaviour.
    /// </summary>
    public double MaxGlideTicks { get; set; } = 0;

    /// <summary>A jump strictly larger than this distance is a teleport: the buffer is cleared and the new position is a hard cut.</summary>
    public double SnapDistance { get; set; } = double.PositiveInfinity;

    /// <summary>Records a position at a server tick; out-of-order/duplicate ticks are ignored.</summary>
    public void Add(TKey key, double tick, double x, double y)
    {
        if (!_tracks.TryGetValue(key, out var track)) _tracks[key] = track = new Track();
        if (tick <= track.LastReceivedTick) return;
        track.LastReceivedTick = tick;

        var b = track.Samples;
        if (b.Count == 0) { b.Add((tick, x, y)); Trim(b); return; }

        var last = b[^1];
        if (MaxGlideTicks > 0 && x == last.X && y == last.Y) return;

        var dist = Math.Sqrt((x - last.X) * (x - last.X) + (y - last.Y) * (y - last.Y));
        if (dist > SnapDistance)
        {
            b.Clear();
            b.Add((tick, x, y));
            return;
        }

        if (MaxGlideTicks > 0 && tick - last.Tick > MaxGlideTicks)
            b.Add((tick - MaxGlideTicks, last.X, last.Y));

        b.Add((tick, x, y));
        Trim(b);
    }

    private static void Trim(List<(double Tick, double X, double Y)> b)
    {
        while (b.Count > MaxSamples) b.RemoveAt(0);
    }

    public void Remove(TKey key) => _tracks.Remove(key);

    /// <summary>Drops every entity not in <paramref name="alive"/>.</summary>
    public void Retain(IReadOnlySet<TKey> alive)
    {
        foreach (var k in _tracks.Keys.Where(k => !alive.Contains(k)).ToList()) _tracks.Remove(k);
    }

    /// <summary>Position at <paramref name="renderTick"/> (fractional server ticks, already offset by the caller's clock), or null if unknown.</summary>
    public (double X, double Y)? Sample(TKey key, double renderTick)
    {
        if (!_tracks.TryGetValue(key, out var track) || track.Samples.Count == 0) return null;
        var b = track.Samples;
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
