using System.Text.Json.Nodes;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.World;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using DarkSun.Persistence;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays the original's two front-end cases of part "ftitle": cold-title-create (the natural title, an ignored event, the Create
/// route: five flash states, the title close, the statistics open; then the statistics close) over the new game's own start state, and
/// mouse-dismissed-game-over (the all-party death over the restored party save: the healthy normalization, the four lethal damages, the normalization that
/// opens the game-over window, the modal wait that only the button ends, DS:116A = 1, the retained death queue). Cells the C# does not model are named in the output.
/// </summary>
public sealed class FrontTitleReplayTests(ITestOutputHelper output)
{
    private sealed class Recording : ITitleHost
    {
        public List<(int Control, int State)> States { get; } = [];
        public List<string> Log { get; } = [];
        public int Presents { get; private set; }
        public GuiControls? Controls { get; private set; }

        public GuiControls OpenWindow(bool fresh)
        {
            Log.Add($"open {fresh}");
            Controls = new GuiControls(new[] { 2048, 2049, 2050, 2051 }.Select(id => new GuiControlRecord("BUTN", id, 0, 0, 10, 10)))
            {
                StateChanged = (id, state) => States.Add((id, state)),
            };
            return Controls;
        }

        public void CloseWindow(bool toWorld) => Log.Add($"close {toWorld}");

        public void Present() => Presents++;

        public void Refresh()
        {
        }
    }

    private static long Read(ReadOnlySpan<byte> record, int offset, string type) => type switch
    {
        "i8" => (sbyte)record[offset],
        "u8" => record[offset],
        "i16" => (short)(record[offset] | record[offset + 1] << 8),
        "u16" => (ushort)(record[offset] | record[offset + 1] << 8),
        _ => throw new InvalidDataException($"unknown field type {type}"),
    };

    private static void Compare(List<string> failures, string name, long original, long actual)
    {
        if (original != actual)
        {
            failures.Add($"{name}: original {original}, C# {actual}");
        }
    }

    private static (string Folder, string Save)? Environment_()
    {
        var folder = GameDirectory.Locate();
        var save = CombatTurnsReplayTests.Save();
        return folder is null || save is null ? null : (folder, save);
    }

    // the new game as the title leaves it: the empty bank restored over region 42
    private static GameWorld NewGameWorld(string folder)
    {
        GffArchive Open(string name) => GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, name)));
        var resource = Open("RESOURCE.GFF");
        var world = SavedWorld.Restore(NewGameBank.Create(), Open("GPLDATA.GFF"), Open("RGN2A.GFF"), new WorldRegisters(), new LoggedScriptWorld(_ => { }),
            new GameResources(Open("SEGOBJEX.GFF"), resource));
        world.LoadExecutableTables(TestInputs.ReadGameFile(Path.Combine(folder, "DSUN.EXE")));
        world.Screens.Dialog = true;
        return world;
    }

    private static List<string> CompareTitle(GameWorld world, TitleScreen title, bool windowPointer, JsonObject state, JsonObject types)
    {
        var failures = new List<string>();
        Compare(failures, "random_state", state["random_state"]!.GetValue<long>(), world.Random.State);
        Compare(failures, "character_dialog", state["character_dialog"]!.GetValue<long>(), world.Screens.Dialog ? 1 : 0);
        Compare(failures, "region_mode", state["region_mode"]!.GetValue<long>(), world.SceneMode);
        Compare(failures, "all_party_dead", state["all_party_dead"]!.GetValue<long>(), world.GameOver ? 1 : 0);
        var fields = types["characters"]!["fields"]!.AsArray();
        var pool = world.Objects.Pool(ObjectKind.Character)!;
        foreach (var row in state["characters"]!.AsArray())
        {
            var index = row!["index"]!.GetValue<int>();
            foreach (var field in fields)
            {
                if (row.AsObject().TryGetPropertyValue(field![1]!.GetValue<string>(), out var value) && value is not null && value is not JsonArray)
                {
                    Compare(failures, $"characters[{index}].{field[1]}", value.GetValue<long>(), Read(pool.AsSpan(index * 71, 71), field[0]!.GetValue<int>(), field[2]!.GetValue<string>()));
                }
            }
        }
        var pointers = state["pointers"]!.AsObject();
        bool Present(string name) => pointers[name]!["present"]!.GetValue<bool>();
        Compare(failures, "pointers.title_window.present", Present("title_window") ? 1 : 0, windowPointer ? 1 : 0);
        Compare(failures, "pointers.statistics_window.present", Present("statistics_window") ? 1 : 0, world.Screens.Open == CharacterScreen.Statistics ? 1 : 0);
        Compare(failures, "pointers.active_window.present", Present("active_window") ? 1 : 0, world.Screens.Open != CharacterScreen.None ? 1 : 0);
        Compare(failures, "pointers.active_character.present", Present("active_character") ? 1 : 0, world.Screens.ActiveActor >= 0 ? 1 : 0);
        if (Present("active_character"))
        {
            Compare(failures, "pointers.active_character.offset", pointers["active_character"]!["offset"]!.GetValue<long>(), 4 + world.Screens.ActiveActor * 71);
            Compare(failures, "pointers.active_combat.offset", pointers["active_combat"]!["offset"]!.GetValue<long>(), 4 + world.Screens.ActiveActor * 58);
        }
        Compare(failures, "pointers.save_window.present", Present("save_window") ? 1 : 0, 0);
        Compare(failures, "pointers.game_over_window.present", Present("game_over_window") ? 1 : 0, 0);
        return failures;
    }

    [Fact]
    public void TheColdTitleIgnoresAnEventThenCreateFlashesClosesAndOpensTheStatistics()
    {
        if (Environment_() is not { } env)
        {
            output.WriteLine("NOT REPLAYABLE: the player's game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return;
        }
        var (folder, save) = env;
        var (loaded, reason) = Step6Case.Frontend("cold-title-create.json", folder, save);
        if (loaded is null)
        {
            output.WriteLine($"NOT REPLAYABLE: {reason}");
            return;
        }
        var states = loaded.States;
        var world = NewGameWorld(folder);
        // the cold boot's startup draw is the case's own first random state (the original seeds from its timer)
        world.Random.State = states[0]["random_state"]!.GetValue<uint>();
        var host = new Recording();
        var title = new TitleScreen(world) { Host = host };
        var windowPointer = false;
        var failures = new List<string>();

        void Check(string step, int checkpoint)
        {
            var differences = CompareTitle(world, title, windowPointer, states[checkpoint], loaded.Types);
            output.WriteLine($"{step}: {(differences.Count == 0 ? "every modelled cell equals checkpoint " + checkpoint : string.Join("; ", differences))}");
            failures.AddRange(differences.Select(d => $"{step}: {d}"));
        }

        // the natural title window (boot flag 1)
        title.Open(1);
        windowPointer = true;
        Check("natural title", 1);
        // call 0: the ignored event 0
        Assert.Equal(0, title.Callback(GuiMessage.Of(loaded.Calls[0]!["argument_words"]!.AsArray().Select(w => w!.GetValue<int>()).ToArray())));
        Check("ignored event 0", 2);
        Assert.True(host.States.Count == 0, "an ignored event flashes nothing");
        // call 2: Create (event 2, control 2049)
        var create = loaded.Calls[2]!["argument_words"]!.AsArray().Select(w => w!.GetValue<int>()).ToArray();
        Assert.Equal(0, title.Callback(GuiMessage.Of(create)));
        Check("Create", 4);
        var expected = loaded.Calls.Where(c => c!["name"]!.GetValue<string>() == "button_set_state" && c["sequence"]!.GetValue<int>() < 15)
            .Select(c => (c!["argument_words"]![2]!.GetValue<int>(), c["argument_words"]![4]!.GetValue<int>())).ToList();
        Assert.True(expected.SequenceEqual(host.States), $"flash: original [{string.Join(' ', expected)}], C# [{string.Join(' ', host.States)}]");
        Assert.Equal(["open True", "close False"], host.Log);
        Assert.False(title.IsOpen);
        // the statistics open: the case's arguments are the two pool pointers and actor 0 (the pools' bases at offset 4)
        var open = loaded.Calls.First(c => c!["name"]!.GetValue<string>() == "statistics_open")!["argument_words"]!.AsArray().Select(w => w!.GetValue<int>()).ToArray();
        Assert.Equal(0, open[4]);
        Assert.Equal(4, open[0]);
        Assert.Equal(4, open[2]);
        // call 72: the statistics close
        world.Screens.CloseStatistics();
        Check("statistics close", 6);
        output.WriteLine("NOT REPLAYABLE: the clock (the running timer) and the original's window segments and linear addresses (runtime allocations); the title window pointer "
            + "is the stale pointer of a closed window (modelled as set by the open), the save menu rows are fsave's");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    private sealed class Modal(Func<GuiMessage> next) : IGameOverHost, IGuiMessageSource
    {
        public GuiControls OpenWindow() => new([new GuiControlRecord("BUTN", GameOver.Button, 0, 0, 319, 199)]);

        public IGuiMessageSource Messages => this;

        public GuiMessage Next() => next();

        public void CloseWindow()
        {
        }

        public void Present()
        {
        }
    }

    [Fact]
    public void TheAllPartyDeathOpensTheGameOverWindowThatOnlyItsButtonDismisses()
    {
        if (Environment_() is not { } env)
        {
            output.WriteLine("NOT REPLAYABLE: the player's game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return;
        }
        var (folder, save) = env;
        var (loaded, reason) = Step6Case.Frontend("mouse-dismissed-game-over.json", folder, save);
        if (loaded is null)
        {
            output.WriteLine($"NOT REPLAYABLE: {reason}");
            return;
        }
        var states = loaded.States;
        var built = CombatInputWorld.Build(folder, save, states[0], loaded.Root["load_segment"]!.GetValue<int>());
        var world = built.World;
        world.SceneMode = (short)states[0]["region_mode"]!.GetValue<int>();
        var failures = new List<string>();

        void Check(string step, int checkpoint)
        {
            var state = states[checkpoint];
            var differences = new List<string>();
            Compare(differences, "all_party_dead", state["all_party_dead"]!.GetValue<long>(), world.GameOver ? 1 : 0);
            Compare(differences, "region_mode", state["region_mode"]!.GetValue<long>(), world.SceneMode);
            Compare(differences, "death_count", state["death_count"]!.GetValue<long>(), world.CombatState.DeathCount);
            var queue = state["death_queue"]!.AsArray().Select(v => v!.GetValue<int>()).ToArray();
            for (var i = 0; i < queue.Length && i < world.CombatState.DeathCount; i++)
            {
                Compare(differences, $"death_queue[{i}]", queue[i], world.CombatState.DeathQueue[i]);
            }
            var pool = world.Objects.Pool(ObjectKind.Combatant)!;
            foreach (var row in state["party_combat"]!.AsArray())
            {
                var index = row!["index"]!.GetValue<int>();
                var (_, slot) = world.Objects.Entry(index);
                Compare(differences, $"party_combat[{index}].hit_points", row["hit_points"]!.GetValue<long>(), Read(pool.AsSpan(slot * 58, 58), 0, "i16"));
                Compare(differences, $"party_combat[{index}].status", row["status"]!.GetValue<long>(), Read(pool.AsSpan(slot * 58, 58), 28, "i8"));
            }
            output.WriteLine($"{step}: {(differences.Count == 0 ? "every modelled cell equals checkpoint " + checkpoint : string.Join("; ", differences))}");
            failures.AddRange(differences.Select(d => $"{step}: {d}"));
        }

        // the window's own cells at the modal-ready boundary (checkpoint 12): the scene suspended (2), nothing dismissed, DS:116A set
        GameOver? game = null;
        var polls = 0;
        GuiMessage output_message = default;
        game = new GameOver(world)
        {
            Host = new Modal(() =>
            {
                polls++;
                if (polls == 1)
                {
                    // the keys the original polled past: Enter is type 6 / control 0 and keeps the wait going (the diagnostic case)
                    Check("modal-ready", 12);
                    Assert.True(game!.IsOpen);
                    return GuiMessage.KeyPressed(0x1C0D);
                }
                var press = loaded.Root["gui_inputs"]!.AsArray().First(i => i!["producer"]!.GetValue<string>() == "native_modal_window_poll_return")!["packet_words"]!.AsArray()
                    .Select(w => w!.GetValue<int>()).ToArray();
                output_message = GuiMessage.Of(press);
                return output_message;
            }),
        };
        world.Flow.Links.GameOver = game.Run;

        world.Flow.End.ResetParty();
        Check("healthy normalization", 2);
        for (var member = 0; member < 4; member++)
        {
            Assert.True(world.Damage.Apply(member, 1000));
            Check($"damage {member}", 4 + member * 2);
        }
        world.Flow.End.ResetParty();
        Check("game over returned", 20);
        Assert.False(game.IsOpen);
        Assert.True(polls >= 2, "the key did not end the modal wait; the button did");
        Assert.Equal(GameOver.Button, game.LastMessage.ControlId);
        var packet = loaded.Root["gui_inputs"]!.AsArray().First(i => i!["producer"]!.GetValue<string>() == "native_modal_window_poll_return")!["packet_words"]!.AsArray()
            .Select(w => w!.GetValue<int>()).Take(8).ToArray();
        Assert.True(packet.SequenceEqual(game.LastMessage.ToArray().Take(8).Select(w => (int)w)), "the modal output's first eight words");
        output.WriteLine("NOT REPLAYABLE: the clock and the random state's drift (the running timer), the window segments (words 8 and 9 of the modal output), "
            + "the input queue's byte counts, the button rectangle's inclusive edge ([0,0,318,198]) and the mouse device packets (the host's SDL events)");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }
}
