using System.Text.Json.Nodes;
using Farm.Protocol;
using Farm.Protocol.Client;
using Farm.Sim;
using Farm.Sim.Construction;
using Farm.Sim.Logistics;
using Farm.Sim.Masteries;
using Farm.Sim.Stations;
using Farm.Sim.Tools;
using Godot;

namespace Farm.Client;

/// <summary>
/// Headless CI smoke check (<c>-- --smoke --no-save</c>): the real Main scene boots solo through the integrated server,
/// then this drives ~150+ frames: first chunk + player snapshot arrive, a MoveInput moves the player, a Till intent is
/// acked and shows up in the replicated chunk; the merchant works; then the M2 buildings: farmhouse shell, bed and resource
/// nodes replicate, walking into the farmhouse lifts its roof, the site and bed panels open, the bed rules answer, respawn
/// lands on the bed and walking out puts the roof back. Finally finishing the Smithy brings its NPC (arrival card, shop panel,
/// favor card whose delivery intent reaches the server). Last, the area tools: with a Copper Hoe a tap tills one tile and a
/// charged hold tills and plants a line; a charged Iron Watering Can waters it. A new world must show Spring ground. Then the player walks to the Grove Shrine,
/// opens its panel, evolves a seeded Treant and fits a part to a seeded Golem. Prints <c>SMOKE OK</c> (exit 0) or <c>SMOKE FAIL: reason</c> (exit 1).
/// </summary>
public sealed class Smoke(GameSession s, Main main, WorldView view, RoofLayer roofs, Hud hud, SpriteStore sprites)
{
    private const int MinFrames = 150;
    private const double TimeoutSeconds = 60;

    private enum Phase { WaitReady, Moving, Tilling, Settle, Buying, Unlocking, Entering, Panels, Sleeping, Delivering, Respawning, Leaving, Arriving, Shopping, Upgrading, Favor, GivingFavor, Equipping, Tapping, ChargeTilling, ChargePlanting, ChargeWatering, ToShrine, ShrineSeeding, ShrinePanel, Evolving, Fitting, ShrineSettle, PlacingFarmObject, FarmObjectSettle, PlacingBridge }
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
    private ulong _smithy;
    private uint _upgradeSeq, _favorSeq;
    private uint? _areaSeq;
    private bool _holding;
    private (ulong Treant, ulong Golem) _ritual;
    private (int X, int Y) _farmObjectTile;
    private (int X, int Y) _bridgeTile;

    /// <summary>Stands in for the mouse once the area-tool phases have picked a tile.</summary>
    public (int X, int Y)? Aim { get; private set; }

    public (int X, int Y) Wish => _phase switch
    {
        Phase.Moving or Phase.Leaving => (1, 0),
        Phase.Entering when s.Client.TileX > 125 => (-1, 0),
        Phase.ToShrine => (Math.Sign(ShrineStand.X - s.Client.TileX), Math.Sign(ShrineStand.Y - s.Client.TileY)),
        _ => (0, 0),
    };

    /// <summary>The tile just east of the Grove Shrine.</summary>
    private static readonly (int X, int Y) ShrineStand = (Landmarks.GroveShrineX + 1, Landmarks.GroveShrineY);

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
                if (VerifyAtlasCoverage() is { } atlasFail) return Fail(atlasFail);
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
                _phase = Phase.Panels;
                break;
            case Phase.Panels: // each panel must survive a few frames: first the site's, then the bed's
                if (_frames < _wait) break;
                if (hud.OpenKind == PanelKind.Site) { hud.Open(PanelKind.Bed, c.Beds[0].Id); _wait = _frames + 5; break; }
                if (hud.OpenKind != PanelKind.Bed) return Fail("site or bed panel closed itself");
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
                if (FinishSmithy() is { } why) return Fail(why);
                _phase = Phase.Arriving;
                break;
            case Phase.Arriving:
                if (c.Buildings.FirstOrDefault(b => b.Def == "landmark_smithy") is not { } smithy || hud.CardTitle is null) break;
                if (!hud.CardTitle.Contains("Blacksmith")) return Fail($"unexpected card '{hud.CardTitle}'");
                _smithy = smithy.Id;
                hud.DismissCard();
                hud.Open(PanelKind.Npc, _smithy);
                _phase = Phase.Shopping;
                break;
            case Phase.Shopping:
                if (hud.OpenKind != PanelKind.Npc) return Fail("NPC panel closed itself");
                if (hud.PanelButtons.FirstOrDefault(b => b.Text.StartsWith("Hoe ->")) is not { } upgrade) break;
                var before = c.Acks.Keys.DefaultIfEmpty().Max();
                upgrade.EmitSignal(Godot.BaseButton.SignalName.Pressed);
                _upgradeSeq = before + 1;
                _phase = Phase.Upgrading;
                break;
            case Phase.Upgrading:
                if (!c.Acks.TryGetValue(_upgradeSeq, out var up)) break;
                // The smoke player does not have enough copper bars (5 required): the shop button must reach the server and be refused for that reason.
                if (up.Status != CommandStatus.Rejected || up.Error != nameof(Farm.Sim.Tools.ToolError.MissingItems)) return Fail($"smithy upgrade: {up.Status} {up.Error}");
                hud.Tab = Hud.NpcTab.Favor;
                _phase = Phase.Favor;
                break;
            case Phase.Favor:
                if (hud.PanelButtons.FirstOrDefault(b => b.Text == "Deliver what you carry") is not { } deliver) break;
                var last = c.Acks.Keys.Max();
                deliver.EmitSignal(Godot.BaseButton.SignalName.Pressed);
                _favorSeq = last + 1;
                _phase = Phase.GivingFavor;
                break;
            case Phase.GivingFavor:
                if (!c.Acks.TryGetValue(_favorSeq, out var given)) break;
                // The player is still across the square from the Smithy.
                if (given.Status != CommandStatus.Rejected || given.Error != "Too far away.") return Fail($"favor delivery: {given.Status} {given.Error}");
                hud.Close();
                if (EquipAreaTools() is { } noTools) return Fail(noTools);
                _phase = Phase.Equipping;
                break;
            case Phase.Equipping:
                if (c.ToolTiers.GetValueOrDefault("hoe") != "copper" || c.ToolTiers.GetValueOrDefault("watering_can") != "iron") break;
                if (PickFurrow() is not { } furrow) break;
                Aim = furrow;
                main.SelectTool(Tool.Till);
                if (main.PressTool(furrow) is not null) return Fail("copper hoe sent a command on press");
                _areaSeq = main.ReleaseTool(); // released at once: a tap
                _phase = Phase.Tapping;
                break;
            case Phase.Tapping:
                if (AreaAck(out var tap) is { } tapFail) return Fail($"tap till: {tapFail}");
                if (!tap || Furrow(1, (t, _) => t.Tilled) is false) break;
                if (Furrow(0, (t, _) => t.Tilled) || Furrow(2, (t, _) => t.Tilled)) return Fail("a tap tilled more than one tile");
                _areaSeq = null;
                _phase = Phase.ChargeTilling;
                break;
            case Phase.ChargeTilling: // the tapped tile is already tilled, so the area command must leave it out
                if (Hold(out var tilled) is { } tillFail) return Fail($"charged till: {tillFail}");
                if (!tilled || !WholeFurrow((t, _) => t.Tilled)) break;
                main.SelectTool(Tool.Plant, "wheat");
                _areaSeq = null;
                _phase = Phase.ChargePlanting;
                break;
            case Phase.ChargePlanting:
                if (Hold(out var planted) is { } plantFail) return Fail($"charged plant: {plantFail}");
                if (!planted || !WholeFurrow((_, crop) => crop is { CropId: "wheat", Dry: true })) break;
                main.SelectTool(Tool.Water);
                _areaSeq = null;
                _phase = Phase.ChargeWatering;
                break;
            case Phase.ChargeWatering: // 3x3 over a 3x1 planting: only the three crops are submitted
                if (Hold(out var watered) is { } waterFail) return Fail($"charged water: {waterFail}");
                if (!watered || !WholeFurrow((_, crop) => crop is { Dry: false })) break;
                if (!hud.MerchantText.StartsWith("Merchant: ")) return Fail($"merchant HUD indicator missing: '{hud.MerchantText}'");
                if (view.CurrentSeason != Season.Spring) return Fail($"a new world should show Spring ground, got {view.CurrentSeason}");
                _phase = Phase.ToShrine;
                break;
            case Phase.ToShrine:
                if ((c.TileX, c.TileY) != ShrineStand) break;
                if (s.SeedShrineSmoke() is not { } seeded) return Fail("smoke needs a solo session");
                _ritual = seeded;
                _phase = Phase.ShrineSeeding;
                break;
            case Phase.ShrineSeeding:
                if (Worker(_ritual.Treant) is not { EligibleStage: "sapling" } || Worker(_ritual.Golem) is null) break;
                hud.Open(PanelKind.Shrine, 0);
                _wait = _frames + 5;
                _phase = Phase.ShrinePanel;
                break;
            case Phase.ShrinePanel:
                if (_frames < _wait) break;
                if (hud.OpenKind != PanelKind.Shrine) return Fail("shrine panel closed itself");
                _seq = s.Send(new EvolveIntent { WorkerId = _ritual.Treant }, "Evolve");
                _phase = Phase.Evolving;
                break;
            case Phase.Evolving:
                if (!c.Acks.TryGetValue(_seq, out var evolved)) break;
                if (evolved.Status != CommandStatus.Ok) return Fail($"evolve rejected: {evolved.Status} {evolved.Error}");
                if (Worker(_ritual.Treant) is not { Stage: "sapling", EligibleStage: "" } || c.Inventory.GetValueOrDefault("rich_mulch") > 0) break;
                _seq = s.Send(new FitPartIntent { WorkerId = _ritual.Golem, Part = "brass_core", Slot = 0 }, "Fit part");
                _phase = Phase.Fitting;
                break;
            case Phase.Fitting:
                if (!c.Acks.TryGetValue(_seq, out var fitted)) break;
                if (fitted.Status != CommandStatus.Ok) return Fail($"fit part rejected: {fitted.Status} {fitted.Error}");
                if (Worker(_ritual.Golem)?.Parts.FirstOrDefault() != "brass_core") break;
                _wait = _frames + 5;
                _phase = Phase.ShrineSettle;
                break;
            case Phase.ShrineSettle:
                if (_frames < _wait) break;
                if (hud.OpenKind != PanelKind.Shrine) return Fail("shrine panel closed after the rituals");
                hud.Close();
                if (s.SoloWorld is not { } world || !world.TryGetEntity(new EntityId(c.PlayerEntityId), out var player))
                    return Fail("smoke needs a solo player entity");
                PlayerMasteries.AddXp(s.Db, player, MasteryIds.Farming, 450);
                if (PickFarmObjectTile() is not { } foTile) return Fail("no free tile for sprinkler_basic");
                _farmObjectTile = foTile;
                _seq = s.Send(new PlaceFarmObjectIntent { Def = "sprinkler_basic", X = foTile.X, Y = foTile.Y }, "Place farm object");
                _phase = Phase.PlacingFarmObject;
                break;
            case Phase.PlacingFarmObject:
                if (!c.Acks.TryGetValue(_seq, out var placed)) break;
                if (placed.Status != CommandStatus.Ok) return Fail($"place sprinkler_basic rejected: {placed.Status} {placed.Error}");
                if (!c.FarmObjects.Any(fo => fo.Def == "sprinkler_basic" && fo.X == _farmObjectTile.X && fo.Y == _farmObjectTile.Y)) break;
                hud.Open(PanelKind.FarmObjects, 0);
                _wait = _frames + 2;
                _phase = Phase.FarmObjectSettle;
                break;
            case Phase.FarmObjectSettle:
                if (_frames < _wait) break;
                if (hud.OpenKind != PanelKind.FarmObjects) return Fail("farm objects panel closed itself");
                if (!hud.PanelButtons.Any(b => b.Text.StartsWith("Sprinkler") && !b.Disabled))
                    return Fail("sprinkler_basic button missing or disabled at Farming Lv4");
                if (!hud.PanelButtons.Any(b => b.Text.StartsWith("Rune Sprinkler") && b.Disabled))
                    return Fail("sprinkler_advanced button should be disabled at Farming Lv4");
                if (!hud.PanelButtons.Any(b => b.Text.StartsWith("Sawmill") && b.Disabled))
                    return Fail("sawmill station button should be disabled at Logging Lv1");
                hud.Close();
                if (s.SoloWorld is not { } bridgeWorld || !bridgeWorld.TryGetEntity(new EntityId(c.PlayerEntityId), out var bridgePlayer))
                    return Fail("smoke needs a solo player entity for bridge");
                PlayerMasteries.AddXp(s.Db, bridgePlayer, MasteryIds.Logging, 450);
                if (PickFarmObjectTile() is not { } brTile) return Fail("no free tile for bridge");
                _bridgeTile = brTile;
                bridgeWorld.SetTile(brTile.X, brTile.Y, new Tile(TerrainKinds.River, 0));
                _seq = s.Send(new PlaceFarmObjectIntent { Def = "bridge", X = brTile.X, Y = brTile.Y }, "Place bridge");
                _phase = Phase.PlacingBridge;
                break;
            case Phase.PlacingBridge:
                if (!c.Acks.TryGetValue(_seq, out var bridgeAck)) break;
                if (bridgeAck.Status != CommandStatus.Ok) return Fail($"place bridge rejected: {bridgeAck.Status} {bridgeAck.Error}");
                if (!c.Chunks.TryGetValue(ChunkCoord.FromTile(_bridgeTile.X, _bridgeTile.Y), out var brChunk)) break;
                var brIdx = (_bridgeTile.Y % WorldConstants.ChunkSize) * WorldConstants.ChunkSize + (_bridgeTile.X % WorldConstants.ChunkSize);
                if (brChunk.Cells[brIdx].Kind != TerrainKinds.Bridge) break;
                GD.Print($"SMOKE OK (season {view.CurrentSeason}, frames={_frames}, tilled {_tillTile}, bought seeds, unlocked town_ledger, farmhouse roof lifted and closed, bed respawn, blacksmith arrived, shop and favor card answered, area tools tapped/tilled/planted/watered at {Aim}, merchant HUD, shrine evolve and fit, placed sprinkler_basic at {_farmObjectTile}, placed bridge at {_bridgeTile}, {c.Sites.Count} sites, {c.ResourceNodes.Count} nodes)");
                return 0;
        }
        return null;
    }

    private WorkerSnapshot? Worker(ulong id) => s.Client.Workers.FirstOrDefault(w => w.Id == id);

    private (int X, int Y)? PickFarmObjectTile()
    {
        var c = s.Client;
        for (var dy = -2; dy <= 2; dy++)
            for (var dx = -2; dx <= 2; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                var x = c.TileX + dx;
                var y = c.TileY + dy;
                if (!World.InBounds(x, y)) continue;
                if (!c.Chunks.TryGetValue(ChunkCoord.FromTile(x, y), out var chunk)) continue;
                var idx = y % WorldConstants.ChunkSize * WorldConstants.ChunkSize + x % WorldConstants.ChunkSize;
                var tile = chunk.Cells[idx];
                if (tile.Cave || tile.Indoor || !s.Db.IsBuildable(tile.Kind)) continue;
                if (chunk.Crops.ContainsKey(idx)) continue;
                if (c.ResourceNodes.Any(n => n.X == x && n.Y == y)) continue;
                if (c.Buildings.Any(b => ConstructionView.Area(b, s.Db) is { } a && a.Contains(x, y))) continue;
                if (Interaction.At(c, s.Db, x, y) is not null) continue;
                if ((x, y) == (Landmarks.GroveShrineX, Landmarks.GroveShrineY)) continue;
                return (x, y);
            }
        return null;
    }

    /// <summary>Hands the smoke player upgraded tools on the integrated server (the bars would take days), then buys a seed so they replicate.</summary>
    private string? EquipAreaTools()
    {
        if (s.SoloWorld is not { } world || !world.TryGetEntity(new EntityId(s.Client.PlayerEntityId), out var player)) return "no solo player entity";
        player.Data ??= new JsonObject();
        player.Data[PlayerTools.DataKey] = new JsonObject
        {
            ["hoe"] = new JsonObject { ["tier"] = "copper" },
            ["watering_can"] = new JsonObject { ["tier"] = "iron" },
        };
        s.Send(new BuyItemIntent { Item = "wheat_seed", N = 1 }, "Buy");
        return null;
    }

    /// <summary>An aim two tiles above or below the player whose vertical three-tile line can all be tilled.</summary>
    private (int X, int Y)? PickFurrow()
    {
        var c = s.Client;
        foreach (var dx in new[] { 0, 1, -1 })
            foreach (var dy in new[] { 2, -2 })
            {
                var aim = (X: c.TileX + dx, Y: c.TileY + dy);
                var area = AreaTools.Preview(c, s.Db, AreaAction.Till, null, aim, (c.TileX, c.TileY));
                if (area.Count == 3 && area.All(t => t.X == aim.X && t.State == AreaTileState.Ok)) return aim;
            }
        return null;
    }

    /// <summary>Tests the replicated tile (and crop, if any) at position 0..2 of the line; 1 is the aimed tile.</summary>
    private bool Furrow(int n, Func<Tile, CropEntry?, bool> test)
    {
        var (x, y) = (Aim!.Value.X, Aim.Value.Y - 1 + n);
        if (!s.Client.Chunks.TryGetValue(ChunkCoord.FromTile(x, y), out var chunk)) return false;
        var i = y % WorldConstants.ChunkSize * WorldConstants.ChunkSize + x % WorldConstants.ChunkSize;
        return test(chunk.Cells[i], chunk.Crops.GetValueOrDefault(i));
    }

    private bool WholeFurrow(Func<Tile, CropEntry?, bool> test) => Furrow(0, test) && Furrow(1, test) && Furrow(2, test);

    /// <summary>Presses, waits for a full charge, releases once; <paramref name="done"/> turns true when that one command is acked Ok.</summary>
    private string? Hold(out bool done)
    {
        done = false;
        if (_areaSeq is null)
        {
            if (!_holding) { _holding = true; return main.PressTool(Aim!.Value) is null ? null : "sent a command on press"; }
            if (!main.ChargeReady) return null;
            _holding = false;
            _areaSeq = main.ReleaseTool();
            return _areaSeq is null ? $"release sent nothing ({s.LastMessage})" : null;
        }
        return AreaAck(out done);
    }

    private string? AreaAck(out bool ok)
    {
        ok = false;
        if (_areaSeq is not { } seq || !s.Client.Acks.TryGetValue(seq, out var ack)) return null;
        if (ack.Status != CommandStatus.Ok) return $"{ack.Status} {ack.Error}";
        ok = true;
        return null;
    }

    /// <summary>Finishes the Smithy ruin straight on the integrated server's world (building it for real would take days).</summary>
    private string? FinishSmithy()
    {
        if (s.SoloWorld is not { } world) return "smoke needs a solo session";
        if (Construction.Sites(world).FirstOrDefault(e => e.Def == "landmark_smithy") is not { } site) return "no smithy ruin in a new world";
        var def = s.Db.Buildings[site.Def!];
        var bill = new Inventory();
        foreach (var (item, n) in def.Materials) bill.Add(s.Db, item, n);
        world.Treasury += def.CharterFee;
        if (!Construction.Start(world, s.Db, site).Ok || !Construction.Deliver(s.Db, site, bill).Ok
            || !Construction.AddWork(world, s.Db, site, def.BuildWorkUnits).Completed) return "could not finish the smithy";
        return null;
    }

    private string? VerifyAtlasCoverage()
    {
        foreach (var req in SpriteCatalog.Required(s.Db))
        {
            if (!sprites.Has(req.Key))
                return $"missing sprite in client atlas: {req.Key}";
            foreach (var anim in req.Animations)
                if (!sprites.Has(req.Key, anim))
                    return $"missing animation '{anim}' for sprite '{req.Key}' in client atlas";
        }
        return null;
    }

    private static int Fail(string why)
    {
        GD.Print($"SMOKE FAIL: {why}");
        return 1;
    }
}
