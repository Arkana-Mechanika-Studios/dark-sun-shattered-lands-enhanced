using DarkSun.Core.World;

namespace DarkSun.Core.Audio;

public sealed partial class SoundEngine
{
    private const int SequenceFree = 0;
    private const int SequenceDone = 2;

    /// <summary>
    /// The sequence pump: retires the music sequences. Refused for descriptor id 0x71 and device states 3 and 5; when the device has a service callback it runs that
    /// and nothing else. Otherwise a finished active sequence is forgotten, and an active sequence that is still going is stopped (and the transition and the queue
    /// mirror are cleared); the pending sequence, finished or not, has its handle released and its buffer freed (a still-going one is first set to the music volume
    /// and stopped).
    /// </summary>
    // orig: sub_45ADE exe 0x3AEDE asm
    // orig: the unfinished-sequence paths stop: the stubs are sub_4474A (AIL id 0xAB) and the volume call sub_44768 (0xB1), and the pending path sets the volume of the
    // sequence it then stops. The native sound witness of music 12 (sweeps/music/music12-o3: the AIL calls with their callers) has the pump's status of the active
    // sequence answering 1 and AIL_stop_sequence called from sub_45ADE + 0x8D right after it, and that sequence's status answering 0 afterwards
    // C: the status is finished when it is 0 (free) or 2 (done); the test "the pending sequence is not -1" before its volume call is always true there.
    public void Pump()
    {
        if (Music.DeviceDescriptor == MusicDriver.RefusingDevice || Music.DeviceState is SoundMode.MusicStopped or SoundMode.Disabled)
        {
            return;
        }
        if ((Info.Flags & 2) != 0 && ServiceCallback is not null)
        {
            ServiceCallback();
            return;
        }
        if (ActiveSequence != NoSequence)
        {
            var status = Device.SequenceStatus(ActiveSequence);
            if (status is SequenceFree or SequenceDone)
            {
                ActiveSequence = NoSequence;
                if (PendingSequence == NoSequence)
                {
                    return;
                }
            }
            if (ActiveSequence != NoSequence)
            {
                Device.StopSequence(ActiveHandle);
                ActiveSequence = NoSequence;
                Music.Transition = MusicDriver.NoTransition;
                Music.QueueMirror = 0;
            }
        }
        if (PendingSequence == NoSequence)
        {
            return;
        }
        var pendingStatus = Device.SequenceStatus(PendingSequence);
        if (pendingStatus is SequenceFree or SequenceDone)
        {
            PendingSequence = NoSequence;
        }
        else
        {
            Device.SetSequenceVolume(PendingHandle, MusicVolume, 0);
            Device.StopSequence(PendingHandle);
            PendingSequence = NoSequence;
        }
        Device.ReleaseSequence(PendingHandle);
        FreeSequenceBuffer();
    }

    // heap_free_forward on the owned sequence buffer
    // DIVERGENCE: the original stores the freed pointer's return value back; the managed buffer is simply dropped.
    private void FreeSequenceBuffer()
    {
        if (SequenceBuffer is not null && SequenceBufferOwned)
        {
            SequenceBuffer = null;
            SequenceBufferOwned = false;
        }
    }
}
