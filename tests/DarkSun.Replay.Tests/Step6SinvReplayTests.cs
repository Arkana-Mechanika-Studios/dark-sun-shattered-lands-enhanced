using System.Text.Json.Nodes;
using DarkSun.Content;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays the character inventory cases of oracle/contracts/step6:
/// party-inventory-move-equip (rebuild, pickup of a worn cell with the unwear hook, validation, placement in storage, the same back to the worn
/// cell with the wear hook, each compared with the checkpoint after it) and party-inventory-stack-split (native Give of a stack, pickup, split,
/// validation, placement, rebuild). The compared cells are the typed item, character, combat and catalog rows, the effect list, the free lists, the
/// random state and the screen's cells (the held graph and node, the character graphs, the cell map outside the residue cells, the selection words).
/// The actors, the visible list, the window pointers, the clocks and everything the screens draw are not modelled here and never counted as a pass.
/// </summary>
public sealed class Step6SinvReplayTests(ITestOutputHelper output)
{
    private const int RebuildOffset = 448523;
    private const int PickupOffset = 453338;
    private const int PlaceOffset = 453531;
    private const int ValidateOffset = 454482;
    private const int SplitOffset = 456389;

    private static (Step6Case? Case, string? Reason, string? Folder, string? Save) Open(string file)
    {
        var folder = GameDirectory.Locate();
        var save = Step6SinvWorld.Save();
        if (folder is null || save is null)
        {
            return (null, "the player's game or the maintainers' saved game SAVE01.SAV (not published) is not at hand", folder, save);
        }
        var (loaded, reason) = Step6Case.Load(file, folder, save);
        return (loaded, reason, folder, save);
    }

    // runs the preparations from the checkpoint on while they are this part's, comparing each result with the checkpoint after it
    private List<string> Replay(Step6Case source, Step6SinvWorld world, int start)
    {
        var failures = new List<string>();
        var inventory = world.Inventory;
        foreach (var step in source.Root["controlled_preparations"]!.AsArray())
        {
            if (step!["before_checkpoint"]!.GetValue<int>() < start)
            {
                continue;
            }
            var offset = step["function_file_offset"]!.GetValue<int>();
            var args = step["argument_words"]!.AsArray().Select(a => a!.GetValue<int>()).ToArray();
            int? ax = null;
            // the check has teeth: before a mutating operation the world is not the state after it
            var after = source.States[step["after_checkpoint"]!.GetValue<int>()];
            if (offset is PickupOffset or PlaceOffset or SplitOffset && world.Differences(after).Count == 0)
            {
                failures.Add($"{step["purpose"]}: the world already equals the checkpoint after the operation, so the comparison proves nothing");
            }
            switch (offset)
            {
                case RebuildOffset: inventory.Rebuild((short)args[0]); break;
                case PickupOffset: inventory.Pickup(args[0]); break;
                case ValidateOffset: ax = inventory.Validate(args[0], args[1], args[2]); break;
                case PlaceOffset: ax = inventory.Place(args[0]); break;
                case SplitOffset: ax = inventory.Split(); break;
                default:
                    output.WriteLine($"stopped before {step["purpose"]} (function 0x{offset:X}: not an operation of this part)");
                    return failures;
            }
            var label = $"{step["purpose"]} (checkpoint {step["after_checkpoint"]})";
            var differences = world.Differences(source.States[step["after_checkpoint"]!.GetValue<int>()]);
            output.WriteLine($"{label}: {(differences.Count == 0 ? "equal" : string.Join("; ", differences))}");
            failures.AddRange(differences.Select(d => $"{label}: {d}"));
            if (ax is { } got && offset is ValidateOffset or PlaceOffset or SplitOffset)
            {
                var original = (short)step["returned_ax"]!.GetValue<int>();
                output.WriteLine($"  AX: original {original}, C# {(short)got}");
                if (original != (short)got)
                {
                    failures.Add($"{label}: AX original {original}, C# {(short)got}");
                }
            }
        }
        return failures;
    }

    [Fact]
    public void TheMoveAndEquipCase()
    {
        var (source, reason, folder, save) = Open("party-inventory-move-equip.json");
        if (source is null)
        {
            output.WriteLine($"NOT REPLAYABLE: {reason}");
            return;
        }
        var start = source.Checkpoint("after_inventory_open");
        var world = Step6SinvWorld.Build(source, folder!, save!, start);
        var failures = Replay(source, world, start);
        output.WriteLine("NOT REPLAYABLE here: the opener, details open / close, item context and the closer (parts sscreens and scontainer), the actors, visible list, window pointers and clock cells");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void TheMoveAndEquipReturnGapCase()
    {
        var (source, reason, folder, save) = Open("party-inventory-move-equip-return-gap.json");
        if (source is null)
        {
            output.WriteLine($"NOT REPLAYABLE: {reason}");
            return;
        }
        var start = source.Checkpoint("after_inventory_open");
        var world = Step6SinvWorld.Build(source, folder!, save!, start);
        var failures = Replay(source, world, start);
        output.WriteLine("INCOMPLETE CASE: the recorder lost the return of call 104 (details close); only the operations before it are compared");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void TheStackSplitCase()
    {
        var (source, reason, folder, save) = Open("party-inventory-stack-split.json");
        if (source is null)
        {
            output.WriteLine($"NOT REPLAYABLE: {reason}");
            return;
        }
        var start = source.Checkpoint("after_inventory_open");
        var world = Step6SinvWorld.Build(source, folder!, save!, start);
        var failures = Replay(source, world, start);
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }
}
