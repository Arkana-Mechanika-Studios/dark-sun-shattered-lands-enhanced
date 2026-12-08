using System.Text.Json.Nodes;
using DarkSun.Host.Headless;

namespace DarkSun.Host.Tests;

/// <summary>
/// The product side of the video-card differential campaigns (oracle/contracts/differential/vga-v1-1-2, vga-v1-2-1 and vga-v1-3-1, the maintainers' notes (not published)): the graphics
/// driver's exclusive-or pixel and line and the rubber-band outline are bound to `dsun-headless differential` and answer hand-made cases over a root surface on
/// the first video page. The full replays of the original's goldens are `python tests/differential_replay.py --label vga-v1-1-2 ...` (and vga-v1-2-1, vga-v1-3-1).
/// </summary>
public sealed class DifferentialVga1Tests
{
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
        JsonNode.Parse(File.ReadAllText(Path.Combine(Folder(key.StartsWith("vga3_", StringComparison.Ordinal) ? "vga-v1-3-1" : key.StartsWith("vga2_", StringComparison.Ordinal) ? "vga-v1-2-1" : "vga-v1-1-2"), "contracts.json")))!
            .AsArray().First(s => (string?)s!["key"] == key)!.AsObject();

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

    // root 0: the first video page, eight pixels wide (two groups of four) and two rows high, so its window rows are eight plane bytes apart
    private static void RootZero(JsonObject s, params int[] pixels)
    {
        s["surface_base"] = new JsonArray(0xA000, 0xA010, 0, 0);
        s["surface_right"] = new JsonArray(7, 0, 0, 0);
        s["surface_bottom"] = new JsonArray(1, 0, 0, 0);
        var window = s["root0_pixels"]!.AsArray();
        for (var i = 0; i < pixels.Length; i++)
        {
            window[i] = pixels[i];
        }
    }

    private static JsonObject Answer(JsonObject spec, Action<JsonObject, JsonObject> set)
    {
        var arguments = Fresh(spec["arguments"]!.AsArray());
        var state = Fresh(spec["state"]!.AsArray());
        set(arguments, state);
        var folder = Path.Combine(Path.GetTempPath(), "dsun-differential-vga1-" + Guid.NewGuid().ToString("N"));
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

    private static int[] Window(JsonObject answer, int count) => answer["state"]!["root0_pixels"]!.AsArray().Take(count).Select(x => x!.GetValue<int>()).ToArray();

    [Fact]
    public void APixelInColumnOneOfItsGroupBecomesTheGroupStartExclusiveOred()
    {
        var answer = Answer(Spec("vga1_xor_pixel"), (a, s) =>
        {
            RootZero(s, 0x10, 0x20, 0x30, 0x40);
            a["x"] = 1;
            a["value"] = 0x0F;
        });
        Assert.Equal([0x10, 0x10 ^ 0x0F, 0x30, 0x40], Window(answer, 4));
    }

    [Fact]
    public void ALevelLineIsDrawnFromItsSecondPointSoEveryPixelReadsTheUnchangedGroupStart()
    {
        var answer = Answer(Spec("vga1_xor_line"), (a, s) =>
        {
            RootZero(s, 0x10, 0x20, 0x30, 0x40);
            a["x2"] = 3;
            a["value"] = 0xFF;
        });
        Assert.Equal([0xEF, 0xEF, 0xEF, 0xEF], Window(answer, 4));
    }

    [Fact]
    public void ASinglePointOutlineIsOnePixel()
    {
        var answer = Answer(Spec("vga1_outline"), (a, s) =>
        {
            RootZero(s, 0x10, 0x20, 0x30, 0x40, 0x50);
            s["colour1"] = 0x0F;
            s["colour8"] = 0x01;
            a["left"] = 4;
            a["right"] = 4;
        });
        Assert.Equal([0x10, 0x20, 0x30, 0x40, 0x50 ^ 0x0E], Window(answer, 5));
    }

    [Fact]
    public void ThePixelReadReturnsThePixelAndAllOnesOutsideTheSurface()
    {
        var spec = Spec("vga2_get_pixel");
        Assert.Equal(0x30, Answer(spec, (a, s) => { RootZero(s, 0x10, 0x20, 0x30, 0x40); a["x"] = 2; })["returned"]!.GetValue<long>());
        Assert.Equal(0xFFFF, Answer(spec, (a, s) => { RootZero(s, 0x10, 0x20, 0x30, 0x40); a["x"] = 8; })["returned"]!.GetValue<long>());
    }

    [Fact]
    public void APlainLevelLineWritesEveryPixelOfItsRow()
    {
        var answer = Answer(Spec("vga2_line"), (a, s) =>
        {
            RootZero(s, 0x10, 0x20, 0x30, 0x40);
            a["x1"] = 1;
            a["x2"] = 3;
            a["colour"] = 0x1FF;
        });
        Assert.Equal([0x10, 0xFF, 0xFF, 0xFF], Window(answer, 4));
    }

    [Fact]
    public void AFillWhoseRightCornerIsLeftOfItsLeftCornerDrawsNothing()
    {
        var answer = Answer(Spec("vga2_fill_rect"), (a, s) =>
        {
            RootZero(s, 0x10, 0x20, 0x30, 0x40);
            a["left"] = 3;
            a["right"] = 1;
            a["colour"] = 0xFF;
        });
        Assert.Equal([0x10, 0x20, 0x30, 0x40], Window(answer, 4));
    }

    [Fact]
    public void AClippedPixelIsShiftedByTheOriginDrawnInsideTheClipRectangleAndRequestsARedraw()
    {
        var answer = Answer(Spec("vga3_plot"), (a, s) =>
        {
            RootZero(s, 0x10, 0x20, 0x30, 0x40);
            s["surface_base"] = new JsonArray(0xA000, 0xA010, 0, 0);
            s["surface_right"] = new JsonArray(7, 0, 7, 0);
            s["surface_bottom"] = new JsonArray(1, 0, 1, 0);
            s["surface_flags"] = new JsonArray(0, 0, 0x40, 0x40);
            s["draw_surface"] = 2;
            s["context_count"] = 1;
            s["context_bounds"] = new JsonArray(0, 0, 3, 0);
            var rectangles = s["context_rectangles"]!.AsArray();
            rectangles[2] = 3;
            s["origin_x"] = 2;
            a["x"] = 1;
            a["colour"] = 0x7F;
        });
        Assert.Equal([0x10, 0x20, 0x30, 0x7F], Window(answer, 4));
        Assert.Equal(1, answer["state"]!["redraw"]!.GetValue<long>());
    }
}
