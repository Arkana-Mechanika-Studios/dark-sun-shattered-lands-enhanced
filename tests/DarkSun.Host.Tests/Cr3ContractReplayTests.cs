using System.Text.Json.Nodes;
using DarkSun.Core.Audio;

namespace DarkSun.Host.Tests;

/// <summary>
/// Replays the recorded-cinematic packets (oracle/contracts/audio and cinematics; the maintainers' notes (not published)) against the C#: the three authored AIL driver programs through the sequencer
/// (callback values and times, the controller 115 substitution, the immediate branch), the native clock sample against the pace the movie clock assumes, and the per-scene stream-frame counts.
/// The packets are committed (no game bytes), so these tests run everywhere.
/// </summary>
public sealed class Cr3ContractReplayTests
{
    private static JsonObject Packet(string folder, string name)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var file = Path.Combine(dir.FullName, "oracle", "contracts", folder, name + ".json");
            if (File.Exists(file) && File.Exists(Path.Combine(dir.FullName, "DarkSun.slnx")))
            {
                return JsonNode.Parse(File.ReadAllBytes(file))!.AsObject();
            }
        }
        throw new DirectoryNotFoundException($"{folder}/{name}.json not found above the test binaries.");
    }

    private sealed class NullPort : IMidiPort
    {
        public void Send(int status, int data1, int data2)
        {
        }
    }

    // the authored program as the sequencer's events: tempo meta events carry no event, their delay joins the next one
    private static XmidiSequence Sequence(JsonNode program)
    {
        var events = new List<XmidiEvent>();
        var carry = 0;
        foreach (var e in program["events"]!.AsArray())
        {
            var delay = carry + (int)e!["delay_units"]!;
            if ((string)e["kind"]! == "tempo")
            {
                carry = delay;
                continue;
            }
            carry = 0;
            Assert.Equal("controller", (string)e["kind"]!);
            events.Add(new XmidiEvent(delay, 0xB0, (byte)(int)e["first"]!, (byte)(int)e["second"]!, 0));
        }
        return new XmidiSequence(events);
    }

    private static List<(long Time, int Value)> Run(XmidiPlayer player, Action<XmidiPlayer>? between = null, int ticks = 4000)
    {
        var seen = new List<(long, int)>();
        player.Callback += value => seen.Add((player.Now, value));
        player.Start();
        player.Advance(0);
        between?.Invoke(player);
        player.Advance(ticks);
        return seen;
    }

    [Fact]
    public void TheTempoProgramCallsBackAtOneSecondSpacingWhateverTheTempoMetaEventsSay()
    {
        var driver = Packet("audio", "ail-driver");
        var action = driver["actions"]!.AsArray()[0]!;
        var native = action["status"] is null ? null : action;
        Assert.NotNull(native);
        var seen = Run(new XmidiPlayer(Sequence(action["program"]!), new NullPort()));
        Assert.Equal([127, 127, 127, 90], seen.Select(s => s.Value));
        // delay 120 took 18..19 BIOS ticks (about a second): 120 units a second, FF51 ignored
        Assert.Equal([0L, 120, 240, 360], seen.Select(s => s.Time));
        Assert.Equal(3, driver["summary"]!["authored_trials"]!.AsArray()[0]!["interval_bios_ticks"]!.AsArray().Count);
    }

    [Fact]
    public void OnlyControllerNineteenCallsBackAndFiveteenSubstitutesTheValue()
    {
        var driver = Packet("audio", "ail-driver");
        var trial = driver["summary"]!["authored_trials"]!.AsArray()[1]!;
        var expected = trial["callback_values"]!.AsArray().Select(v => (int)v!).ToArray();
        var seen = Run(new XmidiPlayer(Sequence(driver["actions"]!.AsArray()[1]!["program"]!), new NullPort()));
        // 80..84, 0 (the 115/127 prefix: the control table's entry 127 in place of 85), 86, 127, 87..90: nothing from 110..114, 116..118, 120
        Assert.Equal(expected, seen.Select(s => s.Value));
        Assert.Equal(1, seen.Count(s => s.Value == 127));
    }

    [Fact]
    public void ABranchRequestTakesTheMarkerAtServiceTimeAndNeverEmitsTheSkippedTrigger()
    {
        var driver = Packet("audio", "ail-driver");
        var trial = driver["summary"]!["authored_trials"]!.AsArray()[2]!;
        var request = trial["branch_request"]!;
        Assert.Equal(2, (int)request["marker"]!);
        var ticks = trial["bios_ticks"]!.AsArray().Select(v => (long)v!).ToArray();
        var start = ticks[0];
        // BIOS ticks are 18.2065 a second, the sequencer's 120 a second
        long Units(long bios) => (long)Math.Round((bios - start) * 120 / 18.2065);
        var requestAt = Units((long)request["bios_tick"]!);
        var player = new XmidiPlayer(Sequence(driver["actions"]!.AsArray()[2]!["program"]!), new NullPort());
        var seen = new List<(long Time, int Value)>();
        player.Callback += value => seen.Add((player.Now, value));
        player.Start();
        player.Advance((int)requestAt);
        Assert.Equal([90], seen.Select(s => s.Value));
        Assert.True(player.Branch(2));
        player.Advance(0);
        // marker 92 at the request's own tick, 91 never
        Assert.Equal([90, 92], seen.Select(s => s.Value));
        Assert.Equal(requestAt, seen[1].Time);
        player.Advance(2000);
        Assert.Equal([90, 92, 93], seen.Select(s => s.Value));
        Assert.Equal(240, seen[2].Time - seen[1].Time);
        Assert.DoesNotContain(seen, s => s.Value == 91);
    }

    [Fact]
    public void TheNativeClockSampleRunsAtTheNinePointSixPaceTheMovieClockAssumes()
    {
        var clock = Packet("audio", "native-clock");
        var cases = clock["cases"]!.AsArray();
        Assert.Equal(100, cases.Count);
        for (var i = 0; i < cases.Count; i++)
        {
            Assert.Equal(i, (int)cases[i]!["ordinal"]!);
            Assert.Equal(127, (int)cases[i]!["value"]!);
            // every value-127 callback adds exactly one to 3931:02C5
            Assert.Equal((int)cases[i]!["before_movie_tick"]! + 1, (int)cases[i]!["after_movie_tick"]!);
            Assert.True((bool)cases[i]!["native_return_observed"]!);
        }
        Assert.InRange((double)clock["mean_callbacks_per_second"]!, 9.5, 9.7);
    }

    [Fact]
    public void TheCinematicPacketsHoldTheStreamFrameCountsTheHostTestsAssert()
    {
        // the counts CinematicsHostTests.TheOpeningScenesPlayFrameByFrame... asserts
        var opening = Packet("cinematics", "opening")["summary"]!;
        Assert.Equal([0, 80, 117, 129, 180, 210, 224, 309], opening["requested_csharp_cumulative_counts"]!.AsArray().Select(v => (int)v!));
        Assert.Equal([0, 80, 37, 12, 51, 30, 14, 85], opening["scenes"]!.AsArray().Select(s => (int)s!["stream_frames"]!));
        Assert.All(opening["scenes"]!.AsArray(), s => Assert.Equal(1, (int)s!["returned_ax"]!));
        var arena = Packet("cinematics", "arena")["summary"]!;
        Assert.Equal([35, 76], arena["scenes"]!.AsArray().Select(s => (int)s!["stream_frames"]!));
    }
}
