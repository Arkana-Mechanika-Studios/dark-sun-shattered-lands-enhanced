using System.Text.Json.Nodes;
using DarkSun.Content;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays oracle/contracts/step6/party-character-sheet.json: the native
/// statistics opener on actor 0 (checkpoint 2), then the controlled callback packet [1, 0, ...] that closes it (checkpoint 4). Compared: the scene mode
/// DS:0BC9, the world and animation enables, the input mode, the dialog word DS:11DA, the selected actor, the window and active-record pointers' presence, the
/// catalog entry the formatter's graph walk reuses, and the callback's return. The item's transient icon (the formatter's draw), the game time and the clocks
/// (the running timer) are reported as not replayable, never counted as a pass.
/// </summary>
public sealed class Step6ScreensReplayTests(ITestOutputHelper output)
{
    private static JsonObject Inventory(JsonObject state) => state["inventory"]!.AsObject();

    private static bool Present(JsonObject state, string pointer) => Inventory(state)["pointers"]![pointer]!["present"]!.GetValue<bool>();

    private static List<string> Compare(GameWorld world, CharacterScreens screens, JsonObject expected)
    {
        var inventory = Inventory(expected);
        var differences = new List<string>();
        void Cell(string name, long original, long actual)
        {
            if (original != actual)
            {
                differences.Add($"{name}: original {original}, C# {actual}");
            }
        }
        Cell("inventory.region_mode", inventory["region_mode"]!.GetValue<long>(), world.SceneMode);
        Cell("world_enabled", expected["world_enabled"]!.GetValue<long>(), world.WorldEnabled ? 1 : 0);
        Cell("animation_enabled", expected["animation_enabled"]!.GetValue<long>(), world.Engine.Animations.ResourcesEnabled ? 1 : 0);
        Cell("cursor_mode", expected["cursor_mode"]!.GetValue<long>(), world.Engine.Input.UpdateMode);
        Cell("inventory.character_dialog", inventory["character_dialog"]!.GetValue<long>(), screens.Dialog ? 1 : 0);
        Cell("inventory.selected_actor", inventory["selected_actor"]!.GetValue<long>(), screens.Actor);
        Cell("pointers.statistics_window.present", Present(expected, "statistics_window") ? 1 : 0, screens.Open == CharacterScreen.Statistics ? 1 : 0);
        Cell("pointers.active_window.present", Present(expected, "active_window") ? 1 : 0, screens.Open != CharacterScreen.None ? 1 : 0);
        Cell("pointers.inventory_window.present", Present(expected, "inventory_window") ? 1 : 0, screens.Open == CharacterScreen.Inventory ? 1 : 0);
        Cell("pointers.active_character.present", Present(expected, "active_character") ? 1 : 0, screens.ActiveActor >= 0 ? 1 : 0);
        Cell("pointers.active_combat.present", Present(expected, "active_combat") ? 1 : 0, screens.ActiveActor >= 0 ? 1 : 0);
        Cell("inventory.secondary_owner", inventory["secondary_owner"]!.GetValue<long>(), world.Inventory.State.SecondaryOwner);
        Cell("inventory.held_node", inventory["held_node"]!.GetValue<long>(), world.Inventory.State.HeldNode);
        foreach (var row in expected["catalog"]!.AsArray().Where(r => r!["index"]!.GetValue<int>() == 520))
        {
            Cell("catalog[520].pool_index", row!["pool_index"]!.GetValue<long>(), world.Objects.Entry(520).Index);
        }
        return differences;
    }

    [Fact]
    public void ThePartyCharacterSheetOpensAndCloses()
    {
        var folder = GameDirectory.Locate();
        var save = CombatTurnsReplayTests.Save();
        if (folder is null || save is null)
        {
            output.WriteLine("NOT REPLAYABLE: the player's game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return;
        }
        var (loaded, reason) = Step6Case.Load("party-character-sheet.json", folder, save);
        if (loaded is null)
        {
            output.WriteLine($"NOT REPLAYABLE: {reason}");
            return;
        }
        var states = loaded.States;
        var opened = loaded.Checkpoint("after_statistics_open");
        var closed = loaded.Checkpoint("after_statistics_callback");
        var world = CombatInputWorld.Build(folder, save, states[0], loaded.Root["load_segment"]!.GetValue<int>());
        var game = world.World;
        var screens = game.Screens;
        // the first checkpoint's scene mode, the world and animation enables and the input mode are the starting cells
        game.SceneMode = (short)Inventory(states[0])["region_mode"]!.GetValue<int>();
        game.WorldEnabled = states[0]["world_enabled"]!.GetValue<int>() != 0;
        game.Engine.Animations.ResourcesEnabled = states[0]["animation_enabled"]!.GetValue<int>() != 0;
        game.Engine.Input.UpdateMode = states[0]["cursor_mode"]!.GetValue<short>();
        var failures = new List<string>();
        Assert.Equal(CharacterScreen.None, screens.Open);

        screens.OpenStatistics(0);
        var afterOpen = Compare(game, screens, states[opened]);
        output.WriteLine($"statistics open: {(afterOpen.Count == 0 ? "every modelled cell equals checkpoint " + opened : string.Join("; ", afterOpen))}");
        failures.AddRange(afterOpen);

        var callback = loaded.Calls.First(c => c!["name"]!.GetValue<string>() == "statistics_callback")!;
        var message = callback["argument_words"]!.AsArray().Select(w => w!.GetValue<ushort>()).ToArray();
        var returned = (short)loaded.Calls.First(c => c!["name"]!.GetValue<string>() == "statistics_callback_return")!["returned_ax"]!.GetValue<int>();
        var result = screens.StatisticsCallback(message);
        if (result != returned)
        {
            failures.Add($"statistics callback return: original {returned}, C# {result}");
        }
        var afterClose = Compare(game, screens, states[closed]);
        output.WriteLine($"callback close: return {result}; {(afterClose.Count == 0 ? "every modelled cell equals checkpoint " + closed : string.Join("; ", afterClose))}");
        failures.AddRange(afterClose);
        output.WriteLine("NOT REPLAYABLE: items[0].icon 0 -> 2395 (the formatter's item draw sets the transient icon; the icon is the OJFF definition's word 12, a display cache), "
            + "game_time and the timed clocks (the running timer), the window and string cells of the display");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }
}
