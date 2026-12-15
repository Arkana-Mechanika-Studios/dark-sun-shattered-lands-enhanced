using DarkSun.Core.Audio;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>Applying the music and sound-effect options (exe 0x7F954); the original has no cases for it, so the expectations are read from the matched C.</summary>
public sealed class AudioSettingsTests
{
    private const int Slot = 7;

    private static (AudioSettings Settings, SoundEngine Engine, SoundEngineTests.RecordingDevice Device, MusicState State) Create(byte rowFlags = 4)
    {
        var device = new SoundEngineTests.RecordingDevice();
        var state = new MusicState();
        // the three-byte rows of DS:1675: only slot 7's row is given
        var table = new byte[3 * (Slot + 1)];
        table[3 * Slot] = 34;
        table[3 * Slot + 1] = rowFlags;
        state.Driver.TrackLimits = table;
        var engine = new SoundEngine(new SoundTable(), device, state.Driver) { MusicVolume = 90, MusicSlot = Slot };
        return (new AudioSettings(engine, state) { Volume = 70, SliderPosition = 20 }, engine, device, state);
    }

    // sub_45DD5: the options window's music slider opens at the volume of the music that is playing (GitHub issue #12: it asked only while a digital sample played)
    [Fact]
    public void ThePlayingVolumeIsTheActiveSequencesUnlessNoneIsPlaying()
    {
        var (_, engine, device, _) = Create();
        Assert.Equal(0xFF, engine.PlayingVolume());
        engine.ActiveSequence = 4;
        device.SequenceStatuses[4] = 1;
        Assert.Equal(90, engine.PlayingVolume());
        device.SequenceStatuses[4] = 2;
        Assert.Equal(0xFF, engine.PlayingVolume());
    }

    [Theory]
    [InlineData(1, 1, 4)]
    [InlineData(1, 0, 2)]
    [InlineData(0, 1, 3)]
    [InlineData(0, 0, 5)]
    public void ThePairOfTogglesPicksTheDeviceMode(int music, int sound, int mode)
    {
        var (settings, _, device, state) = Create();
        settings.MusicSetting = (short)music; // unchanged, so no music is restarted

        settings.Apply(music, sound);

        Assert.Equal((short)mode, state.Driver.DeviceState);
        Assert.Equal((short)music, settings.MusicSetting);
        Assert.Equal((short)sound, settings.SoundSetting);
        Assert.DoesNotContain(device.Calls, c => c.StartsWith("load music", StringComparison.Ordinal));
    }

    [Fact]
    public void ARestoredRecordWithBothTogglesOffStoresItsCellsAndDisablesTheDevice()
    {
        // sub_7D09B: the desert saves of recorded-session hold both toggles off; the original then runs with the device disabled (music slot 255)
        var (settings, _, device, state) = Create();
        settings.MusicSetting = 1;
        settings.SoundSetting = 1;

        settings.Restore(100, 63, 100, 0, 0);

        Assert.Equal((short)5, state.Driver.DeviceState);
        Assert.Equal(((short)0, (short)0), (settings.MusicSetting, settings.SoundSetting));
        Assert.Equal(((byte)100, (byte)63, (byte)100), (settings.Volume, settings.EffectsVolume, settings.SliderPosition));
        Assert.DoesNotContain(device.Calls, c => c.StartsWith("load music", StringComparison.Ordinal));
    }

    [Fact]
    public void WithoutTheSoundGateBothTogglesAreStoredOffAndNothingIsTold()
    {
        var (settings, _, device, state) = Create();
        state.Enabled = false;
        state.Driver.DeviceState = 1;
        settings.MusicSetting = 1;

        settings.Apply(1, 1);

        Assert.Equal((short)1, state.Driver.DeviceState);
        Assert.Empty(device.Calls);
        Assert.Equal((short)0, settings.MusicSetting);
        Assert.Equal((short)0, settings.SoundSetting);
        Assert.Equal((byte)20, settings.SliderPosition);
    }

    [Fact]
    public void AChangedMusicToggleRestartsTheMusicSlotAndGivesItTheVolume()
    {
        var (settings, engine, device, state) = Create();
        settings.MusicSetting = 0;

        settings.Apply(1, 1);

        // the transition loads and starts the slot and applies the engine's volume; then the settings' own volume goes to the new sequence
        Assert.Equal(["load music 7", "start sequence 61", "sequence volume 61 90 0", "sequence volume 61 70 0"], device.Calls);
        Assert.Equal((byte)70, engine.MusicVolume);
        Assert.Equal((byte)Slot, state.Driver.Transition);
        Assert.Equal((byte)20, settings.SliderPosition); // the music took the whole volume
    }

    [Fact]
    public void ASliderPositionFollowsTheVolumeWhenTheMusicHoldsLess()
    {
        var (settings, engine, _, _) = Create();
        settings.Volume = 100;
        engine.Info.Type = 3; // the FM device caps the music at 90
        settings.MusicSetting = 0;

        settings.Apply(1, 0);

        Assert.Equal((byte)90, engine.MusicVolume);
        Assert.Equal((byte)100, settings.SliderPosition);
    }

    [Fact]
    public void AnUnchangedMusicToggleLeavesTheMusicAlone()
    {
        var (settings, _, device, _) = Create();
        settings.MusicSetting = 1;

        settings.Apply(1, 0);

        Assert.Empty(device.Calls);
        Assert.Equal((byte)20, settings.SliderPosition);
    }

    [Fact]
    public void TheToggleIsComparedAsAWholeWord()
    {
        var (settings, _, device, _) = Create();
        settings.MusicSetting = 1;

        settings.Apply(2, 0);

        Assert.Contains("load music 7", device.Calls);
        Assert.Equal((short)2, settings.MusicSetting);
    }

    [Fact]
    public void TheRefusingDescriptorOnlyStoresTheToggles()
    {
        var (settings, _, device, state) = Create();
        state.Driver.DeviceDescriptor = MusicDriver.RefusingDevice;
        state.Driver.DeviceState = 1;
        settings.MusicSetting = 0;

        settings.Apply(1, 1);

        // the mode setter answers 5 and changes nothing; the transition is refused; the volume setter answers the old volume, 90, which is not below 70
        Assert.Equal((short)1, state.Driver.DeviceState);
        Assert.Empty(device.Calls);
        Assert.Equal((byte)20, settings.SliderPosition);
        Assert.Equal((short)1, settings.MusicSetting);
        Assert.Equal((short)1, settings.SoundSetting);
    }
}
