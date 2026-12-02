using System.Text.Json.Nodes;

namespace Farm.Sim.Save;

/// <summary>
/// Schema v2 -> v3 (M1 Step 9): <c>world.json.gz</c> gains <c>contracts</c> (ids of fulfilled contracts). Older saves had
/// no contracts, so the list starts empty; treasury and tech were already persisted and are untouched.
/// </summary>
public sealed class ContractsV2ToV3 : ISaveMigration
{
    public int FromVersion => 2;

    public void Migrate(SaveDocument doc) => doc.World["contracts"] ??= new JsonArray();
}
