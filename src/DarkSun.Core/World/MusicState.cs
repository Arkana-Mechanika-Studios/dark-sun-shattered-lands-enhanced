namespace DarkSun.Core.World;

/// <summary>
/// The music the game has asked for. The two services that ask are distinct and keep distinct caches: the Request 16
/// wrapper (byte DS:0D9A, then the driver's track queue) and the Music opcode (word DS:1671, then the host's sound
/// transition). Both do nothing while the sound gate is zero.
/// </summary>
// orig: sub_6CB29 exe 0x62FD9 matched (Request 16); sub_2A712 exe 0x1FB12 matched (Music opcode); the save has no block for any of
// these cells
public sealed class MusicState
{
    /// <summary>Whether sound is on; nonzero lets either service ask for music.</summary>
    // orig: word DS:1162
    // DIVERGENCE: on by default; the host sets it from the sound configuration
    public bool Enabled { get; set; } = true;

    /// <summary>The track Request 16 last asked for. It changes before the driver can refuse the track.</summary>
    // orig: byte DS:0D9A
    public byte RequestedTrack { get; set; }

    /// <summary>The sound the Music opcode last asked for.</summary>
    // orig: word DS:1671
    // the program image holds 0xFFFF here (EXE file offset 303057: the initial data), so the first Music call of a process always asks; the title screen's Music(17)
    // (sub_80388 exe 0x77E68: sub_2A712(0x11)) is what leaves 17 in it by the time a game is loaded
    public short OpcodeSound { get; set; } = -1;

    public MusicDriver Driver { get; } = new();

    /// <summary>The creature-to-track table the combat music uses.</summary>
    public CombatMusicTable CombatTable { get; } = new();

    /// <summary>
    /// Request 16: asks the driver for a track unless sound is off or the track is already the requested one; the requested
    /// cache is written even when the driver then refuses it.
    /// </summary>
    // orig: sub_6CB29 exe 0x62FD9 (the gate is read again after the cache write, with no call between)
    public void Request(byte track)
    {
        if (!Enabled || track == RequestedTrack)
        {
            return;
        }
        RequestedTrack = track;
        Driver.SelectTrack(track);
    }

    /// <summary>
    /// The Music opcode: true when the sound should now be started (the host's transition, sub_45F75 with 5000 and the sound);
    /// false when sound is off or the sound is the one last asked for.
    /// </summary>
    // orig: sub_2A712 exe 0x1FB12 matched
    public bool Play(int sound)
    {
        if (!Enabled || (short)sound == OpcodeSound)
        {
            return false;
        }
        OpcodeSound = (short)sound;
        return true;
    }
}
