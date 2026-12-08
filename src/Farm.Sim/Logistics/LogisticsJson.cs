using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Farm.Sim.Logistics;

/// <summary>Shared snake_case serializer options for logistics entity payloads (<see cref="Entity.Data"/>).</summary>
internal static class LogisticsJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    public static T Read<T>(Entity e) where T : new() => e.Data is null ? new T() : e.Data.Deserialize<T>(Options) ?? new T();
    public static void Write<T>(Entity e, T state) => e.Data = (JsonObject)JsonSerializer.SerializeToNode(state, Options)!;
}

/// <summary>Reservation key builders (one string per claimable thing so the table stays a flat map).</summary>
internal static class Keys
{
    public static string Tile(int x, int y) => $"tile:{x},{y}";
    public static string Station(EntityId id) => $"station:{id}";
    public static string Src(EntityId id, string item) => $"src:{id}:{item}";
    public static string Room(EntityId id) => $"room:{id}";
    public static string In(EntityId station, string item) => $"in:{station}:{item}";
    public static string InTotal(EntityId station) => $"in:{station}";
    /// <summary>Inbound materials claimed for a construction site (one key per item).</summary>
    public static string Site(EntityId site, string item) => $"site:{site}:{item}";
    /// <summary>Concurrent builders on a construction site.</summary>
    public static string Build(EntityId site) => $"build:{site}";
    public static string Worker(EntityId id) => $"worker:{id}";
    public static string Light(EntityId id) => $"light:{id}";
    public static string RailLine(EntityId lineId, string item) => $"line:{lineId}:{item}";
}
