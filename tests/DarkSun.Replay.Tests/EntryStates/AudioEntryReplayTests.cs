using DarkSun.Core.Audio;
using DarkSun.Core.World;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// the recorded function entries, the Audio functions: the sequence pump sub_45ADE exe 0x3AEDE (SoundEngine.Pump), the driver's format-VOC gateway sub_446C6 exe 0x39AC6
/// (VocSample) and the slot release sub_42462 exe 0x37862 (SoundEngine.StopSlot). Each captured call is loaded from typed cells (<see cref="AudioEntryCase"/>), run through the
/// ported method over a recording device, and compared with the original's exit state: the returned value, every cell the C# holds, and the original's calls into the audio interface
/// library against the C# device calls. The library's own memory (its sequence records and sample structure) has no C# cells and is named where the original writes it.
/// </summary>
public sealed class AudioEntryReplayTests(ITestOutputHelper output)
{
    private static readonly EntryIndex Index = EntryIndex.Load();

    private delegate string? Handler(AudioEntryCase c, Projection p);

    private static readonly Dictionary<int, Handler> Handlers = new()
    {
        [0x3AEDE] = Pump,
        [0x39AC6] = FormatVoc,
        [0x37862] = StopSlot,
    };

    public static IEnumerable<object[]> States() => Index.Functions
        .Where(f => f.Backend == "fequiv_rt" && f.Subsystem == "Audio" && Handlers.ContainsKey(f.FileOffset))
        .SelectMany(f => f.Cases.Select(c => new object[] { f.Name, c.Id }));

    [Fact]
    public void TheIndexNamesTheThreeAudioFunctionsOfBatchesElevenAndTwelve()
    {
        var functions = Index.Functions.Where(f => f.Subsystem == "Audio" && f.Batch is "cr17-entry-batch11" or "cr17-entry-batch12").ToList();
        Assert.Equal([0x3AEDE, 0x39AC6, 0x37862], functions.Select(f => f.FileOffset));
        Assert.All(functions, f => Assert.Equal(4, f.Cases.Count));
    }

    [Theory]
    [MemberData(nameof(States))]
    public void AnAudioCallReplaysToTheOriginalsExitState(string function, string id)
    {
        var (state, missing) = Index.Open(function, id);
        if (state is null)
        {
            output.WriteLine("not replayed: " + missing);
            return;
        }
        Assert.Null(state.ContractProblem());
        var (projection, difference) = Run(state);
        output.WriteLine($"{function} {id}: {difference ?? "equal"}; written cells with no C# home: [{string.Join(", ", projection.HomelessNames)}]");
        Assert.Null(difference);
    }

    private static (Projection Projection, string? Difference) Run(EntryState state)
    {
        var projection = new Projection();
        var difference = Handlers[state.FileOffset](new AudioEntryCase(state), projection) ?? projection.Compare(state);
        return (projection, difference);
    }

    [Fact]
    public void AWrongQueueMirrorOrReturnedOffsetIsReportedAsADifference()
    {
        var (pump, missing) = Index.Open("sub_45ADE", "b11-f03aede-state00");
        var (voc, _) = Index.Open("sub_446C6", "b11-f039ac6-state01");
        if (pump is null || voc is null)
        {
            output.WriteLine("not replayed: " + missing);
            return;
        }
        // the original's exit has the queue mirror 3931:02C8 one off
        var bytes = (byte[])pump.Exit.Bytes.Clone();
        bytes[AudioEntryCase.Driver(0x2C8)]++;
        Assert.Contains("queue mirror", Run(pump.With(exit: pump.Exit.WithBytes(bytes))).Difference);
        // and the offset the original returned one off
        var text = new System.Text.RegularExpressions.Regex("\"eax\":([0-9]+)").Replace(voc.Payload.GetRawText(), m => "\"eax\":" + (long.Parse(m.Groups[1].Value) + 1), 1);
        using var doc = System.Text.Json.JsonDocument.Parse(text);
        var wrong = new EntryState { Function = voc.Function, FileOffset = voc.FileOffset, Id = voc.Id, Entry = voc.Entry, Exit = voc.Exit, Payload = doc.RootElement.Clone() };
        Assert.Contains("the data offset", Run(wrong).Difference);
    }

    private static string? Returned(string what, long expected, long actual) =>
        expected == actual ? null : $"{what}: the C# returns {actual:X}, the original {expected:X}";

    // orig: sub_45ADE exe 0x3AEDE (SoundEngine.Pump), no arguments: refused for the descriptor id 0x71 and the device states 3 and 5, otherwise the active sequence (DS:3D71) that is still
    // going is stopped and forgotten, the transition DS:3D75 and the queue mirror 3931:02C8 cleared; the pending sequence (DS:3D73) is handled the same. The AIL stubs it calls are the
    // sequence status (exe 0x39B56) and stop (0x39B4A); the status word of the library's sequence record (0x717CE, read as 1, stopped to 0) is the library's own memory
    private static string? Pump(AudioEntryCase c, Projection p)
    {
        var descriptor = c.Cells.Pointer(AudioEntryCase.Ds(0x3D04), "the device descriptor pointer DS:3D04");
        var music = new MusicDriver
        {
            DeviceDescriptor = c.Signed(descriptor + 8, "the descriptor id"),
            DeviceState = c.Signed(AudioEntryCase.Driver(0x2B4), "the device state 3931:02B4"),
            Transition = (byte)c.Byte(AudioEntryCase.Ds(0x3D75), "the transition DS:3D75"),
            QueueMirror = (byte)c.Byte(AudioEntryCase.Driver(0x2C8), "the queue mirror 3931:02C8"),
        };
        // the status word of sequence 0 is at 0x717CE; the stride of the library's sequence records is not in the bundles, so no other sequence can be answered
        var device = new RecordingDevice(sequence => sequence == 0
            ? c.Signed(0x717CE, "the status of sequence 0")
            : throw new WorldLoaderLimit($"the status of sequence {sequence}: only sequence 0's record address (0x717CE) is known"));
        var engine = new SoundEngine(new SoundTable(), device, music)
        {
            ActiveSequence = c.Signed(AudioEntryCase.Ds(0x3D71), "the active sequence DS:3D71"),
            PendingSequence = c.Signed(AudioEntryCase.Ds(0x3D73), "the pending sequence DS:3D73"),
            ActiveHandle = c.Signed(AudioEntryCase.Ds(0x3D2B), "the active handle DS:3D2B"),
            PendingHandle = c.Signed(AudioEntryCase.Ds(0x3D2D), "the pending handle DS:3D2D"),
            MusicVolume = (byte)c.Byte(AudioEntryCase.Driver(0x2AE), "the music volume 3931:02AE"),
        };
        engine.Info.Flags = (ushort)c.Signed(descriptor + 0x14, "the descriptor flags");
        if (c.Cells.Pointer(AudioEntryCase.Ds(0x3D93), "the service callback DS:3D93") != 0)
        {
            throw new WorldLoaderLimit("the state names a service callback, which this replay does not model");
        }
        if (c.Cells.Pointer(AudioEntryCase.Ds(0x3D39), "the sequence buffer DS:3D39") != 0)
        {
            throw new WorldLoaderLimit("the state owns a sequence buffer, which this replay does not model");
        }
        engine.Pump();
        p.Word("the active sequence DS:3D71", AudioEntryCase.Ds(0x3D71), engine.ActiveSequence);
        p.Word("the pending sequence DS:3D73", AudioEntryCase.Ds(0x3D73), engine.PendingSequence);
        p.Cell("the transition DS:3D75", AudioEntryCase.Ds(0x3D75), [music.Transition]);
        p.Cell("the queue mirror 3931:02C8", AudioEntryCase.Driver(0x2C8), [music.QueueMirror]);
        p.Homeless("the library's sequence record (status 0x717CE)", 0x717CE, 2);
        p.Homeless("the library's sequence record (0x717D4)", 0x717D4, 2);
        var expected = c.OriginalDeviceCalls().ToList();
        return device.Calls.SequenceEqual(expected) ? null : $"the device calls differ: the C# made [{string.Join(", ", device.Calls)}], the original [{string.Join(", ", expected)}]";
    }

    // orig: sub_446C6 exe 0x39AC6 (the driver's AIL_format_VOC_file gateway, VocSample): (handle, file far, block) with the block 0xFFFF for the start; it reads the file's data-offset
    // word (+20) and answers it in AX (26), leaving the driver's sample structure as it was (its writes store the values already there). The C# reads the same word
    // (VocSample.DataOffset) and must accept the whole file from the start
    private static string? FormatVoc(AudioEntryCase c, Projection p)
    {
        // the writes the original makes (0x705B2, 0x705B8, 0x705F4, 0x70610) store the bytes the cells already held, so they change nothing and need no cell
        var file = Far.Linear((long)c.Cells.Argument(1, far: true) | (long)c.Cells.Argument(2, far: true) << 16);
        var block = c.Cells.Argument(3, far: true);
        if (block != VocSample.FromStart)
        {
            throw new WorldLoaderLimit($"the state asks for the block {block:X}, which this replay does not feed");
        }
        // the file's length: its header, then blocks (type byte, 3-byte length) up to the terminator
        var header = c.Entry.Read(file, 26, "the voice file header");
        var at = VocSample.DataOffset(header);
        while (c.Entry.Read(file + at, 1, "a voice block type")[0] != 0)
        {
            var length = (int)c.Entry.Integer(file + at + 1, 3, false, "a voice block length");
            at += 4 + length;
        }
        var bytes = c.Entry.Read(file, at + 1, "the voice file");
        var offset = VocSample.DataOffset(bytes);
        if (VocSample.Parse(bytes, block) is null)
        {
            return "the C# refuses the voice file the original formatted";
        }
        return Returned("the data offset", c.ReturnedWord, offset);
    }

    // orig: sub_42462 exe 0x37862 (SoundEngine.StopSlot): (sound) far; an entry of the table 3A98:08A2 whose state byte is 0 is left alone. Every captured call finds the state 0, reading
    // the state byte and the record pointer, and writes nothing
    private static string? StopSlot(AudioEntryCase c, Projection p)
    {
        var id = c.Cells.Argument(0, far: true);
        var table = c.Table();
        var device = new RecordingDevice(_ => throw new InvalidOperationException("no sequence is asked about"));
        var music = new MusicDriver();
        var engine = new SoundEngine(table, device, music)
        {
            ActiveSounds = c.Signed(AudioEntryCase.Driver(0x2B7), "the active sound count 3931:02B7"),
        };
        engine.StopSlot(id);
        p.Cell("the sound table state byte", AudioEntryCase.TableAt + 6 * id, [table[id].State]);
        p.Word("the active sound count 3931:02B7", AudioEntryCase.Driver(0x2B7), engine.ActiveSounds);
        p.Cell("the sound record", c.RecordAt(id), table[id].Descriptor.Bytes.ToArray());
        var expected = c.OriginalDeviceCalls().ToList();
        return device.Calls.SequenceEqual(expected) ? null : $"the device calls differ: the C# made [{string.Join(", ", device.Calls)}], the original [{string.Join(", ", expected)}]";
    }
}
