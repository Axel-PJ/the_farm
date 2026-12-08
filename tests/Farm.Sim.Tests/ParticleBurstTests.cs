using Farm.Protocol.Client;

namespace Farm.Sim.Tests;

/// <summary>M3a 2e: deterministic particle burst logic (Godot-free).</summary>
public sealed class ParticleBurstTests
{
    private const double Tolerance = 0.000005;

    [Theory]
    [InlineData(0, 0.0, 0.0, 0.0)]
    [InlineData(0, 0.1, -2.897777, -0.176457)]
    [InlineData(1, 0.1, -3.181981, -2.581981)]
    [InlineData(5, 0.1, 4.346666, -0.564686)]
    public void Soil_offsets_match_the_documented_examples(int index, double age, double x, double y)
    {
        var offset = ParticleBurst.Offset(ParticleKind.Soil, index, age);
        Assert.NotNull(offset);
        Assert.Equal(x, offset.Value.X, 5);
        Assert.Equal(y, offset.Value.Y, 5);
    }

    [Theory]
    [InlineData(-0.001)]
    [InlineData(ParticleBurst.LifeSeconds)]
    [InlineData(1.0)]
    public void Offset_is_null_outside_the_particle_lifetime(double age)
    {
        Assert.Null(ParticleBurst.Offset(ParticleKind.Spark, 0, age));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    public void Offset_is_null_for_an_index_out_of_range(int index)
    {
        Assert.Null(ParticleBurst.Offset(ParticleKind.Water, index, 0.1));
    }

    [Fact]
    public void Confetti_index_ten_is_null()
    {
        Assert.NotNull(ParticleBurst.Offset(ParticleKind.Confetti, 9, 0.1));
        Assert.Null(ParticleBurst.Offset(ParticleKind.Confetti, 10, 0.1));
    }

    [Fact]
    public void Counts_are_ten_for_confetti_and_six_otherwise()
    {
        Assert.Equal(10, ParticleBurst.Count(ParticleKind.Confetti));
        foreach (var kind in new[] { ParticleKind.Soil, ParticleKind.Water, ParticleKind.Wood, ParticleKind.Stone, ParticleKind.Spark })
        {
            Assert.Equal(6, ParticleBurst.Count(kind));
        }
    }

    [Fact]
    public void Colours_match_the_documented_values()
    {
        Assert.Equal(0x8a6142, ParticleBurst.Color(ParticleKind.Soil, 0));
        Assert.Equal(0x6a9bb5, ParticleBurst.Color(ParticleKind.Water, 0));
        Assert.Equal(0xb98d5e, ParticleBurst.Color(ParticleKind.Wood, 0));
        Assert.Equal(0x8b8f99, ParticleBurst.Color(ParticleKind.Stone, 0));
        Assert.Equal(0xf2a83b, ParticleBurst.Color(ParticleKind.Spark, 0));
    }

    [Fact]
    public void Confetti_colours_cycle_by_index_modulo_three()
    {
        Assert.Equal(0xf3a0b0, ParticleBurst.Color(ParticleKind.Confetti, 0));
        Assert.Equal(0xffe08a, ParticleBurst.Color(ParticleKind.Confetti, 1));
        Assert.Equal(0xa7c763, ParticleBurst.Color(ParticleKind.Confetti, 2));
        Assert.Equal(0xf3a0b0, ParticleBurst.Color(ParticleKind.Confetti, 3));
        Assert.Equal(0xffe08a, ParticleBurst.Color(ParticleKind.Confetti, 7));
    }

    [Fact]
    public void No_colour_is_a_mana_cyan()
    {
        // Cyan is reserved for mana (ART-BIBLE §3).
        int[] reserved = { 0x145a66, 0x1fa3b0, 0x46e6e0, 0xc4fff9 };
        foreach (var kind in Enum.GetValues<ParticleKind>())
        {
            for (var i = 0; i < ParticleBurst.Count(kind); i++)
            {
                Assert.DoesNotContain(ParticleBurst.Color(kind, i), reserved);
            }
        }
    }
}
