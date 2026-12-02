using System.Text.Json;
using System.Text.Json.Serialization;

namespace Farm.Sim;

/// <summary>Stable entity identity (ADR-004). Never reused within a save; 0 is invalid.</summary>
[JsonConverter(typeof(EntityIdJsonConverter))]
public readonly record struct EntityId(ulong Value)
{
    public static readonly EntityId None = new(0);
    public bool IsValid => Value != 0;
    public override string ToString() => Value.ToString();
}

internal sealed class EntityIdJsonConverter : JsonConverter<EntityId>
{
    public override EntityId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => new(reader.GetUInt64());
    public override void Write(Utf8JsonWriter writer, EntityId value, JsonSerializerOptions options) => writer.WriteNumberValue(value.Value);
}

/// <summary>Monotonic uint64 id source. The next value is persisted so ids stay stable across saves.</summary>
public sealed class EntityIdAllocator
{
    public ulong Next { get; private set; } = 1;

    public EntityId Allocate()
    {
        if (Next == ulong.MaxValue) throw new InvalidOperationException("EntityId space exhausted.");
        return new EntityId(Next++);
    }

    /// <summary>Restores the persisted counter (used by save/load).</summary>
    public void Restore(ulong next)
    {
        if (next == 0) throw new ArgumentOutOfRangeException(nameof(next), "Next id must be >= 1.");
        Next = next;
    }
}
