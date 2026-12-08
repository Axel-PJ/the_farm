namespace Farm.Sim;

/// <summary>ADR-004 tick order: ApplyCommands → Time → Crops → Needs/Upkeep → JobAssign → WorkerMove/Work → Stations → Events → BuildSnapshot.</summary>
public enum SimPhase
{
    ApplyCommands,
    Time,
    Crops,
    NeedsUpkeep,
    JobAssign,
    WorkerMoveWork,
    Stations,
    Events,
    BuildSnapshot,
}

/// <summary>Per-step context. <see cref="Steps"/> is 1 for a normal tick; larger for coarse steps (fast-forward / offline). <see cref="IsLive"/> is false during offline sim and fast-forward.</summary>
public readonly record struct TickContext(int Steps, TimeFlags Flags, bool IsLive = true);

/// <summary>A sim system: plain class over the <see cref="World"/>, run once per step in its phase.</summary>
public interface ISimSystem
{
    SimPhase Phase { get; }
    void Update(World world, in TickContext ctx);
}

/// <summary>A queued player/server intent, applied in the ApplyCommands phase (the only way outside code mutates the world).</summary>
public interface ISimCommand
{
    void Apply(World world);
}

/// <summary>Fixed-rate (20 Hz) tick driver with phase-ordered systems and TimeFlags-aware coarse stepping.</summary>
public sealed class TickLoop
{
    private readonly List<(SimPhase Phase, int Order, ISimSystem System)> _systems = [];
    private readonly Queue<ISimCommand> _commands = new();
    private double _accumulatorSeconds;
    private int _registrations;

    public TickLoop(World world, int tickRateHz = SimClock.DefaultTickRateHz)
    {
        World = world;
        TickRateHz = tickRateHz > 0 ? tickRateHz : throw new ArgumentOutOfRangeException(nameof(tickRateHz));
        _systems.Add((SimPhase.ApplyCommands, _registrations++, new CommandSystem(_commands)));
        _systems.Add((SimPhase.Time, _registrations++, new TimeSystem()));
    }

    public World World { get; }
    public int TickRateHz { get; }
    public int PendingCommands => _commands.Count;

    /// <summary>Systems in execution order (phase, then registration order).</summary>
    public IEnumerable<ISimSystem> OrderedSystems => _systems.OrderBy(s => s.Phase).ThenBy(s => s.Order).Select(s => s.System);

    public void AddSystem(ISimSystem system)
    {
        ArgumentNullException.ThrowIfNull(system);
        // Systems sharing a phase run in registration order, after the built-ins.
        _systems.Add((system.Phase, _registrations++, system));
    }

    public void Enqueue(ISimCommand command) => _commands.Enqueue(command ?? throw new ArgumentNullException(nameof(command)));

    /// <summary>Runs one step of <paramref name="steps"/> ticks (1 = normal tick, &gt;1 = coarse step).</summary>
    public void Step(int steps = 1, TimeFlags flags = TimeFlags.All, bool isLive = true)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(steps, 1);
        var ctx = new TickContext(steps, flags, isLive);
        foreach (var (_, _, system) in _systems.OrderBy(s => s.Phase).ThenBy(s => s.Order))
            system.Update(World, ctx);
    }

    /// <summary>Real-time driver: accumulates wall time and runs whole 50 ms ticks, capped to avoid spiral of death. Returns ticks run.</summary>
    public int Pump(TimeSpan elapsed, int maxTicks = 5)
    {
        _accumulatorSeconds += elapsed.TotalSeconds;
        var interval = 1.0 / TickRateHz;
        var run = 0;
        while (_accumulatorSeconds >= interval && run < maxTicks)
        {
            Step();
            _accumulatorSeconds -= interval;
            run++;
        }
        if (_accumulatorSeconds >= interval) _accumulatorSeconds = 0; // drop backlog beyond the cap
        return run;
    }

    private sealed class CommandSystem(Queue<ISimCommand> queue) : ISimSystem
    {
        public SimPhase Phase => SimPhase.ApplyCommands;
        public void Update(World world, in TickContext ctx)
        {
            // Snapshot count: commands enqueued while applying run next tick.
            for (var n = queue.Count; n > 0; n--) queue.Dequeue().Apply(world);
        }
    }

    private sealed class TimeSystem : ISimSystem
    {
        public SimPhase Phase => SimPhase.Time;
        public void Update(World world, in TickContext ctx) => world.Clock.Advance(ctx.Steps, ctx.Flags);
    }
}
