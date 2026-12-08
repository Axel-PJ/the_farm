using System.Text.Json;
using System.Text.Json.Nodes;
using Farm.Sim.Content;

namespace Farm.Sim.Stations;

/// <summary>The recipe currently being worked at a station and its accumulated work units.</summary>
public sealed class ActiveRun
{
    public string Recipe { get; set; } = "";
    public double Progress { get; set; }
    /// <summary>Bill that started this run (0 = hands-on); lets the Living Logistics engine resume and count runs.</summary>
    public EntityId Bill { get; set; }
    /// <summary>Player entity that started a hands-on run (0 for worker/bill runs); receives cooking XP and quality roll.</summary>
    public EntityId Starter { get; set; }
}

/// <summary>Runtime state of a placed workstation (ADR-003 "Workstation (placed)"). Stored in <see cref="Entity.Data"/>.</summary>
public sealed class WorkstationState
{
    public Inventory Input { get; set; } = new();
    public Inventory Output { get; set; } = new();
    public ActiveRun? Run { get; set; }
    public double Fuel { get; set; }
    public List<EntityId> Workers { get; set; } = [];
    public List<Logistics.Bill> Bills { get; set; } = [];
}

/// <summary>Read/write bridge between a workstation <see cref="Entity"/> and its typed <see cref="WorkstationState"/>.</summary>
public static class Workstations
{
    public const string EntityKind = "workstation";

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    public static bool IsStation(Entity e) => e.Kind == EntityKind && e.Def is not null;

    public static WorkstationState GetState(Entity e)
    {
        if (!IsStation(e)) throw new ArgumentException($"Entity {e.Id} is not a workstation.", nameof(e));
        return e.Data is null ? new WorkstationState() : e.Data.Deserialize<WorkstationState>(Json) ?? new WorkstationState();
    }

    public static void SetState(Entity e, WorkstationState state) =>
        e.Data = (JsonObject)JsonSerializer.SerializeToNode(state, Json)!;

    public static IEnumerable<Entity> All(World world) => world.Entities.Where(IsStation);

    /// <summary>Footprint-checked placement (top-left anchor). Returns null when out of bounds, overlapping another station, or the footprint's indoor flag contradicts the station's environment.</summary>
    public static Entity? Place(World world, ContentDatabase db, string defId, int x, int y)
    {
        if (!db.Workstations.TryGetValue(defId, out var def)) throw new ArgumentException($"Unknown workstation '{defId}'.", nameof(defId));
        var (w, h) = (def.Size[0], def.Size[1]);
        if (!World.InBounds(x, y) || !World.InBounds(x + w - 1, y + h - 1)) return null;
        if (Logistics.Landmarks.Blocks(world, x, y, w, h)) return null;
        if (Farming.FarmObjects.Blocks(world, x, y, w, h)) return null;
        if (Logistics.Rails.Blocks(world, x, y, w, h)) return null;
        if (!db.CanBuildOn(world, x, y, w, h)) return null;
        foreach (var other in All(world))
        {
            var od = db.Workstations[other.Def!];
            if (x < other.X + od.Size[0] && other.X < x + w && y < other.Y + od.Size[1] && other.Y < y + h) return null;
        }
        // Environment = cave, else indoor, else outdoor (Tile.Environment). A station never straddles two environments,
        // even a multi-environment one, and must be allowed in the footprint's environment.
        var env = world.GetTile(x, y).Environment;
        for (var ty = y; ty < y + h; ty++)
            for (var tx = x; tx < x + w; tx++)
            {
                if (world.GetTile(tx, ty).Environment != env) return null;
                if (!def.AllowsEnvironment(env)) return null; // multi-environment stations fit any of their environments
            }
        if (Construction.Construction.BlocksFootprint(world, x, y, w, h)) return null; // not on top of a construction site
        var e = world.Spawn(EntityKind, defId, x, y);
        SetState(e, new WorkstationState { Fuel = 0 });
        return e;
    }

    /// <summary>True when the world tile lies inside the station's footprint.</summary>
    public static bool Covers(ContentDatabase db, Entity e, int tx, int ty)
    {
        var d = db.Workstations[e.Def!];
        return tx >= e.X && ty >= e.Y && tx < e.X + d.Size[0] && ty < e.Y + d.Size[1];
    }

    public static bool AssignWorker(ContentDatabase db, Entity e, EntityId worker)
    {
        var st = GetState(e);
        if (st.Workers.Contains(worker) || st.Workers.Count >= db.Workstations[e.Def!].WorkerSlots) return false;
        st.Workers.Add(worker);
        SetState(e, st);
        return true;
    }

    public static bool UnassignWorker(Entity e, EntityId worker)
    {
        var st = GetState(e);
        if (!st.Workers.Remove(worker)) return false;
        SetState(e, st);
        return true;
    }
}
