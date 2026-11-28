using DarkSun.Core.World;

namespace DarkSun.Core.Audio;

public sealed partial class SoundEngine
{
    private const int NoDevice = 0;
    // orig: the device type is the word +0x32 of the descriptor DS:3D04, which points at the loaded SOUND.CFG (oracle/contracts/mt32/: the far pointer read in a native
    // run); the music loader sub_43644 reads the LSEQ chunks, the MT-32's sequences, for type 3 (GSEQ for 4, FSEQ for 1 and 2, PSEQ for 0)
    /// <summary>The device type of the MT-32: the music loader reads the LSEQ sequences for it.</summary>
    public const int RolandDeviceType = 3;
    private const ushort DigitalCapable = 1;

    /// <summary>
    /// The sound trigger: starts the sound the table entry names according to its kind. Only the digital sample path can run: it is used when the device plays
    /// digital sounds, keeps a playing sample of higher priority, stops the current one, loads the data when the sound changed, and plays it by the sequence
    /// mode, recording its priority and the sound as loaded. The voice and sequence paths are tested against a device state that cannot hold.
    /// </summary>
    /// <param name="sound">the sound id (a byte)</param>
    /// <param name="volume">0..16, or <see cref="DefaultVolume"/> for the descriptor's volume</param>
    /// <param name="pan">0..16, or <see cref="DefaultPan"/> for the descriptor's balance</param>
    // orig: sub_41C93 exe 0x37093 asm (its blocks are scattered over the function's extent; the near calls reach sub_421F9, sub_42393, sub_424DF and sub_42462)
    // BUG: the voice, sequence-voice and sequence paths all begin with "the slot is idle, the device type is 0 and the device type is 3", which no device type
    // satisfies (the word at +0x32 of the descriptor is compared with 0 and then with 3), so they never run: a voice sound does nothing at all, and neither does a
    // sequence. The paths are kept as written, behind FmPathOpen.
    // DORMANT: see above; they would run if that test were "type 0 or 3". They are the only callers of SetUpChannel, SetVolumes, LongestRemaining and StopSlot here.
    // C: the sound is a byte; the volume and the balance are words, and a digital sample that is already playing is compared with the priority as unsigned bytes.
    // The status of the digital player is asked three times, as the original's repeated tests do.
    public void Start(int sound, int volume, int pan)
    {
        var slot = Table[(byte)sound];
        var descriptor = slot.Descriptor;
        switch (slot.Kind)
        {
            case SoundKind.Voice:
                if (slot.State == 0 && FmPathOpen())
                {
                    StartVoice(sound, volume, pan, descriptor, slot);
                }
                return;
            case SoundKind.Sample:
                if ((Info.Flags & DigitalCapable) != 0)
                {
                    StartSample(sound, volume, pan, descriptor);
                }
                return;
            case SoundKind.SequenceVoice:
                if (slot.State == 0 && FmPathOpen())
                {
                    StartSequenceVoice(sound, volume, pan, descriptor);
                }
                return;
            case SoundKind.Sequence:
                if (slot.State == 0 && FmPathOpen() && descriptor.HasSequence != 0 && PrepareSequence(descriptor))
                {
                    Device.StartSequence(PendingHandle);
                }
                return;
            default:
                return;
        }
    }

    // BUG: both comparisons read the same word, so the conjunction is false for every device type (the original's source evidently meant "type 0 or type 3").
    private bool FmPathOpen() => Info.Type == NoDevice && Info.Type == RolandDeviceType;

    private void StartVoice(int sound, int volume, int pan, SoundDescriptor descriptor, SoundSlot slot)
    {
        MakeRoom();
        descriptor.Channel = (byte)Device.LockChannel();
        SetUpChannel(sound, volume, pan);
        ActiveSounds++;
        slot.State = 1;
    }

    private void StartSequenceVoice(int sound, int volume, int pan, SoundDescriptor descriptor)
    {
        if (descriptor.HasSequence == 0 || !PrepareSequence(descriptor))
        {
            return;
        }
        MakeRoom();
        descriptor.Channel = (byte)Device.LockChannel();
        SetVolumes(sound, volume, pan);
        Device.StartSequence(PendingHandle);
    }

    // frees the channel of the longest-running sound when the device is at its limit
    private void MakeRoom()
    {
        if (Info.VoiceLimit <= ActiveSounds)
        {
            StopSlot(LongestRemaining());
        }
    }

    // prepares the entry's sequence unless the one already prepared is still playing; false when it is
    private bool PrepareSequence(SoundDescriptor descriptor)
    {
        if (PendingHandle != NoSequence && Device.SequenceStatus(PendingHandle) == SequencePlaying)
        {
            return false;
        }
        PendingHandle = (short)Device.PrepareSequence(descriptor.SequenceIndex);
        return true;
    }

    private void StartSample(int sound, int volume, int pan, SoundDescriptor descriptor)
    {
        CurrentSound = (byte)sound;
        if (Device.DigitalStatus() == DigitalPlaying)
        {
            if (descriptor.Priority < CurrentPriority)
            {
                return;
            }
        }
        else if (Device.DigitalStatus() == DigitalPlaying && descriptor.Priority < CurrentPriority)
        {
            return;
        }
        if (Device.DigitalStatus() == DigitalPlaying)
        {
            Device.StopDigital();
        }
        if (CurrentSound != LoadedSound && !Device.LoadSound((byte)sound))
        {
            // orig: sub_41C93 exe 0x37093: a load that returns 0xFFFF calls sub_4541F(0xB, 0x4006A) and jumps to the function's end; sub_4541F (asm seg_3541) prints and exits only when its
            // second argument is 0x69, and here it is 0x6A, so the report is silent and the sound is simply not played (the loaded-sound record and priority stay)
            return;
        }
        if (CurrentSound != LoadedSound && descriptor.Block == WholeSample)
        {
            Device.RegisterSample(descriptor.Block);
        }
        switch (Info.SequenceMode)
        {
            case 1 when Device.SequenceStatus(ActiveSequence) == SequencePlaying && SequenceFlag == 0:
                break;
            case 0 or 1:
                PlayDigital(sound, volume, pan);
                break;
            default:
                return;
        }
        CurrentPriority = descriptor.Priority;
        LoadedSound = CurrentSound;
    }
}
