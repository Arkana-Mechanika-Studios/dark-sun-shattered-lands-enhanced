using DarkSun.Core.Audio;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>
/// The music volume, the sound mode setter, the music start and the music transition start. Expected calls are those the matched C and the typed assembly make in order
/// (the original has no cases for them).
/// </summary>
public sealed class SoundEngineModeTests
{
    private const int Slot = 7;
    private const int Loaded = 61;

    private static (SoundEngine Engine, SoundEngineTests.RecordingDevice Device, MusicDriver Music) Create(byte rowFlags = 0)
    {
        var device = new SoundEngineTests.RecordingDevice();
        var music = new MusicDriver();
        // the three-byte rows of DS:1675: the limit, the flags, a spare byte; only slot 7's row is given
        var table = new byte[3 * (Slot + 1)];
        table[3 * Slot] = 34;
        table[3 * Slot + 1] = rowFlags;
        music.TrackLimits = table;
        var engine = new SoundEngine(new SoundTable(), device, music) { MusicVolume = 90 };
        return (engine, device, music);
    }

    // ---- the music volume (exe 0x3B11A)

    [Theory]
    [InlineData(50, 0, 50)]
    [InlineData(100, 0, 100)]
    [InlineData(150, 0, 100)]
    [InlineData(-5, 0, 0)]
    [InlineData(95, 3, 90)]
    [InlineData(90, 3, 90)]
    [InlineData(40, 3, 40)]
    [InlineData(95, 2, 95)]
    public void TheVolumeIsClampedStoredAndAppliedToTheActiveSequence(int asked, int deviceType, int stored)
    {
        var (engine, device, _) = Create();
        engine.ActiveSequence = 40;
        engine.Info.Type = (short)deviceType;

        Assert.Equal(stored, engine.SetMusicVolume(asked));

        Assert.Equal((byte)stored, engine.MusicVolume);
        Assert.Equal([$"sequence volume 40 {stored} 0"], device.Calls);
    }

    [Fact]
    public void TheVolumeIsAWordSoAHighBitCountsAsNegative()
    {
        var (engine, _, _) = Create();

        Assert.Equal(0, engine.SetMusicVolume(0x8000));
        Assert.Equal(100, engine.SetMusicVolume(0x7FFF));
    }

    [Fact]
    public void TheDeviceIsToldEvenWhenNoSequenceIsPlaying()
    {
        var (engine, device, _) = Create();

        engine.SetMusicVolume(30);

        Assert.Equal(["sequence volume -1 30 0"], device.Calls);
    }

    [Fact]
    public void TheRefusingDescriptorKeepsTheOldVolumeAndAnswersIt()
    {
        var (engine, device, music) = Create();
        music.DeviceDescriptor = MusicDriver.RefusingDevice;

        Assert.Equal(90, engine.SetMusicVolume(10));

        Assert.Equal((byte)90, engine.MusicVolume);
        Assert.Empty(device.Calls);
    }

    // ---- the sound mode (exe 0x3681B)

    [Fact]
    public void TheRefusingDescriptorAnswersFiveAndChangesNothing()
    {
        var (engine, device, music) = Create();
        music.DeviceDescriptor = MusicDriver.RefusingDevice;
        music.DeviceState = 1;

        Assert.Equal(5, engine.SetSoundMode(4));

        Assert.Equal((short)1, music.DeviceState);
        Assert.Empty(device.Calls);
    }

    [Fact]
    public void ModeFiveRetiresAPlayingSequenceThenStopsEveryEffect()
    {
        var (engine, device, music) = Create();
        engine.Info.Type = 1;
        engine.ActiveSequence = 40;
        engine.ActiveHandle = 40;
        engine.ActiveEffects = 1;
        engine.Effects[2].Channel = 5;
        device.SequenceStatuses[40] = 1;
        music.Transition = 3;

        Assert.Equal(5, engine.SetSoundMode(5));

        Assert.Equal(["status 40", "status 40", "stop sequence 40", "release channel 5"], device.Calls);
        Assert.Equal(SoundEngine.NoSequence, engine.ActiveSequence);
        Assert.Equal(MusicDriver.NoTransition, music.Transition);
        Assert.Equal((short)5, music.DeviceState);
        Assert.Equal(EffectSlot.NoChannel, engine.Effects[2].Channel);
        Assert.Equal((short)0, engine.ActiveEffects);
    }

    [Fact]
    public void ModeThreeRetiresAPlayingSequenceAndSetsTheSequenceFlag()
    {
        var (engine, device, music) = Create();
        engine.Info.Type = 1;
        engine.ActiveSequence = 40;
        engine.ActiveHandle = 40;
        device.SequenceStatuses[40] = 1;
        engine.Effects[1].Channel = 5;

        Assert.Equal(3, engine.SetSoundMode(3));

        Assert.Equal(["status 40", "status 40", "stop sequence 40"], device.Calls);          // the effects are left alone
        Assert.Equal((byte)1, engine.SequenceFlag);
        Assert.Equal((short)3, music.DeviceState);
        Assert.Equal((short)5, engine.Effects[1].Channel);
    }

    [Fact]
    public void ASequenceThatIsNotPlayingIsLeftAlone()
    {
        var (engine, device, _) = Create();
        engine.ActiveSequence = 40;
        device.SequenceStatuses[40] = 2;

        engine.SetSoundMode(3);

        Assert.Equal(["status 40"], device.Calls);
    }

    [Fact]
    public void ModeTwoStopsEveryEffectAndModeFourClearsTheSequenceFlag()
    {
        var (engine, device, music) = Create();
        engine.Info.Type = 1;
        engine.ActiveEffects = 1;
        engine.Effects[0].Channel = 4;

        Assert.Equal(2, engine.SetSoundMode(2));

        Assert.Equal(["release channel 4"], device.Calls);
        Assert.Equal((short)2, music.DeviceState);

        engine.SequenceFlag = 1;
        Assert.Equal(4, engine.SetSoundMode(4));
        Assert.Equal((byte)0, engine.SequenceFlag);
        Assert.Equal((short)4, music.DeviceState);
    }

    [Fact]
    public void AnyOtherModeIsJustStored()
    {
        var (engine, device, music) = Create();

        Assert.Equal(1, engine.SetSoundMode(1));

        Assert.Empty(device.Calls);
        Assert.Equal((short)1, music.DeviceState);
    }

    // ---- the music start (exe 0x3B802)

    [Fact]
    public void ATrackWithTheStartBitIsLoadedStartedAndQueuedAsTrackOne()
    {
        var (engine, device, music) = Create(rowFlags: 4);
        engine.SequenceBuffer = new byte[4];
        engine.SequenceBufferOwned = true;

        Assert.True(engine.StartMusic(Slot));

        // the volume goes to the previous active slot (here none): it is set before the new slot is recorded
        Assert.Equal(["load music 7", "start sequence 61", "sequence volume -1 90 0"], device.Calls);
        Assert.Equal((short)Loaded, engine.ActiveSequence);
        Assert.Equal((short)Loaded, engine.ActiveHandle);
        Assert.Equal((byte)1, music.QueueMirror);
        Assert.False(engine.SequenceBufferOwned);
    }

    [Fact]
    public void TheVolumeOfTheMusicStartReachesTheSequenceThatWasActive()
    {
        var (engine, device, _) = Create(rowFlags: 4);
        engine.ActiveSequence = 40;

        engine.StartMusic(Slot);

        Assert.Equal(["load music 7", "start sequence 61", "sequence volume 40 90 0"], device.Calls);
        Assert.Equal((short)Loaded, engine.ActiveSequence);
    }

    [Fact]
    public void AMusicThatCannotBeLoadedStartsNothing()
    {
        var (engine, device, music) = Create(rowFlags: 4);
        device.Music = -1;

        Assert.False(engine.StartMusic(Slot));

        Assert.Equal(["load music 7"], device.Calls);
        Assert.Equal(SoundEngine.NoSequence, engine.ActiveSequence);
        Assert.Equal((byte)0, music.QueueMirror);
    }

    [Theory]
    [InlineData(0, 0, 0)]          // a row without the start bit
    [InlineData(0, 3, 4)]          // device state 3
    [InlineData(0, 5, 4)]          // device state 5
    [InlineData(MusicDriver.RefusingDevice, 0, 4)]
    public void TheDefaultSequenceStartsWhenTheTrackCannotBeUsed(int descriptor, int state, int rowFlags)
    {
        var (engine, device, music) = Create(rowFlags: (byte)rowFlags);
        music.DeviceDescriptor = (short)descriptor;
        music.DeviceState = (short)state;

        Assert.True(engine.StartMusic(Slot));

        Assert.Equal(["load default music", "start sequence 77"], device.Calls);
        Assert.Equal((short)77, engine.ActiveSequence);
        Assert.Equal((short)77, engine.ActiveHandle);
        Assert.Equal((byte)0, music.QueueMirror);
    }

    [Fact]
    public void ARowBeyondTheTableHasNoFlagsSoTheDefaultSequenceStarts()
    {
        var (engine, device, _) = Create(rowFlags: 4);

        Assert.True(engine.StartMusic(200));

        Assert.Equal(["load default music", "start sequence 77"], device.Calls);
    }

    // ---- the music transition start (exe 0x3AD2E)

    [Theory]
    [InlineData(MusicDriver.RefusingDevice, 0)]
    [InlineData(0, 3)]
    [InlineData(0, 5)]
    public void TheTransitionIsRefusedForTheRefusingDescriptorAndDeviceStatesThreeAndFive(int descriptor, int state)
    {
        var (engine, device, music) = Create(rowFlags: 4);
        music.DeviceDescriptor = (short)descriptor;
        music.DeviceState = (short)state;
        engine.Info.Flags = 2;
        var called = false;
        engine.MusicCallback = _ => called = true;

        engine.BeginMusicTransition(Slot);

        Assert.False(called);
        Assert.Empty(device.Calls);
        Assert.Equal(MusicDriver.NoTransition, music.Transition);
    }

    [Fact]
    public void AServiceCallbackTakesTheSlotBeforeTheTableIsRead()
    {
        var (engine, device, music) = Create(rowFlags: 0);
        engine.Info.Flags = 2;
        int? received = null;
        engine.MusicCallback = slot => received = slot;
        engine.SequenceFlag = 1;

        engine.BeginMusicTransition(Slot);

        Assert.Equal(Slot, received);
        Assert.Empty(device.Calls);
        Assert.Equal((byte)1, engine.SequenceFlag);
        Assert.Equal(MusicDriver.NoTransition, music.Transition);
    }

    [Fact]
    public void ARowWithoutTheStartBitDoesNothing()
    {
        var (engine, device, music) = Create(rowFlags: 3);
        engine.SequenceFlag = 1;
        var called = false;
        engine.MusicCallback = _ => called = true;                   // the device flag is clear, so the callback is not the service callback

        engine.BeginMusicTransition(Slot);

        Assert.False(called);
        Assert.Empty(device.Calls);
        Assert.Equal((byte)1, engine.SequenceFlag);
        Assert.Equal(MusicDriver.NoTransition, music.Transition);
    }

    [Fact]
    public void ARowWithTheStartBitLoadsStartsAndRecordsTheTransition()
    {
        var (engine, device, music) = Create(rowFlags: 4);
        engine.SequenceFlag = 1;

        engine.BeginMusicTransition(Slot);

        Assert.Equal(["load music 7", "start sequence 61", "sequence volume 61 90 0"], device.Calls);
        Assert.Equal((byte)0, engine.SequenceFlag);
        Assert.Equal((short)Loaded, engine.ActiveSequence);
        Assert.Equal((byte)Slot, music.Transition);
        Assert.Equal((byte)1, music.QueueMirror);
        Assert.Equal((byte)0, music.QueuedTrack);                    // the driver is not started
    }

    [Fact]
    public void AStartedDriverQueuesTrackOneFirst()
    {
        var (engine, _, music) = Create(rowFlags: 4);
        engine.DriverStarted = true;
        music.Transition = Slot;                                     // the queue refuses while no transition is active

        engine.BeginMusicTransition(Slot);

        Assert.Equal((byte)1, music.QueuedTrack);
        Assert.Equal((byte)Slot, music.Transition);
    }

    [Fact]
    public void ARowHandledByTheCallbackHandsTheSlotOverWithoutLoading()
    {
        var (engine, device, music) = Create(rowFlags: 4 | 2);
        engine.SequenceFlag = 1;
        engine.DriverStarted = true;
        music.Transition = Slot;
        int? received = null;
        engine.MusicCallback = slot => received = slot;

        engine.BeginMusicTransition(Slot);

        Assert.Equal(Slot, received);
        Assert.Empty(device.Calls);
        Assert.Equal((byte)0, engine.SequenceFlag);                   // the resets before the hand-over still happen
        Assert.Equal((byte)1, music.QueuedTrack);
    }

    [Fact]
    public void ARowHandledByTheCallbackDoesNothingMoreWithoutOne()
    {
        var (engine, device, music) = Create(rowFlags: 4 | 2);

        engine.BeginMusicTransition(Slot);

        Assert.Empty(device.Calls);
        Assert.Equal(MusicDriver.NoTransition, music.Transition);
    }

    [Fact]
    public void AMusicThatCannotBeLoadedLeavesTheTransitionAlone()
    {
        var (engine, device, music) = Create(rowFlags: 4);
        device.Music = -1;

        engine.BeginMusicTransition(Slot);

        Assert.Equal(["load music 7"], device.Calls);
        Assert.Equal(MusicDriver.NoTransition, music.Transition);
        Assert.Equal((byte)0, music.QueueMirror);
    }
}
