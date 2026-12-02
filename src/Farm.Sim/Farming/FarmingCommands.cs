namespace Farm.Sim.Farming;

/// <summary>Queueable farming intents for <see cref="TickLoop.Enqueue"/>. <c>OnResult</c> receives the outcome (e.g. to add yield to an inventory).</summary>
public sealed record TillCommand(FarmingSystem Farming, int X, int Y, Action<FarmResult>? OnResult = null) : ISimCommand
{
    public void Apply(World world) => OnResult?.Invoke(Farming.Till(world, X, Y));
}

public sealed record PlantCommand(FarmingSystem Farming, int X, int Y, string CropId, Action<FarmResult>? OnResult = null) : ISimCommand
{
    public void Apply(World world) => OnResult?.Invoke(Farming.Plant(world, X, Y, CropId));
}

public sealed record WaterCommand(FarmingSystem Farming, int X, int Y, Action<FarmResult>? OnResult = null) : ISimCommand
{
    public void Apply(World world) => OnResult?.Invoke(Farming.Water(world, X, Y));
}

public sealed record HarvestCommand(FarmingSystem Farming, int X, int Y, Action<FarmResult>? OnResult = null) : ISimCommand
{
    public void Apply(World world) => OnResult?.Invoke(Farming.Harvest(world, X, Y));
}

/// <summary>
/// Atomic compost application: takes 1 compost from <paramref name="Inventory"/> and fertilizes the tile, or does neither.
/// The tile is validated before the compost is removed, so a refused application never costs the player anything.
/// </summary>
public sealed record ApplyCompostCommand(FarmingSystem Farming, Stations.Inventory Inventory, int X, int Y, Action<FarmResult>? OnResult = null) : ISimCommand
{
    public void Apply(World world) => OnResult?.Invoke(Farming.ApplyCompost(world, Inventory, X, Y));
}
