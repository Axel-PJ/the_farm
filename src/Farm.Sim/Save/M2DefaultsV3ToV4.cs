using System.Text.Json.Nodes;

namespace Farm.Sim.Save;

/// <summary>
/// Schema v3 -> v4 (M2 Step 1a, ADR-006): <c>world.json.gz</c> gains the <c>m2</c> extension object with clean defaults.
/// The calendar itself needs no stored state (season/year derive from <c>clock.day</c> and <c>days_per_season</c>, crop
/// withering from the clock), so an M1 save loads unchanged and keeps every crop, bill and worker.
/// </summary>
public sealed class M2DefaultsV3ToV4 : ISaveMigration
{
    public int FromVersion => 3;

    public void Migrate(SaveDocument doc) => doc.World["m2"] ??= new JsonObject();
}
