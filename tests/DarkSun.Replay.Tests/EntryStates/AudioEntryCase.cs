using DarkSun.Core.Audio;
using DarkSun.Core.World;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// The address -> C# field map of the Audio entry states (the recorded function entries): the sound table 3A98:08A2 (182 entries of 6 bytes: state, kind, far pointer to the 16-byte record), the
/// sound driver's cells in segment 3931 (the active-sound count 02B7, the music volume 02AE, the device state 02B4, the queue mirror 02C8), the sequence cells in DS (3D71 active,
/// 3D73 pending, 3D75 transition, 3D2B / 3D2D the handles, 3D39 / 3D3D the owned buffer, 3D93 the service callback) and the device descriptor the far pointer DS:3D04 names
/// (+8 the id, +0x14 the flags). The audio interface library's own memory (the sequence records, the sample structure) has no C# cells: the device is a recording fake, and the
/// original's call list (the register-ABI stubs, by their file offsets) is compared with the C#'s device calls.
/// </summary>
internal sealed class AudioEntryCase(EntryState state)
{
    public EntryState State { get; } = state;

    public EntryRam Entry => State.Entry;

    public WorldEntryCase Cells { get; } = new(state);

    public static int Ds(int offset) => WorldRam.Ds(offset);

    /// <summary>The sound driver's segment 3931.</summary>
    public static int Driver(int offset) => Far.Image(0x3931, offset);

    public const int TableAt = 0x42A80 + 0x8A2;

    public int ReturnedWord => Cells.ReturnedWord;

    public short Signed(int linear, string what) => Cells.Signed(linear, what);

    public int Byte(int linear, string what) => (int)Entry.Integer(linear, 1, false, what);

    /// <summary>The sound table, every entry with the first 16 bytes of the record its far pointer leads to.</summary>
    public SoundTable Table()
    {
        var table = new SoundTable();
        for (var id = 0; id < SoundTable.Capacity; id++)
        {
            var at = TableAt + 6 * id;
            var slot = table[id];
            slot.State = (byte)Byte(at, $"the state of sound {id}");
            slot.Kind = (byte)Byte(at + 1, $"the kind of sound {id}");
            var record = Cells.Pointer(at + 2, $"the record of sound {id}");
            if (Entry.Read(at + 2, 4, "the record pointer").Any(b => b != 0))
            {
                slot.Descriptor.Load(Entry.Read(record, SoundDescriptor.Size, $"the record of sound {id}"));
            }
        }
        return table;
    }

    /// <summary>The linear address of the record a sound's table entry names.</summary>
    public int RecordAt(int id) => Cells.Pointer(TableAt + 6 * id + 2, $"the record of sound {id}");

    /// <summary>The original's calls into the audio interface library, as the C# device methods they stand for (the stub's file offset, less the 0x10000 of the call list).</summary>
    public IEnumerable<string> OriginalDeviceCalls() => State.Effects.GetProperty("calls").EnumerateArray().Select(call => call[0].GetString() switch
    {
        "res:34756" => "SequenceStatus",
        "res:3474a" => "StopSequence",
        "res:34744" => "StartSequence",
        "res:34714" => "ReleaseSequence",
        "res:34768" => "SetSequenceVolume",
        var other => other!,
    });
}

/// <summary>A sound device that logs the calls the sound rules make and answers the sequence status from a table.</summary>
internal sealed class RecordingDevice(Func<int, int> status) : ISoundDevice
{
    public List<string> Calls { get; } = [];

    public int Counter => 0;

    public bool TimbreLoaded(int bank, int patch) => throw new InvalidOperationException("TimbreLoaded");

    public void LoadTimbre(int bank, int patch) => Calls.Add("LoadTimbre");

    public void SendChannelMessage(int statusWord, int data1, int data2) => Calls.Add("SendChannelMessage");

    public int LockChannel()
    {
        Calls.Add("LockChannel");
        return 1;
    }

    public void ReleaseChannel(int channel) => Calls.Add("ReleaseChannel");

    public int SequenceStatus(int sequence)
    {
        Calls.Add("SequenceStatus");
        return status(sequence);
    }

    public void StartSequence(int sequence) => Calls.Add("StartSequence");

    public void StopSequence(int sequence) => Calls.Add("StopSequence");

    public void ReleaseSequence(int sequence) => Calls.Add("ReleaseSequence");

    public void SetSequenceVolume(int sequence, int volume, int milliseconds) => Calls.Add("SetSequenceVolume");

    public int PrepareSequence(int index)
    {
        Calls.Add("PrepareSequence");
        return -1;
    }

    public int LoadMusic(int sound)
    {
        Calls.Add("LoadMusic");
        return -1;
    }

    public int LoadDefaultMusic()
    {
        Calls.Add("LoadDefaultMusic");
        return -1;
    }

    public void ResetCounter() => Calls.Add("ResetCounter");

    public int DigitalStatus()
    {
        Calls.Add("DigitalStatus");
        return 0;
    }

    public void StopDigital() => Calls.Add("StopDigital");

    public void StartDigital() => Calls.Add("StartDigital");

    public void SetDigitalVolume(int volume) => Calls.Add("SetDigitalVolume");

    public void SetDigitalPan(int pan) => Calls.Add("SetDigitalPan");

    public void FormatSample(int block) => Calls.Add("FormatSample");

    public void RegisterSample(int block) => Calls.Add("RegisterSample");

    public bool LoadSound(int sound)
    {
        Calls.Add("LoadSound");
        return false;
    }
}
