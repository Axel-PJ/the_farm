using Farm.Protocol;
using Farm.Protocol.Client;
using Godot;

namespace Farm.Client;

/// <summary>
/// Headless CI smoke check (<c>-- --smoke --no-save</c>): the real Main scene boots solo through the integrated server,
/// then this drives ~150+ frames: first chunk + player snapshot arrive, a MoveInput moves the player, a Till intent is
/// acked and shows up in the replicated chunk; the merchant works; then the M2 buildings: farmhouse shell, bed and resource
/// nodes replicate, walking into the farmhouse lifts its roof, the site and bed panels open, the bed rules answer, respawn
/// lands on the bed and walking out puts the roof back. Prints <c>SMOKE OK</c> (exit 0) or <c>SMOKE FAIL: reason</c> (exit 1).
/// </summary>
public sealed class Smoke(GameSession s, RoofLayer roofs, Hud hud)
{
    private const int MinFrames = 150;
    private const double TimeoutSeconds = 45;

    private enum Phase { WaitReady, Moving, Tilling, Settle, Buying, Unlocking, Entering, SitePanel, BedPanel, Sleeping, Delivering, Respawning, Leaving }
    private Phase _phase;
    private int _frames;
    private double _elapsed;
    private int _startX, _startY;
    private uint _tillSeq;
    private (int X, int Y) _tillTile;
    private uint _buySeq, _techSeq;
    private long _treasuryBefore;
    private ulong _farmhouse;
    private uint _seq;
    private int _wait;

    public (int X, int Y) Wish => _phase switch
    {
        Phase.Moving or Phase.Leaving => (1, 0),
        Phase.Entering when s.Client.TileX > 125 => (-1, 0),
        _ => (0, 0),
    };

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
                var house = c.Sites.FirstOrDefault(x => x.Def == "farmhouse_repair");
                if (house is null) return Fail("run-down farmhouse site not replicated");
                _farmhouse = house.Id;
                if (c.Beds.Count == 0) return Fail("farmhouse bed not replicated");
                if (c.ResourceNodes.Count == 0) return Fail("no resource nodes replicated");
                if (roofs.Openness(_farmhouse) is not { } shut) return Fail("farmhouse has no roof");
                if (shut > 0f) return Fail($"farmhouse roof open while outside ({shut})");
                _phase = Phase.Entering;
                break;
            case Phase.Entering:
                if (c.TileX > 125 || roofs.Openness(_farmhouse) < 1f) break;
                hud.Open(PanelKind.Site, _farmhouse);
                _wait = _frames + 5;
                _phase = Phase.SitePanel;
                break;
            case Phase.SitePanel:
                if (_frames < _wait) break;
                if (hud.OpenKind != PanelKind.Site) return Fail("site panel closed itself");
                hud.Open(PanelKind.Bed, c.Beds[0].Id);
                _wait = _frames + 5;
                _phase = Phase.BedPanel;
                break;
            case Phase.BedPanel:
                if (_frames < _wait) break;
                if (hud.OpenKind != PanelKind.Bed) return Fail("bed panel closed itself");
                _seq = s.Send(new SleepIntent { Sleeping = true }, "Sleep");
                _phase = Phase.Sleeping;
                break;
            case Phase.Sleeping:
                if (!c.Acks.TryGetValue(_seq, out var nap)) break;
                if (nap.Status != CommandStatus.Rejected) return Fail($"daytime sleep should be rejected, got {nap.Status}");
                if (s.Sleep.Sleeping) return Fail("tracked as sleeping after a rejected sleep");
                _seq = s.Send(new SiteDeliverIntent { SiteId = _farmhouse }, "Deliver");
                _phase = Phase.Delivering;
                break;
            case Phase.Delivering:
                if (!c.Acks.TryGetValue(_seq, out var drop)) break;
                if (drop.Error != "NothingToDeliver") return Fail($"empty-handed delivery: {drop.Status} {drop.Error}");
                _seq = s.Send(new RespawnIntent(), "Return to bed");
                _phase = Phase.Respawning;
                break;
            case Phase.Respawning:
                if (!c.Acks.TryGetValue(_seq, out var back)) break;
                if (back.Status != CommandStatus.Ok) return Fail($"respawn rejected: {back.Status} {back.Error}");
                if (c.TileX != c.Beds[0].X || c.TileY != c.Beds[0].Y) break; // wait for the snapshot
                hud.Close();
                _phase = Phase.Leaving;
                break;
            case Phase.Leaving:
                if (c.TileX < 129 || roofs.Openness(_farmhouse) > 0f) break;
                GD.Print($"SMOKE OK (frames={_frames}, tilled {_tillTile}, bought seeds, unlocked town_ledger, farmhouse roof lifted and closed, bed respawn, {c.Sites.Count} sites, {c.ResourceNodes.Count} nodes)");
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
