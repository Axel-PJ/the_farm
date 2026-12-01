using Farm.Sim;

namespace Farm.Sim.Tests;

public class SimClockTests
{
    [Fact]
    public void Advance_IncrementsTick()
    {
        var clock = new SimClock();
        clock.Advance();
        clock.Advance();
        Assert.Equal(2, clock.Tick);
        Assert.Equal(SimClock.DefaultTickRateHz, clock.TickRateHz);
    }
}
