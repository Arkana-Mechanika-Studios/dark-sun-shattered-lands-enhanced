using System.Text.Json;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// The two world_frame functions whose replay is the pixel replay of the world window: animate_and_redraw (seg_191f/sub_294E4, cases/1e8e4.json)
/// and the idle pump (seg_1587/sub_27661, cases/1ca61.json). Neither has a recorded case today: every capture of them was rejected by the
/// recorder ("Function projection exceeds cap", truncated actor-construction traces, an incomplete VM boundary), so the index counts 0
/// cases for both and there is nothing to draw. The test says so, and fails the moment a recapture adds a case, so that the case gets its
/// replay (the world drawn by the world renderer or the stack after sub_294E4, compared with the pixels the case records) instead of
/// passing unseen. The pixels of the world draw itself are replayed in <see cref="WorldDrawPixelReplayTests"/>.
/// </summary>
public sealed class WorldFrameDrawCasesTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("1e8e4", "seg_191f/sub_294E4", "animate_and_redraw")]
    [InlineData("1ca61", "seg_1587/sub_27661", "idle_pump")]
    public void TheFunctionHasNoRecordedCaseToReplayYet(string file, string function, string name)
    {
        var directory = Path.Combine(PixelReplayEnvironment.Contracts, "world_frame");
        using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "cases", file + ".json")));
        Assert.Equal(function, fixture.RootElement.GetProperty("function").GetString());
        using var contract = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, file + ".json")));
        Assert.Equal(name, contract.RootElement.GetProperty("name").GetString());
        Assert.Equal(function, contract.RootElement.GetProperty("function").GetString());
        using var index = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "index.json")));
        var entry = index.RootElement.GetProperty("functions").EnumerateArray().Single(f => f.GetProperty("fixture").GetString() == $"cases/{file}.json");
        var rejected = entry.GetProperty("rejected_unobserved_entries").EnumerateArray().Select(r => r.GetString()).Distinct().Order().ToList();
        output.WriteLine($"{name} ({function}): {entry.GetProperty("cases").GetInt32()} cases, {fixture.RootElement.GetProperty("cases").GetArrayLength()} in the file; recorder rejected: {string.Join("; ", rejected)}");
        Assert.True(fixture.RootElement.GetProperty("cases").GetArrayLength() == 0 && entry.GetProperty("cases").GetInt32() == 0,
            $"{name} now has recorded cases: replay them (the world window through the world renderer or the stack) and delete this gap test");
    }
}
