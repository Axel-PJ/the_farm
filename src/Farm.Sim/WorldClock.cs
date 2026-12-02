namespace Farm.Sim;

public enum Season { Spring, Summer, Autumn, Winter }

/// <summary>Rule/band selector from content (<c>time_band</c>). <see cref="Any"/> matches both.</summary>
public enum TimeBand { Any, Day, Night }

public static class TimeBands
{
    public static TimeBand Parse(string s) => TryParse(s, out var b) ? b : throw new FormatException($"Unknown time_band '{s}'.");

    public static bool TryParse(string? s, out TimeBand band)
    {
        switch (s)
        {
            case "any": band = TimeBand.Any; return true;
            case "day": band = TimeBand.Day; return true;
            case "night": band = TimeBand.Night; return true;
            default: band = default; return false;
        }
    }

    /// <summary>Whether a rule band is satisfied by the concrete current band.</summary>
    public static bool Matches(TimeBand rule, TimeBand current) => rule == TimeBand.Any || rule == current;
}

/// <summary>Which clocks a step advances (ADR-004: offline runs advance time of day but not the calendar).</summary>
[Flags]
public enum TimeFlags
{
    None = 0,
    TimeOfDay = 1,
    Calendar = 2,
    All = TimeOfDay | Calendar,
}

/// <summary>
/// Raised once per season turn (ADR-006): the calendar crossed into a new season. <see cref="Year"/> is the 1-based year
/// entered; <see cref="Day"/> is the first day of the new season.
/// </summary>
public readonly record struct SeasonChanged(Season From, Season To, int Year, int Day);

/// <summary>
/// Server world clock. ADR-003 constants: 24,000 ticks/day (20 Hz x 20 min), 1,000 ticks/hour.
/// <c>day</c> band is 06:00-20:00, <c>night</c> is 20:00-06:00. A new world starts Day 1 at 06:00.
/// </summary>
public sealed class WorldClock
{
    public const int TicksPerHour = 1_000;
    public const int TicksPerDay = 24_000;
    public const int MinutesPerDay = 1_440;
    public const int DayBandStartTick = 6 * TicksPerHour;   // 06:00
    public const int NightBandStartTick = 20 * TicksPerHour; // 20:00
    /// <summary>Default season length; the real value comes from <c>content/config.json</c> (<c>days_per_season</c>).</summary>
    public const int DefaultDaysPerSeason = 28;
    public const int SeasonCount = 4;

    public WorldClock(int daysPerSeason = DefaultDaysPerSeason)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(daysPerSeason, 1);
        DaysPerSeason = daysPerSeason;
    }

    public int DaysPerSeason { get; }

    /// <summary>1-based calendar day. Frozen when <see cref="TimeFlags.Calendar"/> is not set.</summary>
    public int Day { get; private set; } = 1;
    /// <summary>Tick within the current day, 0..23,999 (0 = 00:00).</summary>
    public int TickOfDay { get; private set; } = DayBandStartTick;
    /// <summary>Total sim ticks executed (always advances).</summary>
    public long TickCount { get; private set; }

    /// <summary>Minute of day, 0..1439.</summary>
    public int Minute => (int)((long)TickOfDay * MinutesPerDay / TicksPerDay);
    public int Hour => TickOfDay / TicksPerHour;
    public Season Season => (Season)((Day - 1) / DaysPerSeason % SeasonCount);
    /// <summary>1-based year (increments on winter -> spring).</summary>
    public int Year => (Day - 1) / (DaysPerSeason * SeasonCount) + 1;
    /// <summary>0-based day within the current season (0 = first day of the season).</summary>
    public int DayOfSeason => (Day - 1) % DaysPerSeason;

    /// <summary>
    /// Raised synchronously from <see cref="Advance"/> (the Time phase) when a step crosses a season boundary, once per step
    /// even if a coarse step spans several seasons. Only calendar-advancing steps can raise it, so it stays frozen offline.
    /// </summary>
    public event Action<SeasonChanged>? SeasonChanged;
    /// <summary>The season turn produced by the most recent <see cref="Advance"/>, if any. Phases after Time read this instead of subscribing.</summary>
    public SeasonChanged? LastSeasonChange { get; private set; }
    /// <summary>Whether the most recent <see cref="Advance"/> moved the calendar to a new day.</summary>
    public bool DayChanged { get; private set; }
    public TimeBand Band => BandAt(TickOfDay);

    public static TimeBand BandAt(int tickOfDay) =>
        tickOfDay >= DayBandStartTick && tickOfDay < NightBandStartTick ? TimeBand.Day : TimeBand.Night;

    /// <summary>Advances by <paramref name="ticks"/> (coarse steps allowed). TickCount always advances.</summary>
    public void Advance(long ticks, TimeFlags flags = TimeFlags.All)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(ticks);
        TickCount += ticks;
        LastSeasonChange = null;
        DayChanged = false;
        if (!flags.HasFlag(TimeFlags.TimeOfDay)) return;

        var total = TickOfDay + ticks;
        var days = total / TicksPerDay;
        TickOfDay = (int)(total % TicksPerDay);
        if (!flags.HasFlag(TimeFlags.Calendar) || days == 0) return;

        var before = Season;
        var seasonIndexBefore = (Day - 1) / DaysPerSeason;
        Day = checked(Day + (int)days);
        DayChanged = true;
        if ((Day - 1) / DaysPerSeason == seasonIndexBefore) return;
        var change = new SeasonChanged(before, Season, Year, Day);
        LastSeasonChange = change;
        SeasonChanged?.Invoke(change);
    }

    public void Restore(int day, int tickOfDay, long tickCount)
    {
        if (day < 1) throw new ArgumentOutOfRangeException(nameof(day));
        if ((uint)tickOfDay >= TicksPerDay) throw new ArgumentOutOfRangeException(nameof(tickOfDay));
        if (tickCount < 0) throw new ArgumentOutOfRangeException(nameof(tickCount));
        Day = day; TickOfDay = tickOfDay; TickCount = tickCount;
    }
}
