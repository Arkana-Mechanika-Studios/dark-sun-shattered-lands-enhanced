using System.Text.Json.Nodes;
using DarkSun.Host.Sdl;
using Xunit.Abstractions;

namespace DarkSun.Host.Tests;

/// <summary>
/// Pins the recorded pace (<see cref="WorldFeel.RecordedFrameTicks"/>; the window's default was this until a later change) to the original-engine walks recorded in oracle/contracts (playthrough/whitesands-exit and
/// overland_playthrough/desert-sequence): between two consecutive changes of the party leader's place the original's clock advanced 8 ticks, and each change was a step of 4 pixels. The recordings
/// are committed (no game bytes), so these tests run everywhere.
/// </summary>
public sealed class WorldPacingRecordingTests(ITestOutputHelper output)
{
    private static JsonObject? Packet(string folder, string name)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var file = Path.Combine(dir.FullName, "oracle", "contracts", folder, name + ".json");
            if (File.Exists(file) && File.Exists(Path.Combine(dir.FullName, "DarkSun.slnx")))
            {
                return JsonNode.Parse(File.ReadAllBytes(file))!.AsObject();
            }
        }
        return null;
    }

    // the leader's (actor 0) changes of place in the frame events: the clock at each change, the pixels moved, and the ticks the event delivered
    private static List<(long Clock, int Pixels, long Delivered, bool StateChanged)> LeaderMoves(JsonObject packet)
    {
        var moves = new List<(long, int, long, bool)>();
        var initial = packet["initial"]!["actors"]!.AsArray().First(a => a!["index"]!.GetValue<int>() == 0)!;
        var x = initial["cached_x"]!.GetValue<int>();
        var y = initial["cached_y"]!.GetValue<int>();
        foreach (var node in packet["events"]!.AsArray())
        {
            var evt = node!["event"]!;
            if (evt["type"]?.GetValue<string>() != "frame")
            {
                continue;
            }
            var actor = node["state"]!["actors"]?.AsArray().FirstOrDefault(a => a!["index"]?.GetValue<int>() == 0);
            if (actor is null || (actor["cached_x"] is null && actor["cached_y"] is null))
            {
                continue;
            }
            var nx = actor["cached_x"]?.GetValue<int>() ?? x;
            var ny = actor["cached_y"]?.GetValue<int>() ?? y;
            moves.Add((node["state"]!["clock"]!.GetValue<long>(), Math.Abs(nx - x) + Math.Abs(ny - y), evt["ticks"]!.GetValue<long>(), actor["animation_state"] is not null));
            (x, y) = (nx, ny);
        }
        return moves;
    }

    [Theory]
    [InlineData("playthrough", "whitesands-exit")]
    [InlineData("overland_playthrough", "desert-sequence")]
    public void TheRecordedWalkStepsOnceEveryDefaultFrameTicksTicks(string folder, string name)
    {
        if (Packet(folder, name) is not { } packet)
        {
            output.WriteLine($"NOT REPLAYABLE: the recording {folder}/{name}.json is not in this checkout");
            return;
        }
        var moves = LeaderMoves(packet);
        // consecutive frame events that moved the leader by a step (not a region change or a placement)
        var gaps = new List<long>();
        for (var i = 1; i < moves.Count; i++)
        {
            if (moves[i].Pixels is > 0 and <= 8 && moves[i - 1].Pixels is > 0 and <= 8)
            {
                gaps.Add(moves[i].Clock - moves[i - 1].Clock);
            }
        }
        output.WriteLine($"{name}: {moves.Count} changes, {gaps.Count} consecutive steps, ticks between them: {string.Join(",", gaps.GroupBy(g => g).Select(g => $"{g.Key}x{g.Count()}"))}");
        Assert.True(gaps.Count >= 20, $"{gaps.Count} consecutive steps");
        // every step was delivered one world frame of 8 ticks, and the gap between two steps was exactly that (the original made one step per frame it was given); the only longer gaps are the
        // pauses of the recorded sequence (the desert walk's 144 ticks between two routes), and none is shorter
        Assert.All(gaps, gap => Assert.True(gap >= WorldFeel.RecordedFrameTicks, $"gap {gap}"));
        Assert.True(gaps.Count(gap => gap == WorldFeel.RecordedFrameTicks) >= gaps.Count - 2, "all but the pauses");
        Assert.All(moves.Where(m => m.Pixels is > 0 and <= 8), m => Assert.Equal(WorldFeel.RecordedFrameTicks, m.Delivered));
    }

    [Fact]
    public void TheRecordedWalkStepIs4PixelsAndTheStepDelayStaysZero()
    {
        if (Packet("playthrough", "whitesands-exit") is not { } packet)
        {
            output.WriteLine("NOT REPLAYABLE: the recording playthrough/whitesands-exit.json is not in this checkout");
            return;
        }
        var moves = LeaderMoves(packet);
        var steps = moves.Where(m => m.Pixels is > 0 and <= 8).ToList();
        Assert.True(steps.Count >= 20);
        // a walk is 4 pixels a frame (a 16-pixel party step is 4 frames) and the actor's step delay (animation state, 0 at the start) is never written, so nothing but the tick limits a step
        Assert.All(steps, s => Assert.Equal(4, s.Pixels));
        Assert.All(steps, s => Assert.False(s.StateChanged));
        // so the recording's pace is 8: 12 frames and 3 party steps a second at the 96 Hz clock
        Assert.Equal(8, WorldFeel.RecordedFrameTicks);
        Assert.Equal(12, GameSession.TicksPerSecond / WorldFeel.RecordedFrameTicks);
    }
}
