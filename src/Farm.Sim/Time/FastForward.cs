namespace Farm.Sim.Time;

/// <summary>
/// Runs the normal sim systems at coarse steps (ADR-004) in bounded slices. Used by both the co-op sleep skip and the offline
/// sim: same systems, only the <see cref="TimeFlags"/> differ. Steps are aligned to the coarse grid of <c>TickCount</c> so
/// hour boundaries and periodic checks land exactly where real-time ticking puts them.
/// </summary>
public sealed class FastForward(TickLoop loop, int coarseStepTicks = 20)
{
    /// <summary>How often (ticks, multiple of the coarse step) the <c>keepGoing</c> predicate is consulted.</summary>
    public const int CheckEveryTicks = 100;

    private Func<bool>? _keepGoing;

    public bool Active => Remaining > 0;
    public long Remaining { get; private set; }
    public TimeFlags Flags { get; private set; } = TimeFlags.All;
    /// <summary>Set when the run ended early because <c>keepGoing</c> returned false.</summary>
    public bool StoppedEarly { get; private set; }

    public void Start(long ticks, TimeFlags flags, Func<bool>? keepGoing = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(ticks);
        Remaining = ticks;
        Flags = flags;
        _keepGoing = keepGoing;
        StoppedEarly = false;
    }

    public void Cancel() => Remaining = 0;

    /// <summary>Advances up to <paramref name="maxTicks"/> ticks of the current run; returns ticks actually simulated.</summary>
    public long Run(long maxTicks)
    {
        long done = 0;
        while (Remaining > 0 && done < maxTicks)
        {
            var tc = loop.World.Clock.TickCount;
            var toGrid = coarseStepTicks - (int)(tc % coarseStepTicks);
            var n = (int)Math.Min(Math.Min(Math.Min(coarseStepTicks, toGrid), Remaining), maxTicks - done);
            loop.Step(n, Flags, isLive: false);
            Remaining -= n;
            done += n;
            if (_keepGoing is not null && Remaining > 0 && loop.World.Clock.TickCount % CheckEveryTicks == 0 && !_keepGoing())
            {
                Remaining = 0;
                StoppedEarly = true;
            }
        }
        return done;
    }

    /// <summary>Runs a whole fast-forward synchronously (tests/tools). Servers must use bounded <see cref="Run"/> slices instead.</summary>
    public long RunToEnd() => Run(long.MaxValue);
}
