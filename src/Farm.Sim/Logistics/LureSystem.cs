using Farm.Sim.Content;

namespace Farm.Sim.Logistics;

/// <summary>
/// Deterministic hourly lure system (ADR-003 "Lure Rule"). At each in-game hour boundary inside the rule's time band, an
/// unclaimed habitat whose lure items are stocked starts a dwell; if the conditions hold for the whole dwell (default one
/// hour) the creature spawns at the map edge, walks to the habitat and claims it (consuming the lure items on arrival). Any
/// break in the conditions resets the timer. Timers live in <see cref="HabitatState"/> and are saved. No RNG.
/// </summary>
public sealed class LureSystem(ContentDatabase db, LogisticsEngine engine) : ISimSystem
{
    /// <summary>How often (ticks) a running dwell is re-validated between the hourly boundaries.</summary>
    public const int RecheckTicks = 20;

    public SimPhase Phase => SimPhase.Events;

    public void Update(World world, in TickContext ctx)
    {
        var now = world.Clock.TickCount;
        var prev = now - ctx.Steps;
        var boundary = now / WorldClock.TicksPerHour != prev / WorldClock.TicksPerHour;
        if (!boundary && now / RecheckTicks == prev / RecheckTicks) return;

        var rules = db.LureRules.Values.OrderBy(r => r.Id, StringComparer.Ordinal).ToList();
        var dwell = (long)db.Config.LureDwellHours * WorldClock.TicksPerHour;
        foreach (var hab in Habitats.All(world).ToList())
        {
            var rule = rules.FirstOrDefault(r => r.RequiresHabitat == hab.Def);
            if (rule is null) continue;
            var hs = Habitats.GetState(hab);

            // Self-heal stale links (occupant/arriving creature no longer exists).
            if (hs.Occupant.IsValid && !world.TryGetEntity(hs.Occupant, out _)) { hs.Occupant = EntityId.None; Habitats.SetState(hab, hs); }
            if (hs.Arriving.IsValid && !world.TryGetEntity(hs.Arriving, out _)) { hs.Arriving = EntityId.None; Habitats.SetState(hab, hs); }
            if (hs.Occupant.IsValid || hs.Arriving.IsValid) continue;

            var valid = TimeBands.Matches(TimeBands.Parse(rule.TimeBand), world.Clock.Band)
                && rule.RequiresStocked.All(r => UnreservedCount(world, r.Item) >= r.N);
            if (!valid)
            {
                if (hs.DwellStartTick >= 0) { hs.DwellStartTick = -1; Habitats.SetState(hab, hs); }
                continue;
            }
            if (hs.DwellStartTick < 0)
            {
                if (boundary) { hs.DwellStartTick = now; Habitats.SetState(hab, hs); }
                continue;
            }
            if (now - hs.DwellStartTick < dwell) continue;
            Spawn(world, hab, hs, rule);
        }
    }

    /// <summary>True while a lure is in flight or could start one (used to keep a bills-and-projects offline run going).</summary>
    public bool HasPendingLure(World world)
    {
        foreach (var hab in Habitats.All(world))
        {
            var rule = db.LureRules.Values.OrderBy(r => r.Id, StringComparer.Ordinal).FirstOrDefault(r => r.RequiresHabitat == hab.Def);
            if (rule is null) continue;
            var hs = Habitats.GetState(hab);
            if (hs.Occupant.IsValid) continue;
            if (hs.Arriving.IsValid || hs.DwellStartTick >= 0) return true;
            if (TimeBands.Matches(TimeBands.Parse(rule.TimeBand), world.Clock.Band) && rule.RequiresStocked.All(r => UnreservedCount(world, r.Item) >= r.N)) return true;
        }
        return false;
    }

    private int UnreservedCount(World world, string item)
    {
        var total = 0;
        foreach (var z in Stockpiles.All(world))
            total += Math.Max(0, Stockpiles.GetState(z).Items.Count(item) - engine.Reservations.Get(Keys.Src(z.Id, item)));
        return total;
    }

    private void Spawn(World world, Entity hab, HabitatState hs, LureRuleDef rule)
    {
        var worker = Workers.Spawn(world, db, rule.Species, 0, hab.Y); // map edge (west), level with the habitat
        var ws = Workers.GetState(worker);
        ws.Activity = Activities.Arriving;
        ws.Job = new JobState
        {
            Kind = JobKind.Arrive, Key = $"arrive:{worker.Id}",
            Stops = [new Stop { Action = StopAction.Claim, Entity = hab.Id }],
        };
        Workers.SetState(worker, ws);
        hs.Arriving = worker.Id;
        hs.DwellStartTick = -1;
        Habitats.SetState(hab, hs);
        world.Ledger.Add(new LedgerEntry(world.Clock.TickCount, LedgerKinds.Lure, $"{rule.Species} lured to {hab.Def} #{hab.Id}.", rule.Species, 1));
        engine.NotifyWorkerAdded();
    }
}
