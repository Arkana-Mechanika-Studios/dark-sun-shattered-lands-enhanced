using System.Security.Cryptography;
using System.Text.Json.Nodes;
using DarkSun.Host.Headless;

namespace DarkSun.Host.Tests;

/// <summary>
/// The product side of the portrait differential wave (oracle/contracts/differential/portrait-v1, the maintainers' notes (not published)): the HUD's portrait
/// callback is bound to `dsun-headless differential` and answers hand-made cases, the routines it calls recorded as the traced calls. The full replay of the
/// original's goldens is `python tests/differential_replay.py --label portrait-v1 ...`.
/// </summary>
public sealed class DifferentialPortraitTests
{
    private const int Width = 28;
    private const string Key = "portrait1_callback";

    private static string Folder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "oracle", "contracts", "differential", "portrait-v1");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }
        throw new DirectoryNotFoundException("oracle/contracts/differential/portrait-v1 was not found above the test binaries.");
    }

    private static JsonObject Spec() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(Folder(), "contracts.json")))!.AsArray().First(s => (string?)s!["key"] == Key)!.AsObject();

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

    // a right click (buttons word 9) on the portrait of member 1, the selected one
    private static JsonArray Click(int buttons)
    {
        var message = new int[12];
        message[1] = 0x2C25;
        message[9] = buttons;
        return Numbers(message);
    }

    // the player's DSUN.EXE hash (the adapter reads the texts from the hash-checked executable), or null without a game folder
    private static string? ExecutableSha256()
    {
        var folder = DarkSun.Content.GameDirectory.Locate();
        if (folder is null || !File.Exists(Path.Combine(folder, "DSUN.EXE")))
        {
            Console.WriteLine("NOT REPLAYABLE: the player's game folder was not found, so the portrait cases could not be answered");
            return null;
        }
        return Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(folder, "DSUN.EXE"))));
    }

    private static JsonObject? Answer(Action<JsonObject, JsonObject> set)
    {
        if (ExecutableSha256() is not { } hash)
        {
            return null;
        }
        var spec = Spec();
        var arguments = Fresh(spec["arguments"]!.AsArray());
        var state = Fresh(spec["state"]!.AsArray());
        state["member"] = 1;
        state["menu_answers"] = Numbers(0, 0);
        set(arguments, state);
        var folder = Path.Combine(Path.GetTempPath(), "dsun-differential-portrait-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var request = new JsonObject
        {
            ["schema"] = DifferentialCommand.RequestSchema,
            ["original_exe_sha256"] = hash,
            ["contracts_sha256"] = "00",
            ["seed"] = 1,
            ["functions"] = new JsonArray(spec.DeepClone()),
            ["cases"] = new JsonArray(new JsonObject { ["id"] = "hand", ["function"] = Key, ["arguments"] = arguments, ["state"] = state }),
        };
        File.WriteAllText(Path.Combine(folder, "request.json"), request.ToJsonString());
        DifferentialCommand.Run(Path.Combine(folder, "request.json"), Path.Combine(folder, "response.json"));
        var answer = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, "response.json")))!["cases"]![0]!.AsObject();
        Directory.Delete(folder, true);
        Assert.True((string?)answer["status"] == "returned", answer.ToJsonString());
        return answer;
    }

    // the recorded calls' codes
    private static int[] Codes(JsonObject? answer)
    {
        if (answer is null)
        {
            return [];
        }
        var calls = answer["state"]!["calls"]!.AsArray().Select(x => x!.GetValue<int>()).ToArray();
        return Enumerable.Range(0, calls[0]).Select(r => calls[1 + r * Width]).ToArray();
    }

    [Fact]
    public void ALeftClickOnlyExchangesTheDisplay()
    {
        if (Answer((a, s) => a["message"] = Click(7)) is not { } answer)
        {
            return;
        }
        Assert.Equal([16], Codes(answer));
    }

    [Fact]
    public void AButtonWordAbove0x7FFFIsARightClick()
    {
        // the original compares the buttons unsigned: 0xFFFF opens the empty slot's menu
        if (Answer((a, s) => a["message"] = Click(0xFFFF)) is not { } answer)
        {
            return;
        }
        Assert.Equal([1, 13, 14, 16], Codes(answer));
    }

    [Fact]
    public void AnEmptySlotInThePartyModeGivesOnlyTheNotice()
    {
        if (Answer((a, s) =>
        {
            a["message"] = Click(8);
            s["mode"] = 1;
        }) is not { } answer)
        {
            return;
        }
        Assert.Equal([2], Codes(answer));
    }

    [Fact]
    public void RemovingTheLeaderSelectsAnotherMemberAndThenAsksAndRemoves()
    {
        if (Answer((a, s) =>
        {
            a["message"] = Click(8);
            s["m0_id"] = 1;
            s["m1_id"] = 1;
            s["leader"] = 1;
            s["leader_answer"] = 0;
            s["menu_answers"] = Numbers(2, 1);
            s["click"] = 1;
        }) is not { } answer)
        {
            return;
        }
        Assert.Equal([1, 12, 1, 7, 13, 14, 15, 16], Codes(answer));
        Assert.Equal(0, answer["state"]!["leader"]!.GetValue<int>());
        Assert.Equal(0, answer["state"]!["cursor"]!.GetValue<int>());
        Assert.Equal(0, answer["state"]!["click"]!.GetValue<int>());
    }
}
