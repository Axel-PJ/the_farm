using Farm.Sim;

namespace Farm.Sim.Tests;

public class TickLoopTests
{
    private sealed class Recorder(SimPhase phase, string name, List<string> log) : ISimSystem
    {
        public SimPhase Phase => phase;
        public void Update(World world, in TickContext ctx) => log.Add($"{name}@{world.Clock.TickCount}");
    }

    private sealed class SetGold(long gold) : ISimCommand
    {
        public void Apply(World world) => world.Treasury = gold;
    }

    [Fact]
    public void Systems_RunInAdr004PhaseOrder_RegardlessOfRegistrationOrder()
    {
        var log = new List<string>();
        var loop = new TickLoop(new World());
        foreach (var p in Enum.GetValues<SimPhase>().Reverse()) loop.AddSystem(new Recorder(p, p.ToString(), log));
        loop.Step();
        var phases = loop.OrderedSystems.Select(s => s.Phase).ToArray();
        Assert.Equal(phases.OrderBy(p => p), phases);
        Assert.Equal(
            ["Crops", "NeedsUpkeep", "JobAssign", "WorkerMoveWork", "Stations", "Events", "BuildSnapshot"],
            log.Select(l => l.Split('@')[0]).Where(n => n is not ("ApplyCommands" or "Time")).ToArray());
    }

    [Fact]
    public void SamePhase_RunsInRegistrationOrder()
    {
        var log = new List<string>();
        var loop = new TickLoop(new World());
        loop.AddSystem(new Recorder(SimPhase.Stations, "a", log));
        loop.AddSystem(new Recorder(SimPhase.Stations, "b", log));
        loop.Step();
        Assert.Equal(["a@1", "b@1"], log);
    }

    [Fact]
    public void Phase_ListMatchesAdr004()
    {
        Assert.Equal(
            ["ApplyCommands", "Time", "Crops", "NeedsUpkeep", "JobAssign", "WorkerMoveWork", "Stations", "Events", "BuildSnapshot"],
            Enum.GetNames<SimPhase>());
    }

    [Fact]
    public void Commands_ApplyBeforeTimeAdvances_AndOnlyOnce()
    {
        var log = new List<string>();
        var world = new World();
        var loop = new TickLoop(world);
        loop.AddSystem(new Recorder(SimPhase.Crops, "crops", log));
        loop.Enqueue(new SetGold(42));
        Assert.Equal(1, loop.PendingCommands);
        loop.Step();
        Assert.Equal(42, world.Treasury);
        Assert.Equal(0, loop.PendingCommands);
        Assert.Equal(["crops@1"], log);
    }

    [Fact]
    public void Step_AdvancesClock_OneTickAtATime()
    {
        var world = new World();
        var loop = new TickLoop(world);
        for (var i = 0; i < 20; i++) loop.Step();
        Assert.Equal(20, world.Clock.TickCount);
    }

    [Fact]
    public void CoarseStep_RunsSystemsOnce_WithStepCount_AndFlags()
    {
        var world = new World();
        var loop = new TickLoop(world);
        TickContext? seen = null;
        var calls = 0;
        loop.AddSystem(new CtxCapture(c => { seen = c; calls++; }));
        loop.Step(1_000, TimeFlags.TimeOfDay);
        Assert.Equal(1, calls);
        Assert.Equal(new TickContext(1_000, TimeFlags.TimeOfDay), seen);
        Assert.Equal(1_000, world.Clock.TickCount);
    }

    [Fact]
    public void CoarseOfflineStep_FreezesCalendar_ButTimeOfDayAdvances()
    {
        var world = new World();
        var loop = new TickLoop(world);
        loop.Step(WorldClock.TicksPerDay * 2, TimeFlags.TimeOfDay);
        Assert.Equal(1, world.Clock.Day);
        Assert.Equal(WorldClock.DayBandStartTick, world.Clock.TickOfDay);
    }

    [Fact]
    public void Pump_RunsWholeTicks_CapsCatchUp()
    {
        var world = new World();
        var loop = new TickLoop(world);
        Assert.Equal(0, loop.Pump(TimeSpan.FromMilliseconds(49)));
        Assert.Equal(1, loop.Pump(TimeSpan.FromMilliseconds(2)));   // 51 ms total -> 1 tick
        Assert.Equal(5, loop.Pump(TimeSpan.FromSeconds(10), maxTicks: 5)); // capped, backlog dropped
        Assert.Equal(0, loop.Pump(TimeSpan.Zero));
        Assert.Equal(6, world.Clock.TickCount);
    }

    [Fact]
    public void Step_RejectsNonPositiveSteps() => Assert.Throws<ArgumentOutOfRangeException>(() => new TickLoop(new World()).Step(0));

    private sealed class CtxCapture(Action<TickContext> a) : ISimSystem
    {
        public SimPhase Phase => SimPhase.Events;
        public void Update(World world, in TickContext ctx) => a(ctx);
    }
}
