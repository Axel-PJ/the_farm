using System.Text.Json.Nodes;

namespace Farm.Sim.Save;

/// <summary>
/// Schema v4 -> v5 (M2 Favors, #85): <c>world.json.gz</c> gains <c>m2.favors</c> (partial deliveries per favor id). Older
/// saves had no favors, so it starts empty.
/// </summary>
public sealed class FavorsV4ToV5 : ISaveMigration
{
    public int FromVersion => 4;

    public void Migrate(SaveDocument doc)
    {
        var m2 = (doc.World["m2"] ??= new JsonObject()).AsObject();
        m2["favors"] ??= new JsonObject();
    }
}
