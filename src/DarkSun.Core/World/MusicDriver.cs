using DarkSun.Core.Audio;

namespace DarkSun.Core.World;

/// <summary>
/// The music driver's request queue: the state that decides whether a track may be queued, and the cells a queued track
/// is written to. Playing the track is the host's work; it reads <see cref="QueuedTrack"/>.
/// </summary>
// orig: the cells music_select_track (sub_461A0, exe 0x3B5A0 matched) reads and writes; the save has no block for any of them
//
public sealed class MusicDriver
{
    /// <summary>The device descriptor id that refuses every track.</summary>
    // orig: the word at +8 of the far descriptor DS:3D04 is compared with 0x71
    public const int RefusingDevice = 0x71;


    /// <summary>No track transition is active.</summary>
    public const byte NoTransition = 0xFF;

    private const int HighestTrack = 0x22;

    /// <summary>The word at +8 of the device descriptor DS:3D04 points to.</summary>
    public short DeviceDescriptor { get; set; }

    /// <summary>The device state word.</summary>
    // orig: 3931:02B4
    public short DeviceState { get; set; }

    /// <summary>
    /// The music slot of the region now set up: the byte the region setup starts the arrival music from, and the options window's music toggle restarts.
    /// It is the byte at +0x2F of the region's RDAT block (<see cref="Regions.RegionColourCycles.MusicSlot"/>), copied here when the block is read.
    /// </summary>
    // orig: byte 3931:028C (= the RDAT block 3931:025D + 0x2F; read by sub_6BE8E and sub_87674, written only by the resource read of sub_6C5C1)
    public byte RegionMusic { get; set; }

    /// <summary>The active transition's slot, or <see cref="NoTransition"/>.</summary>
    // orig: DS:3D75 (set by sub_45F75's active-transition branch, which the host runs)
    public byte Transition { get; set; } = NoTransition;

    /// <summary>
    /// The highest track each transition slot accepts: the first byte of the three-byte rows of the table at DS:1675.
    /// The table is game data the host supplies.
    /// </summary>
    // DIVERGENCE: a slot beyond the supplied table accepts no track (the original reads whatever follows the table)
    public byte[] TrackLimits { get; set; } = [];

    /// <summary>The track last queued: 0 when none, else 1..34.</summary>
    // orig: DS:A37E, mirrored in 3931:02C8
    public byte QueuedTrack { get; set; }

    /// <summary>The copy of the queued track in the sound driver's own segment; queuing a track writes it, and the sound pump clears it (SoundEngine.Pump).</summary>
    // orig: 3931:02C8
    public byte QueueMirror { get; set; }

    /// <summary>Cleared whenever a track is queued; the host sets it when it has started the queued track.</summary>
    // orig: 3931:02C7
    public byte QueueStarted { get; set; }

    /// <summary>Cleared whenever a track is selected (<see cref="SelectTrack"/>; <see cref="QueueTrack"/> leaves it).</summary>
    // orig: DS:A3FD
    public byte QueuePending { get; set; }

    /// <summary>
    /// Queues a track unless the device refuses it: the descriptor, the device state (3 or 5), an active transition's slot
    /// limit, or a track outside 1..34. Nothing is written when it is refused.
    /// </summary>
    // orig: music_select_track sub_461A0 exe 0x3B5A0 matched
    // C: the limit and the track are compared as unsigned words, and only the low byte of the track is stored
    public bool SelectTrack(int track)
    {
        track = (short)track;
        if (!Accepts(track))
        {
            return false;
        }
        QueueStarted = 0;
        QueuePending = 0;
        QueuedTrack = (byte)track;
        QueueMirror = (byte)track;
        return true;
    }

    /// <summary>
    /// Queues a track as <see cref="SelectTrack"/> does, but leaves <see cref="QueuePending"/> as it is: a track already waiting to be taken over keeps waiting.
    /// </summary>
    // orig: sub_46217 exe 0x3B617 matched (the same five refusals as sub_461A0; it writes DS:A37E and 3931:02C8, and clears 3931:02C7 but not DS:A3FD)
    // C: as SelectTrack, the limit and the track are compared as unsigned words and only the low byte of the track is stored
    public bool QueueTrack(int track)
    {
        track = (short)track;
        if (!Accepts(track))
        {
            return false;
        }
        QueueStarted = 0;
        QueuedTrack = (byte)track;
        QueueMirror = (byte)track;
        return true;
    }

    // the refusals both queueing routines share: the descriptor, the device state, an inactive transition, a track above the slot's limit, a track outside 1..34
    private bool Accepts(int track) =>
        !(DeviceDescriptor == RefusingDevice || DeviceState is SoundMode.MusicStopped or SoundMode.Disabled || Transition == NoTransition
          || TrackLimit(Transition) < (ushort)track || (ushort)(track - 1) >= HighestTrack);

    private int TrackLimit(int transition) => transition * 3 < TrackLimits.Length ? TrackLimits[transition * 3] : 0;
}
