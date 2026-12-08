using Farm.Protocol;
using Farm.Sim;
using Farm.Sim.Masteries;
using Farm.Sim.WorldGen;

namespace Farm.Server;

/// <summary>Server-side natural shortcut opening and replication.</summary>
public sealed partial class GameServer
{
    private void OpenShortcut(Session s, CommandMsg msg, OpenShortcutIntent t)
    {
        if (string.IsNullOrEmpty(t.Id))
        {
            Ack(s, msg.ClientSeq, CommandStatus.Invalid, "Unknown shortcut.");
            return;
        }

        Shortcut? shortcut = null;
        foreach (var sc in IslandShortcuts.For(World.Seed))
        {
            if (sc.Id == t.Id)
            {
                shortcut = sc;
                break;
            }
        }
        if (shortcut is null)
        {
            Ack(s, msg.ClientSeq, CommandStatus.Invalid, "Unknown shortcut.");
            return;
        }

        if (!shortcut.Tiles.Any(tile => DistanceTo(s, tile.X, tile.Y, 1, 1) <= _opt.InteractRange))
        {
            Ack(s, msg.ClientSeq, CommandStatus.Rejected, "Too far away.");
            return;
        }

        if (!CheckMasteryUnlock(s.Player!, shortcut.Id, out var lockError))
        {
            Ack(s, msg.ClientSeq, CommandStatus.Rejected, lockError);
            return;
        }

        var err = IslandShortcuts.Open(World, shortcut.Id);
        if (err != ShortcutError.None)
        {
            Ack(s, msg.ClientSeq, CommandStatus.Rejected, ShortcutErrorMessage(err));
            return;
        }

        GrantMasteryAction(s, MasteryIds.Exploration, "open_shortcut");
        SendInventory(s);
        Ack(s, msg.ClientSeq, CommandStatus.Ok);
    }

    private static string ShortcutErrorMessage(ShortcutError err) => err switch
    {
        ShortcutError.Unknown => "Unknown shortcut.",
        ShortcutError.AlreadyOpen => "Shortcut is already open.",
        ShortcutError.NotFound => "Shortcut not present in this world.",
        _ => err.ToString(),
    };

    private List<ShortcutSnapshot> ShortcutSnapshots()
    {
        var result = new List<ShortcutSnapshot>();
        foreach (var sc in IslandShortcuts.For(World.Seed))
        {
            var present = true;
            foreach (var (x, y) in sc.Tiles)
            {
                if (!World.InBounds(x, y)) { present = false; break; }
                var kind = World.GetTile(x, y).Kind;
                if (kind != sc.ClosedKind && kind != sc.OpenKind) { present = false; break; }
            }
            if (!present) continue;
            result.Add(new ShortcutSnapshot
            {
                Id = sc.Id,
                X = sc.Tiles[0].X,
                Y = sc.Tiles[0].Y,
                Open = IslandShortcuts.IsOpen(World, sc),
            });
        }
        return result;
    }
}
