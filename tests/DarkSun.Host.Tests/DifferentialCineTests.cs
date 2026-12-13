using System.Text.Json.Nodes;
using DarkSun.Host.Headless;

namespace DarkSun.Host.Tests;

/// <summary>
/// The product side of the cinematic-transition differential campaign (oracle/contracts/differential/cine-v1-1 and cine-v1-2, the maintainers' notes (not published)): the transition helpers
/// no shipped scene reaches are bound to `dsun-headless differential` and answer hand-made cases over the two screen pages. The full replay of the original's goldens is
/// `python tests/differential_replay.py --label cine-v1-1 ...`.
/// </summary>
public sealed class DifferentialCineTests
{
    private const int Slots = 256;

    private static string Folder(string label)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "oracle", "contracts", "differential", label);
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }
        throw new DirectoryNotFoundException("oracle/contracts/differential/" + label + " was not found above the test binaries.");
    }

    private static JsonObject Spec(string key, string label = "cine-v1-1") =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(Folder(label), "contracts.json")))!.AsArray().First(s => (string?)s!["key"] == key)!.AsObject();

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

    // the two screen pages as the roots of slots 0 and 1, every other slot free; page 0 holds 1 + its column, page 1 is clear
    private static void Pages(JsonObject s)
    {
        s["surface_base"] = Words(Slots, h => h switch { 0 => 0xA000, 1 => 0xA3E8, _ => 0 });
        s["surface_right"] = Words(Slots, h => h < 2 ? 319 : 0);
        s["surface_bottom"] = Words(Slots, h => h < 2 ? 199 : 0);
        s["surface_flags"] = Words(Slots, h => h < 2 ? 0 : 0x80);
        s["page0"] = Words(320 * 200, i => 1 + i % 320 % 255);
    }

    private static JsonArray Words(int count, Func<int, int> value) => new(Enumerable.Range(0, count).Select(i => (JsonNode?)JsonValue.Create(value(i))).ToArray());

    private static JsonObject Answer(JsonObject spec, Action<JsonObject, JsonObject> set)
    {
        var arguments = Fresh(spec["arguments"]!.AsArray());
        var state = Fresh(spec["state"]!.AsArray());
        set(arguments, state);
        var folder = Path.Combine(Path.GetTempPath(), "dsun-differential-cine-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var request = new JsonObject
        {
            ["schema"] = DifferentialCommand.RequestSchema,
            ["original_exe_sha256"] = "00",
            ["contracts_sha256"] = "00",
            ["seed"] = 1,
            ["functions"] = new JsonArray(spec.DeepClone()),
            ["cases"] = new JsonArray(new JsonObject { ["id"] = "hand", ["function"] = (string)spec["key"]!, ["arguments"] = arguments, ["state"] = state }),
        };
        File.WriteAllText(Path.Combine(folder, "request.json"), request.ToJsonString());
        DifferentialCommand.Run(Path.Combine(folder, "request.json"), Path.Combine(folder, "response.json"));
        var answer = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "response.json")))!["cases"]![0]!.AsObject();
        Assert.Equal("returned", (string?)answer["status"]);
        return answer;
    }

    private static int[] Values(JsonObject answer, string name) => answer["state"]![name]!.AsArray().Select(x => x!.GetValue<int>()).ToArray();

    [Fact]
    public void TheOctantsOfThePointZeroTenMarkTheRowsTenAboveAndBelowTheCentreAndTheCentreRow()
    {
        var answer = Answer(Spec("cine_circle_octants"), (a, s) =>
        {
            s["edges"] = Words(2 * 201, _ => -1);
            a["y"] = 10;
        });
        var edges = Values(answer, "edges");
        // rows 0x63 - 10 and 0x63 + 10 get the column 0x9F on both sides; the centre row gets 0x9F - 10 and 0x9F + 10
        Assert.Equal([0x9F, 0x9F], edges.Skip(2 * (0x63 - 10)).Take(2));
        Assert.Equal([0x9F, 0x9F], edges.Skip(2 * (0x63 + 10)).Take(2));
        Assert.Equal([0x9F - 10, 0x9F + 10], edges.Skip(2 * 0x63).Take(2));
    }

    [Fact]
    public void TheAreaCopyMovesARectangleOfTheVisiblePageToTheSamePlaceOnTheHiddenOne()
    {
        var answer = Answer(Spec("cine_copy_area"), (a, s) =>
        {
            Pages(s);
            a["destination"] = 1;
            a["x"] = 10;
            a["y"] = 20;
            a["width"] = 3;
            a["height"] = 2;
        });
        var page = Values(answer, "page1");
        Assert.Equal([0, 11, 12, 13, 0], page.Skip(320 * 20 + 9).Take(5));
        Assert.Equal([0, 11, 12, 13, 0], page.Skip(320 * 21 + 9).Take(5));
        Assert.Equal(0, page[320 * 22 + 10]);
        // the two sub-surfaces were made in the first free slots and given back
        Assert.Equal(0x80, Values(answer, "surface_flags")[2] & 0x80);
        Assert.Equal(0x80, Values(answer, "surface_flags")[3] & 0x80);
    }

    [Fact]
    public void ARowWipeWithNoKeyboardQueueStopsAtItsFirstPollWithTheOldPictureOnBothPagesAndItsSurfaceGivenBack()
    {
        var answer = Answer(Spec("cine2_row_wipe", "cine-v1-2"), (a, s) =>
        {
            Pages(s);
            s["surface_base"]![1] = 0xA400;
            s["arena_next"] = 0xA800;
            s["arena_limit"] = 0xAC00;
            // the edge operand 1 (from the top), a delay of 0; the queue is not installed
            s["script_length"] = 10;
            s["script_words"]![1] = 1;
        });
        Assert.Equal(0, answer["returned"]!.GetValue<int>());
        Assert.Equal(0x0D, answer["state"]!["queue_status"]!.GetValue<int>());
        // the visible page was copied over the hidden one before the poll; the kept surface went back to the arena
        Assert.Equal(Values(answer, "page0"), Values(answer, "page1"));
        Assert.Equal(0xA800, answer["state"]!["arena_next"]!.GetValue<int>());
        Assert.Equal(0x80, Values(answer, "surface_flags")[2] & 0x80);
    }
}
