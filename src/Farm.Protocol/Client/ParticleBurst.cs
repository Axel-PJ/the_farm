namespace Farm.Protocol.Client;

/// <summary>Material behind a small particle burst (M3a-2e, M4-M7 spec §1.1 "Retours tactiles").</summary>
public enum ParticleKind { Soil, Water, Wood, Stone, Spark, Confetti }

/// <summary>
/// Deterministic particle burst for tactile feedback: count, colour and position as a pure function of kind, index and age.
/// Godot-free: the client draws whatever this returns. Cyan is reserved for mana (ART-BIBLE §3), so no colour here is cyan.
/// </summary>
public static class ParticleBurst
{
    /// <summary>How long one particle lives, in seconds.</summary>
    public const double LifeSeconds = 0.35;

    private const double GravityPerSecond = 60;

    /// <summary>Particles per burst: 10 for confetti, 6 for everything else.</summary>
    public static int Count(ParticleKind kind) => kind == ParticleKind.Confetti ? 10 : 6;

    /// <summary>Particle colour as <c>0xRRGGBB</c>. Confetti cycles through three colours by <c>index % 3</c>.</summary>
    public static int Color(ParticleKind kind, int index)
    {
        switch (kind)
        {
            case ParticleKind.Soil: return 0x8a6142;
            case ParticleKind.Water: return 0x6a9bb5;
            case ParticleKind.Wood: return 0xb98d5e;
            case ParticleKind.Stone: return 0x8b8f99;
            case ParticleKind.Spark: return 0xf2a83b;
            case ParticleKind.Confetti:
                // Non-negative modulo, so a negative index still maps to one of the three colours.
                var slot = ((index % 3) + 3) % 3;
                return slot switch
                {
                    0 => 0xf3a0b0,
                    1 => 0xffe08a,
                    _ => 0xa7c763,
                };
            default: throw new ArgumentOutOfRangeException(nameof(kind), kind, null);
        }
    }

    /// <summary>
    /// Offset in pixels from the impact point (Y points down) of particle <paramref name="index"/> at <paramref name="age"/>
    /// seconds, or <c>null</c> when the particle is not alive (age outside [0, <see cref="LifeSeconds"/>) or index out of range).
    /// </summary>
    public static (double X, double Y)? Offset(ParticleKind kind, int index, double age)
    {
        if (age < 0 || age >= LifeSeconds) return null;
        var n = Count(kind);
        if (index < 0 || index >= n) return null;

        // Particles fan out over the upper half-circle; alternate slow and fast ones.
        var angle = Math.PI + Math.PI * (index + 0.5) / n;
        var speed = index % 2 == 0 ? 30.0 : 45.0;

        var x = speed * Math.Cos(angle) * age;
        var y = speed * Math.Sin(angle) * age + GravityPerSecond * age * age;
        return (x, y);
    }
}
