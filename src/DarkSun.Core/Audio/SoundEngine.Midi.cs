namespace DarkSun.Core.Audio;

public sealed partial class SoundEngine
{
    private const int ControlChange = 0xB0;
    private const int NoteOn = 0x90;
    private const int ProgramChange = 0xC0;
    private const int PitchBend = 0xE0;
    private const int VolumeController = 7;
    private const int PanController = 0x0A;
    private const int BankController = 0x72;
    private const int PitchBendCenter = 0x40;
    private const int MinimumVolume = 0x30;
    private const int LevelLimit = 16;

    /// <summary>
    /// Sets up a voice sound's MIDI channel and plays its note: loads the timbre when the synthesizer lacks it, selects the bank and the patch, centres the pitch
    /// bend, sets the volume and balance, and sends the note.
    /// </summary>
    /// <param name="sound">the sound id (a byte)</param>
    /// <param name="volume">0..16, or <see cref="DefaultVolume"/> for the descriptor's volume</param>
    /// <param name="pan">0..16, or <see cref="DefaultPan"/> for the descriptor's balance</param>
    // orig: sub_421F9 exe 0x375F9 asm (the timbre test and load, then controller 0x72 = bank, program change, pitch bend 0/0x40, controller 7, controller 10, note on)
    // C: the MIDI status is a 16-bit word, the high nibble ORed with the channel less one, so a channel of 0 gives 0xFFFF; the volume and the balance are byte
    // computations ((level << 3) - 1 wraps to 255 for level 0), the volume floored at 0x30 and the balance not; a level above 16 is taken as 16.
    public void SetUpChannel(int sound, int volume, int pan)
    {
        var descriptor = Table[(byte)sound].Descriptor;
        if (!Device.TimbreLoaded(descriptor.Bank, descriptor.Patch))
        {
            Device.LoadTimbre(descriptor.Bank, descriptor.Patch);
        }
        Device.SendChannelMessage(Status(ControlChange, descriptor), BankController, descriptor.Bank);
        Device.SendChannelMessage(Status(ProgramChange, descriptor), descriptor.Patch, 0);
        Device.SendChannelMessage(Status(PitchBend, descriptor), 0, PitchBendCenter);
        Device.SendChannelMessage(Status(ControlChange, descriptor), VolumeController, ChannelVolume(descriptor, volume));
        Device.SendChannelMessage(Status(ControlChange, descriptor), PanController, ChannelPan(descriptor, pan));
        Device.SendChannelMessage(Status(NoteOn, descriptor), descriptor.Key, descriptor.Velocity);
    }

    /// <summary>Sets a voice sound's channel volume and balance.</summary>
    /// <param name="sound">the sound id (a byte)</param>
    /// <param name="volume">0..16, or <see cref="DefaultVolume"/></param>
    /// <param name="pan">0..16, or <see cref="DefaultPan"/></param>
    // orig: sub_42393 exe 0x37793 asm
    // BUG: a balance other than the default is sent with controller 7 (the volume controller) instead of controller 10, so it overwrites the volume just set and
    // the channel's balance is never changed; the default balance is sent correctly with controller 10.
    // C: as SetUpChannel for the status word and the byte computations.
    public void SetVolumes(int sound, int volume, int pan)
    {
        var descriptor = Table[(byte)sound].Descriptor;
        Device.SendChannelMessage(Status(ControlChange, descriptor), VolumeController, ChannelVolume(descriptor, volume));
        var explicitPan = (ushort)pan != DefaultPan;
        Device.SendChannelMessage(Status(ControlChange, descriptor), explicitPan ? VolumeController : PanController, ChannelPan(descriptor, pan));
    }

    private static int Status(int kind, SoundDescriptor descriptor) => kind | (ushort)(descriptor.Channel - 1);

    // the volume argument as a controller value: the default sentinel reads the descriptor; else (level << 3) - 1 in a byte, floored at 0x30
    private static int ChannelVolume(SoundDescriptor descriptor, int volume)
    {
        if ((ushort)volume == DefaultVolume)
        {
            return descriptor.DefaultVolume;
        }
        var value = Level((ushort)volume);
        return value < MinimumVolume ? MinimumVolume : value;
    }

    private static int ChannelPan(SoundDescriptor descriptor, int pan) =>
        (ushort)pan == DefaultPan ? descriptor.DefaultPan : Level((ushort)pan);

    // (min(level, 16) << 3) - 1 as a byte
    private static byte Level(ushort level) => (byte)((byte)(Math.Min(level, (ushort)LevelLimit) << 3) - 1);
}
