using System.Text.Json.Nodes;
using DarkSun.Host.Headless;

namespace DarkSun.Host.Tests;

/// <summary>
/// The product side of the image-resource differential campaign (oracle/contracts/differential/content-v1-3, the maintainers' notes (not published)):
/// the recolour, the frame removal and the leading dword are bound to `dsun-headless differential` and answer a hand-made resource. The full
/// replay of the original's goldens is `python tests/differential_replay.py --label content-v1-3 ...`.
/// </summary>
public sealed class DifferentialContentTests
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

    // one 4x4 frame: one row (row byte 3) with one last span (x 0x8000, 3 pixels, 5 encoded bytes: a literal run of two, then a repeat run of
    // one pixel), the end-of-frame byte; then 0x77 fill to the profile's 1024 bytes
    private static byte[] Resource()
    {
        byte[] head = [0, 0, 0, 0, 1, 0, 10, 0, 0, 0];
        byte[] frame = [4, 0, 4, 0, 3, 0x00, 0x80, 3, 5, 2, 0x10, 0x20, 1, 0x30, 0xFF];
        var bytes = Enumerable.Repeat((byte)0x77, 1024).ToArray();
        head.CopyTo(bytes, 0);
        frame.CopyTo(bytes, 10);
        bytes[0] = (byte)(head.Length + frame.Length);
        return bytes;
    }

    private static JsonArray Numbers(IEnumerable<byte> values) => new(values.Select(v => (JsonNode?)JsonValue.Create((int)v)).ToArray());

    private static JsonObject Answer(JsonObject spec, JsonObject arguments, JsonObject state)
    {
        var folder = Path.Combine(Path.GetTempPath(), "dsun-differential-content-" + Guid.NewGuid().ToString("N"));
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

    private static JsonObject Spec(string key) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(Folder("content-v1-3"), "contracts.json")))!.AsArray().First(s => (string?)s!["key"] == key)!.AsObject();

    [Fact]
    public void TheRecolourTranslatesOnlyThePixelBytes()
    {
        var table = Enumerable.Range(0, 256).Select(v => (byte)(v ^ 0xFF)).ToArray();
        var answer = Answer(Spec("content_recolor"), [], new JsonObject { ["resource"] = Numbers(Resource()), ["table"] = Numbers(table) });
        var after = answer["state"]!["resource"]!.AsArray().Select(v => (byte)(int)v!).ToArray();
        var expected = Resource();
        expected[20] ^= 0xFF; // the literal run's two bytes
        expected[21] ^= 0xFF;
        expected[23] ^= 0xFF; // the repeat run's one byte
        Assert.Equal(expected, after);
    }

    [Fact]
    public void TheLeadingDwordIsTheResourcesFirstDword()
    {
        var answer = Answer(Spec("content_leading"), [], new JsonObject { ["resource"] = Numbers(Resource()) });
        Assert.Equal(25, (long)answer["returned"]!);
    }

    [Fact]
    public void RemovingTheOnlyFrameLeavesAnEmptyResource()
    {
        var answer = Answer(Spec("content_frame_removal"), new JsonObject { ["frame"] = 0 }, new JsonObject { ["resource"] = Numbers(Resource()) });
        var after = answer["state"]!["resource"]!.AsArray().Select(v => (byte)(int)v!).ToArray();
        // the size loses the frame (15 bytes) and its slot (4), the count drops to 0
        Assert.Equal<byte>([6, 0, 0, 0, 0, 0], after[..6]);
    }
}
