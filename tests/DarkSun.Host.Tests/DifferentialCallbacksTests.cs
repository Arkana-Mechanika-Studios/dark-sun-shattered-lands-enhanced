using System.Text.Json.Nodes;
using DarkSun.Host.Headless;

namespace DarkSun.Host.Tests;

/// <summary>
/// The product side of the window-callback differential wave (oracle/contracts/differential/callbacks-v1, the maintainers' notes (not published)): the callbacks
/// and panel routines are bound to `dsun-headless differential` and answer hand-made cases, the routines they call recorded as the traced calls. The full replay
/// of the original's goldens is `python tests/differential_replay.py --label callbacks-v1 ...`.
/// </summary>
public sealed class DifferentialCallbacksTests
{
    private const int Width = 16;

    private static string Folder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "oracle", "contracts", "differential", "callbacks-v1");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }
        throw new DirectoryNotFoundException("oracle/contracts/differential/callbacks-v1 was not found above the test binaries.");
    }

    private static JsonObject Spec(string key) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(Folder(), "contracts.json")))!.AsArray().First(s => (string?)s!["key"] == key)!.AsObject();

    // every field at its first choice, or 0 clamped into its range
    private static JsonObject Fresh(JsonArray fields)
    {
        var values = new JsonObject();
        foreach (var field in fields.Select(f => f!.AsObject()))
        {
            var value = field["choices"] is JsonArray choices ? choices[0]!.GetValue<long>()
                : Math.Max(field["minimum"]!.GetValue<long>(), Math.Min(0, field["maximum"]!.GetValue<long>()));
            var count = field["count"]!.GetValue<int>();
            values[(string)field["name"]!] = count > 1 ? new JsonArray(Enumerable.Range(0, count).Select(_ => (JsonNode?)JsonValue.Create(value)).ToArray()) : value;
        }
        return values;
    }

    private static JsonArray Numbers(params int[] values) => new(values.Select(v => (JsonNode?)JsonValue.Create(v)).ToArray());

    private static JsonObject Answer(string key, Action<JsonObject, JsonObject> set)
    {
        var spec = Spec(key);
        var arguments = Fresh(spec["arguments"]!.AsArray());
        var state = Fresh(spec["state"]!.AsArray());
        set(arguments, state);
        var folder = Path.Combine(Path.GetTempPath(), "dsun-differential-callbacks-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var request = new JsonObject
        {
            ["schema"] = DifferentialCommand.RequestSchema,
            ["original_exe_sha256"] = "00",
            ["contracts_sha256"] = "00",
            ["seed"] = 1,
            ["functions"] = new JsonArray(spec.DeepClone()),
            ["cases"] = new JsonArray(new JsonObject { ["id"] = "hand", ["function"] = key, ["arguments"] = arguments, ["state"] = state }),
        };
        File.WriteAllText(Path.Combine(folder, "request.json"), request.ToJsonString());
        DifferentialCommand.Run(Path.Combine(folder, "request.json"), Path.Combine(folder, "response.json"));
        var answer = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "response.json")))!["cases"]![0]!.AsObject();
        Directory.Delete(folder, true);
        Assert.True((string?)answer["status"] == "returned", answer.ToJsonString());
        return answer;
    }

    private static int[] Values(JsonObject answer, string name) => answer["state"]![name]!.AsArray().Select(x => x!.GetValue<int>()).ToArray();

    // the recorded calls, each its leading words
    private static int[][] Calls(JsonObject answer, int words)
    {
        var calls = Values(answer, "calls");
        return Enumerable.Range(0, calls[0]).Select(r => calls.Skip(1 + r * Width).Take(words).ToArray()).ToArray();
    }

    [Fact]
    public void EnterInTheStringDialogAcceptsTheLineAndCallsNothing()
    {
        var answer = Answer("cb1_string_dialog", (a, s) =>
        {
            var message = new int[12];
            message[0] = 6;
            message[6] = 0x1C0D;
            a["message"] = Numbers(message);
            s["ready"] = 0;
        });
        Assert.Equal(0, answer["returned"]!.GetValue<int>());
        Assert.Equal(1, answer["state"]!["ready"]!.GetValue<int>());
        Assert.Empty(Calls(answer, 1));
    }

    [Fact]
    public void TheTradeOpensTheMembersInventoryWithoutASecondOwner()
    {
        var answer = Answer("cb1_trade_inventory", (a, s) => a["owner"] = 2);
        Assert.Equal([[1, 2, 9999]], Calls(answer, 3));
    }

    [Fact]
    public void AnOpenedMarkerWhosePictureIsMissingOnlyAsksForIt()
    {
        var answer = Answer("cb1_marker_opened", (a, s) =>
        {
            a["container"] = 0x32CA;
            s["picture_answer"] = 0;
        });
        Assert.Equal([1], Calls(answer, 1).Select(r => r[0]));
    }
}
