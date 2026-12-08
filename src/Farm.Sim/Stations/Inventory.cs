using System.Text.Json.Serialization;
using Farm.Sim.Content;
using Farm.Sim.Masteries;

namespace Farm.Sim.Stations;

/// <summary>
/// A stack of one item, with optional culinary quality (<c>null</c> = normal, <c>"fine"</c>, <c>"masterwork"</c>; M3a.5).
/// </summary>
public sealed record ItemStack(
    string Item,
    int N,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Quality = null);

/// <summary>
/// Item stacks merged per <see cref="ItemDef.Stack"/> size and optional quality. <see cref="MaxSlots"/> (null = unlimited)
/// bounds how many stacks it can hold; used for the player's carry inventory. Station buffers use a total-count limit
/// enforced by the caller via <see cref="Total"/>.
/// </summary>
public sealed class Inventory
{
    public Inventory() { }
    public Inventory(int? maxSlots) => MaxSlots = maxSlots;

    public int? MaxSlots { get; set; }
    public List<ItemStack> Stacks { get; set; } = [];

    [JsonIgnore] public int Total => Stacks.Sum(s => s.N);

    public int Count(string item) => Stacks.Where(s => s.Item == item).Sum(s => s.N);

    public int Count(string item, string? quality)
    {
        var q = CookingQualities.NormalizeTag(quality);
        return Stacks.Where(s => s.Item == item && CookingQualities.NormalizeTag(s.Quality) == q).Sum(s => s.N);
    }

    public bool Has(IEnumerable<ItemStackDef> needs) =>
        needs.GroupBy(n => n.Item).All(g => Count(g.Key) >= g.Sum(n => n.N));

    /// <summary>How many of <paramref name="item"/> (with optional <paramref name="quality"/>) still fit given stack sizes and slot limit.</summary>
    public int Room(ContentDatabase db, string item, string? quality = null)
    {
        var q = CookingQualities.NormalizeTag(quality);
        var stackSize = db.Items[item].Stack;
        var room = 0;
        var slots = 0;
        foreach (var s in Stacks)
        {
            slots++;
            if (s.Item == item && CookingQualities.NormalizeTag(s.Quality) == q) room += Math.Max(0, stackSize - s.N);
        }
        if (MaxSlots is { } max) room += Math.Max(0, max - slots) * stackSize;
        else room = int.MaxValue;
        return room;
    }

    /// <summary>Adds up to <paramref name="n"/>; returns the amount actually added.</summary>
    public int Add(ContentDatabase db, string item, int n, string? quality = null)
    {
        if (n < 0) throw new ArgumentOutOfRangeException(nameof(n));
        var q = CookingQualities.NormalizeTag(quality);
        var stackSize = db.Items[item].Stack;
        var toAdd = (int)Math.Min(n, (long)Room(db, item, q));
        var left = toAdd;
        for (var i = 0; i < Stacks.Count && left > 0; i++)
        {
            if (Stacks[i].Item != item || CookingQualities.NormalizeTag(Stacks[i].Quality) != q || Stacks[i].N >= stackSize) continue;
            var put = Math.Min(left, stackSize - Stacks[i].N);
            Stacks[i] = Stacks[i] with { N = Stacks[i].N + put };
            left -= put;
        }
        while (left > 0)
        {
            var put = Math.Min(left, stackSize);
            Stacks.Add(new ItemStack(item, put, q));
            left -= put;
        }
        return toAdd;
    }

    /// <summary>Removes exactly <paramref name="n"/> or nothing (preferring lower quality stacks first); returns success.</summary>
    public bool Remove(string item, int n)
    {
        if (n < 0) throw new ArgumentOutOfRangeException(nameof(n));
        if (Count(item) < n) return false;
        var left = n;
        for (var rank = 0; rank <= 2 && left > 0; rank++)
        {
            for (var i = Stacks.Count - 1; i >= 0 && left > 0; i--)
            {
                if (Stacks[i].Item != item || CookingQualities.Rank(Stacks[i].Quality) != rank) continue;
                var take = Math.Min(left, Stacks[i].N);
                left -= take;
                if (take == Stacks[i].N) Stacks.RemoveAt(i);
                else Stacks[i] = Stacks[i] with { N = Stacks[i].N - take };
            }
        }
        return true;
    }

    /// <summary>Removes exactly <paramref name="n"/> of a specific quality tag or nothing; returns success.</summary>
    public bool RemoveQuality(string item, int n, string? quality)
    {
        if (n < 0) throw new ArgumentOutOfRangeException(nameof(n));
        var q = CookingQualities.NormalizeTag(quality);
        if (Count(item, q) < n) return false;
        var left = n;
        for (var i = Stacks.Count - 1; i >= 0 && left > 0; i--)
        {
            if (Stacks[i].Item != item || CookingQualities.NormalizeTag(Stacks[i].Quality) != q) continue;
            var take = Math.Min(left, Stacks[i].N);
            left -= take;
            if (take == Stacks[i].N) Stacks.RemoveAt(i);
            else Stacks[i] = Stacks[i] with { N = Stacks[i].N - take };
        }
        return true;
    }

    /// <summary>
    /// Moves up to <paramref name="n"/> units of <paramref name="item"/> into <paramref name="dest"/> stack by stack,
    /// preserving culinary quality and removing only what <paramref name="dest"/> actually accepted.
    /// </summary>
    public int MoveTo(ContentDatabase db, Inventory dest, string item, int n)
    {
        if (n < 0) throw new ArgumentOutOfRangeException(nameof(n));
        var moved = 0;
        foreach (var stack in Stacks.Where(s => s.Item == item).ToList())
        {
            if (moved >= n) break;
            var want = Math.Min(n - moved, stack.N);
            var put = dest.Add(db, item, want, stack.Quality);
            if (put <= 0) continue;
            RemoveQuality(item, put, stack.Quality);
            moved += put;
        }
        return moved;
    }

    /// <summary>True when every stack in <paramref name="items"/> fits together (accounting for shared free slots).</summary>
    public bool FitsAll(ContentDatabase db, IEnumerable<ItemStack> items)
    {
        var copy = new Inventory(MaxSlots) { Stacks = Stacks.ToList() };
        foreach (var s in items)
            if (copy.Add(db, s.Item, s.N, s.Quality) < s.N) return false;
        return true;
    }
}
