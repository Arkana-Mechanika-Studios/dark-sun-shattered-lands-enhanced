using System.Text.Json.Nodes;
using DarkSun.Host.Headless;

namespace DarkSun.Host.Tests;

/// <summary>
/// The product side of the open-archive differential wave (oracle/contracts/differential/gff-v1, the maintainers' notes (not published)): the search step, the write-back
/// and the directory reload of the resource manager are bound to `dsun-headless differential` and answer hand-made cases over a synthetic file. The full replay of the
/// original's goldens is `python tests/differential_replay.py --label gff-v1 ...`.
/// </summary>
public sealed class DifferentialGffTests
{
    private const uint A = 0x8000_0000;
    private const uint T = 0x8000_0400;
    private const uint B = 0x8000_0800;
    private const uint Fresh = 0x8000_0C00;

    private static string Folder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "oracle", "contracts", "differential", "gff-v1");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }
        throw new DirectoryNotFoundException("oracle/contracts/differential/gff-v1 was not found above the test binaries.");
    }

    private static JsonObject Spec(string key) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(Folder(), "contracts.json")))!.AsArray().First(s => (string?)s!["key"] == key)!.AsObject();

    // every field at its first choice, or 0 clamped into its range
    private static JsonObject Fresh0(JsonArray fields)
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

    private static byte[] Bytes(JsonObject s, string name) => s[name]!.AsArray().Select(x => (byte)x!.GetValue<long>()).ToArray();

    private static void Put(JsonObject s, string name, byte[] bytes) => s[name] = new JsonArray(bytes.Select(b => (JsonNode?)JsonValue.Create((int)b)).ToArray());

    // T's header (+0x10): directory offset +0x1C, size +0x20, flags +0x24; the dirty word +0x2C, the spare count +0x2E; the directory at +0x32
    private static void Archive(JsonObject s, uint offset, uint size, uint flags, short dirty, byte[] directory)
    {
        var body = new byte[0x22];
        "GFFI"u8.CopyTo(body);
        BitConverter.GetBytes(offset).CopyTo(body, 0x0C);
        BitConverter.GetBytes(size).CopyTo(body, 0x10);
        BitConverter.GetBytes(flags).CopyTo(body, 0x14);
        BitConverter.GetBytes(dirty).CopyTo(body, 0x1C);
        Put(s, "t_body", body);
        var toc = new byte[0x100];
        directory.CopyTo(toc, 0);
        Put(s, "t_toc", toc);
        var head = new byte[8];
        head[4] = 7;
        Put(s, "t_head", head);
    }

    private static JsonObject Answer(string key, Action<JsonObject, JsonObject> set)
    {
        var spec = Spec(key);
        var arguments = Fresh0(spec["arguments"]!.AsArray());
        var state = Fresh0(spec["state"]!.AsArray());
        set(arguments, state);
        var folder = Path.Combine(Path.GetTempPath(), "dsun-differential-gff-" + Guid.NewGuid().ToString("N"));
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

    [Fact]
    public void TheWrappingSearchGoesToTheHeadAtTheEndOfTheList()
    {
        var answer = Answer("gff_next_archive", (a, s) =>
        {
            a["cursor"] = B;
            s["mode"] = 2;
            s["head"] = A;
            s["active"] = T;
            s["a_previous"] = T;
            s["t_previous"] = B;
        });
        Assert.Equal((long)A, (long)answer["returned"]!);
    }

    [Fact]
    public void TheWriteBackPutsTheHeaderAndTheDirectoryInTheFile()
    {
        var answer = Answer("gff_flush", (a, s) =>
        {
            a["archive"] = T;
            Archive(s, 0x40, 8, 0, 1, [1, 2, 3, 4, 5, 6, 7, 8]);
            s["file_length"] = 0x20;
        });
        Assert.Equal(0, (long)answer["returned"]!);
        var state = answer["state"]!.AsObject();
        var data = Bytes(state, "file_data");
        Assert.Equal("GFFI"u8.ToArray(), data[..4]);
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }, data[0x40..0x48]);
        Assert.Equal(0x48, (long)state["file_length"]!);
        Assert.Equal(0, BitConverter.ToInt16(Bytes(state, "t_body"), 0x1C));
    }

    [Fact]
    public void AFailingCommitLeavesTheArchiveDirtyWithError21()
    {
        var answer = Answer("gff_flush", (a, s) =>
        {
            a["archive"] = T;
            Archive(s, 0x40, 8, 0, 5, new byte[8]);
            s["file_fail"] = 8;
        });
        Assert.Equal(-1, (long)answer["returned"]!);
        var state = answer["state"]!.AsObject();
        Assert.Equal(21, (long)state["error"]!);
        Assert.Equal(5, BitConverter.ToInt16(Bytes(state, "t_body"), 0x1C));
    }

    [Fact]
    public void AReloadedArchiveLivesInTheNewBlockAndTheReferencesFollowIt()
    {
        var directory = new byte[] { 9, 8, 7, 6, 5, 4, 3, 2, 1, 0 };
        var answer = Answer("gff_reload", (a, s) =>
        {
            Archive(s, 0x100, (uint)directory.Length, 0, 0, new byte[directory.Length]);
            var file = new byte[0x400];
            directory.CopyTo(file, 0x100);
            Put(s, "file_data", file);
            s["file_length"] = 0x200;
            s["head"] = A;
            s["active"] = T;
            s["a_previous"] = T;
            s["t_previous"] = B;
            s["t_next"] = A;
        });
        Assert.Equal(0, (long)answer["returned"]!);
        var state = answer["state"]!.AsObject();
        Assert.Equal((long)Fresh, (long)state["slot_value"]!);
        Assert.Equal((long)Fresh, (long)state["active"]!);
        Assert.Equal((long)Fresh, (long)state["a_previous"]!);
        Assert.Equal(directory, Bytes(state, "fresh_toc")[..directory.Length]);
        Assert.Equal(0x300, BitConverter.ToInt32(Bytes(state, "fresh_head"), 0x2E));
        Assert.Equal(B, BitConverter.ToUInt32(Bytes(state, "fresh_head"), 0x0C));
    }
}
