using System.Text.Json.Nodes;
using DarkSun.Host.Headless;

namespace DarkSun.Host.Tests;

/// <summary>
/// The product side of the fifth GUI differential campaign (oracle/contracts/differential/gui-v1-wave5-6, the maintainers' notes (not published)): the window hide and repaint
/// over hidden windows, the window-relative bitmap draw and the text box's caret placement are bound to `dsun-headless differential` and answer hand-made cases. The
/// full replay of the original's goldens is `python tests/differential_replay.py --label gui-v1-wave5-6 ...`.
/// </summary>
public sealed class DifferentialGuiWave5Tests
{
    private const long First = 0x80000000;
    private const long Second = 0x80000200;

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

    private static JsonObject Spec(string key) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(Folder("gui-v1-wave5-6"), "contracts.json")))!.AsArray().First(s => (string?)s!["key"] == key)!.AsObject();

    // every field at its first choice, or 0 clamped into its range
    private static JsonObject Fresh(JsonArray fields)
    {
        var values = new JsonObject();
        foreach (var field in fields.Select(f => f!.AsObject()))
        {
            var value = field["choices"] is JsonArray choices ? choices[0]!.GetValue<long>()
                : Math.Max(field["minimum"]!.GetValue<long>(), Math.Min(0, field["maximum"]!.GetValue<long>()));
            var count = field["count"]!.GetValue<int>();
            values[(string)field["name"]!] = count > 1 ? new JsonArray(Enumerable.Repeat(value, count).Select(v => (JsonNode?)JsonValue.Create(v)).ToArray()) : value;
        }
        return values;
    }

    private static JsonObject Answer(JsonObject spec, Action<JsonObject, JsonObject> set)
    {
        var arguments = Fresh(spec["arguments"]!.AsArray());
        var state = Fresh(spec["state"]!.AsArray());
        set(arguments, state);
        var folder = Path.Combine(Path.GetTempPath(), "dsun-differential-gui5-" + Guid.NewGuid().ToString("N"));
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

    private static long Value(JsonObject answer, string name) => answer["state"]![name]!.GetValue<long>();

    [Fact]
    public void HidingTheHeadMovesItBehindTheHiddenWindowAndForgetsThePointer()
    {
        var answer = Answer(Spec("gui5_hide_others_hidden"), (a, s) =>
        {
            a["window"] = First;
            s["count"] = 2;
            s["head"] = First;
            s["w0_link"] = Second;
            s["w1_flags"] = 4;
            s["active"] = First;
            s["hit_window"] = First;
            s["pointer_target"] = 5;
            s["pointer_tag"] = 7;
        });
        Assert.Equal(0, answer["returned"]!.GetValue<long>());
        Assert.Equal(Second, Value(answer, "head"));
        Assert.Equal(First, Value(answer, "w1_link"));
        Assert.Equal(0, Value(answer, "w0_link"));
        Assert.Equal(4, Value(answer, "w0_flags"));
        Assert.Equal(Second, Value(answer, "active"));
        Assert.Equal(0, Value(answer, "hit_window"));
        Assert.Equal(0, Value(answer, "pointer_target"));
        Assert.Equal(0, Value(answer, "pointer_tag"));
    }

    [Fact]
    public void TheRepaintClearsTheChainBitAndKeepsTheDesktop()
    {
        var answer = Answer(Spec("gui5_repaint_hidden"), (a, s) =>
        {
            s["gui_flags"] = 0x401;
            s["desktop_count"] = 1;
            s["desktop_bounds"] = new JsonArray(0, 0, 319, 199);
            s["desktop_rectangles"] = new JsonArray(Enumerable.Range(0, 64).Select(i => (JsonNode?)JsonValue.Create(i switch { 2 => 319, 3 => 199, _ => 0 })).ToArray());
            s["region_count"] = 1;
            s["region_bounds"] = new JsonArray(10, 10, 20, 20);
        });
        Assert.Equal(0, answer["returned"]!.GetValue<long>());
        Assert.Equal(1, Value(answer, "gui_flags"));
        Assert.Equal(1, Value(answer, "desktop_count"));
        Assert.Equal([0, 0, 319, 199], answer["state"]!["desktop_bounds"]!.AsArray().Select(x => x!.GetValue<int>()));
        Assert.Equal(0, Value(answer, "menu_count"));
    }

    [Fact]
    public void TheBitmapIsDrawnAtTheWindowRelativePoint()
    {
        var answer = Answer(Spec("gui5_bitmap_null_bitmap"), (a, s) =>
        {
            s["surface"] = 3;
            s["origin_x"] = 10;
            s["origin_y"] = 20;
            a["x"] = 5;
            a["y"] = 6;
            a["flags"] = 1;
            a["frame"] = 2;
        });
        Assert.Equal(0, answer["returned"]!.GetValue<long>());
        Assert.Equal([3, 15, 26, 1, 0, 0, 2], answer["state"]!["draw"]!.AsArray().Select(x => x!.GetValue<int>()));
        Assert.Equal(-1, Answer(Spec("gui5_bitmap_null_window"), (a, s) => a["x"] = 5)["returned"]!.GetValue<long>());
    }

    [Fact]
    public void TheCaretGoesToTheNearestPosition()
    {
        var answer = Answer(Spec("gui5_caret_place"), (a, s) =>
        {
            s["text"] = new JsonArray("ab cd".Select(c => (JsonNode?)JsonValue.Create((int)c)).Concat(Enumerable.Range(0, 59).Select(_ => (JsonNode?)JsonValue.Create(0))).ToArray());
            s["gap_first"] = 5;
            s["gap_last"] = 63;
            s["bounds"] = new JsonArray(0, 0, 100, 50);
            s["text_area"] = new JsonArray(0, 0, 100, 50);
            s["font_height"] = 8;
            s["font_widths"] = new JsonArray(6, 6, 6, 6);
            s["caret_height"] = 8;
            a["x"] = 13;
        });
        Assert.Equal(0, answer["returned"]!.GetValue<long>());
        Assert.Equal(2, Value(answer, "out_position"));
        Assert.Equal(2, Value(answer, "caret_position"));
        Assert.Equal(12, Value(answer, "caret_x"));
    }
}
