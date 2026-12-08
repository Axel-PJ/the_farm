using Farm.Sim.WorldGen;

namespace Farm.Sim.Tests;

public class SeedHashTests
{
    [Fact]
    public void Mix_KnownValues_Match()
    {
        Assert.Equal(16294208416658607535UL, SeedHash.Mix(0));
        Assert.Equal(10451216379200822465UL, SeedHash.Mix(1));
    }

    [Fact]
    public void Hash_KnownValues_Match()
    {
        Assert.Equal(2558736989570252433UL, SeedHash.Hash(0, 0, 0));
        Assert.Equal(10646091845267208524UL, SeedHash.Hash(42, 1, 0));
        Assert.Equal(6266766552776962338UL, SeedHash.Hash(42, 1, 1));
    }

    [Fact]
    public void Range_KnownValues_Match()
    {
        Assert.Equal(4, SeedHash.Range(42, 1, 0, 0, 5));
        Assert.Equal(3, SeedHash.Range(42, 1, 1, 0, 5));
        Assert.Equal(87, SeedHash.Range(12345, 20, 0, 86, 92));
    }

    [Fact]
    public void Range_MaxExclusiveNotGreaterThanMin_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SeedHash.Range(1, 1, 1, 5, 5));
    }
}
