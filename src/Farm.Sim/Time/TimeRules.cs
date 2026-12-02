namespace Farm.Sim.Time;

/// <summary>ADR-002 <c>offline_sim_mode</c>.</summary>
public enum OfflineSimMode
{
    /// <summary>Freeze everything while nobody is connected.</summary>
    Paused,
    /// <summary>Calendar/merchant frozen; stations and workers run until no bill is runnable or the hours cap is hit (default).</summary>
    BillsAndProjects,
    /// <summary>Everything (calendar included) runs at <see cref="TimeRules.OfflineSpeedMult"/>.</summary>
    SlowContinuous,
}

/// <summary>Server time rules (ADR-002 <c>server.toml</c>): co-op sleep and the offline sim.</summary>
public sealed record TimeRules
{
    /// <summary>Percent (0-100) of online players that must be sleeping to skip the night.</summary>
    public int SleepPercentage { get; init; } = 50;
    public OfflineSimMode OfflineMode { get; init; } = OfflineSimMode.BillsAndProjects;
    /// <summary>Offline sim speed relative to real time (0.25 = 5 ticks per second at 20 Hz).</summary>
    public double OfflineSpeedMult { get; init; } = 0.25;
    /// <summary>In-game hours a <c>bills_and_projects</c> offline run may simulate before idling.</summary>
    public double OfflineMaxHours { get; init; } = 8;
    /// <summary>Ticks per coarse step (a divisor of 1,000 keeps hour boundaries on step edges; 20 = the lure recheck grid).</summary>
    public int CoarseStepTicks { get; init; } = 20;
    /// <summary>Hard cap of ticks replayed per frame/slice by fast-forward and offline sim, so they never stall the server (PM: 10k ticks ≈ 1-2 s).</summary>
    public int MaxTicksPerSlice { get; init; } = 400;

    public static bool TryParseMode(string? s, out OfflineSimMode mode)
    {
        switch (s)
        {
            case "paused": mode = OfflineSimMode.Paused; return true;
            case "bills_and_projects": mode = OfflineSimMode.BillsAndProjects; return true;
            case "slow_continuous": mode = OfflineSimMode.SlowContinuous; return true;
            default: mode = default; return false;
        }
    }

    /// <summary>Whether <paramref name="sleeping"/> of <paramref name="online"/> players meet <see cref="SleepPercentage"/>.</summary>
    public bool SleepQuorum(int sleeping, int online) => online > 0 && sleeping > 0 && sleeping * 100L >= (long)SleepPercentage * online;
}
