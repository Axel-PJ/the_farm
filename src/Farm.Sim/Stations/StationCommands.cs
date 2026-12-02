namespace Farm.Sim.Stations;

/// <summary>
/// Queueable station intents for <see cref="TickLoop.Enqueue"/>. Each resolves the station by id and checks + consumes
/// from the player's <see cref="Inventory"/> inside <c>Apply</c>, so two commands queued in one tick can never spend
/// the same items. Range/ownership validation is the server's job (Step 5).
/// </summary>
public sealed record LoadInputCommand(StationInteraction Stations, EntityId Station, Inventory Source, string Item, int N, Action<StationResult>? OnResult = null) : ISimCommand
{
    public void Apply(World world) => OnResult?.Invoke(world.TryGetEntity(Station, out var e) ? Stations.LoadInput(e, Source, Item, N) : new(StationStatus.NotAStation));
}

/// <summary>Atomically moves the missing recipe inputs from the inventory into the station and starts the run.</summary>
public sealed record StartCraftCommand(StationInteraction Stations, EntityId Station, Inventory Source, string RecipeId, Action<StationResult>? OnResult = null) : ISimCommand
{
    public void Apply(World world) => OnResult?.Invoke(world.TryGetEntity(Station, out var e) ? Stations.StartFromInventory(e, Source, RecipeId) : new(StationStatus.NotAStation));
}

public sealed record CollectOutputCommand(StationInteraction Stations, EntityId Station, Inventory Dest, Action<StationResult>? OnResult = null) : ISimCommand
{
    public void Apply(World world) => OnResult?.Invoke(world.TryGetEntity(Station, out var e) ? Stations.CollectOutput(e, Dest) : new(StationStatus.NotAStation));
}

public sealed record RefuelCommand(StationInteraction Stations, EntityId Station, Inventory Source, Action<StationResult>? OnResult = null) : ISimCommand
{
    public void Apply(World world) => OnResult?.Invoke(world.TryGetEntity(Station, out var e) ? Stations.Refuel(e, Source) : new(StationStatus.NotAStation));
}
