namespace Farm.Sim.Logistics;

internal static partial class JobBoard
{
    /// <summary>
    /// Cave light eligibility (ADR-008 §3): diurnal species (<c>day</c>) may only take jobs on lit cave tiles;
    /// nocturnal (<c>night</c>) and constructs (<c>24_7</c>) work anywhere in caves.
    /// </summary>
    public static bool LightOk(Snapshot snap, WorkerInfo w, int x, int y) =>
        w.Species.Schedule != "day"
        || !snap.World.GetTile(x, y).Cave
        || Lights.IsLit(snap.LightSources, x, y, snap.Tick);

    private static bool StopsLit(Snapshot snap, WorkerInfo w, JobState job)
    {
        foreach (var stop in job.Stops)
        {
            int sx, sy;
            if (stop.Entity.IsValid)
            {
                if (!snap.World.TryGetEntity(stop.Entity, out var e)) return false;
                (sx, sy) = (e.X, e.Y);
            }
            else
            {
                (sx, sy) = (stop.X, stop.Y);
            }
            if (!LightOk(snap, w, sx, sy)) return false;
        }
        return true;
    }

    /// <summary>Free, reserved <c>tend_light</c> offers for lanterns below their tend threshold (exempt from the cave light filter).</summary>
    private static IEnumerable<Offer> LightOffers(Snapshot snap, WorkerInfo w)
    {
        var workType = w.Species.Capabilities.ContainsKey("tend_light") ? "tend_light" : "tend";
        foreach (var src in snap.LightSources)
        {
            if (!Lights.NeedsTending(src.Def, src.TendedTick, snap.Tick)) continue;
            var key = Keys.Light(src.Entity.Id);
            if (snap.Res.Get(key) > 0) continue;
            yield return new Offer
            {
                WorkType = workType,
                Envs = [EnvAt(snap.World, src.Entity.X, src.Entity.Y)],
                Dist = Snapshot.Manhattan(w.Entity.X, w.Entity.Y, src.Entity.X, src.Entity.Y),
                Job = new JobState
                {
                    Kind = JobKind.TendLight,
                    WorkType = workType,
                    Key = key,
                    Stops = [new Stop { Action = StopAction.TendLight, Entity = src.Entity.Id, Units = src.Def.WorkUnits }],
                },
                Wants = [(key, 1, 1)],
            };
        }
    }
}
