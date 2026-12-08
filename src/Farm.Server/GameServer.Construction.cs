using Farm.Protocol;
using Farm.Sim;
using Farm.Sim.Construction;
using Con = Farm.Sim.Construction.Construction;

namespace Farm.Server;

/// <summary>M2 Step 3 server side: blueprint placement, hands-on delivery/building, cancel refunds, bed sleep and respawn.</summary>
public sealed partial class GameServer
{
    private List<(ChunkCoord C, SiteSnapshot S)>? _siteCache;
    private List<(ChunkCoord C, BedSnapshot S)>? _bedCache;

    private void ResetConstructionCache() { _siteCache = null; _bedCache = null; }

    private bool TryFindSite(Session s, CommandMsg msg, ulong id, out Entity site)
    {
        site = null!;
        if (!World.TryGetEntity(new EntityId(id), out var e) || !Con.IsSite(e))
        { Ack(s, msg.ClientSeq, CommandStatus.Invalid, "Unknown construction site."); return false; }
        var st = Con.GetState(e);
        if (DistanceTo(s, e.X, e.Y, st.W, st.H) > _opt.InteractRange)
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Too far away."); return false; }
        site = e;
        return true;
    }

    private void Reply(Session s, CommandMsg msg, ConstructionResult r)
    {
        if (!r.Ok) { Ack(s, msg.ClientSeq, CommandStatus.Rejected, r.Status.ToString()); return; }
        PersistInventory(s);
        SendInventory(s);
        Ack(s, msg.ClientSeq, CommandStatus.Ok);
    }

    private void PlaceSite(Session s, CommandMsg msg, PlaceSiteIntent t)
    {
        if (!_db.Buildings.TryGetValue(t.Def ?? "", out var def) || def.IsLandmark || !World.InBounds(t.X, t.Y))
        { Ack(s, msg.ClientSeq, CommandStatus.Invalid, "Unknown building or bad position."); return; }
        if (DistanceTo(s, t.X, t.Y, def.Footprint[0], def.Footprint[1]) > _opt.InteractRange)
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Too far away."); return; }
        if (!CheckMasteryUnlock(s.Player!, t.Def!, out var lockError))
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, lockError); return; }
        if (Con.Sites(World).Count() >= _opt.MaxSites)
        { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Construction site limit reached."); return; }
        Reply(s, msg, Con.Place(World, _db, t.Def!, t.X, t.Y));
    }

    private void SiteCommand(Session s, CommandMsg msg, ulong id, Func<Entity, ConstructionResult> op)
    {
        if (!TryFindSite(s, msg, id, out var site)) return;
        Reply(s, msg, op(site));
    }

    private void StartSite(Session s, CommandMsg msg, StartSiteIntent t) =>
        SiteCommand(s, msg, t.SiteId, site => Con.Start(World, _db, site));

    private void DeliverToSite(Session s, CommandMsg msg, SiteDeliverIntent t) =>
        SiteCommand(s, msg, t.SiteId, site => Con.Deliver(_db, site, s.Inventory));

    private void BuildSite(Session s, CommandMsg msg, SiteBuildIntent t) =>
        SiteCommand(s, msg, t.SiteId, site => Con.AddWork(World, _db, site, _opt.HandBuildUnits));

    private void CancelSite(Session s, CommandMsg msg, CancelSiteIntent t) =>
        SiteCommand(s, msg, t.SiteId, site => Con.Cancel(World, _db, site, s.Inventory));

    /// <summary>Sleeping needs a bed within reach once the world has any bed (worlds without beds keep the M1 behaviour).</summary>
    private bool TryBedSleep(Session s, out string why)
    {
        why = "";
        if (!Beds.All(World).Any()) return true;
        var p = s.Player!;
        var bed = Beds.All(World).Where(b => Beds.InRange(b, p.X, p.Y, _opt.InteractRange)).OrderBy(b => b.Id.Value).FirstOrDefault();
        if (bed is null) { why = "Find a bed to sleep in."; return false; }
        p.Data!["bed"] = bed.Id.Value; // remembered as this player's respawn point
        return true;
    }

    /// <summary>The player's respawn tile: their remembered bed, else the nearest bed; null when the world has no bed.</summary>
    public (int X, int Y)? RespawnPoint(Entity player)
    {
        if (player.Data?["bed"]?.GetValue<ulong>() is { } id && World.TryGetEntity(new EntityId(id), out var remembered) && Beds.IsBed(remembered))
            return Beds.RespawnTile(remembered);
        return Beds.Nearest(World, player.X, player.Y) is { } b ? Beds.RespawnTile(b) : null;
    }

    private void Respawn(Session s, CommandMsg msg)
    {
        if (RespawnPoint(s.Player!) is not { } at) { Ack(s, msg.ClientSeq, CommandStatus.Rejected, "No bed to return to."); return; }
        DismountSessionCart(s);
        const int Sub = WorldConstants.SubTile;
        s.PosX = at.X * Sub + Sub / 2;
        s.PosY = at.Y * Sub + Sub / 2;
        s.FracX = s.FracY = 0;
        s.MoveQueue.Clear();
        s.Sleeping = false;
        SyncPosition(s);
        Ack(s, msg.ClientSeq, CommandStatus.Ok);
    }

    private (List<SiteSnapshot> Sites, List<BedSnapshot> Beds) ConstructionSnapshots(HashSet<ChunkCoord> interest)
    {
        if (_siteCache is null)
        {
            _siteCache = [];
            foreach (var e in Con.Sites(World))
            {
                if (!Con.TryGetDef(_db, e, out var def)) continue;
                var st = Con.GetState(e);
                _siteCache.Add((ChunkCoord.FromTile(e.X, e.Y), new SiteSnapshot
                {
                    Id = e.Id.Value, Def = e.Def!, X = e.X, Y = e.Y, W = st.W, H = st.H, Started = st.Started,
                    Missing = Con.Missing(def, st).Select(m => new ItemCount { Item = m.Item, N = m.N }).ToList(),
                    ProgressPercent = (int)Math.Clamp(st.Progress / def.BuildWorkUnits * 100, 0, 100),
                    CharterFee = st.Started ? 0 : def.CharterFee,
                }));
            }
        }
        _bedCache ??= Beds.All(World).Select(b => (ChunkCoord.FromTile(b.X, b.Y), new BedSnapshot { Id = b.Id.Value, X = b.X, Y = b.Y })).ToList();
        return (_siteCache.Where(x => interest.Contains(x.C)).Select(x => x.S).ToList(), _bedCache.Where(x => interest.Contains(x.C)).Select(x => x.S).ToList());
    }

    private List<BuildingSnapshot> BuildingSnapshots(HashSet<ChunkCoord> interest) =>
        World.Entities.Where(e => Con.IsBuilding(e) && interest.Contains(ChunkCoord.FromTile(e.X, e.Y)))
            .Select(e => new BuildingSnapshot { Id = e.Id.Value, Def = e.Def!, X = e.X, Y = e.Y }).ToList();
}
