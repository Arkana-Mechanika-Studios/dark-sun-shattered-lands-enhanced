using System.Security.Cryptography;
using System.Text.Json.Nodes;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Host.Headless;
using DarkSun.Persistence;
using DarkSun.Presentation;

namespace DarkSun.Host.Tests;

/// <summary>
/// The frame-scheduled event lockstep, dsun.lockstep-events.v2 (docs/LOCKSTEP_HOST.md, "Frame-scheduled v2"): request
/// validation, top-level frame events, the frames run while a question is open, the timing fields, and a script fired by a frame
/// while the outer script is paused at its question. Tests that run events need the player's game and the party save
/// (the maintainers' saved game SAVE01.SAV (not published) of the project, or the file DSUN_LOCKSTEP_SAVE names); like the v1 tests they pass without them, so
/// <see cref="TheEventTestsHadTheGameAndTheSave"/> reports whether they could run.
/// </summary>
public sealed partial class EventLockstepV2Tests
{
    private static (int Chunk, int Entry) Sounds => (3, 68);
    private static (int Chunk, int Entry) Menu => (12, 100);

    private static JsonObject Valid() => JsonNode.Parse("""
        {"schema":"dsun.lockstep-events.v2","projection":"dsun.world-state.v1","exe_sha256":"AB","save":{"path":"s.sav","sha256":"CD","bank":0},
         "archives":{"GPLDATA.GFF":"0000000000000000000000000000000000000000000000000000000000000000"},"random_state":12345,
         "clock":{"mode":"manual-96hz","initial_tick":7,"initial_tick_pending":false,"initial_palette_due":true},
         "events":[{"id":"f1","type":"frame","ticks":3},
                   {"id":"d","type":"gpl","chunk":20,"entry":371,
                    "inputs":{"strings":[{"value":"abc","before_answer":[{"ticks":1},{"ticks":2}]}],"menu":[{"value":1,"before_answer":[]}]}}]}
        """)!.AsObject();

    [Fact]
    public void AValidV2RequestParsesWithItsClockFramesAndScheduledAnswers()
    {
        var request = EventRequest.Parse(Valid());
        Assert.True(request.IsV2);
        Assert.Equal(new ClockSeed(7, false, true), request.Clock);
        Assert.Equal((LockstepEventType.Frame, 3u), (request.Events[0].Type, request.Events[0].Ticks));
        var inputs = request.Events[1].Inputs;
        Assert.Equal(["abc"], inputs.Strings);
        Assert.Equal([1], inputs.Menu);
        Assert.Equal([[1u, 2u]], inputs.Schedule!.Strings);
        Assert.Equal([System.Array.Empty<uint>()], inputs.Schedule.Menu);
    }

    [Fact]
    public void AStringAnswerNamingALocalStringTypesTheTextTheGameHolds()
    {
        // a question whose answer is game text (the manual's word) names the local string the script copied it into; it is read when the question opens
        var request = Valid();
        request["events"]![1]!["inputs"]!["strings"] = JsonNode.Parse("""[{"value":"abc","before_answer":[]},{"value":{"local_string":3},"before_answer":[]}]""");
        var inputs = EventRequest.Parse(request).Events[1].Inputs;
        Assert.Equal([-1, 3], inputs.StringSlots);
        var variables = new ScriptVariables();
        "word"u8.CopyTo(variables.LocalStrings.AsSpan(3 * ScriptVariables.StringSize));
        var input = new EventInput { Variables = variables };
        input.Begin(inputs);
        var window = new TextWindow(input);
        Assert.Equal("abc"u8.ToArray(), input.ReadLine(window));
        Assert.Equal("word"u8.ToArray(), input.ReadLine(window));
        foreach (var bad in new[] { """{"local_string":10}""", """{"local_string":0,"x":1}""", """{"global_string":0}""" })
        {
            request["events"]![1]!["inputs"]!["strings"] = JsonNode.Parse($$"""[{"value":{{bad}},"before_answer":[]}]""");
            Assert.Throws<RequestRejectedException>(() => EventRequest.Parse(request));
        }
    }

    [Fact]
    public void AV1RequestStillParsesAsV1WithNoClockNoFramesAndNoSchedule()
    {
        var v1 = JsonNode.Parse("""
            {"schema":"dsun.lockstep-events.v1","projection":"dsun.world-state.v1","exe_sha256":"AB","save":{"path":"s.sav","sha256":"CD"},
             "archives":{"GPLDATA.GFF":"0000000000000000000000000000000000000000000000000000000000000000"},"random_state":1,
             "events":[{"id":"e","type":"gpl","chunk":1,"entry":2,"inputs":{"menu":[1],"strings":["x"]}}]}
            """)!.AsObject();
        var request = EventRequest.Parse(v1);
        Assert.False(request.IsV2);
        Assert.Null(request.Events[0].Inputs.Schedule);
        // a frame event, a clock and scheduled answers belong to v2
        v1["events"]!.AsArray().Add(JsonNode.Parse("""{"id":"f","type":"frame","ticks":1}"""));
        Assert.Throws<RequestRejectedException>(() => EventRequest.Parse(v1));
    }

    [Theory]
    [InlineData("clock", null)]
    [InlineData("clock.mode", "real-time")]
    [InlineData("clock.initial_tick", -1)]
    [InlineData("clock.initial_tick", 4294967296)]
    [InlineData("clock.initial_tick", "7")]
    [InlineData("clock.initial_tick_pending", 1)]
    [InlineData("clock.extra", 1)]
    public void ABadClockIsRejected(string path, object? value)
    {
        var request = Valid();
        var parts = path.Split('.');
        var holder = parts.Length == 1 ? request : request[parts[0]]!.AsObject();
        if (value is null)
        {
            holder.Remove(parts[^1]);
        }
        else
        {
            holder[parts[^1]] = JsonValue.Create(value is int i ? (long)i : value);
        }
        Assert.Throws<RequestRejectedException>(() => EventRequest.Parse(request));
    }

    [Theory]
    [InlineData("""{"id":"x","type":"frame"}""")]
    [InlineData("""{"id":"x","type":"frame","ticks":-1}""")]
    [InlineData("""{"id":"x","type":"frame","ticks":1.5}""")]
    [InlineData("""{"id":"x","type":"frame","ticks":1,"inputs":{}}""")]
    [InlineData("""{"id":"x","type":"gpl","chunk":1,"entry":1,"inputs":{"menu":[1]}}""")]
    [InlineData("""{"id":"x","type":"gpl","chunk":1,"entry":1,"inputs":{"menu":[{"value":1}]}}""")]
    [InlineData("""{"id":"x","type":"gpl","chunk":1,"entry":1,"inputs":{"menu":[{"before_answer":[]}]}}""")]
    [InlineData("""{"id":"x","type":"gpl","chunk":1,"entry":1,"inputs":{"menu":[{"value":1,"before_answer":[1]}]}}""")]
    [InlineData("""{"id":"x","type":"gpl","chunk":1,"entry":1,"inputs":{"menu":[{"value":1,"before_answer":[{"ticks":"1"}]}]}}""")]
    [InlineData("""{"id":"x","type":"gpl","chunk":1,"entry":1,"inputs":{"menu":[{"value":1,"before_answer":[],"extra":1}]}}""")]
    [InlineData("""{"id":"x","type":"gpl","chunk":1,"entry":1,"inputs":{"strings":[{"value":5,"before_answer":[]}]}}""")]
    [InlineData("""{"id":"x","type":"gpl","chunk":1,"entry":1,"inputs":{"clicks":[]}}""")]
    public void ABadV2EventIsRejected(string eventJson)
    {
        var request = Valid();
        request["events"]!.AsArray().Add(JsonNode.Parse(eventJson));
        Assert.Throws<RequestRejectedException>(() => EventRequest.Parse(request));
    }

    // ---- the answers with their frames (no game needed)

    // ---- events on the real save

    private sealed record Setup(string Root, string Game, string SavePath, SaveBank Bank)
    {
        public string Out => Directory.CreateDirectory(Path.Combine(Root, "build", "tmp", "lockstep-v2-tests")).FullName;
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
        return File.Exists(save) && File.Exists(Path.Combine(game, "DSUN.EXE")) && File.Exists(Path.Combine(game, "RESOURCE.GFF"))
            ? new Setup(root, game, save, SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(save))).Banks[0]) : null;
    }

    private static string? FindUp(params string[] relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, Path.Combine(relative));
            if (File.Exists(path) || Directory.Exists(path))
            {
                return dir.FullName;
            }
        }
        return null;
    }

    private static string Sha(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    /// <summary>A request on the party save. Each event is (id, entry) for a script, or (id, null) for a frame with <paramref name="ticks"/>.</summary>
    private static JsonObject Request(Setup s, uint random, uint tick, bool v2, params (string Id, (int Chunk, int Entry)? Entry, string? Inputs)[] events)
    {
        var region = $"RGN{SavedWorld.RegionNumber(s.Bank):X2}.GFF";
        var archives = new JsonObject
        {
            ["GPLDATA.GFF"] = Sha(Path.Combine(s.Game, "GPLDATA.GFF")),
            [region] = Sha(Path.Combine(s.Game, region)),
            ["SEGOBJEX.GFF"] = Sha(Path.Combine(s.Game, "SEGOBJEX.GFF")),
            ["RESOURCE.GFF"] = Sha(Path.Combine(s.Game, "RESOURCE.GFF")),
        };
        var request = new JsonObject
        {
            ["schema"] = v2 ? EventRequest.SchemaV2 : EventRequest.Schema,
            ["projection"] = WorldStateProjection.Name,
            ["exe_sha256"] = Sha(Path.Combine(s.Game, "DSUN.EXE")),
            ["save"] = new JsonObject { ["path"] = s.SavePath, ["sha256"] = Sha(s.SavePath), ["bank"] = 0 },
            ["archives"] = archives,
            ["random_state"] = random,
            ["events"] = new JsonArray([.. events.Select(e => e.Entry is { } entry
                ? (JsonNode)new JsonObject
                {
                    ["id"] = e.Id, ["type"] = "gpl", ["chunk"] = entry.Chunk, ["entry"] = entry.Entry,
                    ["inputs"] = e.Inputs is null ? new JsonObject() : JsonNode.Parse(e.Inputs),
                }
                : new JsonObject { ["id"] = e.Id, ["type"] = "frame", ["ticks"] = int.Parse(e.Inputs!) })]),
        };
        if (v2)
        {
            request["clock"] = new JsonObject
            {
                ["mode"] = "manual-96hz", ["initial_tick"] = tick, ["initial_tick_pending"] = false, ["initial_palette_due"] = false,
            };
        }
        return request;
    }

    private static (int Code, JsonObject? Response) Run(Setup s, JsonObject request, string name = "response", Action<GameWorld>? afterLoad = null)
    {
        var requestPath = Path.Combine(s.Out, name + "-request.json");
        var responsePath = Path.Combine(s.Out, name + ".json");
        File.Delete(responsePath);
        var bytes = System.Text.Encoding.UTF8.GetBytes(request.ToJsonString());
        File.WriteAllBytes(requestPath, bytes);
        var code = EventLockstep.Run(bytes, request, requestPath, responsePath, afterLoad);
        return (code, File.Exists(responsePath) ? JsonNode.Parse(File.ReadAllText(responsePath))!.AsObject() : null);
    }

    private static string Status(JsonObject response, int index) => (string)response["events"]![index]!["status"]!;

    [Fact]
    public void TheEventTestsHadTheGameAndTheSave()
    {
        // not an assertion about the code: a visible line in the test output saying whether the save-dependent tests ran
        var s = TryLocate();
        Console.WriteLine(s is null ? "v2 event tests: game or save NOT FOUND, they pass without running" : "v2 event tests: game and save found, they run");
    }

}
