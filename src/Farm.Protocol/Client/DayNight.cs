using Farm.Sim;

namespace Farm.Protocol.Client;

/// <summary>Day/night ambient lighting from the world clock (day 06:00-20:00, night 20:00-06:00, with 1-hour dusk/dawn blends).</summary>
public static class DayNight
{
    public readonly record struct Rgb(float R, float G, float B);

    public static readonly Rgb DayColor = Hex(0xffffff);
    public static readonly Rgb NightColor = Hex(0x4a5890);

    /// <summary>Art Bible §5.1 tint stops; before the first and after the last it is night.</summary>
    private static readonly (int Tick, Rgb Color)[] Stops =
    [
        (6_000, NightColor), (6_250, Hex(0xb8b0d0)), (6_750, Hex(0xffe8d0)), (7_000, DayColor),
        (19_000, DayColor), (19_250, Hex(0xf0c8a8)), (19_750, Hex(0xa08ab8)), (20_000, NightColor),
    ];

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

    /// <summary>Colour multiplier to modulate the world with: a linear blend between the Art Bible dawn/dusk stops.</summary>
    public static Rgb Ambient(int tickOfDay)
    {
        var t = ((tickOfDay % WorldClock.TicksPerDay) + WorldClock.TicksPerDay) % WorldClock.TicksPerDay;
        for (var i = 1; i < Stops.Length; i++)
        {
            var (from, to) = (Stops[i - 1], Stops[i]);
            if (t >= from.Tick && t < to.Tick) return Lerp(from.Color, to.Color, (t - from.Tick) / (float)(to.Tick - from.Tick));
        }
        return NightColor;
    }

    private static Rgb Hex(int rgb) => new((rgb >> 16 & 0xff) / 255f, (rgb >> 8 & 0xff) / 255f, (rgb & 0xff) / 255f);

    private static Rgb Lerp(Rgb a, Rgb b, float t) => new(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t);
}
