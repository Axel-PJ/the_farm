using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Stations;

namespace Farm.Sim.Logistics;

internal sealed record StationInfo(Entity Entity, WorkstationDef Def, WorkstationState State);
internal sealed record StockInfo(Entity Entity, StockpileState State);
internal sealed record StopInfo(Entity Entity, RailStopState State);
internal sealed record SiteInfo(Entity Entity, BuildingDef Def, Construction.SiteState State);
internal sealed record WorkerInfo(Entity Entity, WorkerState State, SpeciesDef Species);

/// <summary>
/// Typed read-only view of the logistics entities, built once per assignment pass (inventories don't change while jobs are
/// only being claimed). Reservations are always read live from the <see cref="Reservations"/> table.
/// </summary>
internal sealed class Snapshot
{
    private readonly Dictionary<EntityId, StockInfo> _stockIndex = [];
    private readonly Dictionary<EntityId, StopInfo> _stopIndex = [];
    private List<(int X, int Y, CropState Crop, CropDef Def)>? _crops;

    public Snapshot(World world, ContentDatabase db, Reservations res, TimeBand? band = null, long? tick = null)
    {
        World = world; Db = db; Res = res; Band = band ?? world.Clock.Band; Tick = tick ?? world.Clock.TickCount;
        foreach (var e in world.Entities)
        {
            if (Workstations.IsStation(e) && db.Workstations.TryGetValue(e.Def!, out var wd))
                Stations.Add(new StationInfo(e, wd, Workstations.GetState(e)));
            else if (Stockpiles.IsStockpile(e))
            {
                var si = new StockInfo(e, Stockpiles.GetState(e));
                Zones.Add(si); _stockIndex[e.Id] = si;
            }
            else if (Workers.IsWorker(e) && db.Species.ContainsKey(e.Def!))
            {
                var ws = Workers.GetState(e);
                Crew.Add(new WorkerInfo(e, ws, WorkerStatsCalc.EffectiveSpecies(db, ws)));
            }
            else if (Habitats.IsHabitat(e)) HabitatEntities.Add(e);
            else if (Construction.Construction.IsSite(e) && db.Buildings.TryGetValue(e.Def!, out var bd))
                Sites.Add(new SiteInfo(e, bd, Construction.Construction.GetState(e)));
            else if (Rails.IsStop(e))
            {
                var si = new StopInfo(e, Rails.GetStop(e));
                Stops.Add(si); _stopIndex[e.Id] = si;
            }
        }
        LightSources.AddRange(Lights.Sources(world, db));
    }

    public World World { get; }
    public ContentDatabase Db { get; }
    public Reservations Res { get; }
    public TimeBand Band { get; }
    public long Tick { get; }
    public List<StationInfo> Stations { get; } = [];
    public List<StockInfo> Zones { get; } = [];
    public List<WorkerInfo> Crew { get; } = [];
    public List<Entity> HabitatEntities { get; } = [];
    public List<SiteInfo> Sites { get; } = [];
    public List<StopInfo> Stops { get; } = [];
    public List<LightSource> LightSources { get; } = [];

    public StockInfo? Stockpile(EntityId id) => _stockIndex.GetValueOrDefault(id);
    public StopInfo? RailStop(EntityId id) => _stopIndex.GetValueOrDefault(id);

    /// <summary>Stockpile stock of <paramref name="item"/> not already claimed by a job.</summary>
    public int UnreservedStock(string item)
    {
        var total = 0;
        foreach (var s in Zones) total += Math.Max(0, s.State.Items.Count(item) - Res.Get(Keys.Src(s.Entity.Id, item)));
        return total;
    }

    /// <summary>Ripe (harvestable now) and dry crops, in deterministic order. Computed lazily once per snapshot.</summary>
    public IReadOnlyList<(int X, int Y, CropState Crop, CropDef Def)> Crops
    {
        get
        {
            if (_crops is not null) return _crops;
            _crops = [];
            foreach (var (x, y, crop) in World.AllCrops())
                if (Db.Crops.TryGetValue(crop.CropId, out var def)) _crops.Add((x, y, crop, def));
            return _crops;
        }
    }

    public static int Manhattan(int ax, int ay, int bx, int by) => Math.Abs(ax - bx) + Math.Abs(ay - by);
}
