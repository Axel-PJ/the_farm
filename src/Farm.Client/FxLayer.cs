using Farm.Protocol.Client;
using Godot;

namespace Farm.Client;

/// <summary>Particle bursts in world space (M3a-2l): 2 px squares on whole pixels, redrawn only while a burst is alive.</summary>
public partial class FxLayer : Node2D
{
    private readonly List<(ParticleKind Kind, Vector2 At, double Age)> _bursts = [];

    /// <summary>Starts a burst at <paramref name="at"/>, in world pixels.</summary>
    public void Burst(ParticleKind kind, Vector2 at)
    {
        _bursts.Add((kind, at, 0));
        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        if (_bursts.Count == 0) return;
        for (var i = _bursts.Count - 1; i >= 0; i--)
        {
            var b = _bursts[i];
            if (b.Age + delta >= ParticleBurst.LifeSeconds) _bursts.RemoveAt(i);
            else _bursts[i] = b with { Age = b.Age + delta };
        }
        QueueRedraw(); // also on the frame the last burst expires, to erase it
    }

    public override void _Draw()
    {
        foreach (var (kind, at, age) in _bursts)
            for (var i = 0; i < ParticleBurst.Count(kind); i++)
            {
                if (ParticleBurst.Offset(kind, i, age) is not { } o) continue;
                var corner = new Vector2(Mathf.Round(at.X + (float)o.X) - 1, Mathf.Round(at.Y + (float)o.Y) - 1);
                var rgb = ParticleBurst.Color(kind, i);
                DrawRect(new Rect2(corner, new Vector2(2, 2)), Color.Color8((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
            }
    }
}
