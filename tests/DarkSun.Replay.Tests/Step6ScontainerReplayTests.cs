using System.Text.Json.Nodes;
using DarkSun.Content;
using DarkSun.Core.Objects;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays oracle/contracts/step6/party-wand-queued-use.json: the native Give of the
/// charged wand (item 31008, pool 37), the details window opened on it with the use flag, the Use control's packet through the details callback
/// (the world route: context (0,3,37), the targeting begun), the click on the observed ground point (the cast) and the finalize(1) the cancel
/// path (Targeting.Cancel) runs (counter 65 -> 64, the item kept, the context cleared). Compared: the item rows, the inventory cells this part owns, the targeting words,
/// the input mode, the combat rows and the random state. The GUI queue, the window geometry, the character inventory (opened by sinv's code), the
/// running clock and the presentation are NOT REPLAYABLE here and are listed.
/// </summary>
public sealed class Step6ScontainerReplayTests(ITestOutputHelper output)
{
    private static string? Save()
    {
        return TestInputs.Save("SAVE01.SAV");
    }

    private static readonly (string Name, int Offset, int Width, bool Signed)[] ItemFields =
    [
        ("external_id", 0, 2, true), ("quantity_or_counter", 2, 2, true), ("next_item", 4, 2, true), ("value", 6, 2, true), ("pack", 8, 2, true),
        ("template_index", 10, 2, true), ("icon", 12, 2, true), ("counter", 14, 1, true), ("context", 15, 1, false), ("priority", 16, 1, false),
        ("position", 17, 1, true), ("name_link", 18, 2, true), ("tail", 20, 1, true),
    ];

    private static long Read(ReadOnlySpan<byte> record, int offset, int width, bool signed) => width switch
    {
        1 => signed ? (sbyte)record[offset] : record[offset],
        _ => signed ? (short)(record[offset] | record[offset + 1] << 8) : (ushort)(record[offset] | record[offset + 1] << 8),
    };

    private static List<string> CompareItems(GameWorld game, JsonObject state, IEnumerable<int>? only = null)
    {
        var differences = new List<string>();
        var pool = game.Objects.Pool(ObjectKind.Item)!;
        var stride = game.Objects.Layout.Stride(ObjectKind.Item);
        foreach (var row in state["items"]!.AsArray().Where(r => only is null || only.Contains(r!["index"]!.GetValue<int>())))
        {
            var index = row!["index"]!.GetValue<int>();
            foreach (var (name, offset, width, signed) in ItemFields)
            {
                var want = row[name]!.GetValue<long>();
                var got = Read(pool.AsSpan(index * stride, stride), offset, width, signed);
                if (want != got)
                {
                    differences.Add($"items[{index}].{name}: original {want}, C# {got}");
                }
            }
        }
        return differences;
    }

    private static void WriteItems(GameWorld game, JsonObject state)
    {
        var pool = game.Objects.Pool(ObjectKind.Item)!;
        var stride = game.Objects.Layout.Stride(ObjectKind.Item);
        foreach (var row in state["items"]!.AsArray())
        {
            var index = row!["index"]!.GetValue<int>();
            foreach (var (name, offset, width, _) in ItemFields)
            {
                var value = row[name]!.GetValue<long>();
                pool[index * stride + offset] = (byte)value;
                if (width == 2)
                {
                    pool[index * stride + offset + 1] = (byte)(value >> 8);
                }
            }
        }
    }

    private static List<string> CompareTargeting(GameWorld game, JsonObject expected)
    {
        var differences = new List<string>();
        var t = game.Targeting.State;
        var words = expected["words"]!.AsObject();
        (string, long)[] cells =
        [("9418", t.Aux2), ("941a", t.Aux), ("941c", t.SecondY), ("941e", t.SecondX), ("9420", t.Y), ("9422", t.X), ("9424", t.Target),
         ("9426", t.Caster), ("9428", t.Power), ("942d", t.CursorLegal ? 1 : 0)];
        foreach (var (name, got) in cells)
        {
            if (words[name]!.GetValue<long>() != got)
            {
                differences.Add($"item_targeting.{name}: original {words[name]}, C# {got}");
            }
        }
        if (expected["bytes"]!["942b"]!.GetValue<int>() != t.Level)
        {
            differences.Add($"item_targeting.942b: original {expected["bytes"]!["942b"]}, C# {t.Level}");
        }
        return differences;
    }

    private static List<string> CompareInventory(GameWorld game, JsonObject expected, bool details, bool context)
    {
        var differences = new List<string>();
        var s = game.Inventory.State;
        var use = game.ItemUse;
        void Check(string name, long want, long got)
        {
            if (want != got)
            {
                differences.Add($"inventory.{name}: original {want}, C# {got}");
            }
        }
        if (details)
        {
            Check("details_item", expected["details_item"]!.GetValue<long>(), s.DetailsItem);
            Check("details_toggle", expected["details_toggle"]!.GetValue<long>(), s.DetailsToggle);
            Check("details_use", expected["details_use"]!.GetValue<long>(), s.DetailsUse);
        }
        if (context)
        {
            Check("active_actor", expected["active_actor"]!.GetValue<long>(), use.ActiveActor);
            Check("active_index", expected["active_index"]!.GetValue<long>(), use.ActiveIndex);
            Check("active_mode", expected["active_mode"]!.GetValue<long>(), use.ActiveMode);
            Check("active_prompt", expected["active_prompt"]!.GetValue<long>(), use.Prompt);
        }
        return differences;
    }

    [Fact]
    public void TheQueuedWandUseThroughTheDetailsCallbackToTheFinalizedCharge()
    {
        var folder = GameDirectory.Locate();
        var save = Save();
        var (replay, reason) = folder is null ? (null, "the player's game is not at hand") : Step6Case.Load("party-wand-queued-use.json", folder, save);
        if (replay is null)
        {
            output.WriteLine($"NOT REPLAYABLE: {reason}");
            return;
        }
        var states = replay.States;
        var world = CombatInputWorld.Build(folder!, save!, states[0], replay.Root["load_segment"]!.GetValue<int>());
        var game = world.World;
        var failures = new List<string>();

        // checkpoint 2: the native Give (receiver actor 0, no giver, one RDFF -31008)
        var moved = game.Give(1, -31008, 0, 9999);
        Assert.Equal(1, moved);
        var given = CompareItems(game, states[2]);
        output.WriteLine($"Give of 31008: {(given.Count == 0 ? $"all {states[2]["items"]!.AsArray().Count} item rows equal checkpoint 2" : string.Join("; ", given))}");
        failures.AddRange(given);

        // the character inventory opens (sinv's code): its icons and the suspended scene are written from checkpoint 4
        world.Apply(states[4]);
        WriteItems(game, states[4]);
        game.SceneMode = 1;
        game.SuspendScene();
        game.Inventory.State.SelectedActor = 0;

        // checkpoint 8: the details window opens on pool item 37 with the use flag
        game.ItemUse.OpenDetails(37, 100, 60, 1);
        var opened = CompareInventory(game, states[8]["inventory"]!.AsObject(), details: true, context: false);
        output.WriteLine($"details open: {(opened.Count == 0 ? "details cells equal checkpoint 8" : string.Join("; ", opened))}; use button enabled: {game.ItemUse.UseEnabled}");
        failures.AddRange(opened);
        Assert.True(game.ItemUse.UseEnabled, "the original's call 449 is sub_3A8EA(0x3BC9, state 0), an enabled Use button");

        // checkpoint 20: the unchanged 12-word Use packet through the details callback
        game.ItemUse.DetailsCallback([2, 15305, 0, 2, 14, 0, 201, 55, unchecked((short)19322), 4, 0, 0]);
        var used = CompareInventory(game, states[20]["inventory"]!.AsObject(), details: true, context: true);
        used.AddRange(CompareTargeting(game, states[20]["item_targeting"]!.AsObject()));
        if (game.Engine.Input.UpdateMode != states[20]["cursor_mode"]!.GetValue<int>())
        {
            used.Add($"cursor_mode: original {states[20]["cursor_mode"]}, C# {game.Engine.Input.UpdateMode}");
        }
        if (game.WorldEnabled != (states[20]["world_enabled"]!.GetValue<int>() != 0))
        {
            used.Add($"world_enabled: original {states[20]["world_enabled"]}, C# {game.WorldEnabled}");
        }
        output.WriteLine($"use callback: {(used.Count == 0 ? "inventory cells, targeting words, cursor mode and world flag equal checkpoint 20" : string.Join("; ", used))}");
        failures.AddRange(used);

        // checkpoints 23 .. 34: the preview at the observed ground point, the click (commit, execute, the cast) and finalize(1) of the cancel path
        game.Targeting.Update(488, 168);
        var preview = CompareTargeting(game, states[23]["item_targeting"]!.AsObject());
        output.WriteLine($"preview: {(preview.Count == 0 ? "targeting words equal checkpoint 23" : string.Join("; ", preview))}");
        failures.AddRange(preview);
        game.Targeting.Click(488, 168);
        var final = CompareItems(game, states[34], [37]);
        final.AddRange(CompareInventory(game, states[34]["inventory"]!.AsObject(), details: true, context: true));
        final.AddRange(CompareTargeting(game, states[34]["item_targeting"]!.AsObject()));
        if (game.Engine.Input.UpdateMode != states[34]["cursor_mode"]!.GetValue<int>())
        {
            final.Add($"cursor_mode: original {states[34]["cursor_mode"]}, C# {game.Engine.Input.UpdateMode}");
        }
        final.AddRange(world.Differences(states[34], only: ["combat"]));
        output.WriteLine($"cast and finalize: {(final.Count == 0 ? $"item 37 (counter 64, context 33), the context cleared and {world.Compared} combat cells equal checkpoint 34" : string.Join("; ", final))}");
        failures.AddRange(final);
        output.WriteLine("NOT REPLAYABLE: the random state (original 51460 at load, 2034881553 at the damage call: the running game draws between the checkpoints), the GUI queue (calls 456..466, 634..644), the Use button's window rectangle, the character inventory open / rebuild / close (sinv and sscreens), the preview allocation, the running clock and game_time, the presentation");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }
}
