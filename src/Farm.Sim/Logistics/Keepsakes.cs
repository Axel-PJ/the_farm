using Farm.Sim.Content;

namespace Farm.Sim.Logistics;

/// <summary>Species keepsakes (M2.5): the favourite item a creature may hold for a small stat bonus.</summary>
public static class Keepsakes
{
    /// <summary>
    /// The carry a keepsake grants: <c>carry * mult</c>, rounded down. The epsilon guards against float error
    /// (e.g. 50 * 1.14 = 56.99999999999999 in double must still give 57).
    /// </summary>
    public static int RoundedCarry(int carry, double mult) => (int)Math.Floor(carry * mult + 1e-9);

    /// <summary>L'objet satisfait le keepsake actuel de l'espèce. Faux si null, vide ou inconnu.</summary>
    public static bool Matches(ContentDatabase db, SpeciesDef species, string? item)
    {
        if (string.IsNullOrEmpty(item)) return false;
        if (species.Keepsake is not { } k) return false;
        if (!db.Items.TryGetValue(item, out var def)) return false;
        return k.Item is not null ? k.Item == item : def.Tags.Contains(k.Tag ?? "");
    }
}
