using DarkSun.Core.Audio;
using DarkSun.Core.World;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// the recorded function entries, the Audio functions: the effect release sub_41ADC exe 0x36EDC (SoundEngine.StopEffects) and the options applier sub_87674 exe 0x7F954
/// (AudioSettings.Apply). Each captured call is loaded from typed cells (<see cref="AudioEntryCase"/>: the device descriptor DS:3D04 with its id +8 and type +0x32, the device state
/// 3931:02B4, the nine effect records at DS:16D4 and their count 3931:02CF, the options words DS:1162, DS:11A8 and DS:11AA), run through the ported method over a recording device and
/// compared with the original's exit state: every cell the C# holds, and the original's calls into the audio interface library against the C# device calls.
/// </summary>
public sealed class AudioBatches1314ReplayTests(ITestOutputHelper output)
{
    private static readonly EntryIndex Index = EntryIndex.Load();

    private delegate string? Handler(AudioEntryCase c, Projection p);

    private static readonly Dictionary<int, Handler> Handlers = new()
    {
        [0x36EDC] = StopEffects,
        [0x7F954] = ApplySettings,
    };

    public static IEnumerable<object[]> States() => Index.Functions
        .Where(f => f.Backend == "fequiv_rt" && f.Subsystem == "Audio" && f.Batch == "cr17-entry-batch14" && Handlers.ContainsKey(f.FileOffset))
        .SelectMany(f => f.Cases.Select(c => new object[] { f.Name, c.Id }));

    [Fact]
    public void TheIndexNamesBatch14sTwoAudioFunctions()
    {
        var functions = Index.Functions.Where(f => f.Subsystem == "Audio" && f.Batch == "cr17-entry-batch14").ToList();
        Assert.Equal([0x36EDC, 0x7F954], functions.Select(f => f.FileOffset));
        Assert.All(functions, f => Assert.Equal(4, f.Cases.Count));
    }

    [Theory]
    [MemberData(nameof(States))]
    public void ABatch14AudioCallReplaysToTheOriginalsExitState(string function, string id)
    {
        var (state, missing) = Index.Open(function, id);
        if (state is null)
        {
            output.WriteLine("not replayed: " + missing);
            return;
        }
        Assert.Null(state.ContractProblem());
        var projection = new Projection();
        var difference = Handlers[state.FileOffset](new AudioEntryCase(state), projection) ?? projection.Compare(state);
        output.WriteLine($"{function} {id}: {difference ?? "equal"}; written cells with no C# home: [{string.Join(", ", projection.HomelessNames)}]");
        Assert.Null(difference);
    }

    private static string? Returned(string what, long expected, long actual) =>
        expected == actual ? null : $"{what}: the C# returns {actual:X}, the original {expected:X}";

    private const int EffectTableAt = 0x4B660 + 0x16D4;

    /// <summary>The engine over the cells both functions read: the descriptor (id +8, type +0x32), the device state and the nine effect records with their count.</summary>
    private static (SoundEngine Engine, RecordingDevice Device, MusicState Music) Engine(AudioEntryCase c)
    {
        var descriptor = c.Cells.Pointer(AudioEntryCase.Ds(0x3D04), "the device descriptor pointer DS:3D04");
        var music = new MusicState();
        music.Driver.DeviceDescriptor = c.Signed(descriptor + 8, "the descriptor id");
        music.Driver.DeviceState = c.Signed(AudioEntryCase.Driver(0x2B4), "the device state 3931:02B4");
        var device = new RecordingDevice(_ => throw new InvalidOperationException("no sequence is asked about"));
        var engine = new SoundEngine(new SoundTable(), device, music.Driver) { ActiveEffects = c.Signed(AudioEntryCase.Driver(0x2CF), "the active effect count 3931:02CF") };
        engine.Info.Type = c.Signed(descriptor + 0x32, "the device type");
        for (var slot = 0; slot < EffectSlotTable.Capacity; slot++)
        {
            engine.Effects[slot].Channel = c.Signed(EffectTableAt + 20 * slot, $"the channel of effect slot {slot}");
            engine.Effects[slot].Link = c.Signed(EffectTableAt + 20 * slot + 14, $"the link of effect slot {slot}");
        }
        return (engine, device, music);
    }

    private static void EffectCells(Projection p, SoundEngine engine)
    {
        for (var slot = 0; slot < EffectSlotTable.Capacity; slot++)
        {
            p.Word($"the channel of effect slot {slot}", EffectTableAt + 20 * slot, engine.Effects[slot].Channel);
            p.Word($"the link of effect slot {slot}", EffectTableAt + 20 * slot + 14, engine.Effects[slot].Link);
        }
        p.Word("the active effect count 3931:02CF", AudioEntryCase.Driver(0x2CF), engine.ActiveEffects);
    }

    private static string? DeviceCalls(AudioEntryCase c, RecordingDevice device)
    {
        var expected = c.OriginalDeviceCalls().ToList();
        return device.Calls.SequenceEqual(expected) ? null : $"the device calls differ: the C# made [{string.Join(", ", device.Calls)}], the original [{string.Join(", ", expected)}]";
    }

    // orig: sub_41ADC exe 0x36EDC (SoundEngine.StopEffects): (slot) far, a word; -1 releases every effect slot's channel. Every captured call is the all-slots call on a device that
    // takes it (descriptor id 0x78, state 4, no refused type) with all nine slots holding no channel (0x11), so the loop releases nothing and the original writes nothing
    private static string? StopEffects(AudioEntryCase c, Projection p)
    {
        var (engine, device, music) = Engine(c);
        engine.StopEffects((short)c.Cells.Argument(0, far: true));
        EffectCells(p, engine);
        p.Word("the device state 3931:02B4", AudioEntryCase.Driver(0x2B4), music.Driver.DeviceState);
        return DeviceCalls(c, device);
    }

    // orig: sub_87674 exe 0x7F954 (AudioSettings.Apply): (music toggle, sound toggle) far, words; with the sound gate DS:1162 on, the device mode is set from the pair (both 4, music only 2,
    // effects only 3, neither 5) through the mode setter sub_4141B (the call the original makes, SoundEngine.SetSoundMode: its effect is the device state 3931:02B4); a changed music
    // toggle (DS:11AA) would also restart the music, which no captured call does (the toggle is stored as it was); the sound toggle is DS:11A8
    private static string? ApplySettings(AudioEntryCase c, Projection p)
    {
        var (engine, device, music) = Engine(c);
        var settings = new AudioSettings(engine, music)
        {
            MusicSetting = c.Signed(AudioEntryCase.Ds(0x11AA), "the music toggle DS:11AA"),
            SoundSetting = c.Signed(AudioEntryCase.Ds(0x11A8), "the sound toggle DS:11A8"),
        };
        music.Enabled = c.Signed(AudioEntryCase.Ds(0x1162), "the sound gate DS:1162") != 0;
        settings.Apply((short)c.Cells.Argument(0, far: true), (short)c.Cells.Argument(1, far: true));
        p.Word("the device state 3931:02B4", AudioEntryCase.Driver(0x2B4), music.Driver.DeviceState);
        p.Word("the sound toggle DS:11A8", AudioEntryCase.Ds(0x11A8), settings.SoundSetting);
        p.Word("the music toggle DS:11AA", AudioEntryCase.Ds(0x11AA), settings.MusicSetting);
        EffectCells(p, engine);
        // the original's only call is the mode setter itself (res:3141b, exe 0x3681B); the C# makes it inside Apply, so the device must have been asked nothing else
        var calls = c.State.Effects.GetProperty("calls").EnumerateArray().Select(call => call[0].GetString()).ToList();
        if (!calls.SequenceEqual(["res:3141b"]))
        {
            return $"the original's calls are [{string.Join(", ", calls)}], not the mode setter alone";
        }
        return device.Calls.Count == 0 ? null : $"the C# made device calls [{string.Join(", ", device.Calls)}] where the original made none";
    }
}
