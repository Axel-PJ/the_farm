namespace Farm.Protocol.Client;

/// <summary>Identifiers of the base foley sounds (M3a-2f). No audio asset exists yet: they are generated in memory.</summary>
public enum SoundId { Till, Water, Plant, Harvest, Chop, Mine, Place, Forge }

/// <summary>
/// Renders the base bruitages as PCM (16-bit signed, little-endian, mono, <see cref="SampleRate"/> Hz).
/// Pure and Godot-free: a sine sweep mixed with xorshift noise and a linear decay envelope.
/// </summary>
public static class ToneSynth
{
    public const int SampleRate = 22_050;

    private const double Amplitude = 0.35;
    private const uint NoiseSeed = 0x2545F491;

    private readonly record struct Spec(double Duration, double F0, double F1, double NoiseMix);

    private static Spec SpecFor(SoundId sound) => sound switch
    {
        SoundId.Till => new Spec(0.08, 160, 90, 0.7),
        SoundId.Water => new Spec(0.12, 700, 1100, 0.4),
        SoundId.Plant => new Spec(0.06, 330, 440, 0.1),
        SoundId.Harvest => new Spec(0.10, 520, 780, 0.0),
        SoundId.Chop => new Spec(0.10, 220, 110, 0.5),
        SoundId.Mine => new Spec(0.08, 900, 600, 0.3),
        SoundId.Place => new Spec(0.08, 260, 200, 0.2),
        SoundId.Forge => new Spec(0.12, 1200, 1200, 0.15),
        _ => throw new ArgumentOutOfRangeException(nameof(sound), sound, null),
    };

    /// <summary>Returns the sound as <c>2 * N</c> bytes, where <c>N = round(duration * SampleRate)</c>.</summary>
    public static byte[] Render(SoundId sound)
    {
        var spec = SpecFor(sound);
        int n = (int)Math.Round(spec.Duration * SampleRate);
        var pcm = new byte[2 * n];

        double phase = 0;
        uint x = NoiseSeed;
        for (int i = 0; i < n; i++)
        {
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            double noise = x / (double)uint.MaxValue * 2 - 1;

            double v = (1 - spec.NoiseMix) * Math.Sin(phase) + spec.NoiseMix * noise;
            double env = 1 - i / (double)n;
            short s = (short)Math.Round(v * env * Amplitude * 32767);

            pcm[2 * i] = (byte)(s & 0xFF);
            pcm[2 * i + 1] = (byte)((s >> 8) & 0xFF);

            phase += 2 * Math.PI * (spec.F0 + (spec.F1 - spec.F0) * i / (double)n) / SampleRate;
        }

        return pcm;
    }
}
