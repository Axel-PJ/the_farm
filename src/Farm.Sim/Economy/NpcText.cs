using Farm.Sim.Content;

namespace Farm.Sim.Economy;

/// <summary>Player-facing wording for Landmark NPCs, shared by the sim's Morning Ledger lines and the client (M2 favors spec §1).</summary>
public static class NpcText
{
    /// <summary>Display name derived from an id (<c>retired_blacksmith</c> -> "Retired Blacksmith").</summary>
    public static string Name(string id) =>
        string.Join(' ', id.Split('_', StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToUpperInvariant(w[0]) + w[1..]));

    /// <summary>The arrival line for a finished landmark: "The Retired Blacksmith has moved into the Smithy."</summary>
    public static string ArrivalLine(BuildingDef def)
    {
        var place = def.Name.StartsWith("The ", StringComparison.Ordinal) ? "the " + def.Name[4..] : def.Name;
        return $"The {Name(def.Npc ?? "")} has moved into {place}.";
    }
}
