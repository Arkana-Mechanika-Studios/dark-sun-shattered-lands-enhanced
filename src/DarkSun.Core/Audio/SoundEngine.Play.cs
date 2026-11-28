using DarkSun.Core.World;

namespace DarkSun.Core.Audio;

public sealed partial class SoundEngine
{
    /// <summary>The device descriptor id of the scene in which some sounds are played as another.</summary>
    // orig: the word at +8 of the descriptor, compared with 0x68 by sub_41C11
    public const int SubstituteDevice = 0x68;

    /// <summary>
    /// The sound each sound plays instead when the descriptor id is <see cref="SubstituteDevice"/>; 0 for none. The host supplies it from the player's executable.
    /// </summary>
    // orig: byte +4 of the record the far pointer at the start of each 6-byte entry of the table at DS:A039AD (file offset name mechanic_item_a039ad) points to
    // DIVERGENCE: a sound beyond the supplied table has no substitute (the original reads whatever the table's pointer leads to).
    public byte[] Substitutes { get; set; } = [];

    /// <summary>
    /// The play-sound request: ignored for descriptor id 0x71 and device states 2 and 5. In the scene with descriptor id 0x68 a sound with a substitute plays as that
    /// substitute. The sound is then started with <see cref="Start"/>.
    /// </summary>
    /// <param name="sound">the sound id (a byte)</param>
    /// <param name="volume">0..16, or <see cref="DefaultVolume"/></param>
    /// <param name="pan">0..16, or <see cref="DefaultPan"/></param>
    // orig: sub_41C11 exe 0x37011 matched
    // C: the substitute is a signed byte test for non-zero and is passed on as a byte.
    public void Play(int sound, int volume, int pan)
    {
        if (Exercise.Observer is { } observe)
        {
            observe("sound", ((byte)sound).ToString());
        }
        if (Music.DeviceDescriptor == MusicDriver.RefusingDevice || Music.DeviceState is SoundMode.RefusingSounds or SoundMode.Disabled)
        {
            return;
        }
        var id = (byte)sound;
        if (Music.DeviceDescriptor == SubstituteDevice && id < Substitutes.Length && Substitutes[id] != 0)
        {
            Start(Substitutes[id], volume, pan);
            return;
        }
        Start(id, volume, pan);
    }
}
