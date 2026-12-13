using System.Text.Json.Nodes;
using DarkSun.Core.Audio.Fm;
using DarkSun.Host.Headless;

namespace DarkSun.Host.Tests;

/// <summary>
/// The product side of the sound-card differential wave (oracle/contracts/differential/sound-v1, the maintainers' notes (not published)): the MIDI channel set-up, the channel
/// volumes and the timbre loader are bound to `dsun-headless differential` and answer hand-made cases, the driver calls recorded as the original's traced calls. The full replay
/// of the original's goldens is `python tests/differential_replay.py --label sound-v1 ...`.
/// </summary>
public sealed class DifferentialSoundTests
{
    private const int Slots = 0xB6;

    private static string Folder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "oracle", "contracts", "differential", "sound-v1");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }
        throw new DirectoryNotFoundException("oracle/contracts/differential/sound-v1 was not found above the test binaries.");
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

    private static JsonArray Numbers(IEnumerable<byte> values) => new(values.Select(v => (JsonNode?)JsonValue.Create((int)v)).ToArray());

    private static JsonObject Answer(string key, Action<JsonObject, JsonObject> set)
    {
        var spec = Spec(key);
        var arguments = Fresh(spec["arguments"]!.AsArray());
        var state = Fresh(spec["state"]!.AsArray());
        set(arguments, state);
        var folder = Path.Combine(Path.GetTempPath(), "dsun-differential-sound-" + Guid.NewGuid().ToString("N"));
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

    // the table with entry i pointing at the record 8000:(16 * i); sound 3: channel 2, key 60, velocity 100, bank 5, patch 7, volume 90, balance 64
    private static void Table(JsonObject s)
    {
        var table = new byte[Slots * 6];
        for (var id = 0; id < Slots; id++)
        {
            BitConverter.GetBytes((ushort)(16 * id)).CopyTo(table, 6 * id + 2);
            BitConverter.GetBytes((ushort)0x8000).CopyTo(table, 6 * id + 4);
        }
        var records = new byte[Slots * 16];
        new byte[] { 0, 0, 2, 60, 100, 5, 7, 90, 64 }.CopyTo(records, 16 * 3);
        s["table"] = Numbers(table);
        s["records"] = Numbers(records);
    }

    private static int[] Calls(JsonObject answer) => answer["state"]!["calls"]!.AsArray().Select(x => (int)x!.GetValue<long>()).ToArray();

    [Fact]
    public void AMissingTimbreIsLoadedBeforeTheChannelIsSetUp()
    {
        var answer = Answer("sound_set_up_channel", (a, s) =>
        {
            Table(s);
            s["status_answer"] = 0;
            a["sound"] = 3;
            a["volume"] = 0x1770;
            a["pan"] = 8;
        });
        var calls = Calls(answer);
        Assert.Equal(8, calls[0]);
        // timbre status, timbre load, bank, program, pitch bend, volume (the descriptor's), balance (8 << 3) - 1, note
        Assert.Equal(new[] { 1, 5, 7, 0, 2, 5, 7, 0, 3, 0xB1, 0x72, 5, 3, 0xC1, 7, 0, 3, 0xE1, 0, 0x40, 3, 0xB1, 7, 90, 3, 0xB1, 10, 63, 3, 0x91, 60, 100 },
            calls[1..33]);
    }

    [Fact]
    public void AnExplicitBalanceGoesOutOnTheVolumeController()
    {
        var answer = Answer("sound_set_volumes", (a, s) =>
        {
            Table(s);
            a["sound"] = 3;
            a["volume"] = 1;
            a["pan"] = 16;
        });
        var calls = Calls(answer);
        Assert.Equal(new[] { 2, 3, 0xB1, 7, 0x30, 3, 0xB1, 7, 127 }, calls[..9]);
    }

    [Fact]
    public void TheHeldSequenceIsReleasedBeforeAMissingDefaultSequenceIsReported()
    {
        var answer = Answer("sound_default_music", (_, s) =>
        {
            s["music_flag"] = 1;
            s["read_answer"] = 0;
        });
        var calls = answer["state"]!["calls"]!.AsArray().Select(x => (int)x!.GetValue<long>()).ToArray();
        // the release, the read of CSEQ 1000, the error 0x1E; no preparation
        Assert.Equal(new[] { 3, 1, 0, 0, 0, 0, 2, 0x5343, 0x5145, 1000, 0, 3, 0x1E, 0, 0, 0 }, calls[..16]);
        Assert.Equal(1, (long)answer["state"]!["music_flag"]!);
    }

    [Fact]
    public void TheFirstRecordOfABankAndPatchIsTheTimbre()
    {
        // two records of bank 1 patch 2: the first points at the timbre at 24, the second at the one at 40
        var file = new byte[64];
        new byte[] { 2, 1, 24, 0, 0, 0, 2, 1, 40, 0, 0, 0, 0, 0xFF, 0, 0, 0, 0 }.CopyTo(file, 0);
        file[24] = 14;
        file[26] = 11;
        file[40] = 14;
        file[42] = 22;
        Assert.Equal(11, AilTimbreBank.Parse(file).Find(1, 2)!.Transpose);
        var answer = Answer("sound_timbre", (a, s) =>
        {
            var data = new byte[0x400];
            file.CopyTo(data, 0);
            s["file_data"] = Numbers(data);
            s["file_length"] = file.Length;
            a["bank"] = 1;
            a["patch"] = 2;
        });
        Assert.Equal(0x8000_3000L, (long)answer["returned"]!);
        var block = answer["state"]!["block"]!.AsArray().Select(x => (int)x!.GetValue<long>()).ToArray();
        Assert.Equal(new[] { 14, 0, 11 }, block[..3]);
    }
}
