using Farm.Sim.Content;
using Farm.Sim.Logistics;
using Farm.Sim.Stations;

namespace Farm.Sim.Economy;

/// <summary>Persisted progress on one unfinished favor.</summary>
public sealed class FavorProgress
{
    /// <summary>Item id -> units already handed over (never refunded).</summary>
    public SortedDictionary<string, int> Delivered { get; } = new(StringComparer.Ordinal);
    /// <summary>Names of everyone who delivered something, for the Ledger credit.</summary>
    public SortedSet<string> Contributors { get; } = new(StringComparer.Ordinal);
}

/// <summary>Town-wide partial progress, keyed by favor (contract) id. Completed favors move to <see cref="ContractLog.Completed"/>.</summary>
public sealed class FavorLog
{
    public SortedDictionary<string, FavorProgress> Open { get; } = new(StringComparer.Ordinal);

    public int Delivered(string favorId, string item) => Open.TryGetValue(favorId, out var p) ? p.Delivered.GetValueOrDefault(item) : 0;

    public FavorProgress GetOrAdd(string favorId)
    {
        if (!Open.TryGetValue(favorId, out var p)) Open[favorId] = p = new FavorProgress();
        return p;
    }
}

public enum FavorError { None, UnknownFavor, NpcAbsent, NotYetOpen, AlreadyDone, NothingToDeliver, InventoryFull }

/// <summary><see cref="Delivered"/> is what this call took (empty on failure); <see cref="Completed"/> is true when it finished the favor.</summary>
public readonly record struct FavorResult(FavorError Error, IReadOnlyList<ItemStackDef> Delivered, bool Completed = false)
{
    public bool Ok => Error == FavorError.None;
    public static implicit operator FavorResult(FavorError e) => new(e, []);
}

/// <summary>
/// NPC favors (M2 spec §2): contracts with a <c>giver</c>. They never expire, are town-wide, take partial deliveries that
/// add up, and run in <c>order</c> per NPC so only one is open per NPC. Delivered goods are not refundable.
/// </summary>
public static class Favors
{
    /// <summary>An NPC is present once a finished building names them (the Landmark they moved into).</summary>
    public static bool NpcPresent(World world, ContentDatabase db, string npc) =>
        world.Entities.Any(e => Construction.Construction.IsBuilding(e) && db.Buildings.TryGetValue(e.Def!, out var b) && b.Npc == npc);

    /// <summary>The giver's first unfinished favor in chain order, or null when all are done. Ignores whether the NPC has arrived.</summary>
    public static ContractDef? Next(World world, ContentDatabase db, string npc) =>
        db.Contracts.Values
            .Where(c => c.Giver == npc && !world.Contracts.Completed.Contains(c.Id))
            .OrderBy(c => c.Order ?? 0).ThenBy(c => c.Id, StringComparer.Ordinal)
            .FirstOrDefault();

    /// <summary>The favors that can be delivered to right now: at most one per present NPC.</summary>
    public static IEnumerable<ContractDef> Open(World world, ContentDatabase db) =>
        db.Contracts.Values.Select(c => c.Giver).OfType<string>().Distinct().Order(StringComparer.Ordinal)
            .Where(npc => NpcPresent(world, db, npc))
            .Select(npc => Next(world, db, npc))
            .OfType<ContractDef>();

    /// <summary>What the favor still needs, one stack per item in item order.</summary>
    public static List<ItemStackDef> Missing(World world, ContractDef favor) =>
        favor.Wants.GroupBy(w => w.Item).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new ItemStackDef { Item = g.Key, N = Math.Max(0, g.Sum(w => w.N) - world.Favors.Delivered(favor.Id, g.Key)) })
            .Where(m => m.N > 0).ToList();

    /// <summary>
    /// Hands over every still-needed item available, from <paramref name="player"/> first and then (when
    /// <paramref name="useStockpiles"/>) from stockpile stock that no job has claimed. Never takes more than the favor needs,
    /// and completes the favor in the same call when nothing is missing. All-or-nothing: a failure mutates nothing.
    /// </summary>
    public static FavorResult Deliver(World world, ContentDatabase db, string favorId, Inventory player, string deliverer, bool useStockpiles)
    {
        if (!db.Contracts.TryGetValue(favorId, out var favor) || favor.Giver is not { } npc) return FavorError.UnknownFavor;
        if (world.Contracts.Completed.Contains(favorId)) return FavorError.AlreadyDone;
        if (!NpcPresent(world, db, npc)) return FavorError.NpcAbsent;
        if (Next(world, db, npc)?.Id != favorId) return FavorError.NotYetOpen;

        var claims = useStockpiles ? Reservations.FromWorld(world) : null;
        var missing = Missing(world, favor);
        var plan = new List<(string Item, int FromPlayer, int FromTown)>();
        foreach (var m in missing)
        {
            var fromPlayer = Math.Min(m.N, player.Count(m.Item));
            var fromTown = claims is null ? 0 : Math.Min(m.N - fromPlayer, Town.CountUnreserved(world, m.Item, claims));
            if (fromPlayer + fromTown > 0) plan.Add((m.Item, fromPlayer, fromTown));
        }
        // A favor with nothing missing (its wants shrank in a content update) is completed by any delivery attempt.
        if (plan.Count == 0 && missing.Count > 0) return FavorError.NothingToDeliver;
        // Completing the favor pays its item rewards into the deliverer's inventory: refuse before anything moves if they won't fit.
        if (favor.RewardItems.Count > 0 && CompletesWith(missing, plan) && !RewardFits(db, player, plan, favor.RewardItems))
            return FavorError.InventoryFull;

        var progress = world.Favors.GetOrAdd(favorId);
        var delivered = new List<ItemStackDef>();
        foreach (var (item, fromPlayer, fromTown) in plan)
        {
            if (fromPlayer > 0) player.Remove(item, fromPlayer);
            if (fromTown > 0) Town.TakeUnreserved(world, item, fromTown, claims!);
            var n = fromPlayer + fromTown;
            progress.Delivered[item] = progress.Delivered.GetValueOrDefault(item) + n;
            delivered.Add(new ItemStackDef { Item = item, N = n });
        }
        if (delivered.Count > 0)
        {
            progress.Contributors.Add(deliverer);
            var list = string.Join(", ", delivered.Select(d => $"{d.N} x {d.Item}"));
            world.Ledger.Add(new LedgerEntry(world.Clock.TickCount, LedgerKinds.FavorDelivery, $"{deliverer} delivered {list} for favor {favorId}.", favorId, delivered.Sum(d => d.N)));
        }

        var done = Missing(world, favor).Count == 0;
        if (done) Complete(world, db, favor, progress, player, deliverer);
        return new(FavorError.None, delivered, done);
    }

    /// <summary>Whether this call's plan covers everything the favor still needs.</summary>
    private static bool CompletesWith(List<ItemStackDef> missing, List<(string Item, int FromPlayer, int FromTown)> plan) =>
        missing.All(m => plan.Where(p => p.Item == m.Item).Sum(p => p.FromPlayer + p.FromTown) >= m.N);

    /// <summary>Whether the reward stacks fit into the player's inventory once the plan's items have left it.</summary>
    private static bool RewardFits(ContentDatabase db, Inventory player, List<(string Item, int FromPlayer, int FromTown)> plan, List<ItemStackDef> rewards)
    {
        var after = new Inventory(player.MaxSlots) { Stacks = [.. player.Stacks] };
        foreach (var (item, fromPlayer, _) in plan)
            if (fromPlayer > 0) after.Remove(item, fromPlayer);
        foreach (var r in rewards)
        {
            if (after.Room(db, r.Item) < r.N) return false;
            after.Add(db, r.Item, r.N);
        }
        return true;
    }

    /// <summary>
    /// Pays a completed favor's rewards (M2 spec §4): gold into the treasury, item stacks to the completing deliverer, and the
    /// unlock as a tech flag. Backstory and price modifiers are not stored; they are derived from <see cref="ContractLog.Completed"/>.
    /// </summary>
    private static void Complete(World world, ContentDatabase db, ContractDef favor, FavorProgress progress, Inventory player, string deliverer)
    {
        world.Favors.Open.Remove(favor.Id);
        world.Contracts.Completed.Add(favor.Id);
        world.Treasury += favor.RewardGold;
        var parts = new List<string> { $"{favor.RewardGold}g" };
        foreach (var r in favor.RewardItems)
        {
            player.Add(db, r.Item, r.N);
            parts.Add($"{r.N} x {db.Items.GetValueOrDefault(r.Item)?.Name ?? r.Item} to {deliverer}");
        }
        if (favor.RewardUnlock is { } unlock)
        {
            world.Tech.Add(unlock);
            parts.Add($"unlocked {NpcText.Name(unlock)}");
        }
        var credit = progress.Contributors.Count == 0 ? "" : $" Delivered by {string.Join(", ", progress.Contributors)}.";
        world.Ledger.Add(new LedgerEntry(world.Clock.TickCount, LedgerKinds.FavorDone, $"{Title(db, favor)} done: {string.Join(", ", parts)}.{credit}", favor.Id, favor.RewardGold));
    }

    /// <summary>How the ledger names a favor: "Favor 1 of 3 for the Retired Blacksmith".</summary>
    private static string Title(ContentDatabase db, ContractDef favor) =>
        $"Favor {favor.Order} of {db.Contracts.Values.Count(c => c.Giver == favor.Giver)} for the {NpcText.Name(favor.Giver ?? "")}";

    /// <summary>Backstory keys revealed by an NPC's completed favors (<c>reward_backstory</c>), in chain order. Never stored.</summary>
    public static IEnumerable<string> RevealedBackstory(World world, ContentDatabase db, string npc) =>
        RevealedBackstory(world.Contracts.Completed, db, npc);

    /// <inheritdoc cref="RevealedBackstory(World, ContentDatabase, string)"/>
    public static IEnumerable<string> RevealedBackstory(IReadOnlySet<string> completed, ContentDatabase db, string npc) =>
        db.Contracts.Values
            .Where(c => c.Giver == npc && c.RewardBackstory is not null && completed.Contains(c.Id))
            .OrderBy(c => c.Order ?? 0).ThenBy(c => c.Id, StringComparer.Ordinal)
            .Select(c => c.RewardBackstory!);

    /// <summary>
    /// Product of the completed favors' <c>reward_modifier</c> values for one scope (<c>seeds</c> or <c>tool_upgrades</c>), 1.0 when
    /// none. Derived on every read, so a modifier is never stored and cannot drift from the completed set.
    /// </summary>
    public static double PriceMult(World world, ContentDatabase db, string scope) => PriceMult(world.Contracts.Completed, db, scope);

    /// <inheritdoc cref="PriceMult(World, ContentDatabase, string)"/>
    public static double PriceMult(IReadOnlySet<string> completed, ContentDatabase db, string scope) =>
        db.Contracts.Values
            .Where(c => c.RewardModifier is { } m && m.Scope == scope && completed.Contains(c.Id))
            .Aggregate(1.0, (acc, c) => acc * c.RewardModifier!.Value);

    /// <summary>Applies a favor price multiplier to a price, rounding half away from zero and never going below 1.</summary>
    public static long Discount(long price, double mult)
    {
        if (price <= 0 || mult == 1.0) return price;
        return Math.Max(1, (long)Math.Round(price * mult, MidpointRounding.AwayFromZero));
    }
}
