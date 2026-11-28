using System.Security.Cryptography;
using System.Text.Json.Nodes;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Inventory;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Recorded-session stage 1 (oracle/contracts/playthrough/cr12-stage1, the maintainers' notes (not published)): the contract's hashes against its index, its shape (35 events), and the
/// four members' creation (events 11..28: statistics close, creation open, the creation window's controlled messages) replayed on the Core's CharacterCreation over the
/// restored party save's pools (emptied: a cold boot has no party), each event compared with the original's projection after it (the random state, the masks, the
/// four character rows, the creation record, the dialog flag and the window pointers).
/// </summary>
/// <remarks>
/// NOT REPLAYED here (the format is not the headless host's: dsun.cr12-new-game-frontend.v1 with a cold start, no numbered save, and new_game_boundary events): the eight
/// opening movies (events 0..7, 30, 31), the title (8..10, 32), the arena entry and the checkpoint save (32..34). The SDL host's rig (SdlPlaythroughRig) opens a numbered save
/// and cannot start cold; the SDL replay of this stage needs a cold-start rig and a projection for this schema.
/// </remarks>
public sealed class Cr12Stage1ReplayTests(ITestOutputHelper output)
{
    private const int FirstCreationEvent = 11;
    private const int LastCreationEvent = 28;

    /// <summary>The ratchet: events of the creation range whose projection differs from the original's. Today 0. The six that differed on legal_classes were not a Core bug: the original's
    /// statistics screen, which the accept opens, loads the member's record into the creation record when it draws (sub_70948; StatisticsDraw.Sheet in the Core), so the next member opens with the
    /// last member's legal classes (1024 after the Thief, 128 after the Preserver); this headless replay draws nothing, so the test makes that load itself after an accept.</summary>
    private const int AllowedDifferingEvents = 0;

    private static string Directory() => Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts", "playthrough", "cr12-stage1");

    private static string Hash(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    [Fact]
    public void TheContractIsBoundToItsIndexAndHas35Events()
    {
        var index = JsonNode.Parse(File.ReadAllText(Path.Combine(Directory(), "index.json")))!;
        Assert.Equal("dsun.cr12-stage-index.v1", (string?)index["schema"]);
        Assert.Equal((string?)index["replay_sha256"], Hash(Path.Combine(Directory(), "replay.json")));
        Assert.Equal((string?)index["observation_sha256"], Hash(Path.Combine(Directory(), "observation.json")));
        var replay = JsonNode.Parse(File.ReadAllText(Path.Combine(Directory(), "replay.json")))!;
        Assert.Equal((string?)index["observation_sha256"], (string?)replay["original_observation_sha256"]);
        Assert.Equal(35, replay["events"]!.AsArray().Count);
        Assert.Equal((int)index["events"]!, replay["events"]!.AsArray().Count);
    }

    private static List<string> Compare(CharacterCreation creation, DarkSun.Core.World.GameWorld world, JsonObject projection, JsonArray fields)
    {
        var rows = new List<string>();
        void Cell(string name, long original, long actual)
        {
            if (original != actual)
            {
                rows.Add($"{name}: original {original}, C# {actual}");
            }
        }
        Cell("random_state", (long)projection["random_state"]!, world.Random.State);
        Cell("character_dialog", (long)projection["character_dialog"]!, world.Screens.Dialog ? 1 : 0);
        Cell("creation_sphere_mask", (long)projection["creation_sphere_mask"]!, creation.SphereMask);
        Cell("creation_school_mask", (long)projection["creation_school_mask"]!, creation.SchoolMask);
        var pool = world.Objects.Pool(ObjectKind.Character)!;
        foreach (var row in projection["characters"]!.AsArray())
        {
            var index = (int)row!["index"]!;
            Record(rows, $"characters[{index}]", row.AsObject(), pool.AsSpan(index * 71, 71), fields);
            var classes = row["class_ids"]!.AsArray().Select(c => (int)c!).ToArray();
            for (var i = 0; i < 3; i++)
            {
                Cell($"characters[{index}].class_ids[{i}]", classes[i], pool[index * 71 + 33 + i]);
            }
        }
        var pointers = projection["pointers"]!.AsObject();
        Cell("pointers.statistics_window", (bool)pointers["statistics_window"]! ? 1 : 0, world.Screens.Open == CharacterScreen.Statistics ? 1 : 0);
        Cell("pointers.active_window", (bool)pointers["active_window"]! ? 1 : 0, creation.IsOpen || world.Screens.Open != CharacterScreen.None ? 1 : 0);
        if (projection["creation_character"] is JsonObject scratch && creation.ActiveIsScratch)
        {
            Record(rows, "creation_character", scratch, creation.Scratch, fields);
        }
        return rows;
    }

    private static void Record(List<string> rows, string name, JsonObject expected, ReadOnlySpan<byte> record, JsonArray fields)
    {
        foreach (var field in fields)
        {
            var fieldName = (string)field![1]!;
            if (expected[fieldName] is not { } value)
            {
                continue;
            }
            var offset = (int)field[0]!;
            var actual = (string)field[2]! switch
            {
                "i8" => (long)(sbyte)record[offset],
                "u8" => record[offset],
                "i16" => (short)(record[offset] | record[offset + 1] << 8),
                "u16" => (ushort)(record[offset] | record[offset + 1] << 8),
                var other => throw new InvalidDataException(other),
            };
            if ((long)value != actual)
            {
                rows.Add($"{name}.{fieldName}: original {(long)value}, C# {actual}");
            }
        }
    }

    private sealed class Recording : ICreationScreen
    {
        public void ControlState(int control, int state)
        {
        }

        public void Changed()
        {
        }
    }

    private sealed class CharsaveServices(GffArchive? charsave) : ICreationServices
    {
        public int? SavedCharacterId(int chunk) =>
            charsave?.ReadChunk(GffTag.Parse("CACT"), chunk) is { Length: >= 2 } bytes ? (short)(bytes[0] | bytes[1] << 8) : null;
    }

    [Fact]
    public void TheFourMembersCreationEqualsTheOriginal()
    {
        var folder = GameDirectory.Locate();
        var save = CombatTurnsReplayTests.Save();
        if (folder is null || save is null)
        {
            output.WriteLine("NOT REPLAYABLE: the player's game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return;
        }
        var replay = JsonNode.Parse(File.ReadAllText(Path.Combine(Directory(), "replay.json")))!;
        var events = replay["events"]!.AsArray();
        var types = JsonNode.Parse(File.ReadAllText(Path.Combine(FixtureValues.RewriteRoot(), "oracle", "contracts", "frontend", "types.json")))!;
        var fields = types["characters"]!["fields"]!.AsArray();
        var start = events[FirstCreationEvent - 1]!["expected_projection"]!.AsObject();

        var built = CombatInputWorld.Build(folder, save, new JsonObject(), 0);
        var world = built.World;
        // the cold boot has no party: the title's Create left four empty rows and the statistics window of slot 0
        Array.Clear(world.Objects.Pool(ObjectKind.Character)!);
        Array.Clear(world.Objects.Pool(ObjectKind.Combatant)!);
        for (var handle = 0; handle < 4; handle++)
        {
            world.Objects.ClearKind(handle);
        }
        world.SceneMode = 0;
        Array.Fill(world.Screens.RememberedScreen, RememberedScreenKind.None);
        world.Random.State = (uint)(long)start["random_state"]!;
        world.Screens.Dialog = true;
        world.Screens.OpenStatistics(0);
        var exe = TestInputs.ReadGameFile(Path.Combine(folder, "DSUN.EXE"));
        var charsave = Path.Combine(folder, "CHARSAVE.GFF");
        var creation = new CharacterCreation(world, CreationTables.FromExecutable(exe))
        {
            Screen = new Recording(),
            Services = new CharsaveServices(File.Exists(charsave) ? GffArchive.Parse(File.ReadAllBytes(charsave)) : null),
        };

        var differing = 0;
        string? first = null;
        for (var i = FirstCreationEvent; i <= LastCreationEvent; i++)
        {
            var e = events[i]!["event"]!.AsObject();
            var words = e["arguments"]?.AsArray().Select(a => (ushort)(int)a!).ToArray() ?? [];
            switch ((string)e["service"]!)
            {
                case "statistics_close":
                    // orig: statistics_close is the window closer sub_9199B (exe 0x8A75B), not the callback: the dialog flag stays set
                    world.Screens.CloseStatistics();
                    break;
                case "creation_open":
                    creation.Open(words[0]);
                    break;
                case "creation_message":
                    creation.Callback(words);
                    // orig: the statistics screen the accept opens draws its sheet, and the sheet loads the member's record into the creation record (sub_70948, via
                    // StatisticsDraw.Sheet); this headless replay has no presentation, so the load is made here, which is how the record keeps the last member's legal classes
                    if (!creation.IsOpen && world.Screens.Open == CharacterScreen.Statistics)
                    {
                        creation.LoadScratch(world.Screens.Actor, world.Screens.Actor);
                    }
                    break;
                default:
                    Assert.Fail($"event {i} {(string)e["id"]!}: service {(string)e["service"]!} is not a creation service");
                    break;
            }
            var rows = Compare(creation, world, events[i]!["expected_projection"]!.AsObject(), fields);
            output.WriteLine($"{i} {(string)e["id"]!}: " + (rows.Count == 0 ? "equal" : string.Join("; ", rows.Take(8)) + (rows.Count > 8 ? $" (+{rows.Count - 8})" : "")));
            if (rows.Count > 0)
            {
                differing++;
                first ??= $"{(string)e["id"]!}: {rows[0]}";
            }
        }
        Assert.True(differing <= AllowedDifferingEvents, $"{differing} of {LastCreationEvent - FirstCreationEvent + 1} creation events differ from the original (allowed {AllowedDifferingEvents}), first: {first}");
    }
}
