using System.Globalization;
using System.Text;

namespace Farm.Sim.Time;

/// <summary>
/// The Morning Town Ledger recap (ADR-004): what the town did while nobody was watching — items produced, fuel burned, lure
/// arrivals and bills that ended up blocked (latest reason per bill).
/// </summary>
public sealed class MorningLedger
{
    public long FromTick { get; init; }
    public long ToTick { get; init; }
    public SortedDictionary<string, int> Produced { get; init; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, double> FuelBurned { get; init; } = new(StringComparer.Ordinal);
    /// <summary>One line per lure arrival, in order.</summary>
    public List<string> Lures { get; init; } = [];
    /// <summary>Bill key → latest block reason.</summary>
    public SortedDictionary<string, string> Blocked { get; init; } = new(StringComparer.Ordinal);
    /// <summary>One card text per season_turned entry in the reported slice, in ledger order.</summary>
    public List<string> SeasonTurned { get; init; } = [];
    /// <summary>One line per NPC arrival (a landmark finished and its NPC settled in), in ledger order.</summary>
    public List<string> NpcArrived { get; init; } = [];
    /// <summary>One line per completed favor, crediting who delivered, in ledger order.</summary>
    public List<string> FavorsDone { get; init; } = [];

    public bool IsEmpty => Produced.Count == 0 && FuelBurned.Count == 0 && Lures.Count == 0 && Blocked.Count == 0 && SeasonTurned.Count == 0 && NpcArrived.Count == 0 && FavorsDone.Count == 0;

    /// <summary>Rolls up the entries not yet reported (from <see cref="World.LedgerCursor"/>) without moving the cursor.</summary>
    public static MorningLedger Build(World world)
    {
        var from = Math.Clamp(world.LedgerCursor, 0, world.Ledger.Count);
        var entries = world.Ledger.Skip(from).ToList();
        var ledger = new MorningLedger { FromTick = entries.Count > 0 ? entries[0].Tick : world.Clock.TickCount, ToTick = world.Clock.TickCount };
        foreach (var e in entries)
        {
            switch (e.Kind)
            {
                case LedgerKinds.Produced when e.Subject is not null:
                    ledger.Produced[e.Subject] = ledger.Produced.GetValueOrDefault(e.Subject) + (int)e.Amount; break;
                case LedgerKinds.FuelBurned when e.Subject is not null:
                    ledger.FuelBurned[e.Subject] = Math.Round(ledger.FuelBurned.GetValueOrDefault(e.Subject) + e.Amount, 4); break;
                case LedgerKinds.Lure:
                    ledger.Lures.Add(e.Message); break;
                case LedgerKinds.BillBlocked when e.Subject is not null:
                    var i = e.Message.LastIndexOf(": ", StringComparison.Ordinal);
                    ledger.Blocked[e.Subject] = i >= 0 ? e.Message[(i + 2)..] : e.Message; break;
                case LedgerKinds.SeasonTurned:
                    ledger.SeasonTurned.Add(e.Message); break;
                case LedgerKinds.NpcSettled:
                    ledger.NpcArrived.Add(e.Message); break;
                case LedgerKinds.FavorDone:
                    ledger.FavorsDone.Add(e.Message); break;
            }
        }
        return ledger;
    }

    /// <summary>Builds the recap and marks everything up to now as reported.</summary>
    public static MorningLedger Take(World world)
    {
        var l = Build(world);
        world.LedgerCursor = world.Ledger.Count;
        return l;
    }

    /// <summary>
    /// Readable NPC title from a snake_case content id: <c>retired_blacksmith</c> → <c>The Retired Blacksmith</c>.
    /// Display-only; the id stays the stored key.
    /// </summary>
    public static string NpcTitle(string npcId)
    {
        var words = npcId.Split('_', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => char.ToUpperInvariant(w[0]) + w[1..]);
        return "The " + string.Join(' ', words);
    }

    /// <summary>
    /// The arrival line the Ledger stores for a landmark's NPC, e.g. <c>The Retired Blacksmith has moved into the Smithy.</c>
    /// The place name's leading "The" is lower-cased to match the spec's sentence style.
    /// </summary>
    public static string ArrivalLine(string npcId, string placeName)
    {
        var place = placeName.StartsWith("The ", StringComparison.Ordinal) ? "the " + placeName[4..] : placeName;
        return $"{NpcTitle(npcId)} has moved into {place}.";
    }

    /// <summary>Stable plain-text rendering (also the golden-file format).</summary>
    public string Render()
    {
        var sb = new StringBuilder("Morning Town Ledger\n");
        void Section(string title, IEnumerable<string> lines)
        {
            var l = lines.ToList();
            sb.Append(title).Append(l.Count == 0 ? ": none\n" : ":\n");
            foreach (var x in l) sb.Append("  ").Append(x).Append('\n');
        }
        var inv = CultureInfo.InvariantCulture;
        Section("Produced", Produced.Select(kv => $"{kv.Value} x {kv.Key}"));
        Section("Fuel burned", FuelBurned.Select(kv => $"{kv.Value.ToString("0.##", inv)} x {kv.Key}"));
        Section("Lure arrivals", Lures);
        Section("Blocked bills", Blocked.Select(kv => $"{kv.Key}: {kv.Value}"));
        // NPC arrivals, favors done and Season Turned cards come after the four existing sections and only when present, so the output is unchanged otherwise.
        if (NpcArrived.Count > 0) Section("NPC arrived", NpcArrived);
        if (FavorsDone.Count > 0) Section("Favors done", FavorsDone);
        foreach (var card in SeasonTurned)
        {
            sb.Append("Season Turned:\n");
            foreach (var line in card.Split('\n')) sb.Append("  ").Append(line).Append('\n');
        }
        return sb.ToString();
    }
}
