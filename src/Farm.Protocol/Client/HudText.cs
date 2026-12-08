using Farm.Sim;

namespace Farm.Protocol.Client;

public static class HudText
{
    public static string Clock(int day, int tickOfDay, int daysPerSeason)
    {
        var season = SeasonView.SeasonOfDay(day, daysPerSeason);
        var hour = tickOfDay / WorldClock.TicksPerHour;
        var minute = tickOfDay % WorldClock.TicksPerHour * 60 / WorldClock.TicksPerHour;
        return $"{season} · Day {day} · {hour:D2}:{minute:D2}";
    }

    public static string Sleep(int sleeping, int online)
    {
        if (online <= 1) return "";
        var pct = sleeping * 100 / online;
        return $"Sleeping {sleeping}/{online} ({pct}%)";
    }

    public static IReadOnlyList<(string Label, bool Selected)> Hotbar(int selected)
    {
        string[] labels = ["1 Till", "2 Plant", "3 Water", "4 Harvest", "5 Station", "6 Stockpile", "7 Build", "8 Lantern"];
        var result = new List<(string Label, bool Selected)>(labels.Length);
        for (var i = 0; i < labels.Length; i++)
            result.Add((labels[i], i == selected));
        return result;
    }
}
