namespace Farm.Sim.Logistics;

/// <summary>Pre-placed, immovable world landmarks (ADR-006): created with the world, never built or moved by players.</summary>
public static class Landmarks
{
    public const string EntityKind = "landmark";
    public const string GroveShrineDef = "grove_shrine";
    /// <summary>The shrine sits a few tiles from the default spawn (128,128): the hub of town from day 1.</summary>
    public const int GroveShrineX = 124;
    public const int GroveShrineY = 128;

    public static bool IsLandmark(Entity e) => e.Kind == EntityKind;
    public static bool IsGroveShrine(Entity e) => e.Kind == EntityKind && e.Def == GroveShrineDef;
    public static Entity? FindGroveShrine(World world) => world.Entities.FirstOrDefault(IsGroveShrine);

    /// <summary>Places the Grove Shrine unless the world already has one (idempotent; also upgrades M1 saves). Returns the shrine.</summary>
    public static Entity EnsureGroveShrine(World world) =>
        FindGroveShrine(world) ?? world.Spawn(EntityKind, GroveShrineDef, GroveShrineX, GroveShrineY);

    /// <summary>Whether any landmark occupies a tile of the rectangle (landmarks are 1x1).</summary>
    public static bool Blocks(World world, int x, int y, int w, int h) =>
        world.Entities.Any(l => IsLandmark(l) && l.X >= x && l.X < x + w && l.Y >= y && l.Y < y + h);
}
