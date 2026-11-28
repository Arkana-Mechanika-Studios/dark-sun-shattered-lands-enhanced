using System.Text.Json;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays the original's four world pixel captures (oracle/contracts/world_draw/*.json: one 320 x 200 VGA frame taken one frame
/// after the last idle-pump observation of a scene, with the PNG and RGB hashes) through the C# <see cref="DarkSun.Presentation.WorldRenderer"/>:
/// the scene's final actor table, visible list and camera come from the same run's world_frame scene file (WorldFrameState), the map and the
/// region's art from the capture's save and the player's files. A case whose C# frame has the original's RGB hash must stay equal; a case
/// that differs is pinned at what the C# draws today until the world view moves onto the GUI stack (wave C, S1), and the pin is the gate:
/// the move must either reach the original's hash (then the case becomes an equal case here) or knowingly re-pin.
/// </summary>
/// <remarks>
/// The original frames were pruned (only their hashes stayed in the contracts), so the number of differing pixels cannot be recounted
/// here. What is known without them, and pinned: how many pixels the C# draws and where (the world view only; the original's frame also holds
/// the interface frame, the portraits and the command bar, which the world renderer never draws), and the hash of what it draws.
/// </remarks>
public sealed class WorldDrawPixelReplayTests(ITestOutputHelper output)
{
    // The world renderer draws the whole 320 x 200 target (the ground covers every pixel), so the difference to the original is the
    // original's interface frame (HUD panels over the view: portraits, command bar, frame art) plus anything the renderer draws
    // differently inside the view; the pins are the RGB hashes of the C# frames at the commit that added this test.
    // A pin changes only when the world drawing changes: the screen move to the stack (wave C, S1) must reach the original's hash
    // (and then the case is an equal case and needs no pin) or re-pin knowingly with the cause.
    private static readonly Dictionary<string, string> Pins = new()
    {
        ["party-open-ground"] = "a4a4b5af23a883a21737643fdf43a7947d074a8ab1833a49d2e3bdcc3bf01648",
        ["party-gate-click"] = "93563ed76225a69d5cc2beeba72d2a03605359caa7e44ee59d46f831a03cf8d6",
        ["party-npc-click"] = "1c725fddf9bbe7530c2b0b09716d26440530c2f9253578a4f985270ca7c50b84",
        ["region02-after-load"] = "878c024e5575306e0c8e73b8f4caecf2a8ba0f557bd224c10c3e43a830389589",
    };

    [Theory]
    [InlineData("party-open-ground")]
    [InlineData("party-gate-click")]
    [InlineData("party-npc-click")]
    [InlineData("region02-after-load")]
    public void TheWorldFrameIsTheOriginalsOrIsPinnedWhereItDiffers(string name)
    {
        if (PixelReplayEnvironment.Locate() is not { } environment)
        {
            output.WriteLine("NOT REPLAYABLE: the game folder or test saves folder is not at hand");
            return;
        }
        var contracts = PixelReplayEnvironment.Contracts;
        using var capture = JsonDocument.Parse(File.ReadAllText(Path.Combine(contracts, "world_draw", name + ".json")));
        var root = capture.RootElement;
        Assert.Equal("dsun.world-pixels.v1", root.GetProperty("schema").GetString());
        Assert.Equal(new[] { 320, 200 }, root.GetProperty("size").EnumerateArray().Select(v => v.GetInt32()).ToArray());
        if (environment.Binding(root.GetProperty("exe_sha256").GetString(), null, null) is { } wrongFiles)
        {
            output.WriteLine("NOT REPLAYABLE: " + wrongFiles);
            return;
        }
        var save = environment.SaveWith(root.GetProperty("save_sha256").GetString()!);
        if (save is null)
        {
            output.WriteLine($"NOT REPLAYABLE: the capture's save ({root.GetProperty("save_sha256").GetString()![..8]}) is not in test saves folder");
            return;
        }

        var scene = WorldSceneReplay.ReadScene(Path.Combine(contracts, "world_frame", name + ".json"));
        var frame = WorldSceneReplay.Render(environment, save, scene);
        frame.Save("world-" + name);
        var original = root.GetProperty("rgb_sha256").GetString()!;
        var bounds = frame.Bounds();
        var boundsText = bounds is { } b ? $"{b.Left},{b.Top}..{b.Right},{b.Bottom}" : "empty";
        output.WriteLine($"{name}: scene of {scene.Frames} frames, clock {scene.Clock}, camera ({scene.CameraX}, {scene.CameraY}), " +
            $"{scene.VisibleCount} visible records; C# draws {frame.CoveredCount} of 64000 pixels in {boundsText}");
        output.WriteLine($"  original rgb {original}");
        output.WriteLine($"  C#       rgb {frame.RgbSha256}");

        if (frame.RgbSha256 == original)
        {
            output.WriteLine("  EQUAL to the original");
            return;
        }
        // differs: the pin must hold until the screen moves to the stack
        Assert.Equal(Pins[name], frame.RgbSha256);
    }

    [Fact]
    public void TheSceneIndexNamesTheFourCasesAndTheirSaves()
    {
        var contracts = PixelReplayEnvironment.Contracts;
        using var index = JsonDocument.Parse(File.ReadAllText(Path.Combine(contracts, "world_draw", "scenes.json")));
        var cases = index.RootElement.GetProperty("cases").EnumerateArray().ToList();
        Assert.Equal(Pins.Keys.Order(), cases.Select(c => Path.GetFileNameWithoutExtension(c.GetProperty("file").GetString()!)).Order());
        foreach (var c in cases)
        {
            using var capture = JsonDocument.Parse(File.ReadAllText(Path.Combine(contracts, "world_draw", c.GetProperty("file").GetString()!)));
            Assert.Equal(c.GetProperty("save_sha256").GetString(), capture.RootElement.GetProperty("save_sha256").GetString());
            // each capture has the world_frame scene of the same run (its recorded state is what the replay draws)
            Assert.True(File.Exists(Path.Combine(contracts, "world_frame", c.GetProperty("file").GetString()!)), c.GetProperty("file").GetString());
        }
    }
}
