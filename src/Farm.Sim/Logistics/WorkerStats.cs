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
}
