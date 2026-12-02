using Farm.Sim.Content;
using Farm.Sim.Stations;

namespace Farm.Sim.Logistics;

/// <summary>
/// M2 Step 5 (ADR-006): season counters and the eligibility pass. Runs in the Events phase of every step. Counters only move
/// when the step advances the calendar (<see cref="TimeFlags.Calendar"/>), so they stay frozen during the offline sim. On a
/// season turn it ages creatures, evaluates eligibility for the next stage plus the leading Stage-3 branch, and resets the
/// season counters. Becoming eligible is automatic; evolving is the player's <see cref="EvolveCommand"/>.
/// </summary>
public sealed class EvolutionSystem(ContentDatabase db) : ISimSystem
{
    public SimPhase Phase => SimPhase.Events;

    public void Update(World world, in TickContext ctx)
    {
        if (!ctx.Flags.HasFlag(TimeFlags.Calendar)) return;
        var clock = world.Clock;
        var turned = clock.LastSeasonChange is not null;
        foreach (var e in Workers.All(world))
        {
            if (!db.Species.TryGetValue(e.Def!, out var sp) || !sp.Stages.Any(st => st.IsEvolution)) continue;
            var s = Workers.GetState(e);
            if (s.EvoLastDay == 0) s.EvoLastDay = clock.Day;

            var days = clock.Day - s.EvoLastDay;
            if (days > 0)
            {
                s.EvoLastDay = clock.Day;
                s.DaysTrackedThisSeason += days;
                if (s.Need.Food >= db.Config.EatThreshold && !s.Napping) s.DaysFedThisSeason += days;
                if (s.Need.HabitatOk) s.DaysHousedThisSeason += days;
            }
            if (turned) EvaluateSeason(world, e, sp, s);

            var env = world.GetTile(e.X, e.Y).Indoor ? "indoor" : "outdoor";
            s.EnvTicksThisSeason[env] = s.EnvTicksThisSeason.GetValueOrDefault(env) + ctx.Steps;
            Workers.SetState(e, s);
        }
    }

    private void EvaluateSeason(World world, Entity e, SpeciesDef sp, WorkerState s)
    {
        // Only a season lived in full counts toward age (a creature bought mid-season starts counting at the next turn).
        if (s.DaysTrackedThisSeason >= world.Clock.DaysPerSeason) s.AgeSeasons++;

        var next = SpeciesEvolution.NextStage(sp, s.StageId);
        if (next is not null)
        {
            var wasEligible = s.EligibleStage == next.Id;
            var previous = s.LeadingBranch;
            if (next.Branches.Count > 0) s.LeadingBranch = SpeciesEvolution.LeadingBranch(next, s.EnvTicksThisSeason)!.Id;
            if (wasEligible && s.LeadingBranch != previous && s.LeadingBranch != "")
                Log(world, e, s, LedgerKinds.EvolutionReady, $"{s.Name} is growing toward {s.LeadingBranch}.", s.LeadingBranch);
            if (!wasEligible && Meets(s, next))
            {
                s.EligibleStage = next.Id;
                var to = next.Branches.Count > 0 ? s.LeadingBranch : next.Id;
                Log(world, e, s, LedgerKinds.EvolutionReady, $"{s.Name} is ready to evolve into {to}.", to);
            }
        }
        s.DaysTrackedThisSeason = 0;
        s.DaysFedThisSeason = 0;
        s.DaysHousedThisSeason = 0;
        s.EnvTicksThisSeason = [];
    }

    private static bool Meets(WorkerState s, StageDef next)
    {
        if (s.AgeSeasons < next.MinAgeSeasons || s.DaysTrackedThisSeason <= 0) return false;
        var fed = (double)s.DaysFedThisSeason / s.DaysTrackedThisSeason;
        var housed = (double)s.DaysHousedThisSeason / s.DaysTrackedThisSeason;
        return fed >= next.FedRatio && housed >= next.HabitatRatio;
    }

    private static void Log(World world, Entity e, WorkerState s, string kind, string message, string subject) =>
        world.Ledger.Add(new LedgerEntry(world.Clock.TickCount, kind, message, subject, e.Id.Value));
}

public enum EvolveStatus
{
    Ok,
    NotAWorker,
    NotAShrine,
    NoPlayer,
    OutOfRange,
    NotEligible,
    MissingTreat,
}

public readonly record struct EvolveResult(EvolveStatus Status, string? NewStage = null)
{
    public bool Ok => Status == EvolveStatus.Ok;
}

/// <summary>
/// The Grove Shrine ritual (M2-creature-evolution §2): the player and the creature must both stand within
/// <see cref="Range"/> tiles of the shrine. Every check runs before anything is consumed, and the command applies inside
/// the single-threaded ApplyCommands phase, so the treat is spent exactly once and only on success (same pattern as #20).
/// </summary>
public sealed record EvolveCommand(ContentDatabase Db, EntityId Player, EntityId Worker, EntityId Shrine, Inventory Source,
    string? PlayerName = null, Action<EvolveResult>? OnResult = null) : ISimCommand
{
    public const int Range = 3;

    public void Apply(World world) => OnResult?.Invoke(Run(world));

    private EvolveResult Run(World world)
    {
        if (!world.TryGetEntity(Shrine, out var shrine) || !Landmarks.IsGroveShrine(shrine)) return new(EvolveStatus.NotAShrine);
        if (!world.TryGetEntity(Worker, out var w) || !Workers.IsWorker(w) || !Db.Species.TryGetValue(w.Def!, out var sp)) return new(EvolveStatus.NotAWorker);
        if (!world.TryGetEntity(Player, out var player)) return new(EvolveStatus.NoPlayer);
        if (!Near(player, shrine) || !Near(w, shrine)) return new(EvolveStatus.OutOfRange);

        var s = Workers.GetState(w);
        var next = SpeciesEvolution.NextStage(sp, s.StageId);
        if (next is null || s.EligibleStage != next.Id) return new(EvolveStatus.NotEligible);
        if (Source.Count(next.TreatItem!) < 1) return new(EvolveStatus.MissingTreat);

        var branch = next.Branches.Count == 0 ? null
            : next.Branches.FirstOrDefault(b => b.Id == s.LeadingBranch) ?? SpeciesEvolution.LeadingBranch(next, s.EnvTicksThisSeason);
        Source.Remove(next.TreatItem!, 1);
        s.StageId = branch?.Id ?? next.Id;
        s.EligibleStage = "";
        s.LeadingBranch = "";
        Workers.SetState(w, s);
        var by = PlayerName ?? $"player {Player}";
        world.Ledger.Add(new LedgerEntry(world.Clock.TickCount, LedgerKinds.Evolved, $"{s.Name} evolved into {s.StageId} (by {by}).", s.StageId, w.Id.Value));
        return new(EvolveStatus.Ok, s.StageId);
    }

    private static bool Near(Entity a, Entity b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)) <= Range;
}
