namespace Farm.Protocol.Client;

/// <summary>M3a 2d: pure impact feedback for trees and rocks (Godot-free). Micro-shake offset in whole pixels and the 4-frame tool-swing cursor. Never affects Farm.Sim.</summary>
public static class ImpactMotion
{
    /// <summary>Total duration of the impact micro-shake, in seconds.</summary>
    public const double ShakeSeconds = 0.18;

    /// <summary>Total duration of the tool swing, in seconds (4 frames of 0.06 s).</summary>
    public const double SwingSeconds = 0.24;

    private const double ShakeFrequencyHz = 22;
    private const double SwingFrameSeconds = 0.06;
    private const int SwingFrameCount = 4;

    /// <summary>Horizontal/vertical pixel offset of an impacted node at <paramref name="age"/> seconds after the hit; decays linearly to 0.</summary>
    public static int ShakeOffsetPx(double age)
    {
        if (age < 0 || age >= ShakeSeconds) return 0;
        var amplitude = 2 * (1 - age / ShakeSeconds);
        var wave = Math.Sin(2 * Math.PI * ShakeFrequencyHz * age);
        return (int)Math.Round(amplitude * wave, MidpointRounding.AwayFromZero);
    }

    /// <summary>Tool-swing image index (0..3) at <paramref name="age"/> seconds after the swing started; null when no swing is playing.</summary>
    public static int? SwingFrame(double age)
    {
        if (age < 0 || age >= SwingSeconds) return null;
        return Math.Min(SwingFrameCount - 1, (int)(age / SwingFrameSeconds));
    }
}
