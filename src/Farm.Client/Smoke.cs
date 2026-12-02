using Farm.Protocol;
using Godot;

namespace Farm.Client;

/// <summary>
/// Headless CI smoke check (<c>-- --smoke --no-save</c>): the real Main scene boots solo through the integrated server,
/// then this drives ~150+ frames: first chunk + player snapshot arrive, a MoveInput moves the player, a Till intent is
/// acked and shows up in the replicated chunk. Prints <c>SMOKE OK</c> (exit 0) or <c>SMOKE FAIL: reason</c> (exit 1).
/// </summary>
public sealed class Smoke(GameSession s)
{
    private const int MinFrames = 150;
    private const double TimeoutSeconds = 30;

    private enum Phase { WaitReady, Moving, Tilling, Settle, Buying, Unlocking }
    private Phase _phase;
    private int _frames;
    private double _elapsed;
    private int _startX, _startY;
    private uint _tillSeq;
    private (int X, int Y) _tillTile;
    private uint _buySeq, _techSeq;
    private long _treasuryBefore;

    public (int X, int Y) Wish => _phase == Phase.Moving ? (1, 0) : (0, 0);

    /// <summary>Advances the check; returns an exit code when finished.</summary>
    public int? Step(double dt)
    {
        _frames++; _elapsed += dt;
        var c = s.Client;
        if (_elapsed > TimeoutSeconds) return Fail($"timeout in phase {_phase} (state={c.State}, chunks={c.Chunks.Count}, players={c.Players.Count}, frames={_frames})");
        if (c.State is ClientState.Rejected or ClientState.Disconnected) return Fail($"client state {c.State}: {c.Rejection?.Message}");

        switch (_phase)
        {
            case Phase.WaitReady:
                if (!s.Ready || c.Chunks.Count == 0 || !c.Players.Any(p => p.Slot == c.Slot)) break;
                _startX = c.X; _startY = c.Y;
                _phase = Phase.Moving;
                break;
            case Phase.Moving:
                if (c.X - _startX < 2 * Farm.Sim.WorldConstants.SubTile) break; // two tiles east
                if (c.Y != _startY) return Fail("moved on Y while only moving east");
                _tillTile = (c.TileX + 1, c.TileY);
                _tillSeq = s.Send(new TillIntent { X = _tillTile.X, Y = _tillTile.Y }, "Till");
                _phase = Phase.Tilling;
                break;
            case Phase.Tilling:
                if (!c.Acks.TryGetValue(_tillSeq, out var ack)) break;
                if (ack.Status != CommandStatus.Ok) return Fail($"till rejected: {ack.Status} {ack.Error}");
                _phase = Phase.Settle;
                break;
            case Phase.Settle:
                var coord = Farm.Sim.ChunkCoord.FromTile(_tillTile.X, _tillTile.Y);
                if (!c.Chunks.TryGetValue(coord, out var chunk)) break;
                var i = _tillTile.Y % 16 * 16 + _tillTile.X % 16;
                if (!chunk.Cells[i].Tilled || _frames < MinFrames) break;
                _treasuryBefore = c.Treasury;
                _buySeq = s.Send(new BuyItemIntent { Item = "wheat_seed", N = 2 }, "Buy");
                _phase = Phase.Buying;
                break;
            case Phase.Buying:
                if (!c.Acks.TryGetValue(_buySeq, out var buy)) break;
                if (buy.Status != CommandStatus.Ok) return Fail($"merchant buy rejected: {buy.Status} {buy.Error}");
                if (c.Treasury >= _treasuryBefore) break; // wait for the replicated treasury
                if (c.HasTech(Farm.Sim.Economy.Tech.TownLedger)) return Fail("town_ledger unlocked before purchase");
                _techSeq = s.Send(new BuyTechIntent { Tech = Farm.Sim.Economy.Tech.TownLedger }, "Unlock");
                _phase = Phase.Unlocking;
                break;
            case Phase.Unlocking:
                if (!c.Acks.TryGetValue(_techSeq, out var tech)) break;
                if (tech.Status != CommandStatus.Ok) return Fail($"town_ledger unlock rejected: {tech.Status} {tech.Error}");
                if (!c.HasTech(Farm.Sim.Economy.Tech.TownLedger)) break;
                GD.Print($"SMOKE OK (frames={_frames}, moved {c.X - _startX} units, tilled {_tillTile}, bought seeds, unlocked town_ledger, treasury {c.Treasury})");
                return 0;
        }
        return null;
    }

    private static int Fail(string why)
    {
        GD.Print($"SMOKE FAIL: {why}");
        return 1;
    }
}
