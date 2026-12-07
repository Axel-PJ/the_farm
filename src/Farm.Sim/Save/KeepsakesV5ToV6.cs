namespace Farm.Sim.Save;

/// <summary>
/// Schema v5 -> v6 (M2.5 keepsakes): workers gain <c>keepsake_item</c>. Older saves had no keepsakes, and an absent field
/// reads as <c>null</c> (no keepsake held), so there is nothing to rewrite.
/// </summary>
public sealed class KeepsakesV5ToV6 : ISaveMigration
{
    public int FromVersion => 5;

    public void Migrate(SaveDocument doc) { }
}
