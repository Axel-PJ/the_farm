using System.Text.Json.Serialization;
using Farm.Sim.Content;

namespace Farm.Sim.Stations;

/// <summary>A plain stack of one item (ADR-003: no per-item quality in M1).</summary>
public sealed record ItemStack(string Item, int N);

/// <summary>
/// Plain item stacks merged per <see cref="ItemDef.Stack"/> size. <see cref="MaxSlots"/> (null = unlimited) bounds
/// how many stacks it can hold; used for the player's carry inventory. Station buffers use a total-count limit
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

    public bool Has(IEnumerable<ItemStackDef> needs) =>
        needs.GroupBy(n => n.Item).All(g => Count(g.Key) >= g.Sum(n => n.N));

    /// <summary>How many of <paramref name="item"/> still fit given stack sizes and slot limit.</summary>
    public int Room(ContentDatabase db, string item)
    {
        var stackSize = db.Items[item].Stack;
        var room = 0;
        var slots = 0;
        foreach (var s in Stacks)
        {
            slots++;
            if (s.Item == item) room += Math.Max(0, stackSize - s.N);
        }
        if (MaxSlots is { } max) room += Math.Max(0, max - slots) * stackSize;
        else room = int.MaxValue;
        return room;
    }

    /// <summary>Adds up to <paramref name="n"/>; returns the amount actually added.</summary>
    public int Add(ContentDatabase db, string item, int n)
    {
        if (n < 0) throw new ArgumentOutOfRangeException(nameof(n));
        var stackSize = db.Items[item].Stack;
        var toAdd = (int)Math.Min(n, (long)Room(db, item));
        var left = toAdd;
        for (var i = 0; i < Stacks.Count && left > 0; i++)
        {
            if (Stacks[i].Item != item || Stacks[i].N >= stackSize) continue;
            var put = Math.Min(left, stackSize - Stacks[i].N);
            Stacks[i] = Stacks[i] with { N = Stacks[i].N + put };
            left -= put;
        }
        while (left > 0)
        {
            var put = Math.Min(left, stackSize);
            Stacks.Add(new ItemStack(item, put));
            left -= put;
        }
        return toAdd;
    }

    /// <summary>Removes exactly <paramref name="n"/> or nothing; returns success.</summary>
    public bool Remove(string item, int n)
    {
        if (n < 0) throw new ArgumentOutOfRangeException(nameof(n));
        if (Count(item) < n) return false;
        var left = n;
        for (var i = Stacks.Count - 1; i >= 0 && left > 0; i--)
        {
            if (Stacks[i].Item != item) continue;
            var take = Math.Min(left, Stacks[i].N);
            left -= take;
            if (take == Stacks[i].N) Stacks.RemoveAt(i);
            else Stacks[i] = Stacks[i] with { N = Stacks[i].N - take };
        }
        return true;
    }
}
