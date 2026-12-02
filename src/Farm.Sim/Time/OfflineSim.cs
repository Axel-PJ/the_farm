using Farm.Sim.Logistics;

namespace Farm.Sim.Time;

/// <summary>
/// Offline sim (0 players connected, ADR-002/004): the same systems as live play, advanced at <c>offline_speed_mult</c> in
/// bounded coarse slices. <c>bills_and_projects</c> freezes the calendar (time of day still advances, so night shifts and
/// lures keep working) and idles once nothing is runnable or <c>offline_max_hours</c> is reached; <c>slow_continuous</c>
/// advances every clock; <c>paused</c> does nothing. Call <see cref="Reset"/> when the last player leaves.
/// </summary>
public sealed class OfflineSim(TickLoop loop, LogisticsEngine? engine, TimeRules rules)
{
    private readonly FastForward _ff = new(loop, rules.CoarseStepTicks);
    private double _budget;

    /// <summary>Ticks simulated since the last <see cref="Reset"/>.</summary>
    public long SimulatedTicks { get; private set; }
    /// <summary>True once a bills-and-projects run ran out of work (stays idle until <see cref="Reset"/>).</summary>
    public bool Idle { get; private set; }

    public void Reset()
    {
        _budget = 0;
        SimulatedTicks = 0;
        Idle = false;
        _ff.Cancel();
    }

    /// <summary>Accrues wall time and simulates whatever whole ticks it buys, capped per call. Returns ticks simulated.</summary>
    public long Pump(TimeSpan elapsed)
    {
        if (rules.OfflineMode == OfflineSimMode.Paused || Idle) return 0;
        _budget += elapsed.TotalSeconds * loop.TickRateHz * rules.OfflineSpeedMult;
        var ticks = Math.Min((long)_budget, rules.MaxTicksPerSlice);
        if (ticks < 1) return 0;

        var bills = rules.OfflineMode == OfflineSimMode.BillsAndProjects;
        if (bills)
        {
            var left = (long)(rules.OfflineMaxHours * WorldClock.TicksPerHour) - SimulatedTicks;
            ticks = Math.Min(ticks, left);
            if (ticks < 1 || !HasWork()) { GoIdle(); return 0; }
        }
        _budget -= ticks;
        _ff.Start(ticks, bills ? TimeFlags.TimeOfDay : TimeFlags.All, bills ? HasWork : null);
        var ran = _ff.Run(ticks);
        SimulatedTicks += ran;
        if (bills && (_ff.StoppedEarly || SimulatedTicks >= rules.OfflineMaxHours * WorldClock.TicksPerHour)) GoIdle();
        return ran;
    }

    private void GoIdle()
    {
        Idle = true;
        _budget = 0;
        engine?.ReportBlockedBills(loop.World);
    }

    private bool HasWork() => engine?.HasRunnableWork(loop.World) ?? false;
}
