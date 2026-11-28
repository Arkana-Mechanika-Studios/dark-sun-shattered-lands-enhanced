using DarkSun.Core.Audio;

namespace DarkSun.Presentation.Gui.Interface;

/// <summary>A sound device that plays nothing: the sound engine of a host with no audio, so the interface's music and sound keys have an engine to work on.</summary>
// orig: the AIL driver calls of ISoundDevice; a host or test without an audio output uses this device (the music and sound effects are not played), the engine's state still changes as the keys ask
// DIVERGENCE: nothing sounds; every query answers "nothing there" (no timbre, a free sequence, no sound loaded)
public sealed class SilentSoundDevice : ISoundDevice
{
    /// <inheritdoc />
    public bool TimbreLoaded(int bank, int patch) => false;

    /// <inheritdoc />
    public void LoadTimbre(int bank, int patch)
    {
    }

    /// <inheritdoc />
    public void SendChannelMessage(int status, int data1, int data2)
    {
    }

    /// <inheritdoc />
    public int LockChannel() => 0;

    /// <inheritdoc />
    public void ReleaseChannel(int channel)
    {
    }

    /// <inheritdoc />
    public int SequenceStatus(int sequence) => 0;

    /// <inheritdoc />
    public void StartSequence(int sequence)
    {
    }

    /// <inheritdoc />
    public void StopSequence(int sequence)
    {
    }

    /// <inheritdoc />
    public void ReleaseSequence(int sequence)
    {
    }

    /// <inheritdoc />
    public void SetSequenceVolume(int sequence, int volume, int milliseconds)
    {
    }

    /// <inheritdoc />
    public int PrepareSequence(int index) => -1;

    /// <inheritdoc />
    public int LoadMusic(int sound) => -1;

    /// <inheritdoc />
    public int LoadDefaultMusic() => -1;

    /// <inheritdoc />
    public void ResetCounter()
    {
    }

    /// <inheritdoc />
    public int Counter => 0;

    /// <inheritdoc />
    public int DigitalStatus() => 0;

    /// <inheritdoc />
    public void StopDigital()
    {
    }

    /// <inheritdoc />
    public void StartDigital()
    {
    }

    /// <inheritdoc />
    public void SetDigitalVolume(int volume)
    {
    }

    /// <inheritdoc />
    public void SetDigitalPan(int pan)
    {
    }

    /// <inheritdoc />
    public void FormatSample(int block)
    {
    }

    /// <inheritdoc />
    public void RegisterSample(int block)
    {
    }

    /// <inheritdoc />
    public bool LoadSound(int sound) => false;
}
