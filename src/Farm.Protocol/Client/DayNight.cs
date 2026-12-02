using Farm.Sim;

namespace Farm.Protocol.Client;

/// <summary>Day/night ambient lighting from the world clock (day 06:00-20:00, night 20:00-06:00, with 1-hour dusk/dawn blends).</summary>
public static class DayNight
{
    public readonly record struct Rgb(float R, float G, float B);

    public static readonly Rgb DayColor = new(1f, 1f, 1f);
    public static readonly Rgb NightColor = new(0.30f, 0.34f, 0.62f);
    public static readonly Rgb DuskColor = new(1f, 0.72f, 0.5f);

    /// <summary>Fraction of daylight 0 (full night) .. 1 (full day) for a tick of day.</summary>
    public static float Daylight(int tickOfDay)
    {
        const int Blend = WorldClock.TicksPerHour;
        var t = ((tickOfDay % WorldClock.TicksPerDay) + WorldClock.TicksPerDay) % WorldClock.TicksPerDay;
        if (t >= WorldClock.DayBandStartTick + Blend && t < WorldClock.NightBandStartTick - Blend) return 1f;
        if (t >= WorldClock.DayBandStartTick && t < WorldClock.DayBandStartTick + Blend) return (t - WorldClock.DayBandStartTick) / (float)Blend; // dawn: 06:00-07:00
        if (t >= WorldClock.NightBandStartTick - Blend && t < WorldClock.NightBandStartTick) return (WorldClock.NightBandStartTick - t) / (float)Blend; // dusk: 19:00-20:00
        return 0f;
    }

    /// <summary>Colour multiplier to modulate the world with; warm tint at dawn/dusk.</summary>
    public static Rgb Ambient(int tickOfDay)
    {
        var d = Daylight(tickOfDay);
        var warm = 1f - Math.Abs(d * 2f - 1f); // peaks mid-blend
        var baseC = Lerp(NightColor, DayColor, d);
        return Lerp(baseC, new Rgb(DuskColor.R * baseC.R, DuskColor.G * baseC.G, DuskColor.B * baseC.B), warm * 0.5f);
    }

    private static Rgb Lerp(Rgb a, Rgb b, float t) => new(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t);
}
