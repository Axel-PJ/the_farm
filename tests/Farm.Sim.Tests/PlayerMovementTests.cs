using Farm.Sim;

namespace Farm.Sim.Tests;

public class PlayerMovementTests
{
    private static bool Passable(int tx, int ty) => (tx, ty) != (130, 128);

    [Fact]
    public void Step_StopsAtBlockedTileAtWestEdge()
    {
        Assert.Equal((2079, 2056), PlayerMovement.Step(2078, 2056, 4, 0, Passable));
    }

    [Fact]
    public void Step_StopsAtBlockedTileAtWestWall()
    {
        Assert.Equal((2080, 2056), PlayerMovement.Step(2082, 2056, -4, 0, (tx, ty) => (tx, ty) != (129, 128)));
    }

    [Fact]
    public void Step_SlidesAlongWall()
    {
        Assert.Equal((2079, 2059), PlayerMovement.Step(2078, 2056, 3, 3, Passable));
    }

    [Fact]
    public void Step_StopsOnYAxisUsingUpdatedX()
    {
        Assert.Equal((2082, 2079), PlayerMovement.Step(2078, 2078, 4, 4, (tx, ty) => (tx, ty) != (130, 130)));
    }

    [Fact]
    public void Step_AllowsExitFromBlockedTile()
    {
        Assert.Equal((2083, 2056), PlayerMovement.Step(2082, 2056, 1, 0, Passable));
    }

    [Fact]
    public void Step_ClampsAtWorldEdge()
    {
        Assert.Equal((0, 0), PlayerMovement.Step(1, 1, -4, -4, Passable));
    }

    [Fact]
    public void Step_MovesFreelyWhenPassable()
    {
        Assert.Equal((104, 96), PlayerMovement.Step(100, 100, 4, -4, (_, _) => true));
    }
}
