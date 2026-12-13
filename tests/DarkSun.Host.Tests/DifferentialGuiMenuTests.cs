using System.Text.Json.Nodes;
using DarkSun.Host.Headless;

namespace DarkSun.Host.Tests;

/// <summary>
/// The product side of the GUI menu differential wave (oracle/contracts/differential/gui-menu-v1, the maintainers' notes (not published)): the drop-down menu routines and the caption
/// draw are bound to `dsun-headless differential` and answer hand-made cases, their drawing recorded as the traced primitive calls. The full replay of the original's goldens is
/// `python tests/differential_replay.py --label gui-menu-v1 ...`.
/// </summary>
public sealed class DifferentialGuiMenuTests
{
    private const uint Menu0 = 0x8000_1000;
    private const uint Menu1 = 0x8000_1100;
    private const int Width = 19;

    private static string Folder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "oracle", "contracts", "differential", "gui-menu-v1");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }
        throw new DirectoryNotFoundException("oracle/contracts/differential/gui-menu-v1 was not found above the test binaries.");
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

    // a menu entry's name in its 13 name bytes
    private static void Name(JsonObject s, string prefix, string name)
    {
        s[prefix + "name_length"] = name.Length;
        s[prefix + "name"] = Numbers([.. name.Select(c => (int)c), .. Enumerable.Repeat(0, 13 - name.Length)]);
    }

    private static JsonObject Answer(string key, Action<JsonObject, JsonObject> set)
    {
        var spec = Spec(key);
        var arguments = Fresh(spec["arguments"]!.AsArray());
        var state = Fresh(spec["state"]!.AsArray());
        // the cursor flips between two different pages, so it neither draws nor erases
        state["page_work"] = 1;
        set(arguments, state);
        var folder = Path.Combine(Path.GetTempPath(), "dsun-differential-menu-" + Guid.NewGuid().ToString("N"));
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

    // the recorded primitive calls, each its leading words
    private static int[][] Draws(JsonObject answer, int words)
    {
        var draws = Values(answer, "draws");
        return Enumerable.Range(0, draws[0]).Select(r => draws.Skip(1 + r * Width).Take(words).ToArray()).ToArray();
    }

    [Fact]
    public void AnEntryWhoseHotkeyIsItsFirstLetterIsDrawnInTwoPartsTheLetterInTheSelectedColour()
    {
        var answer = Answer("menu1_draw_item", (a, s) =>
        {
            s["m0_count"] = 1;
            Name(s, "m0_i0_", "Abc");
            s["m0_i0_hotkey"] = (int)'A';
            s["m0_i0_bounds"] = Numbers(10, 20, 50, 30);
            s["colours"] = Numbers(0, 0, 0, 0, 0x34, 0xFE, 0x1B, 0, 0, 0);
            a["index"] = 0;
        });
        // the text goes to (left + 3, top + 2); the glyphs of the empty font are 0 wide, so the rest starts where the letter did
        Assert.Equal([[6, 13, 22, 0, 0, 0xFD, 0x34, 'A'], [6, 13, 22, 0, 0, 0xFD, 0xFE, 'b' | 'c' << 8]], Draws(answer, 8));
    }

    [Fact]
    public void AnUnknownOperationLeavesTheErrorCode15AndDrawsNothing()
    {
        var answer = Answer("menu1_set_state", (a, s) =>
        {
            s["mw_count"] = 1;
            s["mw_e0_tag"] = 0x554E454D;
            s["mw_e0_pointer"] = Menu0;
            s["mw_e0_id"] = 5;
            s["m0_count"] = 1;
            s["m0_i0_command"] = 7;
            a["menu_id"] = 5;
            a["command"] = 7;
            a["operation"] = 3;
        });
        Assert.Equal(-1, answer["returned"]!.GetValue<int>());
        Assert.Equal(0x15, answer["state"]!["error_code"]!.GetValue<int>());
        Assert.Equal(0, Values(answer, "draws")[0]);
    }

    [Fact]
    public void SelectingAnEntryWithASubmenuOpensItTheEntrySelectedThenTheRaisedFrameAndTheSubmenusEntries()
    {
        var answer = Answer("menu1_select_item", (a, s) =>
        {
            s["m0_count"] = 1;
            s["m0_selected"] = -1;
            Name(s, "m0_i0_", "Go");
            s["m0_i0_link"] = 1;
            s["m0_i0_submenu"] = Menu1;
            s["m1_count"] = 1;
            s["m1_selected"] = -1;
            s["m1_owner"] = Menu0;
            s["m1_root"] = Menu0;
            Name(s, "m1_i0_", "It");
            a["menu"] = Menu0;
            a["index"] = 0;
        });
        Assert.Equal(0, answer["returned"]!.GetValue<int>());
        Assert.Equal(0, answer["state"]!["m0_selected"]!.GetValue<int>());
        Assert.Equal(1, answer["state"]!["menu_open"]!.GetValue<int>());
        Assert.Equal(Menu0, answer["state"]!["open_root"]!.GetValue<uint>());
        // the entry's text, the submenu's frame (four lines and the fill) and its entry's text
        Assert.Equal([6, 1, 1, 1, 1, 2, 6], Draws(answer, 1).Select(r => r[0]));
    }
}
