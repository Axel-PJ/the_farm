using Farm.Sim.Construction;

namespace Farm.Sim.Logistics;

internal static partial class JobBoard
{
    /// <summary>
    /// Construction offers (ADR-006): sites are stockpile sinks with a fixed bill, so missing materials are plain haul jobs from the
    /// nearest stocked zone (claims on <see cref="Keys.Site"/> keep two workers from over-delivering); a fully stocked site posts
    /// <c>build</c> jobs that accrue work units in fixed chunks.
    /// </summary>
    private static IEnumerable<Offer> SiteOffers(Snapshot snap, WorkerInfo w, int carry)
    {
        var res = snap.Res;
        foreach (var site in snap.Sites)
        {
            if (!site.State.Started) continue;
            var siteEnv = EnvAt(snap.World, site.Entity.X, site.Entity.Y);
            var missing = Construction.Construction.Missing(site.Def, site.State);
            foreach (var m in missing)
            {
                var want = m.N - res.Get(Keys.Site(site.Entity.Id, m.Item));
                if (want <= 0) continue;
                var src = snap.Zones
                    .Where(z => z.State.Items.Count(m.Item) - res.Get(Keys.Src(z.Entity.Id, m.Item)) > 0)
                    .OrderBy(z => Snapshot.Manhattan(z.Entity.X, z.Entity.Y, site.Entity.X, site.Entity.Y)).ThenBy(z => z.Entity.Id.Value)
                    .FirstOrDefault();
                if (src is null) continue;
                var unreserved = src.State.Items.Count(m.Item) - res.Get(Keys.Src(src.Entity.Id, m.Item));
                var n = Math.Min(Math.Min(want, carry), unreserved);
                if (n <= 0) continue;
                yield return new Offer
                {
                    Job = HaulJob(src.Entity, site.Entity, m.Item, n), WorkType = "haul",
                    Envs = [EnvAt(snap.World, src.Entity.X, src.Entity.Y), siteEnv],
                    Dist = Snapshot.Manhattan(w.Entity.X, w.Entity.Y, src.Entity.X, src.Entity.Y),
                    Wants =
                    [
                        (Keys.Src(src.Entity.Id, m.Item), n, src.State.Items.Count(m.Item)),
                        (Keys.Site(site.Entity.Id, m.Item), n, m.N),
                    ],
                };
            }
            if (missing.Count > 0) continue;
            var left = Construction.Construction.RemainingWork(site.Def, site.State);
            if (left <= 0) continue;
            yield return new Offer
            {
                WorkType = "build", Envs = [siteEnv],
                Dist = Snapshot.Manhattan(w.Entity.X, w.Entity.Y, site.Entity.X, site.Entity.Y),
                Job = new JobState
                {
                    Kind = JobKind.Build, WorkType = "build", Key = $"build:{site.Entity.Id}",
                    Stops = [new Stop { Action = StopAction.Build, Entity = site.Entity.Id, Units = Math.Min(Construction.Construction.BuildChunkUnits, left) }],
                },
                Wants = [(Keys.Build(site.Entity.Id), 1, Construction.Construction.BuildSlots)],
            };
        }
    }
}
