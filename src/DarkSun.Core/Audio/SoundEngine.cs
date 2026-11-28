using DarkSun.Core.World;

namespace DarkSun.Core.Audio;

/// <summary>The fields of the sound device descriptor (DS:3D04) the sound rules read besides the id that <see cref="MusicDriver.DeviceDescriptor"/> holds.</summary>
// orig: the far descriptor at DS:3D04: +8 the id (MusicDriver.DeviceDescriptor), +0x14 flags, +0x32 type, +0x34 voice limit, +0x3A sequence mode
public sealed class SoundDeviceInfo
{
    /// <summary>Bit 0: the device plays digital samples. Bit 1: the device has a service callback the pump calls.</summary>
    // orig: word +0x14 (sub_41C93 tests 1, sub_45ADE tests 2)
    public ushort Flags { get; set; }

    /// <summary>The device type, 0..4, the sequences the music loader reads: 0 PSEQ, 1 and 2 FSEQ, 3 LSEQ (the MT-32), 4 GSEQ (General MIDI); 0 and 3 are the types the voice paths of sub_41C93 name.</summary>
    // orig: word +0x32
    public short Type { get; set; }

    /// <summary>The most sounds that may occupy channels at once.</summary>
    // orig: word +0x34
    public short VoiceLimit { get; set; }

    /// <summary>How a digital sample is played: 0 plays it at once, 1 plays it unless a sequence is playing and the sequence flag is set, any other value does not play it.</summary>
    // orig: byte +0x3A
    // UNCERTAIN: the name; only the three behaviours are traced.
    public byte SequenceMode { get; set; }
}

/// <summary>
/// The rules that decide which sound plays on which slot and at what volume, over the sound table and the device behind <see cref="ISoundDevice"/>: the slot
/// picker and release, the MIDI channel set-up, the digital player, the sound trigger and the sequence pump. The host owns the hardware; this owns the game's
/// cells (the active-sound count, the current and last-loaded sound, the cached volume and balance, the sequence slots).
/// </summary>
// orig: the sound trigger sub_41C93 of seg_3172 and its helpers, sub_4577B of seg_354C, sub_414B5 of seg_3140 and sub_45ADE of seg_3592 (each method names its own
// offset); the cells are in DS (4356) and in the sound driver's segment 3931
public sealed partial class SoundEngine(SoundTable table, ISoundDevice device, MusicDriver music)
{
    /// <summary>The volume argument that means "use the descriptor's default".</summary>
    public const int DefaultVolume = 0x1770;

    /// <summary>The balance argument that means "use the descriptor's default".</summary>
    public const int DefaultPan = 0x1771;

    /// <summary>The sequence handle that means none.</summary>
    public const short NoSequence = -1;

    /// <summary>The sound table.</summary>
    public SoundTable Table { get; } = table;

    /// <summary>The hardware.</summary>
    public ISoundDevice Device { get; } = device;

    /// <summary>The music driver whose descriptor id, device state, transition and queue mirror the sound rules also read and write.</summary>
    public MusicDriver Music { get; } = music;

    /// <summary>The descriptor fields besides the id.</summary>
    public SoundDeviceInfo Info { get; } = new();

    /// <summary>How many sounds hold a channel now.</summary>
    // orig: word 3931:02B7
    public short ActiveSounds { get; set; }

    /// <summary>Whether a playing sequence holds a digital sample back in sequence mode 1 (nonzero holds it).</summary>
    // orig: byte 3931:02BF
    // UNCERTAIN: the name; only its use as a gate in sub_41C93 and sub_414B5 is traced.
    public byte SequenceFlag { get; set; }

    /// <summary>The music volume the pump gives a sequence it is replacing.</summary>
    // orig: byte 3931:02AE
    public byte MusicVolume { get; set; }

    /// <summary>The sound being started now (a byte).</summary>
    // orig: byte 3931:91CB87 (the file-offset name of the cell the code reads as a far byte)
    public byte CurrentSound { get; set; }

    /// <summary>The sound whose data the sound buffer holds.</summary>
    // orig: byte 6464CA
    public byte LoadedSound { get; set; }

    /// <summary>The priority of the sample last started.</summary>
    // orig: byte AFFA83
    public byte CurrentPriority { get; set; }

    /// <summary>The digital volume last sent to the device (the device is told only when it changes).</summary>
    // orig: byte C223AC
    public byte CachedVolume { get; set; }

    /// <summary>The digital balance last sent to the device when the descriptor's default is used.</summary>
    // orig: byte DB0AD8
    public byte CachedPan { get; set; }

    /// <summary>The offset added to every digital volume: the last track volume less the descriptor's volume.</summary>
    // orig: word C466D7
    public short MasterVolume { get; set; }

    /// <summary>The sequence slot of the music now playing, or <see cref="NoSequence"/>.</summary>
    // orig: word DS:3D71
    public short ActiveSequence { get; set; } = NoSequence;

    /// <summary>The sequence slot waiting to take over, or <see cref="NoSequence"/>.</summary>
    // orig: word DS:3D73
    public short PendingSequence { get; set; } = NoSequence;

    /// <summary>The handle of the active sequence.</summary>
    // orig: word DS:3D2B
    // UNCERTAIN: how it differs from the slot in 3D71; the pump uses the slot to ask the status and the handle to stop and release.
    public short ActiveHandle { get; set; }

    /// <summary>The handle of the pending (or last prepared) sequence, or -1.</summary>
    // orig: word DS:3D2D
    public short PendingHandle { get; set; } = NoSequence;

    /// <summary>The memory the pending sequence's data occupies, when the engine owns it.</summary>
    // orig: far pointer DS:3D39 with its owned flag word DS:3D3D
    public byte[]? SequenceBuffer { get; set; }

    /// <summary>Whether the engine frees <see cref="SequenceBuffer"/> when the pending sequence ends.</summary>
    // orig: word DS:3D3D
    public bool SequenceBufferOwned { get; set; }

    /// <summary>The service routine the pump calls instead of its own work when the device asks for one (flag bit 1 of <see cref="SoundDeviceInfo.Flags"/>).</summary>
    // orig: far pointer DS:3D93
    public Action? ServiceCallback { get; set; }
}
