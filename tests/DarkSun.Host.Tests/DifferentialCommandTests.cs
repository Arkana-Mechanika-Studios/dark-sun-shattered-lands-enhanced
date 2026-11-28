using System.Security.Cryptography;
using System.Text.Json.Nodes;
using DarkSun.Host.Headless;

namespace DarkSun.Host.Tests;

/// <summary>
/// The product side of the generated-input differential oracle: a small generated request with no game bytes, and the
/// response shape the comparator requires. The full campaigns replay through tests/differential_replay.py.
/// </summary>
public sealed class DifferentialCommandTests
{
    private static string Field(string name, string type, int count, long minimum, long maximum) =>
        $$"""{"name":"{{name}}","type":"{{type}}","count":{{count}},"minimum":{{minimum}},"maximum":{{maximum}}}""";

    private static string Function(string key, string arguments, string state, string returnType) =>
        $$"""{"key":"{{key}}","subsystem":"test","arguments":[{{arguments}}],"state":[{{state}}],"return_type":"{{returnType}}"}""";

    private static string Request(string cases, string schema = DifferentialCommand.RequestSchema)
    {
        var rectangle = Function("rectangle_set",
            string.Join(',', new[] { "left", "top", "right", "bottom" }.Select(n => Field(n, "i16", 1, -32768, 32767))), Field("output", "i16", 4, -32768, 32767), "void");
        var width = Function("text_width", "",
            string.Join(',', Field("glyph_widths", "u16", 128, 0, 65535), Field("glyph_count", "u16", 1, 128, 128), Field("text", "u8", 4, 0, 255)), "i16");
        var dice = Function("dice_plain", string.Join(',', Field("count", "i16", 1, -2, 64), Field("sides", "i16", 1, 1, 32767)),
            Field("random_state", "u32", 1, 0, 4294967295), "i16");
        var unknown = Function("not_a_function", "", Field("x", "u8", 1, 0, 1), "u8");
        return $$"""{"schema":"{{schema}}","original_exe_sha256":"00","contracts_sha256":"11","seed":1,"functions":[{{rectangle}},{{width}},{{dice}},{{unknown}}],"cases":[{{cases}}]}""";
    }

    private static string Zeros(int count) => string.Join(',', Enumerable.Repeat(0, count));

    private static JsonObject Run(string request, out int exit, out string path)
    {
        var folder = Path.Combine(Path.GetTempPath(), "dsun-differential-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        path = Path.Combine(folder, "request.json");
        File.WriteAllText(path, request);
        var response = Path.Combine(folder, "response.json");
        exit = DifferentialCommand.Run(path, response);
        return File.Exists(response) ? JsonNode.Parse(File.ReadAllText(response))!.AsObject() : new JsonObject();
    }

    [Fact]
    public void AGeneratedRequestAnswersEveryCaseWithItsReturnAndTheCompleteExitState()
    {
        var cases = string.Join(',',
            """{"id":"r0","function":"rectangle_set","arguments":{"left":1,"top":-2,"right":3,"bottom":4},"state":{"output":[9,9,9,9]}}""",
            $$$"""{"id":"t0","function":"text_width","arguments":{},"state":{"glyph_widths":[{{{Zeros(128)}}}],"glyph_count":128,"text":[128,0,0,0]}}""",
            """{"id":"d0","function":"dice_plain","arguments":{"count":2,"sides":6},"state":{"random_state":12345}}""");
        var response = Run(Request(cases), out var exit, out var path);

        Assert.Equal(0, exit);
        Assert.Equal(DifferentialCommand.ResponseSchema, (string?)response["schema"]);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))), (string?)response["request_sha256"]);
        Assert.Equal("11", (string?)response["contracts_sha256"]);
        Assert.Equal("dsun-headless", (string?)response["host"]!["name"]);
        foreach (var name in new[] { "adapter_sha256", "core_sha256", "content_sha256" })
        {
            Assert.Equal(64, ((string?)response["host"]![name])!.Length);
        }
        var answers = response["cases"]!.AsArray().Select(c => c!.AsObject()).ToArray();
        Assert.Equal(["r0", "t0", "d0"], answers.Select(a => (string?)a["id"]));
        Assert.All(answers, a => Assert.Equal("returned", (string?)a["status"]));
        // a void function returns null and states its output; the rectangle is the set values
        Assert.Null(answers[0]["returned"]);
        Assert.Equal([1, -2, 3, 4], answers[0]["state"]!["output"]!.AsArray().Select(n => (int)n!));
        // the unchecked text profile: a byte of 0x80 is sign-extended and widths the glyph count word (128) of the zero colour map
        Assert.Equal(128, (int)answers[1]["returned"]!);
        // the dice return is narrowed to i16 and the random state advanced
        Assert.InRange((int)answers[2]["returned"]!, 2, 12);
        Assert.NotEqual(12345L, (long)answers[2]["state"]!["random_state"]!);
    }

    [Fact]
    public void UnknownFunctionsAreUnsupportedAndBadCasesAreErrorsNeitherAPass()
    {
        var cases = string.Join(',',
            """{"id":"u0","function":"not_a_function","arguments":{},"state":{"x":0}}""",
            """{"id":"u1","function":"unlisted","arguments":{},"state":{}}""",
            """{"id":"e0","function":"dice_plain","arguments":{"count":2,"sides":0},"state":{"random_state":1}}""",
            """{"id":"e1","function":"dice_plain","arguments":{"count":2},"state":{"random_state":1}}""");
        var response = Run(Request(cases), out var exit, out _);

        Assert.Equal(1, exit);
        var answers = response["cases"]!.AsArray().Select(c => c!.AsObject()).ToArray();
        Assert.Equal(["unsupported", "unsupported", "error", "error"], answers.Select(a => (string?)a["status"]));
        Assert.All(answers, a => Assert.NotNull((string?)a["reason"]));
        Assert.All(answers, a => Assert.False(a.ContainsKey("state")));
    }

    [Fact]
    public void ARejectedRequestExitsTwoAndWritesNoResponse()
    {
        Run(Request("", "dsun.other"), out var exit, out _);
        Assert.Equal(2, exit);
        var duplicate = """{"id":"a","function":"dice_plain","arguments":{"count":1,"sides":6},"state":{"random_state":1}}""";
        var response = Run(Request(duplicate + "," + duplicate), out exit, out _);
        Assert.Equal(2, exit);
        Assert.Empty(response);
        Run("not json", out exit, out _);
        Assert.Equal(2, exit);
    }

    private static string NextRequest(string exeSha256, string cases)
    {
        var region = string.Join(',', Field("region_count", "u16", 1, 0, 16), Field("region_bounds", "i16", 4, -32768, 32767), Field("region_rectangles", "i16", 64, -32768, 32767));
        var held = Function("inventory_has_held", "", Field("held_node", "i16", 1, -32768, 32767), "i16");
        var sum = Function("character_sum_three", "", Field("bytes", "u8", 3, 0, 255), "i16");
        var count = Function("character_class_count", "", Field("classes", "u8", 3, 0, 255), "i16");
        var race = Function("power_race_fourteen", "", Field("race", "u8", 1, 0, 255), "i16");
        var empty = Function("region_empty", "", region, "i16");
        return $$"""{"schema":"{{DifferentialCommand.RequestSchema}}","original_exe_sha256":"{{exeSha256}}","contracts_sha256":"11","seed":1,"functions":[{{empty}},{{held}},{{sum}},{{count}},{{race}}],"cases":[{{cases}}]}""";
    }

    [Fact]
    public void TheSecondWaveAnswersOneKeyOfEachGroupWithoutTheGame()
    {
        var cases = string.Join(',',
            $$$"""{"id":"g0","function":"region_empty","arguments":{},"state":{"region_count":0,"region_bounds":[0,0,0,0],"region_rectangles":[{{{Zeros(64)}}}]}}""",
            """{"id":"i0","function":"inventory_has_held","arguments":{},"state":{"held_node":-1}}""",
            """{"id":"i1","function":"inventory_has_held","arguments":{},"state":{"held_node":5}}""",
            """{"id":"c0","function":"character_sum_three","arguments":{},"state":{"bytes":[200,100,3]}}""",
            """{"id":"p0","function":"power_race_fourteen","arguments":{},"state":{"race":14}}""",
            """{"id":"p1","function":"power_race_fourteen","arguments":{},"state":{"race":13}}""");
        var response = Run(NextRequest("00", cases), out var exit, out _);

        Assert.Equal(0, exit);
        var answers = response["cases"]!.AsArray().Select(c => c!.AsObject()).ToArray();
        Assert.All(answers, a => Assert.Equal("returned", (string?)a["status"]));
        Assert.Equal(1, (int)answers[0]["returned"]!);
        Assert.Equal([0, 1], answers.Skip(1).Take(2).Select(a => (int)a["returned"]!));
        // the three bytes are summed signed: -56 + 100 + 3
        Assert.Equal(47, (int)answers[3]["returned"]!);
        Assert.Equal([1, 0], answers.Skip(4).Select(a => (int)a["returned"]!));
        // the typed state comes back whole, and the held node is unchanged
        Assert.Equal(-1, (int)answers[1]["state"]!["held_node"]!);
    }

    [Fact]
    public void TheCreationTablesComeFromTheHashCheckedPlayerExecutable()
    {
        var cases = """{"id":"k0","function":"character_class_count","arguments":{},"state":{"classes":[1,0,0]}}""";
        // a request naming another executable hash is refused case by case, never answered from an unchecked file
        var refused = Run(NextRequest("00", cases), out var exit, out _);
        Assert.Equal(1, exit);
        Assert.Equal("error", (string?)refused["cases"]![0]!["status"]);

        var folder = DarkSun.Content.GameDirectory.Locate();
        if (folder is null || !File.Exists(Path.Combine(folder, "DSUN.EXE")))
        {
            Console.WriteLine("NOT REPLAYABLE: the player's game folder was not found, so the creation tables could not be read");
            return;
        }
        var hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(folder, "DSUN.EXE"))));
        var answered = Run(NextRequest(hash, cases), out exit, out _);
        Assert.Equal(0, exit);
        Assert.Equal("returned", (string?)answered["cases"]![0]!["status"]);
        Assert.Equal(1, (int)answered["cases"]![0]!["returned"]!);
    }
}
