using System.Text.Json.Nodes;
using DarkSun.Host.Headless;

namespace DarkSun.Host.Tests;

/// <summary>
/// The product side of the sound-engine differential campaign (oracle/contracts/differential/audio-v1-1, the maintainers' notes (not published)):
/// the channel-stealing choice is bound to `dsun-headless differential` and answers a hand-made table. The full replay of the original's goldens
/// is `python tests/differential_replay.py --label audio-v1-1 ...`.
/// </summary>
public sealed class DifferentialAudioTests
{
    private const int Slots = 0xB6;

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

    private static JsonArray Numbers(IEnumerable<byte> values) => new(values.Select(v => (JsonNode?)JsonValue.Create((int)v)).ToArray());

    [Fact]
    public void TheVoiceWithTheMostTimeLeftIsChosen()
    {
        var table = new byte[Slots * 6];
        var records = new byte[Slots * 16];
        for (var id = 0; id < Slots; id++)
        {
            BitConverter.GetBytes((ushort)(16 * id)).CopyTo(table, 6 * id + 2);
            BitConverter.GetBytes((ushort)0x8000).CopyTo(table, 6 * id + 4);
        }
        // three playing sounds: a voice with 10 left, a sequence voice with 30 left and an effect (kind 2) with 50 left, which is not eligible
        foreach (var (id, kind, length, elapsed) in new[] { (5, 4, 20, 10), (9, 6, 40, 10), (12, 2, 60, 10) })
        {
            table[6 * id] = 1;
            table[6 * id + 1] = (byte)kind;
            BitConverter.GetBytes((short)length).CopyTo(records, 16 * id + 9);
            BitConverter.GetBytes((short)elapsed).CopyTo(records, 16 * id + 11);
        }
        var spec = JsonNode.Parse(File.ReadAllText(Path.Combine(Folder("audio-v1-1"), "contracts.json")))!.AsArray().Single()!.AsObject();
        var folder = Path.Combine(Path.GetTempPath(), "dsun-differential-audio-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var request = new JsonObject
        {
            ["schema"] = DifferentialCommand.RequestSchema,
            ["original_exe_sha256"] = "00",
            ["contracts_sha256"] = "00",
            ["seed"] = 1,
            ["functions"] = new JsonArray(spec.DeepClone()),
            ["cases"] = new JsonArray(new JsonObject
            {
                ["id"] = "hand", ["function"] = "audio_longest_remaining", ["arguments"] = new JsonObject(),
                ["state"] = new JsonObject { ["table"] = Numbers(table), ["records"] = Numbers(records) },
            }),
        };
        File.WriteAllText(Path.Combine(folder, "request.json"), request.ToJsonString());
        DifferentialCommand.Run(Path.Combine(folder, "request.json"), Path.Combine(folder, "response.json"));
        var answer = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "response.json")))!["cases"]![0]!.AsObject();
        Assert.Equal("returned", (string?)answer["status"]);
        Assert.Equal(9, (long)answer["returned"]!);
    }
}
