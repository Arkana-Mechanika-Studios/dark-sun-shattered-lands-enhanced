namespace DarkSun.Core.Audio;

/// <summary>What the player's executable holds for the sound rules: the sound table with its records, the substitutes, and the music rows.</summary>
public sealed class SoundData(SoundTable table, byte[] substitutes, byte[] musicRows)
{
    /// <summary>The sound table, every entry with the record its far pointer leads to.</summary>
    public SoundTable Table { get; } = table;

    /// <summary>The sound each sound plays instead in the scene with descriptor id 0x68 (byte +4 of each record); 0 for none.</summary>
    public byte[] Substitutes { get; } = substitutes;

    /// <summary>
    /// The three-byte rows of the music table, one per music slot: the id of the sequence resource, the highest track the slot accepts, and the flags
    /// (<see cref="SoundEngine"/> reads bit 2 "starts with a track" and bit 1 "handled by the callback").
    /// </summary>
    public byte[] MusicRows { get; } = musicRows;

    /// <summary>The rows from the second byte on, the table <see cref="DarkSun.Core.World.MusicDriver.TrackLimits"/> and the sound rules read (DS:1675).</summary>
    public byte[] TrackLimits => MusicRows.Length == 0 ? [] : MusicRows[1..];

    /// <summary>The sequence resource id of a music slot; 0 beyond the table.</summary>
    public int SequenceResource(int slot) => (uint)slot * 3 < MusicRows.Length ? MusicRows[slot * 3] : 0;
}

/// <summary>
/// Reads the sound tables out of the player's own DSUN.EXE (the image's initialised data; nothing is embedded here): the table of 182 six-byte entries at 3A98:08A2 and the
/// records its far pointers lead to, and the music rows at DS:1674.
/// </summary>
// orig: the table 3A98:08A2 (exe 0x40622: byte state, byte kind, far pointer to the record; sub_424DF scans ids 0..0xB5, sub_41C93 and sub_43752 read the entries) and the
// rows DS:1674 + 3 * slot (exe 0x49FD4; sub_43644 exe 0x38A44 reads the first byte as the sequence chunk id, sub_461A0 the second as the track limit, sub_4592E the third as flags).
// A segment paragraph S is at exe S * 16 + 0x5400 (as DS 4356 is at 297312), and the far pointers in the image hold those same load-relative paragraphs.
// C: nothing rewrites the table before the first sound is asked for (the state bytes are 0 in the image and the code that changes them was traced:
// sub_41C93 and sub_42462); the substitutes are read as byte +4 of each record as SoundEngine.Substitutes documents.
public static class SoundTableLoader
{
    private const int SegmentBase = 0x5400;
    private const int TableSegment = 0x3A98;
    private const int TableOffset = 0x8A2;
    private const int DataSegment = 0x4356;
    private const int MusicRowsOffset = 0x1674;
    private const int MusicRowCount = 31;
    private const int EntrySize = 6;

    /// <summary>Reads the tables from an executable image (the whole DSUN.EXE).</summary>
    /// <exception cref="InvalidDataException">when the image is too short to hold the table</exception>
    public static SoundData FromExecutable(byte[] exe)
    {
        ArgumentNullException.ThrowIfNull(exe);
        var table = new SoundTable();
        var substitutes = new byte[SoundTable.Capacity];
        var start = Address(TableSegment, TableOffset);
        if (start + SoundTable.Capacity * EntrySize > exe.Length)
        {
            throw new InvalidDataException("The executable is too short for the sound table.");
        }
        for (var id = 0; id < SoundTable.Capacity; id++)
        {
            var at = start + id * EntrySize;
            var slot = table[id];
            slot.State = exe[at];
            slot.Kind = exe[at + 1];
            var offset = exe[at + 2] | exe[at + 3] << 8;
            var segment = exe[at + 4] | exe[at + 5] << 8;
            // DIVERGENCE: a null far pointer or one beyond the image leaves a zeroed record (the original follows whatever the pointer leads to)
            if (segment == 0 && offset == 0)
            {
                continue;
            }
            var record = Address(segment, offset);
            if (record >= exe.Length)
            {
                continue;
            }
            slot.Descriptor.Load(exe.AsSpan(record, Math.Min(SoundDescriptor.Size, exe.Length - record)));
            substitutes[id] = slot.Descriptor.Bytes[4];
        }
        var rows = Address(DataSegment, MusicRowsOffset);
        if (rows + MusicRowCount * 3 > exe.Length)
        {
            throw new InvalidDataException("The executable is too short for the music rows.");
        }
        return new SoundData(table, substitutes, exe.AsSpan(rows, MusicRowCount * 3).ToArray());
    }

    private static int Address(int segment, int offset) => segment * 16 + SegmentBase + (offset & 0xFFFF);
}

/// <summary>The install's sound configuration file, as far as the host reads it.</summary>
// orig: SOUND.CFG of the game folder (59 bytes: words 0x0330 and 2, two -1 words, then 0x78 at +8, 0x0220, 5, 1, 1 and 0x7B at +0x12, then the driver file names "mt32mpu.adv"
// and "sbpdig.adv"); the driver install (not ported) reads it
// C: the word at +8 is taken as the device id the sound rules compare with 0x71 and 0x68 (the installed file holds 0x78); it matters only for 0x71, which is mapped;
// nothing else of the file is used (the host chooses its own devices).
public static class SoundConfig
{
    /// <summary>The device id the host gives the sound rules when the install has no usable SOUND.CFG.</summary>
    public const int DefaultDeviceId = 0x78;

    /// <summary>The device id of an install's SOUND.CFG (the word at +8); <see cref="DefaultDeviceId"/> when the file is missing, short or names a refusing device.</summary>
    public static int DeviceId(ReadOnlySpan<byte> file)
    {
        if (file.Length < 10)
        {
            return DefaultDeviceId;
        }
        var id = file[8] | file[9] << 8;
        return id is 0 or 0xFFFF or MusicDriverRefusal ? DefaultDeviceId : id;
    }

    private const int MusicDriverRefusal = World.MusicDriver.RefusingDevice;
}
