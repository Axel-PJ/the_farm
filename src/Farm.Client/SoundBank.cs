using Farm.Protocol.Client;
using Godot;

namespace Farm.Client;

/// <summary>The generated foley of <see cref="ToneSynth"/> (M3a-2l): one stream per sound, played on a few rotating players.</summary>
public partial class SoundBank : Node
{
    private const int Voices = 4;

    private readonly Dictionary<SoundId, AudioStreamWav> _streams = [];
    private readonly AudioStreamPlayer[] _players = new AudioStreamPlayer[Voices];
    private int _next;

    public override void _Ready()
    {
        foreach (var sound in Enum.GetValues<SoundId>())
            _streams[sound] = new AudioStreamWav
            {
                Format = AudioStreamWav.FormatEnum.Format16Bits,
                MixRate = ToneSynth.SampleRate,
                Stereo = false,
                Data = ToneSynth.Render(sound),
            };
        for (var i = 0; i < Voices; i++) AddChild(_players[i] = new AudioStreamPlayer());
    }

    public void Play(SoundId sound)
    {
        var player = _players[_next];
        _next = (_next + 1) % Voices;
        player.Stream = _streams[sound];
        player.Play();
    }
}
