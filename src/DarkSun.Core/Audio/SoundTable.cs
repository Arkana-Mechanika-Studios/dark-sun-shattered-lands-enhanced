namespace DarkSun.Core.Audio;

/// <summary>What a sound table entry plays (the entry's second byte).</summary>
// UNCERTAIN: the names. The kinds are told apart by what sub_41C93 does with each: 5 starts a digital sample, 4 and 6 take a MIDI channel (the slot picker
// sub_424DF only considers those two), 6 and 7 also prepare and start a sequence.
public static class SoundKind
{
    /// <summary>A note on a locked MIDI channel (tone and volume set from the descriptor).</summary>
    public const byte Voice = 4;

    /// <summary>A digital sample.</summary>
    public const byte Sample = 5;

    /// <summary>A sequence played with a locked channel.</summary>
    public const byte SequenceVoice = 6;

    /// <summary>A sequence only.</summary>
    public const byte Sequence = 7;
}

/// <summary>
/// The record a sound table entry points to. The bytes it holds depend on the entry's kind, so it is kept as bytes with a named view per field the sound code
/// reads: the layouts overlap (+2 is a channel byte for voices and a block word for samples; +6 a patch for voices and a priority for samples; +9 and +0xB are
/// words for voices and +0xA and +0xB bytes for samples).
/// </summary>
// orig: the far record at +2 of a 3A98:08A2 entry; fields as the sound functions of SoundEngine read them (their offsets are on those methods)
// UNCERTAIN: the record's full size and the first word (+0, which sub_42462 passes to the AIL release call with the channel, the driver handle the host does not
// need) are not modelled; 16 bytes cover the last field read (+0xE).
public sealed class SoundDescriptor
{
    /// <summary>The record size this model keeps.</summary>
    public const int Size = 16;

    private readonly byte[] _bytes = new byte[Size];

    /// <summary>The MIDI channel, 1-based (voice kinds; the MIDI status nibble is this less one). Written when a channel is locked.</summary>
    // orig: byte +2
    public byte Channel
    {
        get => _bytes[2];
        set => _bytes[2] = value;
    }

    /// <summary>The block word passed to the sample loader; 0xFFFF means from the start (sample kind).</summary>
    // orig: word +2
    public ushort Block
    {
        get => Word(2);
        set => SetWord(2, value);
    }

    /// <summary>The note played on the channel (voice kinds).</summary>
    // orig: byte +3
    public byte Key
    {
        get => _bytes[3];
        set => _bytes[3] = value;
    }

    /// <summary>The velocity of the note (voice kinds).</summary>
    // orig: byte +4
    public byte Velocity
    {
        get => _bytes[4];
        set => _bytes[4] = value;
    }

    /// <summary>The timbre bank (voice kinds).</summary>
    // orig: byte +5
    public byte Bank
    {
        get => _bytes[5];
        set => _bytes[5] = value;
    }

    /// <summary>The timbre patch (voice kinds).</summary>
    // orig: byte +6
    public byte Patch
    {
        get => _bytes[6];
        set => _bytes[6] = value;
    }

    /// <summary>The priority a sample is played at; a playing sample is not interrupted by a lower one (sample kind).</summary>
    // orig: byte +6
    public byte Priority
    {
        get => _bytes[6];
        set => _bytes[6] = value;
    }

    /// <summary>The volume controller value used when the caller asks for the default (voice kinds).</summary>
    // orig: byte +7
    public byte DefaultVolume
    {
        get => _bytes[7];
        set => _bytes[7] = value;
    }

    /// <summary>The pan controller value used when the caller asks for the default (voice kinds).</summary>
    // orig: byte +8
    public byte DefaultPan
    {
        get => _bytes[8];
        set => _bytes[8] = value;
    }

    /// <summary>The length of the sound in the units the timer counts (voice kinds).</summary>
    // orig: word +9
    // UNCERTAIN: the unit; sub_424DF treats Length - Elapsed as the time remaining, and sub_42462 sets Elapsed to Length when a slot is stopped.
    public short Length
    {
        get => (short)Word(9);
        set => SetWord(9, (ushort)value);
    }

    /// <summary>The time used so far (voice kinds); the timer that advances it is not ported.</summary>
    // orig: word +0xB
    public short Elapsed
    {
        get => (short)Word(0xB);
        set => SetWord(0xB, (ushort)value);
    }

    /// <summary>The id of the resource the sample's data is read from (sample kind).</summary>
    // orig: word +7; sub_43752 exe 0x38B52 pushes it as the chunk id of its BVOC (or FVOC) read; for voices +7 is the default-volume byte
    public ushort Resource
    {
        get => Word(7);
        set => SetWord(7, value);
    }

    /// <summary>The volume the sample is played at before the master offset (sample kind).</summary>
    // orig: byte +0xA
    public byte SampleVolume
    {
        get => _bytes[0xA];
        set => _bytes[0xA] = value;
    }

    /// <summary>The balance the sample is played at when the caller asks for the default (sample kind).</summary>
    // orig: byte +0xB
    public byte SamplePan
    {
        get => _bytes[0xB];
        set => _bytes[0xB] = value;
    }

    /// <summary>Nonzero when the entry has a sequence to prepare (sequence kinds).</summary>
    // orig: byte +0xD
    public byte HasSequence
    {
        get => _bytes[0xD];
        set => _bytes[0xD] = value;
    }

    /// <summary>The index the sequence is prepared from (sequence kinds).</summary>
    // orig: byte +0xE
    public byte SequenceIndex
    {
        get => _bytes[0xE];
        set => _bytes[0xE] = value;
    }

    /// <summary>The record's bytes.</summary>
    public ReadOnlySpan<byte> Bytes => _bytes;

    /// <summary>Reads the record's bytes from the executable's image (the first <see cref="Size"/> bytes; a shorter source leaves the rest zero).</summary>
    public void Load(ReadOnlySpan<byte> bytes)
    {
        Array.Clear(_bytes);
        bytes[..Math.Min(bytes.Length, Size)].CopyTo(_bytes);
    }

    private ushort Word(int offset) => (ushort)(_bytes[offset] | (_bytes[offset + 1] << 8));

    private void SetWord(int offset, ushort value)
    {
        _bytes[offset] = (byte)value;
        _bytes[offset + 1] = (byte)(value >> 8);
    }
}

/// <summary>One entry of the sound table: whether it is playing, what kind of sound it is, and its record.</summary>
// orig: a 6-byte entry at 3A98:08A2 + 6 * id: byte 0 the state, byte 1 the kind, the far pointer at +2 the record
public sealed class SoundSlot
{
    /// <summary>1 while the sound occupies a channel (set by sub_41C93, cleared by sub_42462), else 0.</summary>
    // orig: byte +0
    public byte State { get; set; }

    /// <summary>The kind of sound; see <see cref="SoundKind"/>.</summary>
    // orig: byte +1
    public byte Kind { get; set; }

    /// <summary>The entry's record.</summary>
    // DIVERGENCE: a slot always has a record (zeroed unless set); the original follows whatever far pointer the table holds.
    public SoundDescriptor Descriptor { get; set; } = new();
}

/// <summary>The table of sounds the game can play, indexed by sound id.</summary>
// orig: 3A98:08A2, 182 entries of 6 bytes (sub_424DF scans ids 0..0xB5)
// DIVERGENCE: the table is supplied by the host from the player's executable; an id beyond it throws where the original reads whatever data follows.
public sealed class SoundTable
{
    /// <summary>The number of entries the slot picker scans.</summary>
    public const int Capacity = 0xB6;

    private readonly SoundSlot[] _slots = new SoundSlot[Capacity];

    /// <summary>An empty table: every entry state 0, kind 0, with a zeroed record.</summary>
    public SoundTable()
    {
        for (var k = 0; k < Capacity; k++)
        {
            _slots[k] = new SoundSlot();
        }
    }

    /// <summary>The entry of a sound id.</summary>
    public SoundSlot this[int id] => _slots[id];
}
