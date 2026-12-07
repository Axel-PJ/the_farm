using Farm.Sim;
using Farm.Sim.Logistics;
using Farm.Sim.Stations;
using Xunit;

namespace Farm.Sim.Tests;

/// <summary>M2.5 C4 (ADR-007 §6): <see cref="Keepsakes.Despawn"/> is the only way a creature leaves the world.</summary>
public sealed class KeepsakeDespawnTests
{
    private static IEnumerable<LedgerEntry> Lost(World world) =>
        world.Ledger.Where(l => l.Kind == LedgerKinds.ItemLost);

    [Fact]
    public void Keepsake_returns_to_a_stockpile_and_the_creature_is_removed()
    {
        var t = new Town_();
        t.Stock(10, 5);
        var treant = t.Worker("treant", 5, 5);
        var s = t.State(treant);
        s.KeepsakeItem = "copper_bar";
        Workers.SetState(treant, s);

        Keepsakes.Despawn(t.World, Town_.Db, treant, s);

        Assert.Equal(1, t.Count("copper_bar"));
        Assert.False(t.World.TryGetEntity(treant.Id, out _));
        Assert.Empty(Lost(t.World));
        Assert.Null(s.KeepsakeItem);
    }

    [Fact]
    public void Without_a_keepsake_the_creature_is_removed_and_stock_and_ledger_are_unchanged()
    {
        var t = new Town_();
        t.Stock(10, 5);
        t.Store("copper_bar", 2);
        var treant = t.Worker("treant", 5, 5);
        var s = t.State(treant);
        var ledgerBefore = t.World.Ledger.Count;

        Keepsakes.Despawn(t.World, Town_.Db, treant, s);

        Assert.False(t.World.TryGetEntity(treant.Id, out _));
        Assert.Equal(2, t.Count("copper_bar"));
        Assert.Equal(ledgerBefore, t.World.Ledger.Count);
    }

    [Fact]
    public void No_stockpile_logs_the_keepsake_as_lost_and_removes_the_creature()
    {
        var t = new Town_();
        var treant = t.Worker("treant", 5, 5);
        var s = t.State(treant);
        s.KeepsakeItem = "copper_bar";

        Keepsakes.Despawn(t.World, Town_.Db, treant, s);

        var entry = Assert.Single(Lost(t.World));
        Assert.Equal("copper_bar", entry.Subject);
        Assert.Equal(1, entry.Amount);
        Assert.False(t.World.TryGetEntity(treant.Id, out _));
    }

    [Fact]
    public void Full_stockpile_logs_the_keepsake_as_lost()
    {
        var t = new Town_();
        t.Stock(10, 5, 1, 1);
        t.Store("wood", 1000);                          // fill the single 1x1 tile
        var treant = t.Worker("treant", 5, 5);
        var s = t.State(treant);
        s.KeepsakeItem = "copper_bar";

        Keepsakes.Despawn(t.World, Town_.Db, treant, s);

        var entry = Assert.Single(Lost(t.World));
        Assert.Equal("copper_bar", entry.Subject);
        Assert.Equal(1, entry.Amount);
        Assert.Equal(0, t.Count("copper_bar"));
        Assert.False(t.World.TryGetEntity(treant.Id, out _));
    }

    [Fact]
    public void Unknown_item_is_logged_as_lost_without_throwing()
    {
        var t = new Town_();
        t.Stock(10, 5);
        var treant = t.Worker("treant", 5, 5);
        var s = t.State(treant);
        s.KeepsakeItem = "nope";

        var ex = Record.Exception(() => Keepsakes.Despawn(t.World, Town_.Db, treant, s));

        Assert.Null(ex);
        var entry = Assert.Single(Lost(t.World));
        Assert.Equal("nope", entry.Subject);
        Assert.False(t.World.TryGetEntity(treant.Id, out _));
    }

    [Fact]
    public void Claim_habitat_without_wheat_despawns_the_creature_and_returns_its_keepsake()
    {
        var t = new Town_();
        t.Stock(2, 2);                                  // stockpile elsewhere, no wheat anywhere
        var habitat = t.Habitat("loam_patch", 20, 20);
        var treant = t.Worker("treant", 20, 20);
        var s = t.State(treant);
        s.Activity = Activities.Arriving;
        s.KeepsakeItem = "copper_bar";
        s.Job = new JobState
        {
            Kind = JobKind.Arrive,
            Key = $"arrive:{treant.Id}",
            Stops = [new Stop { Action = StopAction.Claim, Entity = habitat.Id }],
        };
        Workers.SetState(treant, s);

        t.Run(1);

        Assert.False(t.World.TryGetEntity(treant.Id, out _));
        Assert.Equal(1, t.Count("copper_bar"));
        Assert.Empty(Lost(t.World));
    }
}
