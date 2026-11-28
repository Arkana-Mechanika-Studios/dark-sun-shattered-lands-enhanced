using System.Text.Json.Nodes;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Inventory;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays oracle/contracts/frontend/cold-creation-fighter-accept.json: the native creation
/// open on party slot 0, the DONE gate, the Fighter toggle off and on, the prime-stat reroll and the accepted finalize, each controlled call compared
/// with the checkpoint after it: the random state, the scratch character record and the masks, the four party rows, the active-record pointers and the
/// statistics window. The case is a cold boot without a load; the C# start state is the case's own first checkpoint (its projected cells over an empty
/// character pool) over the restored party save's world, which only provides the pools: the new-game start (the title's Start) is ftitle's part.
/// </summary>
public sealed class FrontCreateReplayTests(ITestOutputHelper output)
{
    private sealed class Recording : ICreationScreen
    {
        public List<(int Control, int State)> Events { get; } = [];

        public void ControlState(int control, int state) => Events.Add((control, state));

        public void Changed()
        {
        }
    }

    private sealed class CharsaveServices(GffArchive? charsave) : ICreationServices
    {
        public int? SavedCharacterId(int chunk) =>
            charsave?.ReadChunk(GffTag.Parse("CACT"), chunk) is { Length: >= 2 } bytes ? (short)(bytes[0] | bytes[1] << 8) : null;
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

    private static void CompareRecord(List<string> failures, string name, JsonObject expected, ReadOnlySpan<byte> record, JsonArray fields)
    {
        foreach (var field in fields)
        {
            var field_name = field![1]!.GetValue<string>();
            if (expected.TryGetPropertyValue(field_name, out var value) && value is not null)
            {
                Compare(failures, $"{name}.{field_name}", value.GetValue<long>(), Read(record, field[0]!.GetValue<int>(), field[2]!.GetValue<string>()));
            }
        }
    }

    private static List<string> CompareState(CharacterCreation creation, DarkSun.Core.World.GameWorld world, JsonObject state, JsonObject types)
    {
        var failures = new List<string>();
        Compare(failures, "random_state", state["random_state"]!.GetValue<long>(), world.Random.State);
        Compare(failures, "character_dialog", state["character_dialog"]!.GetValue<long>(), world.Screens.Dialog ? 1 : 0);
        Compare(failures, "creation_sphere_mask", state["creation_sphere_mask"]!.GetValue<long>(), creation.SphereMask);
        Compare(failures, "creation_school_mask", state["creation_school_mask"]!.GetValue<long>(), creation.SchoolMask);
        var layout = types["characters"]!.AsObject();
        var fields = layout["fields"]!.AsArray();
        var pool = world.Objects.Pool(ObjectKind.Character)!;
        foreach (var row in state["characters"]!.AsArray())
        {
            var index = row!["index"]!.GetValue<int>();
            CompareRecord(failures, $"characters[{index}]", row.AsObject(), pool.AsSpan(index * 71, 71), fields);
        }
        var pointers = state["pointers"]!.AsObject();
        bool Present(string name) => pointers[name]!["present"]!.GetValue<bool>();
        Compare(failures, "pointers.active_character.present", Present("active_character") ? 1 : 0, creation.ActiveIsScratch || world.Screens.ActiveActor >= 0 ? 1 : 0);
        Compare(failures, "pointers.statistics_window.present", Present("statistics_window") ? 1 : 0, world.Screens.Open == CharacterScreen.Statistics ? 1 : 0);
        Compare(failures, "pointers.active_window.present", Present("active_window") ? 1 : 0,
            creation.IsOpen || world.Screens.Open != CharacterScreen.None ? 1 : 0);
        if (state["creation_character"] is JsonObject scratch)
        {
            if (creation.ActiveIsScratch)
            {
                CompareRecord(failures, "creation_character", scratch, creation.Scratch, fields);
                Compare(failures, "pointers.active_character.offset", pointers["active_character"]!["offset"]!.GetValue<long>(), 0x48);
            }
            else
            {
                var slot = world.Screens.ActiveActor;
                CompareRecord(failures, "creation_character (the party record)", scratch, pool.AsSpan(slot * 71, 71), fields);
                Compare(failures, "pointers.active_character.offset", pointers["active_character"]!["offset"]!.GetValue<long>(), 4 + slot * 71);
                Compare(failures, "pointers.active_combat.offset", pointers["active_combat"]!["offset"]!.GetValue<long>(), 4 + slot * 58);
            }
        }
        return failures;
    }

    [Fact]
    public void TheColdCreationOfAFighterIsAccepted()
    {
        var folder = GameDirectory.Locate();
        var save = CombatTurnsReplayTests.Save();
        if (folder is null || save is null)
        {
            output.WriteLine("NOT REPLAYABLE: the player's game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return;
        }
        var (loaded, reason) = Step6Case.Frontend("cold-creation-fighter-accept.json", folder, save);
        if (loaded is null)
        {
            output.WriteLine($"NOT REPLAYABLE: {reason}");
            return;
        }
        var states = loaded.States;
        var built = CombatInputWorld.Build(folder, save, states[0], loaded.Root["load_segment"]!.GetValue<int>());
        var world = built.World;
        // the case's first checkpoint over an empty character and combat pool: nothing of the restored party is left (the cold boot has no party)
        Array.Clear(world.Objects.Pool(ObjectKind.Character)!);
        Array.Clear(world.Objects.Pool(ObjectKind.Combatant)!);
        for (var handle = 0; handle < 4; handle++)
        {
            world.Objects.ClearKind(handle);
        }
        world.SceneMode = 0;
        world.Screens.Dialog = states[0]["character_dialog"]!.GetValue<int>() != 0;
        // the executable's initial remembered screens are 0 (DS:4971 is zero in the file image)
        Array.Fill(world.Screens.RememberedScreen, RememberedScreenKind.None);
        world.Random.State = states[0]["random_state"]!.GetValue<uint>();

        var exe = TestInputs.ReadGameFile(Path.Combine(folder, "DSUN.EXE"));
        var charsavePath = Path.Combine(folder, "CHARSAVE.GFF");
        var screen = new Recording();
        var creation = new CharacterCreation(world, CreationTables.FromExecutable(exe))
        {
            Screen = screen,
            Services = new CharsaveServices(File.Exists(charsavePath) ? GffArchive.Parse(File.ReadAllBytes(charsavePath)) : null),
        };
        var failures = new List<string>();

        // expected control states: the creation window's button_set_state rows of a native call (the window pointer's segment of the capture)
        List<(int Control, int State)> Expected(JsonObject call, JsonObject? last)
        {
            var first = call["first_call_sequence"]!.GetValue<int>();
            var end = call["last_call_sequence"]!.GetValue<int>();
            var window = loaded.Calls.First(c => c!["name"]!.GetValue<string>() == "creation_class_toggle")!["argument_words"];
            _ = window;
            return [.. loaded.Calls
                .Where(c => c!["sequence"]!.GetValue<int>() >= first && c["sequence"]!.GetValue<int>() <= end && c["name"]!.GetValue<string>() == "button_set_state"
                    && c["argument_words"]![1]!.GetValue<int>() is 33590 or 36050
                    && c["argument_words"]![2]!.GetValue<int>() < 4096)
                .Select(c => (c!["argument_words"]![2]!.GetValue<int>(), c["argument_words"]![4]!.GetValue<int>()))];
        }

        void Check(string step, int checkpoint, JsonObject? preparation)
        {
            var differences = CompareState(creation, world, states[checkpoint], loaded.Types);
            if (preparation is not null)
            {
                var expected = Expected(preparation, null);
                var actual = screen.Events;
                if (!expected.SequenceEqual(actual))
                {
                    differences.Add($"control states: original [{string.Join(' ', expected.Select(e => $"{e.Control}:{e.State}"))}], C# [{string.Join(' ', actual.Select(e => $"{e.Control}:{e.State}"))}]");
                }
            }
            screen.Events.Clear();
            output.WriteLine($"{step}: {(differences.Count == 0 ? "every modelled cell equals checkpoint " + checkpoint : string.Join("; ", differences))}");
            failures.AddRange(differences.Select(d => $"{step}: {d}"));
        }

        var preparations = loaded.Root["controlled_preparations"]!.AsArray().Select(p => p!.AsObject()).ToArray();
        // 0: the title closes (ftitle's); 1: creation opens
        creation.Open(0);
        Check("creation open", 4, preparations[1]);
        creation.DoneGate();
        Check("DONE gate", 6, preparations[2]);
        creation.ToggleClass(3, false, true);
        Check("Fighter toggled off", 8, preparations[3]);
        creation.ToggleClass(3, false, true);
        Check("Fighter toggled on", 10, preparations[4]);
        var returned = loaded.Calls.First(c => c!["name"]!.GetValue<string>() == "creation_stat_roll_return" && c["sequence"]!.GetValue<int>() == 181)!["returned_ax"]!.GetValue<int>();
        var rolled = creation.ScoreService(0, true, 0, 1);
        Compare(failures, "stat roll AX", returned, rolled);
        Check("prime stat reroll", 12, preparations[5]);
        creation.Finish(0, true);
        Check("accepted finalize", 14, null);
        var discipline = loaded.Calls.First(c => c!["name"]!.GetValue<string>() == "creation_discipline_return")!["returned_ax"]!.GetValue<int>();
        Compare(failures, "discipline AX", discipline, (ushort)creation.DisciplineResult);
        output.WriteLine("NOT REPLAYABLE: clock (the running timer), the title window pointer (ftitle), the window segments and the save menu rows (fsave), "
            + "the button_set_state rows of windows other than the creation window's class and DONE controls (the host's screens); the start state is the case's first checkpoint, not the new-game state");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }
}
