using Farm.Protocol.Client;

namespace Farm.Sim.Tests;

/// <summary>M3a-2f: in-memory generation of the base bruitages (Godot-free).</summary>
public sealed class ToneSynthTests
{
    private const short MaxAbsSample = 11469;

    [Theory]
    [InlineData(SoundId.Till, 3528)]
    [InlineData(SoundId.Plant, 2646)]
    [InlineData(SoundId.Harvest, 4410)]
    [InlineData(SoundId.Water, 5292)]
    public void Length_is_two_bytes_per_sample(SoundId sound, int expectedBytes)
    {
        Assert.Equal(expectedBytes, ToneSynth.Render(sound).Length);
    }

    [Fact]
    public void Harvest_without_noise_starts_at_zero()
    {
        var pcm = ToneSynth.Render(SoundId.Harvest);

        Assert.Equal(0, pcm[0]);
        Assert.Equal(0, pcm[1]);
    }

    [Theory]
    [InlineData(SoundId.Till)]
    [InlineData(SoundId.Water)]
    [InlineData(SoundId.Plant)]
    [InlineData(SoundId.Harvest)]
    [InlineData(SoundId.Chop)]
    [InlineData(SoundId.Mine)]
    [InlineData(SoundId.Place)]
    [InlineData(SoundId.Forge)]
    public void Render_is_deterministic(SoundId sound)
    {
        Assert.Equal(ToneSynth.Render(sound), ToneSynth.Render(sound));
    }

    [Theory]
    [InlineData(SoundId.Till)]
    [InlineData(SoundId.Water)]
    [InlineData(SoundId.Plant)]
    [InlineData(SoundId.Harvest)]
    [InlineData(SoundId.Chop)]
    [InlineData(SoundId.Mine)]
    [InlineData(SoundId.Place)]
    [InlineData(SoundId.Forge)]
    public void Every_sound_has_a_non_zero_sample(SoundId sound)
    {
        var pcm = ToneSynth.Render(sound);

        bool anyNonZero = false;
        for (int i = 0; i < pcm.Length; i += 2)
        {
            if (BitConverter.ToInt16(pcm, i) != 0)
            {
                anyNonZero = true;
                break;
            }
        }

        Assert.True(anyNonZero);
    }

    [Theory]
    [InlineData(SoundId.Till)]
    [InlineData(SoundId.Water)]
    [InlineData(SoundId.Plant)]
    [InlineData(SoundId.Harvest)]
    [InlineData(SoundId.Chop)]
    [InlineData(SoundId.Mine)]
    [InlineData(SoundId.Place)]
    [InlineData(SoundId.Forge)]
    public void Samples_stay_within_headroom(SoundId sound)
    {
        var pcm = ToneSynth.Render(sound);

        for (int i = 0; i < pcm.Length; i += 2)
        {
            short s = BitConverter.ToInt16(pcm, i);
            Assert.InRange(Math.Abs((int)s), 0, MaxAbsSample);
        }
    }
}
