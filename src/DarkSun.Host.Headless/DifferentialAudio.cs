using System.Text.Json.Nodes;
using DarkSun.Core.Audio;

using static DarkSun.Host.Headless.DifferentialGuiHelpers;

namespace DarkSun.Host.Headless;

/// <summary>Product-method adapter for the sound-engine differential batch (the recorder (not published), contracts/differential/audio-v1-1): the channel-stealing choice over the case's whole sound table.</summary>
// orig: audio_* entries (sub_424DF); tests: DifferentialAudioTests
internal static class DifferentialAudio
{
    public static bool Supports(string key) => key.StartsWith("audio_", StringComparison.Ordinal);

    public static long Invoke(string key, JsonObject a, JsonObject s)
    {
        if (key != "audio_longest_remaining")
        {
            throw new NotSupportedException("Unknown function " + key);
        }
        var bytes = Bytes(s, "table");
        var records = Bytes(s, "records");
        var table = new SoundTable();
        for (var id = 0; id < SoundTable.Capacity; id++)
        {
            var entry = bytes.AsSpan(6 * id, 6);
            // the profile gives entry i the record 8000:(16 * i), which is records[16 * i ..]
            if (BitConverter.ToUInt16(entry[2..]) != SoundDescriptor.Size * id || BitConverter.ToUInt16(entry[4..]) != 0x8000)
            {
                throw new InvalidDataException("A table entry points outside the profile's records.");
            }
            table[id].State = entry[0];
            table[id].Kind = entry[1];
            table[id].Descriptor.Load(records.AsSpan(SoundDescriptor.Size * id, SoundDescriptor.Size));
        }
        return new SoundEngine(table, Reject<ISoundDevice>(), null!).LongestRemaining();
    }

    private static byte[] Bytes(JsonObject s, string name) => s[name]!.AsArray().Select(x => checked((byte)x!.GetValue<long>())).ToArray();
}
