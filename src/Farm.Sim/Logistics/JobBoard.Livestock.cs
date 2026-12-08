using Farm.Sim.Livestock;

namespace Farm.Sim.Logistics;

internal static partial class JobBoard
{
    /// <summary>
    /// Generates <c>feed</c> and <c>collect</c> jobs from domesticated livestock for worker creatures (ADR-009).
    /// Troughs and Silos are normal stockpiles, so feed is picked up from any stockpile holding <c>def.FeedItem</c>
    /// and collected produce is dropped into the best stockpile.
    /// </summary>
    private static IEnumerable<Offer> LivestockOffers(Snapshot snap, WorkerInfo w)
    {
        var canHaul = w.Species.Capabilities.ContainsKey("haul");
        var canTend = w.Species.Capabilities.ContainsKey("tend");
        if (!canHaul && !canTend) yield break;

        var workType = canHaul ? "haul" : "tend";
        var carry = Math.Max(1, w.Species.Stats.Carry);

        foreach (var animal in LivestockSystem.All(snap.World))
        {
            var s = LivestockSystem.GetState(animal);
            if (s.Wild || !snap.Db.Livestock.TryGetValue(s.Species, out var def)) continue;

            // 1. Feed job when FedTicksRemaining <= LowFeedThresholdTicks
            if (s.FedTicksRemaining <= LivestockSystem.LowFeedThresholdTicks)
            {
                var feedKey = $"livestock_feed:{animal.Id.Value}";
                if (snap.Res.Get(feedKey) == 0)
                {
                    var src = snap.Zones
                        .Where(z => z.State.Items.Count(def.FeedItem) - snap.Res.Get(Keys.Src(z.Entity.Id, def.FeedItem)) > 0)
                        .OrderBy(z => Snapshot.Manhattan(z.Entity.X, z.Entity.Y, animal.X, animal.Y))
                        .ThenBy(z => z.Entity.Id.Value)
                        .FirstOrDefault();

                    if (src is not null)
                    {
                        var srcKey = Keys.Src(src.Entity.Id, def.FeedItem);
                        var srcCount = src.State.Items.Count(def.FeedItem);
                        yield return new Offer
                        {
                            WorkType = workType,
                            Envs = [EnvAt(snap.World, src.Entity.X, src.Entity.Y), EnvAt(snap.World, animal.X, animal.Y)],
                            Dist = Snapshot.Manhattan(w.Entity.X, w.Entity.Y, src.Entity.X, src.Entity.Y),
                            Job = new JobState
                            {
                                Kind = JobKind.FeedLivestock,
                                WorkType = workType,
                                Key = feedKey,
                                Stops =
                                [
                                    new Stop { Action = StopAction.PickUp, Entity = src.Entity.Id, Item = def.FeedItem, N = 1 },
                                    new Stop { Action = StopAction.FeedLivestock, Entity = animal.Id, Item = def.FeedItem, N = 1 },
                                ],
                            },
                            Wants = [(feedKey, 1, 1), (srcKey, 1, srcCount)],
                        };
                    }
                }
            }

            // 2. Collect job when StoredProduce > 0
            if (s.StoredProduce > 0)
            {
                var collectKey = $"livestock_collect:{animal.Id.Value}";
                if (snap.Res.Get(collectKey) == 0
                    && BestStockpile(snap, def.ProduceItem, animal.X, animal.Y, minRoom: 1) is { } dst)
                {
                    var roomKey = Keys.Room(dst.Zone.Entity.Id);
                    var rawRoom = Stockpiles.Room(snap.Db, dst.Zone.State, def.ProduceItem);
                    var availRoom = rawRoom - snap.Res.Get(roomKey);
                    var n = Math.Min(s.StoredProduce, Math.Min(carry, availRoom));
                    if (n > 0)
                    {
                        yield return new Offer
                        {
                            WorkType = workType,
                            Envs = [EnvAt(snap.World, animal.X, animal.Y), EnvAt(snap.World, dst.Zone.Entity.X, dst.Zone.Entity.Y)],
                            Dist = Snapshot.Manhattan(w.Entity.X, w.Entity.Y, animal.X, animal.Y),
                            Job = new JobState
                            {
                                Kind = JobKind.CollectLivestock,
                                WorkType = workType,
                                Key = collectKey,
                                Stops =
                                [
                                    new Stop { Action = StopAction.CollectLivestock, Entity = animal.Id, Item = def.ProduceItem, N = n },
                                    new Stop { Action = StopAction.DropOff, Entity = dst.Zone.Entity.Id, Item = def.ProduceItem, N = n },
                                ],
                            },
                            Wants = [(collectKey, 1, 1), (roomKey, n, rawRoom)],
                        };
                    }
                }
            }
        }
    }
}
