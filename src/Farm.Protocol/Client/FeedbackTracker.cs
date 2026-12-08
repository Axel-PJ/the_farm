using Farm.Protocol;

namespace Farm.Protocol.Client;

/// <summary>
/// Purely client-side effects to play when a command is acknowledged (M3a-2g, ADR-008 "Game feel").
/// Tiles are in grid coordinates; <see cref="ShakeNodeId"/> is set only for gathering a resource node.
/// </summary>
public sealed record FeedbackCue(ParticleKind Particles, SoundId Sound, IReadOnlyList<(int X, int Y)> Tiles, ulong? ShakeNodeId);

/// <summary>
/// Remembers the feedback cue of each sent command and releases it on its <see cref="CommandAck"/>.
/// Never touches the simulation or the protocol.
/// </summary>
public sealed class FeedbackTracker
{
    private readonly Dictionary<uint, FeedbackCue> _pending = new();

    /// <summary>Records the cue for <paramref name="intent"/> under <paramref name="seq"/>, if the intent has one.</summary>
    public void Sent(uint seq, Intent intent, IReadOnlyList<ResourceNodeSnapshot> nodes, (int X, int Y) playerTile)
    {
        var cue = CueFor(intent, nodes, playerTile);
        if (cue is null)
            _pending.Remove(seq);
        else
            _pending[seq] = cue;
    }

    /// <summary>
    /// Forgets the cue of the acknowledged command. Returns it only when the server accepted the command (<see cref="CommandStatus.Ok"/>);
    /// returns <c>null</c> for a refused command, an unknown or already-handled <c>seq</c>.
    /// </summary>
    public FeedbackCue? OnAck(CommandAck ack)
    {
        if (!_pending.Remove(ack.ClientSeq, out var cue))
            return null;
        return ack.Status == CommandStatus.Ok ? cue : null;
    }

    private static FeedbackCue? CueFor(Intent intent, IReadOnlyList<ResourceNodeSnapshot> nodes, (int X, int Y) playerTile)
    {
        switch (intent)
        {
            case TillIntent t:
                return Single(ParticleKind.Soil, SoundId.Till, t.X, t.Y);
            case AreaTillIntent t:
                return Area(ParticleKind.Soil, SoundId.Till, t.Xs, t.Ys);

            case WaterIntent w:
                return Single(ParticleKind.Water, SoundId.Water, w.X, w.Y);
            case AreaWaterIntent w:
                return Area(ParticleKind.Water, SoundId.Water, w.Xs, w.Ys);

            case PlantIntent p:
                return Single(ParticleKind.Soil, SoundId.Plant, p.X, p.Y);
            case AreaPlantIntent p:
                return Area(ParticleKind.Soil, SoundId.Plant, p.Xs, p.Ys);
            case PlantSaplingIntent p:
                return Single(ParticleKind.Soil, SoundId.Plant, p.X, p.Y);

            case HarvestIntent h:
                return Single(ParticleKind.Soil, SoundId.Harvest, h.X, h.Y);

            case GatherNodeIntent g:
            {
                var node = nodes.FirstOrDefault(n => n.Id == g.NodeId);
                if (node is null)
                    return null;
                var tiles = new (int X, int Y)[] { (node.X, node.Y) };
                return node.Def == "tree"
                    ? new FeedbackCue(ParticleKind.Wood, SoundId.Chop, tiles, node.Id)
                    : new FeedbackCue(ParticleKind.Stone, SoundId.Mine, tiles, node.Id);
            }

            case PlaceStationIntent s:
                return Single(ParticleKind.Soil, SoundId.Place, s.X, s.Y);
            case PlaceStockpileIntent s:
                return Single(ParticleKind.Soil, SoundId.Place, s.X, s.Y);
            case PlaceSiteIntent s:
                return Single(ParticleKind.Soil, SoundId.Place, s.X, s.Y);
            case PlaceFarmObjectIntent f:
                return Single(ParticleKind.Soil, SoundId.Place, f.X, f.Y);

            case UpgradeToolIntent:
                return new FeedbackCue(ParticleKind.Spark, SoundId.Forge, new[] { playerTile }, null);

            default:
                return null;
        }
    }

    private static FeedbackCue Single(ParticleKind particles, SoundId sound, int x, int y) =>
        new(particles, sound, new[] { (x, y) }, null);

    /// <summary>Pairs the two lists index by index; a length mismatch is cut to the shorter one.</summary>
    private static FeedbackCue Area(ParticleKind particles, SoundId sound, IReadOnlyList<int> xs, IReadOnlyList<int> ys)
    {
        var count = Math.Min(xs.Count, ys.Count);
        var tiles = new (int X, int Y)[count];
        for (var i = 0; i < count; i++)
            tiles[i] = (xs[i], ys[i]);
        return new FeedbackCue(particles, sound, tiles, null);
    }
}
