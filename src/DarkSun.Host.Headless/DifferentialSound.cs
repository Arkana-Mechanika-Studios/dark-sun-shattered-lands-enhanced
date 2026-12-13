using System.Buffers.Binary;
using System.Text.Json.Nodes;
using DarkSun.Core.Audio;
using DarkSun.Core.Audio.Fm;

using static DarkSun.Host.Headless.DifferentialGuiHelpers;

namespace DarkSun.Host.Headless;

/// <summary>
/// Product-method adapter for the sound-card wave (the recorder (not published), contracts/differential/sound-v1, keys sound_*): the MIDI channel set-up
/// and the channel volumes on a device that records every call (the timbre status answering the case's word), and the FM timbre loader as the timbre file's
/// parse and search, and the default music load on a music slot that records its steps. The recorded calls are written as the trace of the original's driver calls: one record per call, its 1-based kind (timbre status, timbre
/// load, channel message) and its arguments.
/// </summary>
// Checks the sound_* entries (sub_421F9 exe 0x375F9, sub_42393 exe 0x37793, sub_42CB6 exe 0x380B6, sub_464BF exe 0x3B8BF); tests: DifferentialSoundTests
internal static class DifferentialSound
{
    private const int Records = 12;
    private const int Width = 4;
    private const uint Block = 0x8000_3000;

    public static bool Supports(string key) => key.StartsWith("sound_", StringComparison.Ordinal);

    public static long Invoke(string key, JsonObject a, JsonObject s)
    {
        switch (key)
        {
            case "sound_set_up_channel":
            case "sound_set_volumes":
            {
                var device = new RecordingDevice((ushort)ReadUInt(s, "status_answer") != 0);
                var engine = new SoundEngine(Table(s), device, null!);
                var (sound, volume, pan) = ((int)ReadNumber(a, "sound"), (int)ReadNumber(a, "volume"), (int)ReadNumber(a, "pan"));
                if (key == "sound_set_up_channel")
                {
                    engine.SetUpChannel(sound, volume, pan);
                }
                else
                {
                    engine.SetVolumes(sound, volume, pan);
                }
                PutNumbers(s, "calls", Trace(device.Calls));
                return 0;
            }
            case "sound_timbre":
            {
                var file = Bytes(s, "file_data").AsSpan(0, checked((int)ReadUInt(s, "file_length"))).ToArray();
                var timbre = AilTimbreBank.Parse(file).Find((int)ReadNumber(a, "bank"), (int)ReadNumber(a, "patch"))
                    ?? throw new InvalidDataException("The file does not hold the timbre (outside the profile).");
                // the loaded record where the loader put it (the allocation's block): the length word (14) and the twelve timbre bytes
                var block = Bytes(s, "block");
                BinaryPrimitives.WriteUInt16LittleEndian(block, 14);
                block[2] = (byte)timbre.Transpose;
                timbre.Modulator.CopyTo(block, 3);
                block[8] = timbre.Feedback;
                timbre.Carrier.CopyTo(block, 9);
                PutNumbers(s, "block", block.Select(b => (int)b));
                return ReadUInt(s, "alloc_answer") == Block ? Block : throw new InvalidDataException("The allocation is outside the profile.");
            }
            case "sound_default_music":
            {
                var slot = new RecordingSlot((byte)ReadNumber(s, "music_flag"), ReadUInt(s, "read_answer") != 0, (int)ReadUInt(s, "prepare_answer"));
                try
                {
                    s["music_handle"] = (short)DefaultMusic.Load(slot);
                }
                catch (SoundFatalException e)
                {
                    slot.Calls.Add([3, e.Code]);
                }
                s["music_flag"] = slot.Flag;
                PutNumbers(s, "calls", Trace(slot.Calls, 5));
                return 0;
            }
            default:
                throw new NotSupportedException(key);
        }
    }

    // the device's music slot: the flag byte it holds music by (set by a create, as SdlSoundDevice keeps the created handle), each step recorded as the
    // original's traced call (1 release, 2 read with the type's dword and the id's dword, 3 the error report with its code, 4 the preparation)
    private sealed class RecordingSlot(byte flag, bool present, int handle) : IMusicSlot
    {
        public List<int[]> Calls { get; } = [];

        public byte Flag { get; private set; } = flag;

        public bool HoldsMusic => Flag != 0;

        public void ReleaseMusic() => Calls.Add([1]);

        public byte[]? ReadMusic(string type, int id)
        {
            var tag = BinaryPrimitives.ReadUInt32LittleEndian(System.Text.Encoding.ASCII.GetBytes(type));
            Calls.Add([2, (int)(tag & 0xFFFF), (int)(tag >> 16), id & 0xFFFF, (id >> 16) & 0xFFFF]);
            return present ? [0] : null;
        }

        public int CreateMusic(byte[] bytes)
        {
            Calls.Add([4]);
            Flag = 1;
            return handle;
        }
    }

    // the whole table: entry i points at the record 8000:(16 * i)
    private static SoundTable Table(JsonObject s)
    {
        var bytes = Bytes(s, "table");
        var records = Bytes(s, "records");
        var table = new SoundTable();
        for (var id = 0; id < SoundTable.Capacity; id++)
        {
            var entry = bytes.AsSpan(6 * id, 6);
            if (BitConverter.ToUInt16(entry[2..]) != SoundDescriptor.Size * id || BitConverter.ToUInt16(entry[4..]) != 0x8000)
            {
                throw new InvalidDataException("A table entry points outside the profile's records.");
            }
            table[id].State = entry[0];
            table[id].Kind = entry[1];
            table[id].Descriptor.Load(records.AsSpan(SoundDescriptor.Size * id, SoundDescriptor.Size));
        }
        return table;
    }

    private static IEnumerable<int> Trace(List<int[]> calls, int width = Width)
    {
        if (calls.Count > Records)
        {
            throw new InvalidDataException("More driver calls than the trace holds.");
        }
        var values = new List<int> { calls.Count };
        foreach (var call in calls)
        {
            values.AddRange(call);
            values.AddRange(Enumerable.Repeat(0, width - call.Length));
        }
        values.AddRange(Enumerable.Repeat(0, width * (Records - calls.Count)));
        return values;
    }

    private static byte[] Bytes(JsonObject s, string name) => s[name]!.AsArray().Select(x => checked((byte)x!.GetValue<long>())).ToArray();

    // the MIDI part of the device: each call recorded as the original's traced driver call (1 timbre status, 2 timbre load, 3 channel message); the other
    // members are not reached by the two routines
    private sealed class RecordingDevice(bool timbreLoaded) : ISoundDevice
    {
        public List<int[]> Calls { get; } = [];

        public bool TimbreLoaded(int bank, int patch)
        {
            Calls.Add([1, bank, patch]);
            return timbreLoaded;
        }

        public void LoadTimbre(int bank, int patch) => Calls.Add([2, bank, patch]);

        void ISoundDevice.SendChannelMessage(int status, int first, int second) => Calls.Add([3, status & 0xFFFF, first & 0xFFFF, second & 0xFFFF]);

        public int LockChannel() => throw Unexpected();

        public void ReleaseChannel(int channel) => throw Unexpected();

        public int SequenceStatus(int sequence) => throw Unexpected();

        public void StartSequence(int sequence) => throw Unexpected();

        public void StopSequence(int sequence) => throw Unexpected();

        public void ReleaseSequence(int sequence) => throw Unexpected();

        public void SetSequenceVolume(int sequence, int volume, int milliseconds) => throw Unexpected();

        public int PrepareSequence(int index) => throw Unexpected();

        public int LoadMusic(int sound) => throw Unexpected();

        public int LoadDefaultMusic() => throw Unexpected();

        public void ResetCounter() => throw Unexpected();

        public int Counter => throw Unexpected();

        public int DigitalStatus() => throw Unexpected();

        public void StopDigital() => throw Unexpected();

        public void StartDigital() => throw Unexpected();

        public void SetDigitalVolume(int volume) => throw Unexpected();

        public void SetDigitalPan(int pan) => throw Unexpected();

        public void FormatSample(int block) => throw Unexpected();

        public void RegisterSample(int block) => throw Unexpected();

        public bool LoadSound(int sound) => throw Unexpected();

        private static InvalidOperationException Unexpected() => new("A sound device call outside the MIDI channel routines.");
    }
}
