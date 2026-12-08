using Farm.Sim.Content;

namespace Farm.Sim.WorldGen;

/// <summary>
/// Builds a brand-new game on Île 1 (ADR-008 §2), for solo, host and dedicated alike. Loaded saves never come through here:
/// their terrain and entities are whatever was persisted. A bare <c>new World()</c> remains an empty meadow.
/// </summary>
public static class WorldFactory
{
    /// <summary>A new world that is a pure function of (<paramref name="db"/>, <paramref name="seed"/>). The caller draws the seed.</summary>
    public static World CreateNew(ContentDatabase db, ulong seed)
    {
        var world = new World(db.Config.DaysPerSeason) { Seed = seed };
        IslandGenerator.Generate(world, seed);
        Construction.WorldSeeder.Seed(world, db); // run-down Farmhouse + Landmark ruins
        ResourceNodeSeeder.Seed(world, db);       // starter ring; must precede the populator (it skips a world that has nodes)
        IslandPopulator.Populate(world, db, seed);
        return world;
    }
}
