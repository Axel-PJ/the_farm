using Farm.Sim.Content;

namespace Farm.Sim.Logistics;

/// <summary>The stats a worker has right now. Never stored: always recomputed from (species, stage, parts).</summary>
public readonly record struct WorkerStats(double WorkSpeed, double MoveSpeed, int Carry, double Tank, double BurnPerHour);

/// <summary>Pure, deterministic worker stat calculation (M2 Step 6, golem parts).</summary>
public static class WorkerStatsCalc
{
    /// <summary>
    /// The species' stats at <paramref name="stageId"/>, with the fitted <paramref name="parts"/> applied as absolute
    /// overrides, then the keepsake bonus (M2.5) when <paramref name="keepsakeItem"/> satisfies the species' keepsake.
    /// Order: base, stage, parts, keepsake. Only constructs (<c>Kind == "construct"</c>) honour parts; empty or unknown part
    /// ids are ignored. Does not mutate any argument.
    /// </summary>
    public static WorkerStats Compute(ContentDatabase db, string speciesId, string stageId, IReadOnlyList<string>? parts, string? keepsakeItem = null)
    {
        var sp = db.EffectiveSpecies(speciesId, stageId);
        var r = new WorkerStats(
            sp.Stats.WorkSpeed,
            sp.Stats.MoveSpeed,
            sp.Stats.Carry,
            sp.Upkeep.Power?.Tank ?? 0,
            sp.Upkeep.Power?.BurnPerHour ?? 0);

        if (sp.Kind == "construct" && parts is not null) r = ApplyParts(db, r, parts);
        if (sp.Keepsake is { } keepsake && Keepsakes.Matches(db, sp, keepsakeItem)) r = ApplyKeepsake(r, keepsake);
        return r;
    }

    private static WorkerStats ApplyParts(ContentDatabase db, WorkerStats r, IReadOnlyList<string> parts)
    {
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

    /// <summary>The keepsake multiplies its stat (unlike parts and stages, which override). Carry rounds down.</summary>
    private static WorkerStats ApplyKeepsake(WorkerStats r, KeepsakeDef keepsake)
    {
        foreach (var (stat, mult) in keepsake.StatMods)
        {
            r = stat switch
            {
                "work_speed" => r with { WorkSpeed = r.WorkSpeed * mult },
                "move_speed" => r with { MoveSpeed = r.MoveSpeed * mult },
                "carry" => r with { Carry = Keepsakes.RoundedCarry(r.Carry, mult) },
                _ => r,
            };
        }
        return r;
    }

    /// <summary>
    /// The species a worker behaves as right now: the stage-effective species with its fitted parts and active keepsake
    /// folded in. Returns the shared cached <see cref="SpeciesDef"/> unchanged when neither changes anything; otherwise a
    /// fresh copy (never cached, since parts and keepsakes change at runtime).
    /// </summary>
    public static SpeciesDef EffectiveSpecies(ContentDatabase db, WorkerState s)
    {
        var sp = db.EffectiveSpecies(s.Species, s.StageId);
        var fitted = sp.Kind == "construct" && HasPart(s.Parts);
        var kept = sp.Keepsake is not null && Keepsakes.Matches(db, sp, s.KeepsakeItem);
        if (!fitted && !kept) return sp;

        var st = Compute(db, s.Species, s.StageId, s.Parts, s.KeepsakeItem);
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
            Keepsake = sp.Keepsake,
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
