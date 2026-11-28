namespace DarkSun.Core.Audio;

/// <summary>A digital sample: unsigned 8-bit mono PCM at a rate.</summary>
/// <param name="Pcm">the samples, 0x80 being silence</param>
/// <param name="Rate">samples per second</param>
public sealed record PcmClip(byte[] Pcm, int Rate)
{
    /// <summary>The length in milliseconds.</summary>
    public int Milliseconds => Rate <= 0 ? 0 : (int)(Pcm.LongLength * 1000L / Rate);
}

/// <summary>
/// Reads the game's digital sound resources: Creative Voice Files (the header "Creative Voice File" 0x1A and the blocks), as the BVOC chunks of RESOURCE.GFF hold them.
/// Supported: 8-bit PCM sound data (blocks 1, 2 and 8), silence (3), markers (4), repeat loops with a count (6 and 7) and the new-format block (9) for 8-bit mono PCM.
/// </summary>
// orig: the file formatter AIL id 0x7B (sub_446C6 exe 0x39AC6; ISoundDevice.FormatSample) prepares a VOC file from a block; the 111 BVOC chunks of the installed RESOURCE.GFF are
// single-block files (block 1, divisor 0x83 = 8000 Hz, codec 0)
// UNCERTAIN: the AIL driver's own handling of blocks the installed files do not use (compressed codecs, stereo, an unending repeat); they are refused or played once here.
public static class VocSample
{
    // the block types of a voice file (the byte that starts each block)
    private enum VocBlock : byte
    {
        SoundData = 1,
        Continuation = 2,
        Silence = 3,
        Marker = 4,
        Repeat = 6,
        EndRepeat = 7,
        Extended = 8,
        NewFormat = 9,
    }

    private const string Signature = "Creative Voice File";
    private const int HeaderMinimum = 26;

    /// <summary>The block number that means "from the start".</summary>
    public const int FromStart = 0xFFFF;

    /// <summary>Reads a voice file, starting at a marker block (<see cref="FromStart"/> for the whole file).</summary>
    /// <param name="file">the chunk's bytes</param>
    /// <param name="block">the marker value to start after, or <see cref="FromStart"/></param>
    /// <returns>the sample, or null when the bytes are not a voice file this reader supports or the marker is missing</returns>
    // orig: AIL_format_VOC_file(buffer, block) (sub_446C6): the block word is the marker the playback starts at, 0xFFFF for the start
    public static PcmClip? Parse(ReadOnlySpan<byte> file, int block = FromStart)
    {
        if (file.Length < HeaderMinimum || !file[..Signature.Length].SequenceEqual("Creative Voice File"u8))
        {
            return null;
        }
        var at = DataOffset(file);
        if (at < HeaderMinimum || at > file.Length)
        {
            return null;
        }
        var output = new List<byte>(file.Length);
        var rate = 0;
        var extended = false;
        var started = block == FromStart;
        var repeats = new Stack<(int Start, int Remaining)>();
        var steps = 0;
        while (at < file.Length && file[at] != 0)
        {
            if (++steps > 1_000_000)
            {
                return null;
            }
            var type = file[at];
            if (at + 4 > file.Length)
            {
                return null;
            }
            var length = file[at + 1] | file[at + 2] << 8 | file[at + 3] << 16;
            var body = at + 4;
            if (body + length > file.Length)
            {
                return null;
            }
            var next = body + length;
            switch (type)
            {
                case (byte)VocBlock.SoundData when length >= 2:
                    if (file[body + 1] != 0)
                    {
                        return null;
                    }
                    if (!extended)
                    {
                        rate = RateOfDivisor(file[body]);
                    }
                    extended = false;
                    if (started)
                    {
                        output.AddRange(file.Slice(body + 2, length - 2));
                    }
                    break;
                case (byte)VocBlock.Continuation:
                    if (started)
                    {
                        output.AddRange(file.Slice(body, length));
                    }
                    break;
                case (byte)VocBlock.Silence when length >= 3:
                    if (started)
                    {
                        output.AddRange(Enumerable.Repeat((byte)0x80, Word(file, body) + 1));
                    }
                    break;
                case (byte)VocBlock.Marker when length >= 2:
                    if (!started && Word(file, body) == block)
                    {
                        started = true;
                    }
                    break;
                case (byte)VocBlock.Repeat when length >= 2:
                    repeats.Push((next, Word(file, body)));
                    break;
                case (byte)VocBlock.EndRepeat when repeats.Count > 0:
                    var (start, remaining) = repeats.Pop();
                    // a count of 0xFFFF is an unending repeat: it plays once here
                    if (remaining is > 0 and < 0xFFFF)
                    {
                        repeats.Push((start, remaining - 1));
                        next = start;
                    }
                    break;
                case (byte)VocBlock.Extended when length >= 4:
                    // the extended block precedes a type 1 block of the same sound and overrides its rate: 256000000 / (channels * (65536 - divisor)); stereo is refused
                    if (file[body + 2] != 0 || file[body + 3] != 0)
                    {
                        return null;
                    }
                    rate = 256_000_000 / (65536 - Word(file, body));
                    extended = true;
                    break;
                case (byte)VocBlock.NewFormat when length >= 12:
                    rate = Word(file, body) | file[body + 2] << 16 | file[body + 3] << 24;
                    if (file[body + 4] != 8 || file[body + 5] != 1 || Word(file, body + 6) != 0)
                    {
                        return null;
                    }
                    if (started)
                    {
                        output.AddRange(file.Slice(body + 12, length - 12));
                    }
                    break;
            }
            at = next;
        }
        return rate > 0 && started ? new PcmClip(output.ToArray(), rate) : null;
    }

    /// <summary>Where the first block starts: the header's data-offset word at +20.</summary>
    // orig: AIL_format_VOC_file (sub_446C6 exe 0x39AC6, the driver's routine) reads this word of the file and answers it in AX (26 for every installed BVOC chunk); tests:
    // the recorded entry replay (AudioEntryReplayTests)
    public static int DataOffset(ReadOnlySpan<byte> file) => Word(file, 20);

    private static int Word(ReadOnlySpan<byte> file, int at) => file[at] | file[at + 1] << 8;

    private static int RateOfDivisor(int divisor) => 1_000_000 / (256 - divisor);
}
