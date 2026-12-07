namespace Farm.Sim.Content;

/// <summary>Stage-graph navigation and effect merging for M2 creature evolution (ADR-006 Step 5). Pure functions over content.</summary>
public static class SpeciesEvolution
{
    /// <summary>The stage entry and (for a branching stage) the branch that <paramref name="stageId"/> names; index -1 when unknown.</summary>
    public static (int Index, BranchDef? Branch) Locate(SpeciesDef sp, string stageId)
    {
        for (var i = 0; i < sp.Stages.Count; i++)
        {
            var st = sp.Stages[i];
            if (st.Id == stageId) return (i, null);
            var b = st.Branches.FirstOrDefault(b => b.Id == stageId);
            if (b is not null) return (i, b);
        }
        return (-1, null);
    }

    /// <summary>The evolution stage a creature in <paramref name="stageId"/> can grow into next, or null at the end of the line.</summary>
    public static StageDef? NextStage(SpeciesDef sp, string stageId)
    {
        var (i, _) = Locate(sp, stageId);
        // An unknown id (e.g. a legacy M1 stage) counts as the starting stage.
        var next = Math.Max(i, 0) + 1;
        return next < sp.Stages.Count && sp.Stages[next].IsEvolution ? sp.Stages[next] : null;
    }

    /// <summary>
    /// The branch the creature is currently growing toward: the environment with the most ticks wins; a tie goes to
    /// <c>outdoor</c>, then to the branch declared first. Null when the stage does not branch.
    /// </summary>
    public static BranchDef? LeadingBranch(StageDef stage, IReadOnlyDictionary<string, int> envTicks)
    {
        BranchDef? best = null;
        var bestTicks = -1;
        foreach (var b in stage.Branches)
        {
            var ticks = envTicks.GetValueOrDefault(b.When.Environment);
            var wins = ticks > bestTicks || (ticks == bestTicks && b.When.Environment == "outdoor");
            if (wins) { best = b; bestTicks = ticks; }
        }
        return best;
    }

    /// <summary>The species with every stage up to and including <paramref name="stageId"/> merged in (capabilities overwrite, stats override).</summary>
    public static SpeciesDef Effective(SpeciesDef sp, string stageId)
    {
        var (target, branch) = Locate(sp, stageId);
        if (target < 1) return sp;
        var fx = new SpeciesDef
        {
            Id = sp.Id, Name = sp.Name, Kind = sp.Kind, Schedule = sp.Schedule, Upkeep = sp.Upkeep, Stages = sp.Stages, Keepsake = sp.Keepsake,
            Capabilities = new Dictionary<string, double>(sp.Capabilities),
            Environments = [.. sp.Environments],
            Stats = new StatsDef { WorkSpeed = sp.Stats.WorkSpeed, MoveSpeed = sp.Stats.MoveSpeed, Carry = sp.Stats.Carry },
        };
        for (var i = 1; i <= target; i++)
        {
            var st = sp.Stages[i];
            if (!st.IsEvolution) continue;
            if (st.Branches.Count > 0) { if (i == target && branch is not null) Merge(fx, branch); }
            else Merge(fx, st);
        }
        return fx;
    }

    private static void Merge(SpeciesDef fx, StageEffectsDef e)
    {
        foreach (var (k, v) in e.AddCapabilities) fx.Capabilities[k] = v;
        foreach (var env in e.AddEnvironments) if (!fx.Environments.Contains(env)) fx.Environments.Add(env);
        foreach (var (k, v) in e.StatMods)
            switch (k)
            {
                case "work_speed": fx.Stats.WorkSpeed = v; break;
                case "move_speed": fx.Stats.MoveSpeed = v; break;
                case "carry": fx.Stats.Carry = (int)v; break;
            }
    }
}
