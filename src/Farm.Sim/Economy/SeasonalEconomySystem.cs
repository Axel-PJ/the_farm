using Farm.Sim.Content;
using Farm.Sim.Farming;

namespace Farm.Sim.Economy;

/// <summary>
/// M2 Step 7 (#40): reacts to a season turn. Resets the new season's contract pool and writes ONE structured
/// <see cref="LedgerKinds.SeasonTurned"/> entry whose Message is the pre-rendered Morning Ledger card. Runs in the Events
/// phase after <c>EvolutionSystem</c>, so the step's evolution_ready entries already exist. Offline (time-of-day-only) steps
/// never turn the calendar, so they never produce a card.
/// </summary>
public sealed class SeasonalEconomySystem(ContentDatabase db) : ISimSystem
{
    public SimPhase Phase => SimPhase.Events;

    public void Update(World world, in TickContext ctx)
    {
        if (!ctx.Flags.HasFlag(TimeFlags.Calendar) || world.Clock.LastSeasonChange is not { } ch) return;

        ContractPools.ResetForSeason(world, db, ch.To);

        var tick = world.Clock.TickCount;
        var withered = world.Ledger.Count(l => l.Tick == tick && l.Kind == LedgerKinds.Withered);
        var evolutionReady = world.Ledger.Where(l => l.Tick == tick && l.Kind == LedgerKinds.EvolutionReady).ToList();
        var newlyInSeason = db.Crops.Values
            .Where(c => FarmingSystem.InSeason(c, ch.To) && !FarmingSystem.InSeason(c, ch.From))
            .Select(c => c.Id)
            .Order(StringComparer.Ordinal)
            .ToList();

        var lines = new List<string>
        {
            $"Season Turned: {ch.From} -> {ch.To} (Year {ch.Year})",
            $"Withered: {withered}",
            newlyInSeason.Count == 0 ? "In season: none" : $"In season: {string.Join(", ", newlyInSeason)}",
            $"Ready to evolve: {evolutionReady.Count}",
        };
        lines.AddRange(evolutionReady.Select(e => $"  {e.Message}"));

        world.Ledger.Add(new LedgerEntry(tick, LedgerKinds.SeasonTurned, string.Join("\n", lines), ch.To.ToString().ToLowerInvariant(), ch.Year));
    }
}
