using System.Security.Cryptography;
using System.Text.Json.Nodes;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Core.World;
using DarkSun.Host.Headless;
using DarkSun.Persistence;
using DarkSun.Presentation;

namespace DarkSun.Host.Tests;

/// <summary>
/// The C# host of the event lockstep (docs/LOCKSTEP_HOST.md): request validation, the answers to the script's
/// questions, event order and skipping, and the projection's field names. The tests that run events need the player's game
/// and a saved game (the maintainers' saved game SAVE01.SAV (not published) of the project, or the file DSUN_LOCKSTEP_SAVE names) and pass without them.
/// </summary>
public sealed class EventLockstepTests
{
    // entries the survey shows run to their end from this save (3:68 plays two sounds, 19:129 and 74:422 show text and 74:422
    // draws random numbers), one that stops on the Clone opcode (48:118; it ran on to Teleport before the save's registers were read; the request does not name SEGOBJEX.GFF, so no actors are built) and one that asks a menu question (12:100)
    private static (int Chunk, int Entry) Sounds => (3, 68);
    private static (int Chunk, int Entry) Text => (19, 129);
    private static (int Chunk, int Entry) Random => (74, 422);
    private static (int Chunk, int Entry) Teleport => (48, 118);
    private static (int Chunk, int Entry) Menu => (12, 100);

    // ---- request validation (no game needed)

    private static JsonObject Valid() => JsonNode.Parse("""
        {"schema":"dsun.lockstep-events.v1","projection":"dsun.world-state.v1","exe_sha256":"AB","save":{"path":"s.sav","sha256":"CD","bank":0},
         "archives":{"GPLDATA.GFF":"0000000000000000000000000000000000000000000000000000000000000000"},"random_state":12345,
         "events":[{"id":"e1","type":"gpl","chunk":62,"entry":2717,"inputs":{"menu":[1,2],"yes_no":[1],"strings":["NAME"],"numbers":[3]}}]}
        """)!.AsObject();

    [Fact]
    public void AValidRequestParsesWithItsInputs()
    {
        var request = EventRequest.Parse(Valid());
        var e = Assert.Single(request.Events);
        Assert.Equal(("e1", LockstepEventType.Gpl, 62, 2717), (e.Id, e.Type, e.Chunk, e.Entry));
        Assert.Equal([1, 2], e.Inputs.Menu);
        Assert.Equal([1], e.Inputs.YesNo);
        Assert.Equal(["NAME"], e.Inputs.Strings);
        Assert.Equal([3], e.Inputs.Numbers);
        Assert.Equal(12345u, request.RandomState);
        Assert.Equal(0, request.Bank);
    }

    [Fact]
    public void TheExampleRequestOfTheDocsParses()
    {
        var path = Path.Combine(FindUp("docs", "lockstep-events.example.json") ?? "", "docs", "lockstep-events.example.json");
        if (!File.Exists(path))
        {
            return;
        }
        Assert.NotEmpty(EventRequest.Parse(JsonNode.Parse(File.ReadAllText(path))!.AsObject()).Events);
    }

    [Theory]
    [InlineData("schema", "dsun.lockstep-request.v1")]
    [InlineData("projection", "dsun.game-state.v1")]
    public void ARequestForAnotherSchemaOrProjectionIsRejected(string field, string value)
    {
        var request = Valid();
        request[field] = value;
        Assert.Throws<RequestRejectedException>(() => EventRequest.Parse(request));
    }

    [Theory]
    [InlineData("""{"id":"e1","type":"gpl","chunk":1,"entry":1}""", "repeated")]
    [InlineData("""{"id":"","type":"gpl","chunk":1,"entry":1}""", "empty")]
    [InlineData("""{"id":"x","type":"exe","chunk":1,"entry":1}""", "not gpl or mas")]
    [InlineData("""{"id":"x","type":"gpl","chunk":"one","entry":1}""", "not an integer")]
    [InlineData("""{"id":"x","type":"gpl","chunk":1,"entry":1,"inputs":{"clicks":[1]}}""", "unknown input kind")]
    [InlineData("""{"id":"x","type":"gpl","chunk":1,"entry":1,"inputs":{"menu":["1"]}}""", "non-integer")]
    [InlineData("""{"id":"x","type":"gpl","chunk":1,"entry":1,"inputs":{"strings":[1]}}""", "non-string")]
    [InlineData("""{"id":"x","type":"gpl","chunk":1,"entry":1,"inputs":{"yes_no":1}}""", "not an array")]
    public void ABadEventIsRejected(string eventJson, string reason)
    {
        var request = Valid();
        request["events"]!.AsArray().Add(JsonNode.Parse(eventJson));
        var e = Assert.Throws<RequestRejectedException>(() => EventRequest.Parse(request));
        Assert.Contains(reason, e.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("random_state", -1)]
    [InlineData("random_state", 4294967296)]
    public void ARandomStateOutsideThirtyTwoBitsIsRejected(string field, long value)
    {
        var request = Valid();
        request[field] = value;
        Assert.Throws<RequestRejectedException>(() => EventRequest.Parse(request));
    }

    [Fact]
    public void ARequestMissingItsArchivesOrSaveIsRejected()
    {
        foreach (var field in new[] { "archives", "save", "events", "exe_sha256" })
        {
            var request = Valid();
            request.Remove(field);
            Assert.Throws<RequestRejectedException>(() => EventRequest.Parse(request));
        }
    }

    [Fact]
    public void AnArchiveNeedsItsSha256()
    {
        var request = Valid();
        request["archives"]!["GPLDATA.GFF"] = "short";
        Assert.Throws<RequestRejectedException>(() => EventRequest.Parse(request));
    }

    // ---- the answers (no game needed)

    private static (TextWindow Window, EventInput Input) Window(EventInputs inputs)
    {
        var input = new EventInput();
        input.Begin(inputs);
        return (new TextWindow(input), input);
    }

    private static EventInputs With(int[]? menu = null, int[]? yesNo = null) => new(menu ?? [], yesNo ?? [], [], []);

    [Theory]
    [InlineData(1, 1)]
    [InlineData(0, 0)]
    [InlineData(2, 0)]
    public void TheYesNoQuestionIsAnsweredFromYesNo(int answer, int accumulator)
    {
        var (window, input) = Window(With(yesNo: [answer]));
        Assert.Equal(accumulator, window.YesNo());
        Assert.Empty(input.Unused);
    }

    [Fact]
    public void AYesNoQuestionWithNoAnswerLeftIsInputExhausted()
    {
        var (window, _) = Window(With(menu: [1]));
        Assert.Throws<InputExhaustedException>(() => window.YesNo());
    }

    [Fact]
    public void AMenuIsAnsweredInOrderAndAnExtraQuestionExhaustsTheInput()
    {
        var (window, input) = Window(With(menu: [2, 1]));
        OpenMenu(window);
        Assert.Equal(2, window.MenuChoice());
        OpenMenu(window);
        Assert.Equal(1, window.MenuChoice());
        OpenMenu(window);
        Assert.Throws<InputExhaustedException>(() => window.MenuChoice());
        Assert.Empty(input.Unused);
    }

    [Fact]
    public void AMenuAnswerOutsideTheMenuIsInvalidNotDefaulted()
    {
        var (window, _) = Window(With(menu: [3]));
        OpenMenu(window);
        Assert.Throws<InputInvalidException>(() => window.MenuChoice());
    }

    [Fact]
    public void ShownTextIsRecordedAsPagesAndUnusedAnswersAreReported()
    {
        var (window, input) = Window(new EventInputs([5], [1], ["NAME"], [3]));
        window.Print("Hello"u8, 0);
        window.Print("END"u8, 0);
        Assert.Equal(["Hello"], input.Pages);
        Assert.Equal(new Dictionary<string, int> { ["menu"] = 1, ["yes_no"] = 1, ["strings"] = 1, ["numbers"] = 1 }, input.Unused);
    }

    private static void OpenMenu(TextWindow window)
    {
        window.MenuLine(0, "Title"u8);
        window.MenuLine(1, "First"u8);
        window.MenuLine(2, "Second"u8);
    }

    // ---- the projection (no game needed)

    [Fact]
    public void EveryOrderAndActorFieldHasOneName()
    {
        var orders = WorldFieldTables.CanonicalOrderFields.Select(f => f.Name).ToList();
        Assert.Equal(orders.Count, orders.Distinct().Count());
        Assert.DoesNotContain("clear_word", orders);
        Assert.Contains("idle_chunk", orders);
        Assert.Equal(20, WorldFieldTables.ActorFields.Count);
    }

    [Fact]
    public void TheMapBitplanesInvertTheSavedLayout()
    {
        var planes = new byte[3136];
        new System.Random(7).NextBytes(planes);
        var bank = new SaveBank(0, new Dictionary<int, byte[]> { [SavedWorld.MapFlags] = planes });
        var live = SavedWorld.LiveMap(new RegionGrid(new byte[RegionGrid.Cells]), bank);
        Assert.Equal(planes, WorldStateProjection.MapFlagPlanes(live));
    }

    // ---- events on the real save

    private sealed record Setup(string Root, string Game, string SavePath, SaveBank Bank)
    {
        public string Out => Directory.CreateDirectory(Path.Combine(Root, "build", "tmp", "lockstep-tests")).FullName;
    }

    private static Setup? TryLocate()
    {
        var game = GameDirectory.Locate();
        var root = FindUp("DarkSun.slnx");
        if (game is null || root is null)
        {
            return null;
        }
        var save = Environment.GetEnvironmentVariable("DSUN_LOCKSTEP_SAVE") is { Length: > 0 } fromEnvironment ? fromEnvironment
            : TestInputs.Save("SAVE01.SAV") ?? Path.Combine(root, "build", "saves", "SAVE01.SAV");
        return File.Exists(save) && File.Exists(Path.Combine(game, "DSUN.EXE"))
            ? new Setup(root, game, save, SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(save))).Banks[0]) : null;
    }

    /// <summary>The folder above the test binaries that holds the given relative path.</summary>
    private static string? FindUp(params string[] relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, Path.Combine(relative))) || Directory.Exists(Path.Combine(dir.FullName, Path.Combine(relative))))
            {
                return dir.FullName;
            }
        }
        return null;
    }

    private static string Sha(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    private static JsonObject Request(Setup s, uint random, params (string Id, (int Chunk, int Entry) Entry, string? Inputs)[] events)
    {
        var region = $"RGN{SavedWorld.RegionNumber(s.Bank):X2}.GFF";
        var request = new JsonObject
        {
            ["schema"] = EventRequest.Schema,
            ["projection"] = WorldStateProjection.Name,
            ["exe_sha256"] = Sha(Path.Combine(s.Game, "DSUN.EXE")),
            ["save"] = new JsonObject { ["path"] = s.SavePath, ["sha256"] = Sha(s.SavePath), ["bank"] = 0 },
            ["archives"] = new JsonObject
            {
                ["GPLDATA.GFF"] = Sha(Path.Combine(s.Game, "GPLDATA.GFF")),
                [region] = Sha(Path.Combine(s.Game, region)),
            },
            ["random_state"] = random,
            ["events"] = new JsonArray([.. events.Select(e => (JsonNode)new JsonObject
            {
                ["id"] = e.Id, ["type"] = "gpl", ["chunk"] = e.Entry.Chunk, ["entry"] = e.Entry.Entry,
                ["inputs"] = e.Inputs is null ? new JsonObject() : JsonNode.Parse(e.Inputs),
            })]),
        };
        return request;
    }

    private static (int Code, JsonObject? Response) Run(Setup s, JsonObject request)
    {
        var requestPath = Path.Combine(s.Out, "request.json");
        var responsePath = Path.Combine(s.Out, "response.json");
        File.Delete(responsePath);
        var bytes = System.Text.Encoding.UTF8.GetBytes(request.ToJsonString());
        File.WriteAllBytes(requestPath, bytes);
        var code = EventLockstep.Run(bytes, request, requestPath, responsePath);
        return (code, File.Exists(responsePath) ? JsonNode.Parse(File.ReadAllText(responsePath))!.AsObject() : null);
    }

    private static string Status(JsonObject response, int index) => (string)response["events"]![index]!["status"]!;

    [Fact]
    public void EventsRunInOrderOnOneWorldAndEachStateFollowsTheLast()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        var (code, response) = Run(s, Request(s, 12345, ("a", Sounds, null), ("b", Text, null), ("c", Random, null)));
        Assert.Equal(0, code);
        Assert.Equal(["a", "b", "c"], response!["events"]!.AsArray().Select(e => (string)e!["id"]!));
        Assert.All(response["events"]!.AsArray(), e => Assert.Equal("ran", (string)e!["status"]!));
        Assert.Equal(["sound 36", "sound 37"], response["events"]![0]!["services"]!.AsArray().Select(x => (string)x!));
        Assert.Single(response["events"]![1]!["text"]!.AsArray());
        // only the third event draws random numbers: the generator's state moves there and nowhere else
        Assert.Equal(12345, (long)response["events"]![0]!["state"]!["random_state"]!);
        Assert.Equal(12345, (long)response["events"]![1]!["state"]!["random_state"]!);
        Assert.NotEqual(12345, (long)response["events"]![2]!["state"]!["random_state"]!);
    }

    [Fact]
    public void TheSeedSetsTheGeneratorAndTheSameRequestAnswersTheSame()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        var request = Request(s, 777, ("r", Random, null));
        var first = Run(s, request).Response!["events"]![0]!["state"]!.ToJsonString();
        var again = Run(s, request).Response!["events"]![0]!["state"]!.ToJsonString();
        Assert.Equal(first, again);
        var other = Run(s, Request(s, 778, ("r", Random, null))).Response!["events"]![0]!["state"]!["random_state"];
        Assert.NotEqual(777, (long)other!);
        Assert.NotEqual(first, Run(s, Request(s, 778, ("r", Random, null))).Response!["events"]![0]!["state"]!.ToJsonString());
    }

    [Fact]
    public void ARunWithoutAnswersFailsInputExhaustedKeepsItsStateAndSkipsTheRest()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        var (code, response) = Run(s, Request(s, 1, ("a", Sounds, null), ("b", Menu, null), ("c", Sounds, null), ("d", Sounds, null)));
        Assert.Equal(1, code);
        Assert.Equal(["ran", "input exhausted", "skipped", "skipped"], Enumerable.Range(0, 4).Select(i => Status(response!, i)));
        var failed = response!["events"]![1]!;
        Assert.Contains("input exhausted", (string)failed["reason"]!, StringComparison.Ordinal);
        Assert.NotNull(failed["state"]);            // the state after the failed event, so the harness sees how far it got
        Assert.NotEmpty(failed["text"]!.AsArray()); // what it showed before it asked
        Assert.Null(response["events"]![2]!["state"]);
        Assert.Equal(4, response["events"]!.AsArray().Count);
    }

    [Fact]
    public void AnswersAreConsumedAndWhatIsLeftOverIsReported()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        var (_, none) = Run(s, Request(s, 1, ("m", Menu, null)));
        var (_, answered) = Run(s, Request(s, 1, ("m", Menu, """{"menu":[1],"numbers":[4]}""")));
        var before = none!["events"]![0]!["text"]!.AsArray().Count;
        var after = answered!["events"]![0]!["text"]!.AsArray().Count;
        Assert.True(after > before, $"the first answer should let the script go on and show more ({before} pages, then {after})");
        Assert.Equal(1, (int)answered["events"]![0]!["unused_inputs"]!["numbers"]!);
    }

    [Fact]
    public void AnEventTheCSharpCannotRunIsUnsupportedWithItsReasonAndState()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        var (code, response) = Run(s, Request(s, 1, ("t", Teleport, null), ("after", Sounds, null)));
        Assert.Equal(1, code);
        Assert.Equal("unsupported", Status(response!, 0));
        Assert.Contains("Clone", (string)response!["events"]![0]!["reason"]!, StringComparison.Ordinal);
        Assert.Equal("25 SpawnActors", (string)response["events"]![0]!["last_opcode"]!);
        Assert.NotNull(response["events"]![0]!["state"]);
        Assert.Equal("skipped", Status(response, 1));
    }

    [Theory]
    [InlineData("exe_sha256")]
    [InlineData("save")]
    [InlineData("archives")]
    public void AHashThatDoesNotMatchRejectsTheRequestWithoutAResponse(string what)
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        var request = Request(s, 1, ("a", Sounds, null));
        var wrong = new string('0', 64);
        switch (what)
        {
            case "exe_sha256":
                request[what] = wrong;
                break;
            case "save":
                request["save"]!["sha256"] = wrong;
                break;
            default:
                request["archives"]!["GPLDATA.GFF"] = wrong;
                break;
        }
        var (code, response) = Run(s, request);
        Assert.Equal(2, code);
        Assert.Null(response);
    }

    [Fact]
    public void ARegionArchiveTheRequestDoesNotNameRejectsTheRequest()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        var request = Request(s, 1, ("a", Sounds, null));
        var region = $"RGN{SavedWorld.RegionNumber(s.Bank):X2}.GFF";
        request["archives"]!.AsObject().Remove(region);
        Assert.Equal(2, Run(s, request).Code);
    }

    /// <summary>The names LOCKSTEP_HOST.md lists for dsun.world-state.v1, each present in the state or listed as unmodelled.</summary>
    [Fact]
    public void TheProjectionHasEveryFieldTheProtocolListsOrNamesItUnmodelled()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        var (_, response) = Run(s, Request(s, 1, ("a", Sounds, null)));
        var state = response!["events"]![0]!["state"]!.AsObject();
        var unmodelled = response["unmodelled"]!.AsArray().Select(x => (string)x!).ToList();
        bool Covered(string name) => state.ContainsKey(name) || unmodelled.Any(u => u == name || u.StartsWith(name + "[", StringComparison.Ordinal));

        var listed = new List<string>();
        listed.AddRange(Enumerable.Range(0x20, 13).Select(slot => $"name_{slot:x2}"));
        listed.AddRange(["global_flags", "global_words", "global_longs", "global_strings"]);
        listed.AddRange(["local_flags", "local_words", "local_longs", "local_strings"]);
        listed.Add("object_catalog");
        listed.AddRange(Enumerable.Range(1, 5).Select(k => $"pool_{k}"));
        foreach (var actor in Enumerable.Range(0, ActorTable.Capacity))
        {
            listed.AddRange(WorldFieldTables.ActorFields.Keys.Select(f => $"actor_{actor}_{f}"));
        }
        listed.AddRange(Enumerable.Range(0, VisibleObjects.Capacity).Select(i => $"visible_{i}_actor"));
        foreach (var order in Enumerable.Range(0, OrderTable.Slots))
        {
            listed.AddRange(WorldFieldTables.CanonicalOrderFields.Select(f => $"order_{order}_{f.Name}"));
        }
        listed.AddRange(["active_order_head", "free_lists", "catalog_counts", "effects", "effect_count", "map_flags",
            "party_guest_joined", "party_guest_handle", "random_state"]);

        var missing = listed.Where(name => !Covered(name)).Take(10).ToList();
        Assert.True(missing.Count == 0, "missing: " + string.Join(", ", missing));
        // nothing is invented: a name the protocol does not list is not in the state either
        var known = listed.ToHashSet();
        var invented = state.Select(p => p.Key).Where(k => !known.Contains(k)).Take(10).ToList();
        Assert.True(invented.Count == 0, "not listed by the protocol: " + string.Join(", ", invented));
        // and nothing both present and unmodelled
        Assert.True(!unmodelled.Any(state.ContainsKey), "a field is both present and unmodelled");
    }

    [Fact]
    public void TheProjectionOfALoadedSaveReproducesTheSavedBlocks()
    {
        if (TryLocate() is not { } s)
        {
            return;
        }
        // the sounds event changes no world cell, so its state is the loaded save's
        var (_, response) = Run(s, Request(s, 1, ("a", Sounds, null)));
        var state = response!["events"]![0]!["state"]!;
        Assert.Equal(Convert.ToHexStringLower(s.Bank.Blocks[SavedWorld.MapFlags][..3136]), (string)state["map_flags"]!);
        Assert.Equal(Convert.ToHexStringLower(s.Bank.Blocks[SavedWorld.EffectList]), (string)state["effects"]!);
        var actors = s.Bank.Blocks[SavedWorld.Actors];
        Assert.Equal(actors[0], (byte)(int)state["actor_0_flags"]!);
        Assert.Equal((short)(actors[ActorTable.RecordSize * 3 + 26] | actors[ActorTable.RecordSize * 3 + 27] << 8), (int)state["actor_3_template"]!);
        Assert.Equal((sbyte)s.Bank.Blocks[SavedWorld.Orders][18], (int)state["order_0_next"]!);
    }
}
