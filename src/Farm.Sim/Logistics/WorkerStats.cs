using Farm.Sim.Content;

namespace Farm.Sim.Logistics;

/// <summary>The stats a worker has right now. Never stored: always recomputed from (species, stage, parts).</summary>
public readonly record struct WorkerStats(double WorkSpeed, double MoveSpeed, int Carry, double Tank, double BurnPerHour);

/// <summary>Pure, deterministic worker stat calculation (M2 Step 6, golem parts).</summary>
public static class WorkerStatsCalc
{
    /// <summary>
    /// The species' stats at <paramref name="stageId"/>, with the fitted <paramref name="parts"/> applied as absolute
    /// overrides. Only constructs (<c>Kind == "construct"</c>) honour parts; empty or unknown part ids are ignored.
    /// Does not mutate any argument.
    /// </summary>
    public static WorkerStats Compute(ContentDatabase db, string speciesId, string stageId, IReadOnlyList<string>? parts)
    {
        var sp = db.EffectiveSpecies(speciesId, stageId);
        var r = new WorkerStats(
            sp.Stats.WorkSpeed,
            sp.Stats.MoveSpeed,
            sp.Stats.Carry,
            sp.Upkeep.Power?.Tank ?? 0,
            sp.Upkeep.Power?.BurnPerHour ?? 0);

        if (sp.Kind != "construct" || parts is null) return r;

        var slots = Math.Min(parts.Count, PartSlots.Count);
        for (var i = 0; i < slots; i++)
        {
            var id = parts[i];
            if (string.IsNullOrEmpty(id) || !db.Parts.TryGetValue(id, out var part)) continue;
            foreach (var (key, value) in part.StatMods)
            {
                r = key switch
                {
                    "work_speed" => r with { WorkSpeed = value },
                    "move_speed" => r with { MoveSpeed = value },
                    "carry" => r with { Carry = (int)value },
                    "tank" => r with { Tank = value },
                    "burn_per_hour" => r with { BurnPerHour = value },
                    _ => r,
                };
            }
        }
        return r;
    }

    /// <summary>
    /// The species a worker behaves as right now: the stage-effective species with its fitted parts folded in.
    /// Returns the shared cached <see cref="SpeciesDef"/> unchanged when no part changes anything; otherwise a fresh copy
    /// (never cached, since parts change at runtime).
    /// </summary>
    public static SpeciesDef EffectiveSpecies(ContentDatabase db, WorkerState s)
    {
        var sp = db.EffectiveSpecies(s.Species, s.StageId);
        if (sp.Kind != "construct" || !HasPart(s.Parts)) return sp;

        var st = Compute(db, s.Species, s.StageId, s.Parts);
        var pw = sp.Upkeep.Power;
        return new SpeciesDef
        {
            Id = sp.Id,
            Name = sp.Name,
            Kind = sp.Kind,
            Capabilities = sp.Capabilities,
            Schedule = sp.Schedule,
            Environments = sp.Environments,
            Stages = sp.Stages,
            Stats = new StatsDef { WorkSpeed = st.WorkSpeed, MoveSpeed = st.MoveSpeed, Carry = st.Carry },
            Upkeep = new UpkeepDef
            {
                Food = sp.Upkeep.Food,
                Habitat = sp.Upkeep.Habitat,
                Power = pw is null ? null : new PowerDef { Kind = pw.Kind, Item = pw.Item, Tank = st.Tank, BurnPerHour = st.BurnPerHour },
            },
        };
    }

    private static bool HasPart(string[]? parts)
    {
        if (parts is null) return false;
        foreach (var p in parts) if (!string.IsNullOrEmpty(p)) return true;
        return false;
    }
}
