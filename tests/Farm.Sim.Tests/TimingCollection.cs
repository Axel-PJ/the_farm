namespace Farm.Sim.Tests;

/// <summary>
/// Tests qui mesurent des durées de tick. Exécutés seuls, après les tests parallèles : sinon le p99
/// mesure la contention CPU de la suite et non le coût de la simulation.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class TimingCollection
{
    public const string Name = "Timing";
}
