using System.Reflection;
using System.Text.Json;
using DarkSun.Core.Audio;
using DarkSun.Core.World;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>A sound device that records the name of every call and answers the default of the return type (the audio cases must reach the device only when the original does).</summary>
public class RecordingSoundDevice : DispatchProxy
{
    public List<string> Calls { get; } = [];

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        Calls.Add(targetMethod!.Name);
        return targetMethod.ReturnType.IsValueType && targetMethod.ReturnType != typeof(void) ? Activator.CreateInstance(targetMethod.ReturnType) : null;
    }
}

/// <summary>
/// Replays the 50 original cases of <c>oracle/contracts/audio_state/control.json</c> (10 functions, the maintainers' notes (not published)): the Request 16 cache (exe 0x62FD9), the Music
/// opcode cache (0x1FB12), the two track queueing helpers (0x3B5A0, 0x3B617) and the driver state setter (0x3681B). The control cells the packet records are built as the C#
/// state (MusicState, MusicDriver, SoundEngine), the port is called and every cell is compared: the cells the C# models against the recorded after values, and the cells it
/// does not model must be unchanged by the original (the packet says so). The five functions that replaced.csv lists as host-replaced (the stream staging 0x3B48E and cleanup
/// 0x3B517, the track query 0x3B1D5, the sequence-finished query 0x3A9F9, the latch 0x3AD24) have no C# to call; their 17 cases are reported NOT REPLAYABLE with that reason.
/// </summary>
public sealed class AudioStateReplayTests(ITestOutputHelper output)
{
    private static readonly string[] Modelled =
    [
        "enable", "descriptor_kind", "driver_state", "bank", "track_limit", "request_cache", "music_cache", "pending_flag", "pending_selector", "pending_track",
        "transition_count", "paused", "sequence",
    ];

    private static Dictionary<string, long> Cells(JsonElement e) => e.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetInt64());

    private sealed class Rig
    {
        public MusicState Music { get; } = new();
        public RecordingSoundDevice Device { get; }
        public SoundEngine Engine { get; }

        public Rig(Dictionary<string, long> before)
        {
            Music.Enabled = before["enable"] != 0;
            Music.RequestedTrack = (byte)before["request_cache"];
            Music.OpcodeSound = (short)before["music_cache"];
            var driver = Music.Driver;
            driver.DeviceDescriptor = (short)before["descriptor_kind"];
            driver.DeviceState = (short)before["driver_state"];
            driver.Transition = (byte)before["bank"];
            if (driver.Transition != MusicDriver.NoTransition)
            {
                // the three-byte rows of DS:1675: the first byte of the bank's row is the highest track the bank accepts
                var table = new byte[driver.Transition * 3 + 3];
                table[driver.Transition * 3] = (byte)before["track_limit"];
                driver.TrackLimits = table;
            }
            driver.QueueStarted = (byte)before["pending_flag"];
            driver.QueueMirror = (byte)before["pending_selector"];
            driver.QueuedTrack = (byte)before["pending_track"];
            driver.QueuePending = (byte)before["transition_count"];
            var proxy = DispatchProxy.Create<ISoundDevice, RecordingSoundDevice>();
            Device = (RecordingSoundDevice)(object)proxy;
            Engine = new SoundEngine(new SoundTable(), proxy, driver) { SequenceFlag = (byte)before["paused"], ActiveSequence = (short)before["sequence"] };
        }

        public Dictionary<string, long> Project(Dictionary<string, long> before)
        {
            var driver = Music.Driver;
            var bank = driver.Transition;
            return new()
            {
                ["enable"] = Music.Enabled ? 1 : 0,
                ["descriptor_kind"] = driver.DeviceDescriptor,
                ["driver_state"] = driver.DeviceState,
                ["bank"] = bank,
                // a bank of 255 (none) has no row: the limit cell is not modelled and must be the one the case started with
                ["track_limit"] = bank != MusicDriver.NoTransition ? driver.TrackLimits[bank * 3] : before["track_limit"],
                ["request_cache"] = Music.RequestedTrack,
                ["music_cache"] = Music.OpcodeSound,
                ["pending_flag"] = driver.QueueStarted,
                ["pending_selector"] = driver.QueueMirror,
                ["pending_track"] = driver.QueuedTrack,
                ["transition_count"] = driver.QueuePending,
                ["paused"] = Engine.SequenceFlag,
                ["sequence"] = Engine.ActiveSequence,
            };
        }
    }

    // every recorded after cell against the C#'s (modelled cells), and the unmodelled ones against the original's own before (the case says they stay)
    private static List<string> Compare(Rig rig, Dictionary<string, long> before, Dictionary<string, long> after)
    {
        var problems = new List<string>();
        var actual = rig.Project(before);
        foreach (var key in Modelled)
        {
            problems.Add(OriginalCasePacket.Check(key, after[key], actual[key]));
        }
        foreach (var key in after.Keys.Except(Modelled))
        {
            problems.Add(OriginalCasePacket.Check("unmodelled cell " + key + " (the original must leave it)", before[key], after[key]));
        }
        return problems;
    }

    private static string ReturnCheck(JsonElement c, long actual) =>
        c.GetProperty("return_contract").GetBoolean() ? OriginalCasePacket.Check("return", c.GetProperty("return_value").GetInt64(), actual) : "";

    // none of these cases reaches the audio device in the original
    private static IEnumerable<string> Calls(Rig rig) => rig.Device.Calls.Count == 0 ? [] : [$"device calls [{string.Join(",", rig.Device.Calls)}]"];

    [Fact]
    public void TheTrackQueueingHelpersReplay()
    {
        var packet = OriginalCasePacket.Load(output, "audio_state", "control.json");
        foreach (var (offset, select) in new[] { (0x3B5A0, true), (0x3B617, false) })
        {
            foreach (var c in packet.CasesAt(offset))
            {
                var (before, after) = (Cells(c.GetProperty("before")), Cells(c.GetProperty("after")));
                var rig = new Rig(before);
                var track = (int)c.GetProperty("arguments")[0].GetInt64();
                var accepted = select ? rig.Music.Driver.SelectTrack(track) : rig.Music.Driver.QueueTrack(track);
                var problems = Compare(rig, before, after);
                // acceptance is visible in the pending-track write
                problems.Add(OriginalCasePacket.Check("accepted", after["pending_track"] != before["pending_track"] || after["pending_selector"] != before["pending_selector"] ? 1 : 0, accepted ? 1 : 0));
                problems.AddRange(Calls(rig));
                packet.Compared(OriginalCasePacket.Id(c), [.. problems]);
            }
        }
        packet.Finish();
    }

    [Fact]
    public void TheRequestCachesReplay()
    {
        var packet = OriginalCasePacket.Load(output, "audio_state", "control.json");
        foreach (var c in packet.CasesAt(0x62FD9))
        {
            var (before, after) = (Cells(c.GetProperty("before")), Cells(c.GetProperty("after")));
            var rig = new Rig(before);
            rig.Music.Request((byte)c.GetProperty("arguments")[0].GetInt64());
            packet.Compared(OriginalCasePacket.Id(c), [.. Compare(rig, before, after), .. Calls(rig)]);
        }
        foreach (var c in packet.CasesAt(0x1FB12))
        {
            var (before, after) = (Cells(c.GetProperty("before")), Cells(c.GetProperty("after")));
            var rig = new Rig(before);
            var sound = (int)c.GetProperty("arguments")[0].GetInt64();
            var started = rig.Music.Play(sound);
            // the original goes on to the sound transition (exe 0x3B375) exactly when the cache changed; the C# host runs it as BeginMusicTransition
            var problems = new List<string>
            {
                OriginalCasePacket.Check("transition requested", after["music_cache"] != before["music_cache"] ? 1 : 0, started ? 1 : 0),
            };
            if (started)
            {
                rig.Engine.BeginMusicTransition(sound);
            }
            problems.AddRange(Compare(rig, before, after));
            problems.AddRange(Calls(rig));
            packet.Compared(OriginalCasePacket.Id(c), [.. problems]);
        }
        packet.Finish();
    }

    [Fact]
    public void TheDriverStateSetterReplays()
    {
        var packet = OriginalCasePacket.Load(output, "audio_state", "control.json");
        foreach (var c in packet.CasesAt(0x3681B))
        {
            var (before, after) = (Cells(c.GetProperty("before")), Cells(c.GetProperty("after")));
            var rig = new Rig(before);
            var result = rig.Engine.SetSoundMode((int)c.GetProperty("arguments")[0].GetInt64());
            packet.Compared(OriginalCasePacket.Id(c), [.. Compare(rig, before, after), ReturnCheck(c, result), .. Calls(rig)]);
        }
        packet.Finish();
    }

    [Fact]
    public void TheHostReplacedFunctionsAreReportedNotReplayable()
    {
        var packet = OriginalCasePacket.Load(output, "audio_state", "control.json");
        var reasons = new Dictionary<int, string>
        {
            [0x3B48E] = "sub_4608E stage_streams is host-replaced (replaced.csv): the host allocates its own audio buffers, there is no C# port to call",
            [0x3B517] = "sub_46117 commit_stream_cleanup is host-replaced (replaced.csv): the DOS far-heap release is the garbage collector, there is no C# port to call",
            [0x3B1D5] = "sub_45DD5 current_track is host-replaced (replaced.csv): the SDL audio host answers the query, there is no C# port to call",
            [0x3A9F9] = "sub_455F9 sequence_finished is host-replaced (replaced.csv): host audio playback status, there is no C# port to call",
            [0x3AD24] = "sub_45924 set_audio_latch is host-replaced (replaced.csv): no equivalent state exists, there is no C# port to call",
        };
        var counted = 0;
        foreach (var (offset, reason) in reasons)
        {
            foreach (var c in packet.CasesAt(offset))
            {
                packet.NotReplayable(OriginalCasePacket.Id(c), reason);
                counted++;
            }
        }
        Assert.Equal(17, counted);
        Assert.Equal(50, packet.Cases.Count());
        packet.Finish();
    }
}
