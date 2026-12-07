using Farm.Sim.Logistics;

namespace Farm.Sim.Content;

internal static partial class ContentValidator
{
    /// <summary>Stats a keepsake may multiply (exactly one per keepsake).</summary>
    private static readonly HashSet<string> KeepsakeStats = ["work_speed", "move_speed", "carry"];

    /// <summary>Validates <c>species.keepsake</c>. Called from <see cref="ValidateSpecies"/>; a species without a keepsake is valid.</summary>
    private static void ValidateKeepsake(ContentDatabase db, SpeciesDef s, List<ContentIssue> e)
    {
        if (s.Keepsake is not { } k) return;
        var f = ContentLoader.SpeciesFile; var p = $"{s.Id}.keepsake";

        if ((k.Item is null) == (k.Tag is null))
            e.Add(new(f, p, "exactly one of item or tag is required."));
        else if (k.Item is not null)
            Ref(f, $"{p}.item", "item", k.Item, db.Items, e);
        else if (!db.Items.Values.Any(i => i.Tags.Contains(k.Tag!)))
            e.Add(new(f, $"{p}.tag", $"no item carries tag '{k.Tag}'."));

        if (k.StatMods.Count != 1)
        {
            e.Add(new(f, $"{p}.stat_mods", "exactly one stat required."));
        }
        foreach (var (stat, mult) in k.StatMods)
        {
            if (!KeepsakeStats.Contains(stat)) e.Add(new(f, $"{p}.stat_mods.{stat}", "must be work_speed, move_speed or carry."));
            if (!(mult > 1 && mult <= KeepsakeDef.MaxStatMult))
                e.Add(new(f, $"{p}.stat_mods.{stat}", $"multiplier must be > 1 and <= {KeepsakeDef.MaxStatMult:0.##}."));
        }

        // Carry is an integer: the bonus must survive rounding. Each stage and branch is checked against the stage-0 base.
        if (k.StatMods.TryGetValue("carry", out var carryMult) && carryMult > 1 && carryMult <= KeepsakeDef.MaxStatMult)
        {
            var baseCarry = s.Stats.Carry;
            foreach (var id in StageIds(s))
            {
                var stageCarry = SpeciesEvolution.Effective(s, id).Stats.Carry;
                if (Keepsakes.RoundedCarry(stageCarry, carryMult) <= baseCarry)
                    e.Add(new(f, $"{p}.stat_mods.carry", $"rounded carry at stage '{id}' ({stageCarry} x {carryMult:0.##}) must exceed the base carry {baseCarry}."));
            }
        }
    }

    /// <summary>Every stage and branch id of the species, in declaration order.</summary>
    private static IEnumerable<string> StageIds(SpeciesDef s)
    {
        foreach (var st in s.Stages)
        {
            if (st.Branches.Count == 0) yield return st.Id;
            else foreach (var b in st.Branches) yield return b.Id;
        }
    }
}
