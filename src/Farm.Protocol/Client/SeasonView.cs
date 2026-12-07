using Farm.Sim;

namespace Farm.Protocol.Client;

/// <summary>The season the client draws, derived from the replicated day number.</summary>
public static class SeasonView
{
    /// <summary>Season of a 1-based day; seasons cycle Spring, Summer, Autumn, Winter.</summary>
    public static Season SeasonOfDay(int day, int daysPerSeason) => (Season)((day - 1) / daysPerSeason % 4);
}
