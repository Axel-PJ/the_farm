using Farm.Sim.Content;
using Farm.Sim.Farming;
using Farm.Sim.Masteries;
using Farm.Sim.Stations;

namespace Farm.Sim.Logistics;

/// <summary>
/// Living Logistics Engine (ADR-004): needs/upkeep, job assignment, worker movement and work. Registers one adapter per tick
/// phase (<see cref="SimPhase.NeedsUpkeep"/>, <see cref="SimPhase.JobAssign"/>, <see cref="SimPhase.WorkerMoveWork"/>,
/// <see cref="SimPhase.Stations"/>) plus the <see cref="LureSystem"/>. Coarse steps (fast-forward / offline) replay the same
/// logic tick by tick so behaviour is identical to real-time play.
/// </summary>
public sealed class LogisticsEngine
{
    /// <summary>Work units per tick at work_speed 1.0 (10 wu per real second at 20 Hz; GDD §5.4).</summary>
    public const double WorkUnitsPerTick = 0.5;
    /// <summary>Ticks between job-board scans while workers sit idle (a worker finishing a job triggers an immediate scan).</summary>
    public const int AssignIntervalTicks = 5;
    /// <summary>How long a failed offer (unreachable, vanished target...) is ignored.</summary>
    public const int FailCooldownTicks = 200;
    /// <summary>Ticks between keepsake scans (M2.5); a multiple of <see cref="AssignIntervalTicks"/>.</summary>
    public const int KeepsakeScanTicks = 100;
    private const int BillRefreshTicks = 20;
    private const int SelfCareRetryTicks = 20;

    private readonly ContentDatabase _db;
    private readonly FarmingSystem _farming;
    private readonly StationInteraction _stations;
    private readonly Dictionary<string, long> _failUntil = [];
    private readonly Dictionary<EntityId, PathRun> _runs = [];
    private readonly Dictionary<EntityId, long> _nextSelfCare = [];
    private readonly Dictionary<string, double> _fuelBurned = [];
    private readonly Dictionary<EntityId, BlockReason> _loggedBlock = [];
    private World? _ready;
    private bool _justFreed;
    private int _pathBudget;

    private sealed class PathRun
    {
        public GoalRect Goal;
        public int[] Path = [];
        public int Index;
    }

    public LogisticsEngine(ContentDatabase db, FarmingSystem farming)
    {
        _db = db;
        _farming = farming;
        _stations = new StationInteraction(db);
    }

    public Reservations Reservations { get; } = new();
    public Pathfinder Paths { get; } = new();
    /// <summary>World tick being simulated (derived from the clock, so it survives save/load and is exact inside coarse steps).</summary>
    public long Tick { get; internal set; }
    public LureSystem Lures => _lures ??= new LureSystem(_db, this);
    private LureSystem? _lures;

    /// <summary>Registers the engine's systems on the loop (call once per <see cref="TickLoop"/>).</summary>
    public void Install(TickLoop loop)
    {
        loop.AddSystem(new Adapter(this, SimPhase.NeedsUpkeep));
        loop.AddSystem(new Adapter(this, SimPhase.JobAssign));
        loop.AddSystem(new Adapter(this, SimPhase.WorkerMoveWork));
        loop.AddSystem(new Adapter(this, SimPhase.Stations));
        loop.AddSystem(Lures);
        loop.AddSystem(new EvolutionSystem(_db));
        loop.AddSystem(new Farm.Sim.Economy.SeasonalEconomySystem(_db));
        loop.AddSystem(new Farm.Sim.Livestock.LivestockTickSystem(_db));
    }

    private sealed class Adapter(LogisticsEngine eng, SimPhase phase) : ISimSystem
    {
        public SimPhase Phase => phase;

        public void Update(World world, in TickContext ctx)
        {
            if (ctx.Steps > 1)
            {
                // Coarse step: the first adapter replays Needs → Assign → Work per tick; the others have nothing to do.
                if (phase == SimPhase.NeedsUpkeep) eng.RunCoarse(world, ctx.Steps);
                else if (phase == SimPhase.Stations) eng.RefreshBills(world);
                return;
            }
            var band = world.Clock.Band;
            eng.Tick = world.Clock.TickCount;
            switch (phase)
            {
                case SimPhase.NeedsUpkeep: eng.NeedsPhase(world, band); break;
                case SimPhase.JobAssign: eng.AssignPhase(world, band); break;
                case SimPhase.WorkerMoveWork: eng.WorkPhase(world, band); break;
                case SimPhase.Stations:
                    if (eng.Tick % BillRefreshTicks == 0) eng.RefreshBills(world);
                    break;
            }
        }
    }

    private void RunCoarse(World world, int steps)
    {
        var tod = world.Clock.TickOfDay;
        for (var i = 1; i <= steps; i++)
        {
            var band = WorldClock.BandAt(((tod - steps + i) % WorldClock.TicksPerDay + WorldClock.TicksPerDay) % WorldClock.TicksPerDay);
            Tick = world.Clock.TickCount - steps + i;
            NeedsPhase(world, band);
            AssignPhase(world, band);
            WorkPhase(world, band);
        }
    }

    // =====================================================================================================
    // Public helpers
    // =====================================================================================================

    /// <summary>Block reasons for a station's bills using the live reservation table.</summary>
    public IReadOnlyList<(Bill Bill, BlockReason Reason)> BillReport(World world, Entity station)
    {
        var snap = new Snapshot(world, _db, Reservations);
        var info = snap.Stations.First(s => s.Entity.Id == station.Id);
        return info.State.Bills.Select(b => (b, BillRules.Evaluate(snap, info, b))).ToList();
    }

    /// <summary>
    /// Verifies the reservation invariants: the table equals the sum of all job claims, and exclusive claims
    /// (tiles, target workers, station slots) are never held more than once. Returns violations (empty = healthy).
    /// </summary>
    public IReadOnlyList<string> CheckInvariants(World world)
    {
        var problems = new List<string>();
        var sums = new Dictionary<string, int>();
        foreach (var e in Workers.All(world))
            foreach (var c in Workers.GetState(e).Job?.Claims ?? [])
                sums[c.Key] = sums.GetValueOrDefault(c.Key) + c.N;
        foreach (var (k, n) in sums)
        {
            if (Reservations.Get(k) != n) problems.Add($"table[{k}]={Reservations.Get(k)} but jobs hold {n}");
            if ((k.StartsWith("tile:") || k.StartsWith("worker:") || k.StartsWith("light:") || k.StartsWith("livestock_feed:") || k.StartsWith("livestock_collect:")) && n > 1) problems.Add($"{k} double-claimed ({n})");
            if (k.StartsWith("build:") && n > Construction.Construction.BuildSlots) problems.Add($"{k} over build slots ({n})");
            if (k.StartsWith("site:") && !SiteClaimWithinBill(world, k, n)) problems.Add($"{k} claims more than the building's bill ({n})");
            if (k.StartsWith("station:") && ulong.TryParse(k["station:".Length..], out var id)
                && world.TryGetEntity(new EntityId(id), out var st) && Workstations.IsStation(st) && n > _db.Workstations[st.Def!].WorkerSlots)
                problems.Add($"{k} over slot capacity ({n})");
        }
        foreach (var (k, n) in Reservations.Held)
            if (!sums.ContainsKey(k)) problems.Add($"table[{k}]={n} held by no job (leak)");
        foreach (var stop in Rails.AllStops(world))
        {
            var total = Rails.GetStop(stop).Items.Total;
            if (total > Rails.StopCapacity) problems.Add($"rail_stop {stop.Id} over capacity ({total})");
        }
        foreach (var cart in Rails.AllCarts(world))
        {
            var total = Rails.GetCart(cart).Cargo.Total;
            if (total > Rails.CartCapacity) problems.Add($"minecart {cart.Id} over capacity ({total})");
        }
        return problems;
    }

    /// <summary>A <c>site:&lt;id&gt;:&lt;item&gt;</c> claim may never exceed the bill's amount of that item (the site may be gone mid-job).</summary>
    private bool SiteClaimWithinBill(World world, string key, int n)
    {
        var parts = key.Split(':');
        if (parts.Length != 3 || !ulong.TryParse(parts[1], out var id)) return false;
        if (!world.TryGetEntity(new EntityId(id), out var site)) return true;
        return Construction.Construction.TryGetDef(_db, site, out var def) && def.Materials.TryGetValue(parts[2], out var need) && n <= need;
    }

    // =====================================================================================================
    // Phase: needs & upkeep
    // =====================================================================================================

    private void EnsureReady(World world)
    {
        if (ReferenceEquals(_ready, world)) return;
        _ready = world;
        _runs.Clear();
        Reservations.Rebuild(Workers.All(world).Select(e => Workers.GetState(e).Job).Where(j => j is not null)!);
    }

    private void NeedsPhase(World world, TimeBand band)
    {
        EnsureReady(world);
        Paths.Sync(world, _db);
        _pathBudget = _db.Config.PathRequestsPerTick;
        if (Tick % WorldClock.TicksPerHour == 0) FlushFuelBurn(world);
        foreach (var orphanId in Routes.Orphans(world))
            Routes.Delete(world, orphanId);
        foreach (var e in Workers.All(world).ToList())
        {
            var s = Workers.GetState(e);
            if (s.Job is { Route.IsValid: true } job
                && (!world.TryGetEntity(job.Route, out var re) || !Routes.IsRoute(re)))
            {
                EndJob(world, e, s, failed: true);
                Workers.SetState(e, s);
            }
        }
        foreach (var e in Workers.All(world).ToList()) NeedsFor(world, e, band);
    }

    private void NeedsFor(World world, Entity e, TimeBand band)
    {
        if (!_db.Species.TryGetValue(e.Def!, out var sp)) return;
        var cfg = _db.Config;
        var s = Workers.GetState(e);

        if (world.Clock.Day > s.LastAgedDay)
        {
            s.AgeDays += world.Clock.Day - s.LastAgedDay;
            s.LastAgedDay = world.Clock.Day;
        }
        if (sp.Kind == "organic") s.Need.Food = Math.Max(0, s.Need.Food - cfg.FoodDecayPerHour / WorldClock.TicksPerHour);
        s.Need.HabitatOk = HomeValid(world, e.Id, s.Home);
        if (!sp.Stages.Any(st => st.IsEvolution)) // evolving species change stage only through the Grove Shrine
            s.StageId = Workers.StageFor(sp, s.AgeDays, s.Need.Food >= cfg.EatThreshold, s.Need.HabitatOk);

        if (s.Errand is { } errand)
        {
            if (band == TimeBand.Night) errand.NightSeen = true;
            else if (band == TimeBand.Day && errand.NightSeen) ReturnFromErrand(world, e, s, errand);
        }
        else if (s.Job is null && s.Activity != Activities.Arriving)
        {
            SelfCare(world, e, sp, s, band);
        }
        Workers.SetState(e, s);
    }

    private void ReturnFromErrand(World world, Entity e, WorkerState s, ErrandState errand)
    {
        if (s.Job is not null) EndJob(world, e, s, failed: false);
        var loot = Errands.Roll(_db, world.Seed, e.Id, errand.DepartDay, world.Clock.DaysPerSeason);
        s.Errand = null;
        s.Activity = Activities.Idle;
        if (loot is null) return;

        s.Carry = loot;
        var itemName = _db.Items.TryGetValue(loot.Item, out var def) ? def.Name : loot.Item;
        world.Ledger.Add(new LedgerEntry(Tick, LedgerKinds.Errand, $"{s.Name} came back from the night with {loot.N} x {itemName}.", loot.Item, loot.N));

        foreach (var z in Stockpiles.All(world)
            .OrderBy(z => Snapshot.Manhattan(z.X, z.Y, e.X, e.Y))
            .ThenBy(z => z.Id.Value))
        {
            var st = Stockpiles.GetState(z);
            var rawRoom = Stockpiles.Room(_db, st, loot.Item);
            var freeRoom = rawRoom - Reservations.Get(Keys.Room(z.Id));
            if (freeRoom <= 0) continue;

            var claimN = Math.Min(loot.N, freeRoom);
            var job = new JobState
            {
                Kind = JobKind.ErrandReturn,
                WorkType = "haul",
                Key = $"errand_return:{e.Id}",
                Stops = [new Stop { Action = StopAction.DropOff, Entity = z.Id, Item = loot.Item, N = loot.N }],
            };
            if (Reservations.TryClaim(job, [(Keys.Room(z.Id), claimN, rawRoom), (Keys.In(z.Id, loot.Item), claimN, int.MaxValue)]))
            {
                Begin(s, job);
                return;
            }
        }
    }

    private static bool HomeValid(World world, EntityId worker, EntityId home) =>
        home.IsValid && world.TryGetEntity(home, out var h) && Habitats.IsHabitat(h) && Habitats.GetState(h).Occupant == worker;

    /// <summary>Between-jobs behaviours (ADR-004 "Needs System"): eat, refuel, go home. Not job-board jobs.</summary>
    private void SelfCare(World world, Entity e, SpeciesDef sp, WorkerState s, TimeBand band)
    {
        var cfg = _db.Config;
        var canRetry = Tick >= _nextSelfCare.GetValueOrDefault(e.Id);

        if (s.Carry is { } carried && carried.Item != StationInteraction.WaterItem && canRetry)
        {
            var left = carried.N - Stockpiles.StoreNearest(world, _db, e.X, e.Y, carried.Item, carried.N, carried.Quality);
            s.Carry = left > 0 ? carried with { N = left } : null;
            if (left > 0) _nextSelfCare[e.Id] = Tick + SelfCareRetryTicks;
            else _justFreed = true;
        }

        if (WorkerStatsCalc.EffectiveSpecies(_db, s).Upkeep.Power is { Item: { } fuelItem } pw && s.Fuel is { } fuel)
        {
            if (fuel <= 0) { s.Activity = Activities.IdleUnpowered; return; }
            if (fuel < pw.Tank * cfg.RefuelThreshold && canRetry)
            {
                var want = (int)Math.Floor(pw.Tank - fuel);
                var job = FindStockJob(world, e, JobKind.SelfRefuel, StopAction.Fill, [fuelItem], want);
                if (job is not null) { Begin(s, job); return; }
                _nextSelfCare[e.Id] = Tick + SelfCareRetryTicks;
            }
        }
        else if (sp.Kind == "organic")
        {
            if (s.Need.Food < cfg.EatThreshold)
            {
                if (canRetry)
                {
                    var job = FindStockJob(world, e, JobKind.Eat, StopAction.Eat, sp.Upkeep.Food, 1);
                    if (job is not null) { Begin(s, job); return; }
                    s.Napping = true; // no food in any stockpile: napping (reduced speed) until a meal arrives
                    _nextSelfCare[e.Id] = Tick + SelfCareRetryTicks;
                }
            }
            else s.Napping = false;
        }

        var onShift = JobBoard.OnShift(sp, band);
        if (!onShift && HomeValid(world, e.Id, s.Home) && s.Activity != Activities.Resting)
        {
            var home = world.TryGetEntity(s.Home, out var h) ? h : null;
            if (home is not null)
            {
                Begin(s, new JobState
                {
                    Kind = JobKind.GoHome, Key = $"home:{e.Id}",
                    Stops = [new Stop { Action = StopAction.Rest, Entity = home.Id }],
                });
                return;
            }
        }
        s.Activity = s.Napping ? Activities.Napping
            : s.Activity == Activities.Resting && !onShift ? Activities.Resting
            : Activities.Idle;
    }

    private static void Begin(WorkerState s, JobState job)
    {
        s.Job = job;
        s.Activity = Activities.Working;
    }

    /// <summary>Nearest stockpile holding an unreserved item from <paramref name="items"/>; builds a one-stop self-care job and claims it.</summary>
    private JobState? FindStockJob(World world, Entity e, JobKind kind, StopAction action, IReadOnlyList<string> items, int n)
    {
        foreach (var z in Stockpiles.All(world).OrderBy(z => Snapshot.Manhattan(z.X, z.Y, e.X, e.Y)).ThenBy(z => z.Id.Value))
        {
            var inv = Stockpiles.GetState(z).Items;
            foreach (var item in items)
            {
                var free = inv.Count(item) - Reservations.Get(Keys.Src(z.Id, item));
                if (free <= 0) continue;
                var take = Math.Min(n, free);
                var job = new JobState
                {
                    Kind = kind, Key = $"{kind}:{e.Id}", WorkType = "",
                    Stops = [new Stop { Action = action, Entity = z.Id, Item = item, N = take }],
                };
                if (Reservations.TryClaim(job, [(Keys.Src(z.Id, item), take, inv.Count(item))])) return job;
            }
        }
        return null;
    }

    // =====================================================================================================
    // Phase: job assignment
    // =====================================================================================================

    private void AssignPhase(World world, TimeBand band)
    {
        if (!_justFreed && Tick % AssignIntervalTicks != 0) return;
        _justFreed = false;
        var snap = new Snapshot(world, _db, Reservations, band, Tick);
        foreach (var w in snap.Crew)
        {
            if (w.State.Errand is not null || w.State.Job is not null || w.State.Activity == Activities.Arriving) continue;
            if (w.State.Carry is { Item: not StationInteraction.WaterItem }) continue;
            var job = JobBoard.Pick(snap, w, Reservations, _failUntil, Tick) ?? PickKeepsake(snap, w);
            if (job is null) continue;
            var s = Workers.GetState(w.Entity);
            Begin(s, job);
            Workers.SetState(w.Entity, s);
        }
    }

    /// <summary>Lowest priority of all (M2.5): only for an idle, on-shift, powered creature that has no keepsake yet.</summary>
    private JobState? PickKeepsake(Snapshot snap, WorkerInfo w)
    {
        var s = w.State;
        if (Tick % KeepsakeScanTicks != 0 || w.Species.Keepsake is null || s.KeepsakeItem is not null) return null;
        if (s.Activity != Activities.Idle || s.Napping || !JobBoard.OnShift(w.Species, snap.Band)) return null;
        if (w.Species.Upkeep.Power is not null && !(s.Fuel > 0)) return null;
        if (_failUntil.GetValueOrDefault($"keepsake:{w.Entity.Id}") > Tick) return null;
        return Keepsakes.TryClaim(snap, w);
    }

    // =====================================================================================================
    // Phase: movement & work
    // =====================================================================================================

    private void WorkPhase(World world, TimeBand band)
    {
        foreach (var e in Workers.All(world).ToList())
        {
            if (!_db.Species.TryGetValue(e.Def!, out var sp)) continue;
            var s = Workers.GetState(e);
            if (s.Job is null) continue;
            StepWorker(world, e, WorkerStatsCalc.EffectiveSpecies(_db, s), s);
            if (world.TryGetEntity(e.Id, out _)) Workers.SetState(e, s);
        }
        Carts.AdvanceAll(world, _db, 1);
    }

    private enum Outcome { Continue, Advance, Fail }

    private void StepWorker(World world, Entity e, SpeciesDef sp, WorkerState s)
    {
        var cfg = _db.Config;
        var job = s.Job!;

        // Fuel burns while a construct is on a job; an empty tank interrupts it (claims released, load dropped).
        // Errand travel never burns fuel so a construct is guaranteed to return at dawn.
        if (job.Kind is not (JobKind.Errand or JobKind.ErrandReturn) && sp.Upkeep.Power is { } pw && s.Fuel is { } fuel)
        {
            var burn = Math.Min(fuel, pw.BurnPerHour / WorldClock.TicksPerHour);
            fuel -= burn;
            s.Fuel = fuel;
            if (pw.Item is { } burnItem) _fuelBurned[burnItem] = _fuelBurned.GetValueOrDefault(burnItem) + burn;
            if (fuel <= 0)
            {
                EndJob(world, e, s, failed: true); // releases claims and drops the load into the nearest stockpile
                s.Activity = Activities.IdleUnpowered;
                return;
            }
        }

        var stop = job.Stops[job.Index];
        var goal = TargetRect(world, stop);
        if (goal is null) { EndJob(world, e, s, failed: true); return; }

        if (!goal.Value.Reached(e.X, e.Y))
        {
            var haulMult = job.Kind == JobKind.Haul && s.Carry is not null ? sp.Capabilities.GetValueOrDefault("haul", 1.0) : 1.0;
            var speed = sp.Stats.MoveSpeed * haulMult * (s.Napping ? cfg.NappingSpeedMult : 1.0) / SimClock.DefaultTickRateHz;
            switch (Move(world, e, s, goal.Value, speed))
            {
                case MoveResult.NoPath when job.Kind == JobKind.Arrive:
                    // Can't walk in from the edge: the creature just appears at its habitat.
                    e.X = goal.Value.X; e.Y = goal.Value.Y;
                    break;
                case MoveResult.NoPath when job.Kind == JobKind.Errand:
                    // Can't reach the edge: disappear in place and still return at dawn.
                    EndJob(world, e, s, failed: false);
                    s.Activity = Activities.ErrandAway;
                    return;
                case MoveResult.NoPath:
                    EndJob(world, e, s, failed: true);
                    return;
                default:
                    return;
            }
        }

        var cap = sp.Capabilities.GetValueOrDefault(job.WorkType, 1.0);
        var wu = sp.Stats.WorkSpeed * cap * WorkUnitsPerTick * (s.Napping ? cfg.NappingSpeedMult : 1.0);

        if (stop.Action == StopAction.Craft)
        {
            switch (DoCraft(world, job, stop, wu))
            {
                case Outcome.Fail: EndJob(world, e, s, failed: true); return;
                case Outcome.Continue: return;
            }
        }
        else
        {
            if (stop.Units > 0)
            {
                job.Progress += wu;
                if (job.Progress < stop.Units) return;
                job.Progress = 0;
            }
            switch (Act(world, e, sp, s, stop))
            {
                case Outcome.Fail: EndJob(world, e, s, failed: true); return;
                case Outcome.Continue: return;
            }
        }

        job.Index++;
        job.Progress = 0;
        if (job.Index < job.Stops.Count) return;
        var kind = job.Kind;
        EndJob(world, e, s, failed: false);
        if (kind == JobKind.GoHome) s.Activity = Activities.Resting;
        else if (kind == JobKind.Errand) s.Activity = Activities.ErrandAway;
    }

    private void EndJob(World world, Entity e, WorkerState s, bool failed)
    {
        var job = s.Job;
        if (job is null) return;
        Reservations.Release(job);
        if (failed)
        {
            _failUntil[job.Key] = Tick + FailCooldownTicks;
            DropCarried(world, e, s);
        }
        s.Job = null;
        s.Activity = Activities.Idle;
        _runs.Remove(e.Id);
        _justFreed = true;
    }

    /// <summary>Carried items go into the nearest stockpile that accepts them (ADR-004 step 3); water simply spills.</summary>
    private void DropCarried(World world, Entity e, WorkerState s)
    {
        if (s.Carry is not { } carry) return;
        var keepRemainder = s.Job is { Route.IsValid: true } or { Kind: JobKind.SelfRefuel or JobKind.Eat or JobKind.GoHome or JobKind.ErrandReturn }
            || CookingQualities.NormalizeTag(carry.Quality) is not null;
        s.Carry = null;
        if (carry.Item == StationInteraction.WaterItem) return;
        var left = carry.N - Stockpiles.StoreNearest(world, _db, e.X, e.Y, carry.Item, carry.N, carry.Quality);
        if (left > 0)
        {
            if (keepRemainder)
            {
                s.Carry = carry with { N = left };
                _nextSelfCare[e.Id] = Tick + SelfCareRetryTicks;
            }
            else
            {
                world.Ledger.Add(new LedgerEntry(world.Clock.TickCount, LedgerKinds.ItemLost, $"{left} {carry.Item} had nowhere to go.", carry.Item, left));
            }
        }
    }

    private GoalRect? TargetRect(World world, Stop stop)
    {
        if (!stop.Entity.IsValid) return new GoalRect(stop.X, stop.Y, 1, 1);
        if (!world.TryGetEntity(stop.Entity, out var t)) return null;
        if (Workstations.IsStation(t)) { var d = _db.Workstations[t.Def!]; return new GoalRect(t.X, t.Y, d.Size[0], d.Size[1]); }
        if (Stockpiles.IsStockpile(t)) { var st = Stockpiles.GetState(t); return new GoalRect(t.X, t.Y, st.W, st.H); }
        if (Habitats.IsHabitat(t)) { var d = _db.Habitats[t.Def!]; return new GoalRect(t.X, t.Y, d.Size[0], d.Size[1]); }
        if (Construction.Construction.IsSite(t)) { var cs = Construction.Construction.GetState(t); return new GoalRect(t.X, t.Y, cs.W, cs.H); }
        return new GoalRect(t.X, t.Y, 1, 1);
    }

    // ---- movement ----

    private enum MoveResult { Moving, Waiting, NoPath }

    private MoveResult Move(World world, Entity e, WorkerState s, GoalRect goal, double tilesPerTick)
    {
        if (!_runs.TryGetValue(e.Id, out var run) || run.Goal != goal || run.Index >= run.Path.Length)
        {
            if (_pathBudget <= 0) return MoveResult.Waiting; // budgeted: try again next tick
            _pathBudget--;
            var path = Paths.FindPath(e.X, e.Y, goal);
            if (path is null) return MoveResult.NoPath;
            _runs[e.Id] = run = new PathRun { Goal = goal, Path = path };
        }
        s.MoveProgress += tilesPerTick;
        while (s.MoveProgress >= 1 && run.Index < run.Path.Length)
        {
            var next = run.Path[run.Index];
            var (nx, ny) = (next % WorldConstants.WorldSizeTiles, next / WorldConstants.WorldSizeTiles);
            if (!Paths.Walkable(nx, ny)) { _runs.Remove(e.Id); s.MoveProgress = 0; return MoveResult.Moving; } // blocked: repath
            e.X = nx; e.Y = ny;
            run.Index++;
            s.MoveProgress -= 1;
        }
        if (run.Index >= run.Path.Length) s.MoveProgress = Math.Min(s.MoveProgress, 1);
        return MoveResult.Moving;
    }

    // ---- actions at a stop ----

    private Outcome DoCraft(World world, JobState job, Stop stop, double wu)
    {
        if (!world.TryGetEntity(stop.Entity, out var station) || !Workstations.IsStation(station)) return Outcome.Fail;
        var st = Workstations.GetState(station);
        if (st.Run is null)
        {
            if (!_stations.StartRecipe(station, stop.Item!).Ok) return Outcome.Fail;
            st = Workstations.GetState(station);
            st.Run!.Bill = job.Bill;
            Workstations.SetState(station, st);
        }
        else if (st.Run.Recipe != stop.Item) return Outcome.Fail;
        var r = _stations.Work(station, wu);
        if (!r.Ok) return Outcome.Fail;
        if (r.Amount == 0) return Outcome.Continue;

        st = Workstations.GetState(station);
        var bill = st.Bills.FirstOrDefault(b => b.Id == job.Bill);
        if (bill is not null) { bill.Done++; Workstations.SetState(station, st); }
        foreach (var o in _db.Recipes[stop.Item!].Outputs)
            world.Ledger.Add(new LedgerEntry(world.Clock.TickCount, LedgerKinds.Produced, $"{o.N} {o.Item} made at {station.Def} #{station.Id}.", o.Item, o.N));
        return Outcome.Advance;
    }

    private Outcome Act(World world, Entity e, SpeciesDef sp, WorkerState s, Stop stop)
    {
        switch (stop.Action)
        {
            case StopAction.PickUp:
            {
                if (!world.TryGetEntity(stop.Entity, out var src)) return Outcome.Fail;
                var inv = InventoryOf(src, out var save);
                if (inv is null) return Outcome.Fail;
                var job = s.Job!;
                StockpileState? dstStock = null;
                if (job.Index + 1 < job.Stops.Count && job.Stops[job.Index + 1] is { Action: StopAction.DropOff } nextDrop
                    && world.TryGetEntity(nextDrop.Entity, out var dstEntity) && Stockpiles.IsStockpile(dstEntity))
                {
                    dstStock = Stockpiles.GetState(dstEntity);
                }

                string? quality;
                var maxForDst = int.MaxValue;
                if (s.Carry is { } existing)
                {
                    if (existing.Item != stop.Item!) return Outcome.Fail;
                    quality = CookingQualities.NormalizeTag(existing.Quality);
                    if (dstStock is not null)
                    {
                        maxForDst = Stockpiles.Room(_db, dstStock, stop.Item!, quality);
                        if (maxForDst <= 0) return Outcome.Fail;
                    }
                }
                else if (dstStock is not null)
                {
                    ItemStack? chosen = null;
                    foreach (var st in inv.Stacks)
                    {
                        if (st.Item != stop.Item!) continue;
                        var q = CookingQualities.NormalizeTag(st.Quality);
                        var room = Stockpiles.Room(_db, dstStock, stop.Item!, q);
                        if (room > 0) { chosen = st; maxForDst = room; break; }
                    }
                    if (chosen is null) return Outcome.Fail;
                    quality = CookingQualities.NormalizeTag(chosen.Quality);
                }
                else
                {
                    var first = inv.Stacks.FirstOrDefault(st => st.Item == stop.Item!);
                    if (first is null) return Outcome.Fail;
                    quality = CookingQualities.NormalizeTag(first.Quality);
                }

                var take = Math.Min(Math.Min(stop.N, inv.Count(stop.Item!, quality)), Math.Min(sp.Stats.Carry - (s.Carry?.N ?? 0), maxForDst));
                if (take <= 0 || !inv.RemoveQuality(stop.Item!, take, quality)) return Outcome.Fail;
                save();
                s.Carry = s.Carry is { } prev ? prev with { N = prev.N + take } : new ItemStack(stop.Item!, take, quality);
                if (job.Index + 1 < job.Stops.Count && job.Stops[job.Index + 1] is { Action: StopAction.DropOff } drop) drop.N = s.Carry.N;
                return Outcome.Advance;
            }
            case StopAction.DropOff:
                return DropOff(world, e, s, stop);
            case StopAction.Harvest:
            {
                var r = _farming.Harvest(world, stop.X, stop.Y);
                if (!r.Ok || r.Yield is not { } y) return Outcome.Fail;
                s.Carry = new ItemStack(y.ItemId, y.Count);
                var job = s.Job!;
                if (job.Stops[job.Index + 1] is { Action: StopAction.DropOff } drop) { drop.N = y.Count; drop.Item = y.ItemId; }
                return Outcome.Advance;
            }
            case StopAction.FetchWater:
            {
                if (!world.TryGetEntity(stop.Entity, out var well)) return Outcome.Fail;
                var tmp = new Inventory();
                if (!_stations.FetchWater(well, tmp).Ok) return Outcome.Fail;
                s.Carry = new ItemStack(StationInteraction.WaterItem, 1);
                return Outcome.Advance;
            }
            case StopAction.Water:
                if (s.Carry is not { Item: StationInteraction.WaterItem } || !_farming.Water(world, stop.X, stop.Y).Ok) return Outcome.Fail;
                s.Carry = null;
                return Outcome.Advance;
            case StopAction.Eat:
            {
                if (!world.TryGetEntity(stop.Entity, out var z) || !Stockpiles.IsStockpile(z)) return Outcome.Fail;
                var st = Stockpiles.GetState(z);
                var food = sp.Upkeep.Food.FirstOrDefault(f => st.Items.Count(f) > 0);
                if (food is null || !st.Items.Remove(food, 1)) return Outcome.Fail;
                Stockpiles.SetState(z, st);
                s.Need.Food = 1.0;
                s.Napping = false;
                return Outcome.Advance;
            }
            case StopAction.Fill:
            {
                if (!world.TryGetEntity(stop.Entity, out var z) || !Stockpiles.IsStockpile(z) || sp.Upkeep.Power is not { } pw) return Outcome.Fail;
                var st = Stockpiles.GetState(z);
                var n = (int)Math.Min(Math.Min(stop.N, st.Items.Count(stop.Item!)), Math.Floor(pw.Tank - (s.Fuel ?? 0)));
                if (n <= 0 || !st.Items.Remove(stop.Item!, n)) return Outcome.Fail;
                Stockpiles.SetState(z, st);
                s.Fuel = (s.Fuel ?? 0) + n;
                return Outcome.Advance;
            }
            case StopAction.Build:
                return world.TryGetEntity(stop.Entity, out var bs) && Construction.Construction.AddWork(world, _db, bs, stop.Units).Ok ? Outcome.Advance : Outcome.Fail;
            case StopAction.Rest:
                return Outcome.Advance; // the job ends next; StepWorker then marks the worker Resting
            case StopAction.Claim:
                return ClaimHabitat(world, e, s, stop) ? Outcome.Advance : Outcome.Fail;
            case StopAction.TakeKeepsake:
                return TakeKeepsake(world, s, stop) ? Outcome.Advance : Outcome.Fail;
            case StopAction.TendLight:
            {
                if (!world.TryGetEntity(stop.Entity, out var light) || !Lights.IsLight(light)) return Outcome.Fail;
                Lights.Tend(light, Tick);
                return Outcome.Advance;
            }
            case StopAction.Depart:
                return Outcome.Advance;
            case StopAction.FeedLivestock:
            {
                if (s.Carry is not { } carry || carry.Item != stop.Item || carry.N < 1) return Outcome.Fail;
                if (!world.TryGetEntity(stop.Entity, out var animal) || !Farm.Sim.Livestock.LivestockSystem.IsLivestock(animal)) return Outcome.Fail;
                var ls = Farm.Sim.Livestock.LivestockSystem.GetState(animal);
                if (ls.Wild || !_db.Livestock.TryGetValue(ls.Species, out var def)) return Outcome.Fail;
                Farm.Sim.Livestock.LivestockSystem.ApplyFeed(animal, def);
                s.Carry = carry.N > 1 ? carry with { N = carry.N - 1 } : null;
                return Outcome.Advance;
            }
            case StopAction.CollectLivestock:
            {
                if (s.Carry is not null) return Outcome.Fail;
                if (!world.TryGetEntity(stop.Entity, out var animal) || !Farm.Sim.Livestock.LivestockSystem.IsLivestock(animal)) return Outcome.Fail;
                var (item, count) = Farm.Sim.Livestock.LivestockSystem.TakeStoredProduce(_db, animal, stop.N);
                if (count <= 0) return Outcome.Fail;
                s.Carry = new ItemStack(item, count);
                return Outcome.Advance;
            }
        }
        return Outcome.Fail;
    }

    private Outcome DropOff(World world, Entity e, WorkerState s, Stop stop)
    {
        if (s.Carry is not { } carry) return Outcome.Fail;
        if (!world.TryGetEntity(stop.Entity, out var dst)) return Outcome.Fail;
        var left = carry.N;
        if (Stockpiles.IsStockpile(dst))
        {
            var st = Stockpiles.GetState(dst);
            var put = Math.Min(left, Stockpiles.Room(_db, st, carry.Item, carry.Quality));
            if (put > 0) { left -= st.Items.Add(_db, carry.Item, put, carry.Quality); Stockpiles.SetState(dst, st); }
            if (left > 0)
            {
                // Destination full or no longer accepting: redirect to the best other stockpile, else give up (items get dropped).
                var snap = new Snapshot(world, _db, Reservations);
                if (JobBoard.BestStockpile(snap, carry.Item, e.X, e.Y, exclude: dst.Id, minRoom: 1, quality: carry.Quality) is { } alt)
                {
                    stop.Entity = alt.Zone.Entity.Id;
                    s.Carry = carry with { N = left };
                    return Outcome.Continue;
                }
            }
        }
        else if (Construction.Construction.IsSite(dst))
        {
            left -= Construction.Construction.Accept(_db, dst, carry.Item, left); // overflow (hand-delivered meanwhile) fails the job and returns to a stockpile
        }
        else if (Workstations.IsStation(dst))
        {
            var st = Workstations.GetState(dst);
            var put = Math.Min(left, Math.Max(0, _db.Workstations[dst.Def!].InputBuffer - st.Input.Total));
            if (put > 0) { left -= st.Input.Add(_db, carry.Item, put, carry.Quality); Workstations.SetState(dst, st); }
        }
        else if (Rails.IsStop(dst))
        {
            var st = Rails.GetStop(dst);
            var put = Math.Min(left, Math.Max(0, Rails.StopCapacity - st.Items.Total));
            if (put > 0) { left -= st.Items.Add(_db, carry.Item, put, carry.Quality); Rails.SetStop(dst, st); }
        }
        else if (Workers.IsWorker(dst) && _db.Species.ContainsKey(dst.Def!) && Workers.GetState(dst) is var t
                 && WorkerStatsCalc.EffectiveSpecies(_db, t).Upkeep.Power is { } pw)
        {
            var put = (int)Math.Min(left, Math.Max(0, Math.Floor(pw.Tank - (t.Fuel ?? 0))));
            if (put > 0)
            {
                t.Fuel = (t.Fuel ?? 0) + put;
                if (t.Activity == Activities.IdleUnpowered) t.Activity = Activities.Idle;
                Workers.SetState(dst, t);
                left -= put;
            }
        }
        else return Outcome.Fail;

        s.Carry = left > 0 ? carry with { N = left } : null;
        return left > 0 ? Outcome.Fail : Outcome.Advance;
    }

    /// <summary>Takes the one reserved unit if the take rule still holds; nothing is modified when it returns false.</summary>
    private bool TakeKeepsake(World world, WorkerState s, Stop stop)
    {
        if (s.KeepsakeItem is not null) return false;
        var snap = new Snapshot(world, _db, Reservations);
        var item = stop.Item!;
        if (snap.Stockpile(stop.Entity) is not { } zone || !Keepsakes.CanTake(snap, zone, item, ownClaim: 1)) return false;
        if (!_db.Items.TryGetValue(item, out var def)) return false; // content changed mid-trip: fail before touching stock
        if (!zone.State.Items.Remove(item, 1)) return false;
        Stockpiles.SetState(zone.Entity, zone.State);
        s.KeepsakeItem = item;

        var name = def.Name.ToLowerInvariant();
        var article = "aeiou".Contains(name[0]) ? "an" : "a";
        world.Ledger.Add(new LedgerEntry(world.Clock.TickCount, LedgerKinds.Keepsake,
            $"{s.Name} helped itself to {article} {name}. It looks very pleased.", item, 1));
        return true;
    }

    private bool ClaimHabitat(World world, Entity e, WorkerState s, Stop stop)
    {
        if (!world.TryGetEntity(stop.Entity, out var hab) || !Habitats.IsHabitat(hab)) return false;
        var hs = Habitats.GetState(hab);
        hs.Arriving = EntityId.None;
        if (hs.Occupant.IsValid && hs.Occupant != e.Id) { Habitats.SetState(hab, hs); return false; }
        // Lure items are consumed on arrival; if they vanished meanwhile the creature wanders off again.
        var rule = _db.LureRules.Values.OrderBy(r => r.Id, StringComparer.Ordinal)
            .FirstOrDefault(r => r.RequiresHabitat == hab.Def && r.Species == e.Def);
        if (rule is not null)
        {
            if (rule.RequiresStocked.Any(r => Town.Count(world, r.Item) < r.N))
            {
                Habitats.SetState(hab, hs);
                Keepsakes.Despawn(world, _db, e, s);
                return false;
            }
            foreach (var r in rule.RequiresStocked) Town.Take(world, r.Item, r.N);
        }
        hs.Occupant = e.Id;
        hs.DwellStartTick = -1;
        Habitats.SetState(hab, hs);
        s.Home = hab.Id;
        s.Need.HabitatOk = true;
        s.Activity = Activities.Idle;
        return true;
    }

    private static Inventory? InventoryOf(Entity src, out Action save)
    {
        if (Stockpiles.IsStockpile(src))
        {
            var st = Stockpiles.GetState(src);
            save = () => Stockpiles.SetState(src, st);
            return st.Items;
        }
        if (Workstations.IsStation(src))
        {
            var st = Workstations.GetState(src);
            save = () => Workstations.SetState(src, st);
            return st.Output;
        }
        if (Rails.IsStop(src))
        {
            var st = Rails.GetStop(src);
            save = () => Rails.SetStop(src, st);
            return st.Items;
        }
        save = () => { };
        return null;
    }

    // =====================================================================================================
    // Bill status (Ledger)
    // =====================================================================================================

    private void RefreshBills(World world, bool force = false)
    {
        var snap = new Snapshot(world, _db, Reservations);
        foreach (var s in snap.Stations)
        {
            var changed = false;
            foreach (var b in s.State.Bills)
            {
                var reason = BillRules.Evaluate(snap, s, b);
                // Only a block that survives two consecutive refreshes reaches the Ledger (reservations make brief NoInputs blips);
                // `force` (the sim is about to idle) trusts the current evaluation.
                if ((force || reason == b.Block) && reason is BlockReason.NoInputs or BlockReason.OutputFull or BlockReason.NoPower or BlockReason.TargetMet
                    && _loggedBlock.GetValueOrDefault(b.Id) != reason)
                {
                    _loggedBlock[b.Id] = reason;
                    var key = $"{b.Recipe} at {s.Def.Id} #{s.Entity.Id}";
                    world.Ledger.Add(new LedgerEntry(world.Clock.TickCount, LedgerKinds.BillBlocked, $"{key}: {reason}", key));
                }
                else if (reason != b.Block && !force) _loggedBlock.Remove(b.Id);
                if (reason == b.Block) continue;
                b.Block = reason;
                changed = true;
            }
            if (changed) Workstations.SetState(s.Entity, s.State);
        }
    }

    /// <summary>Records why every bill is currently blocked (called when an offline run idles so the Morning Town Ledger can say why).</summary>
    public void ReportBlockedBills(World world) => RefreshBills(world, force: true);

    /// <summary>Appends the fuel burned by workers since the last hour boundary as one Ledger entry per fuel item.</summary>
    private void FlushFuelBurn(World world)
    {
        foreach (var (item, amount) in _fuelBurned.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            if (amount > 0)
                world.Ledger.Add(new LedgerEntry(world.Clock.TickCount, LedgerKinds.FuelBurned, $"{Math.Round(amount, 2)} {item} burned.", item, Math.Round(amount, 4)));
        _fuelBurned.Clear();
    }

    /// <summary>
    /// Whether the town still has something to do: a job or run in flight, a runnable bill, a lure pending, or crops needing
    /// hands. Ends a <c>bills_and_projects</c> offline run when false (ADR-004: targets met, caps hit, no fuel, no inputs).
    /// </summary>
    public bool HasRunnableWork(World world)
    {
        var snap = new Snapshot(world, _db, Reservations);
        if (Lures.HasPendingLure(world)) return true;
        if (snap.Crew.Any(w => w.State.Errand is not null)) return true;
        if (snap.Crew.Any(w => w.State.Job is { Kind: not JobKind.TendLight }) || snap.Stations.Any(st => st.State.Run is not null)) return true;
        if (Rails.AllCarts(world).Any(c => Carts.HasPendingMove(world, c))) return true;
        var hands = snap.Crew.Any(w => w.State.Activity != Activities.Arriving && w.State.Activity != Activities.IdleUnpowered);
        if (!hands) return false;
        if (snap.Zones.Count > 0 && snap.Stations.Any(st => st.State.Output.Total > 0)) return true; // finished goods waiting to be hauled
        foreach (var st in snap.Stations)
            foreach (var b in st.State.Bills)
                if (BillRules.Evaluate(snap, st, b) == BlockReason.None) return true;
        foreach (var site in snap.Sites)
        {
            if (!site.State.Started) continue;
            var missing = Construction.Construction.Missing(site.Def, site.State);
            if (missing.Count == 0 ? Construction.Construction.RemainingWork(site.Def, site.State) > 0 : missing.Any(m => snap.UnreservedStock(m.Item) > 0)) return true;
        }
        foreach (var (cx, cy, crop, def) in snap.Crops)
            if (FarmingSystem.IsRipe(def, crop, snap.World.GetTile(cx, cy).Fertilized) || FarmingSystem.NeedsWater(crop)) return true;
        foreach (var w in snap.Crew)
            if (w.State.Activity != Activities.Arriving && w.State.Activity != Activities.IdleUnpowered
                && w.State.Carry is not { Item: not StationInteraction.WaterItem }
                && JobBoard.HasRouteWork(snap, w))
                return true;
        return false;
    }

    /// <summary>Called by the lure system when a creature is spawned so its in-flight state is tracked.</summary>
    internal void NotifyWorkerAdded() => _justFreed = true;
}
