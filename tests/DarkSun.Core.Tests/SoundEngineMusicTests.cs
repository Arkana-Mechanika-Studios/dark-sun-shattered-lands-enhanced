using DarkSun.Core.Audio;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>
/// The sound requests above the slot rules: the music change, the effect slot release, the play-sound request with its substitutes, and the second queueing routine of the
/// music driver. Expected calls are those the matched C and the typed assembly make in order (the original has no cases for them).
/// </summary>
public sealed class SoundEngineMusicTests
{
    private const int Sound = 7;
    private const int Loaded = 61;
    private const int Playing = 40;

    private static (SoundEngine Engine, SoundEngineTests.RecordingDevice Device, MusicDriver Music) Create()
    {
        var device = new SoundEngineTests.RecordingDevice();
        var music = new MusicDriver();
        var engine = new SoundEngine(new SoundTable(), device, music) { MusicVolume = 90 };
        return (engine, device, music);
    }

    // ---- the music change (exe 0x3B375)

    [Fact]
    public void WithNoSequenceTheMusicIsLoadedStartedSilentAndFadedIn()
    {
        var (engine, device, music) = Create();
        device.SequenceStatuses[Loaded] = 1;

        engine.PlayMusic(5000, Sound);

        Assert.Equal(
        [
            "load music 7", "sequence volume 61 0 0", "start sequence 61",
            "status 61", "sequence volume 61 0 0", "sequence volume 61 90 5000",
        ], device.Calls);
        Assert.Equal((short)Loaded, engine.ActiveSequence);
        Assert.Equal((short)Loaded, engine.ActiveHandle);
        Assert.Equal((byte)Sound, music.Transition);
    }

    [Fact]
    public void ASequenceThatIsPlayingIsFadedOutRetiredAndReplaced()
    {
        var (engine, device, music) = Create();
        engine.ActiveSequence = Playing;
        engine.ActiveHandle = Playing;
        device.SequenceStatuses[Playing] = 1;
        device.SequenceStatuses[Loaded] = 1;
        device.CounterStep = 2500;
        music.Transition = 3;

        engine.PlayMusic(5000, Sound);

        Assert.Equal(
        [
            "status 40",                                  // playing: not free, not done
            "reset counter", "status 40", "sequence volume 40 0 5000",   // the fade to silence
            "counter 2500", "counter 5000",               // the wait: until the counter reaches the time
            "status 40", "stop sequence 40",              // the pump retires the sequence
            "load music 7", "start sequence 61",          // no silent start: the old music faded out first
            "status 61", "sequence volume 61 0 0", "sequence volume 61 90 5000",
        ], device.Calls);
        Assert.Equal((short)Loaded, engine.ActiveSequence);
        Assert.Equal((byte)Sound, music.Transition);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void ASequenceThatIsFreeOrDoneIsNotFaded(int status)
    {
        var (engine, device, music) = Create();
        engine.ActiveSequence = Playing;
        device.SequenceStatuses[Playing] = status;
        device.SequenceStatuses[Loaded] = 1;

        engine.PlayMusic(2500, Sound);

        Assert.Equal(
        [
            "status 40", "load music 7", "sequence volume 61 0 0", "start sequence 61",
            "status 61", "sequence volume 61 0 0", "sequence volume 61 90 2500",
        ], device.Calls);
        Assert.Equal((byte)Sound, music.Transition);
    }

    [Fact]
    public void MusicThatCannotBeLoadedLeavesTheTransitionAlone()
    {
        var (engine, device, music) = Create();
        device.Music = -1;
        music.Transition = 3;

        engine.PlayMusic(5000, Sound);

        Assert.Equal(["load music 7"], device.Calls);
        Assert.Equal((byte)3, music.Transition);
        Assert.Equal(SoundEngine.NoSequence, engine.ActiveSequence);

        // after a fade-out: the pump has already retired the old sequence (and cleared the transition) when the load fails
        device.Calls.Clear();
        engine.ActiveSequence = Playing;
        engine.ActiveHandle = Playing;
        device.SequenceStatuses[Playing] = 1;
        engine.PlayMusic(1000, Sound);
        Assert.Equal("load music 7", device.Calls[^1]);
        Assert.Equal(MusicDriver.NoTransition, music.Transition);
        Assert.Equal(SoundEngine.NoSequence, engine.ActiveSequence);
    }

    // orig: sub_43644 exe 0x38A44: a sequence chunk the archive does not hold is reported by sub_4541F(0x17, 0x6A, 0xB), which returns, and the loader ends with no new handle and the
    // failure word 3931:0290 still 0; sub_45F75 then starts the handle DS:3D2B already held and sets the transition slot (native: sweeps/music/music24-m2, slot 24 after the call)
    [Fact]
    public void MusicWhoseSequenceIsMissingStartsTheHandleAlreadyHeldAndSetsTheTransition()
    {
        var (engine, device, music) = Create();
        device.Music = ISoundDevice.MissingMusic;
        engine.ActiveHandle = Playing;
        music.Transition = 3;

        engine.PlayMusic(5000, 24);

        Assert.Equal(["load music 24", "sequence volume 40 0 0", "start sequence 40", "status 40"], device.Calls.Take(4));
        Assert.Equal((short)Playing, engine.ActiveHandle);
        Assert.Equal((short)Playing, engine.ActiveSequence);
        Assert.Equal((byte)24, music.Transition);
    }

    [Fact]
    public void TheWaitComparesTheCounterWithTheTimeAs16BitWords()
    {
        var (engine, device, _) = Create();
        engine.ActiveSequence = Playing;
        device.SequenceStatuses[Playing] = 1;
        device.CounterStep = 1000;

        engine.PlayMusic(2500, Sound);

        Assert.Equal(["counter 1000", "counter 2000", "counter 3000"], device.Calls.Where(c => c.StartsWith("counter", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(MusicDriver.RefusingDevice, 0)]
    [InlineData(0, 3)]
    [InlineData(0, 5)]
    public void TheMusicChangeIsRefusedByTheDescriptorAndTheDeviceState(int descriptor, int state)
    {
        var (engine, device, music) = Create();
        music.DeviceDescriptor = (short)descriptor;
        music.DeviceState = (short)state;

        engine.PlayMusic(5000, Sound);

        Assert.Empty(device.Calls);
        Assert.Equal(MusicDriver.NoTransition, music.Transition);
    }

    // ---- the effect slots (exe 0x36EDC)

    private static (SoundEngine Engine, SoundEngineTests.RecordingDevice Device) WithEffects()
    {
        var (engine, device, _) = Create();
        engine.Info.Type = 1;
        engine.Effects[2].Channel = 5;
        engine.Effects[2].Link = 4;
        engine.Effects[4].Channel = 6;
        engine.Effects[7].Channel = 9;
        engine.ActiveEffects = 3;
        return (engine, device);
    }

    [Fact]
    public void StoppingASlotReleasesItAndItsLinkedSlot()
    {
        var (engine, device) = WithEffects();

        engine.StopEffects(2);

        Assert.Equal(["release channel 5", "release channel 6"], device.Calls);
        Assert.Equal(
            [EffectSlot.NoChannel, EffectSlot.NoChannel, (short)9],
            [engine.Effects[2].Channel, engine.Effects[4].Channel, engine.Effects[7].Channel]);
        Assert.Equal((short)1, engine.ActiveEffects);
    }

    [Fact]
    public void ALinkWithoutAChannelIsLeftAlone()
    {
        var (engine, device) = WithEffects();
        engine.Effects[4].Channel = EffectSlot.NoChannel;

        engine.StopEffects(2);

        Assert.Equal(["release channel 5"], device.Calls);
        Assert.Equal((short)2, engine.ActiveEffects);
    }

    [Fact]
    public void AnIdleSlotDoesNothing()
    {
        var (engine, device) = WithEffects();

        engine.StopEffects(3);

        Assert.Empty(device.Calls);
        Assert.Equal((short)3, engine.ActiveEffects);
    }

    [Fact]
    public void StoppingOneSlotNeverTakesTheCountBelowZeroButStoppingAllDoes()
    {
        var (engine, device) = WithEffects();
        engine.ActiveEffects = 0;

        engine.StopEffects(7);
        Assert.Equal((short)0, engine.ActiveEffects);

        engine.Effects[7].Channel = 9;
        engine.StopEffects(SoundEngine.AllEffects);

        Assert.Equal(["release channel 9", "release channel 5", "release channel 6", "release channel 9"], device.Calls);
        Assert.Equal((short)-3, engine.ActiveEffects);
        Assert.All(Enumerable.Range(0, EffectSlotTable.Capacity), i => Assert.Equal(EffectSlot.NoChannel, engine.Effects[i].Channel));
    }

    [Theory]
    [InlineData(MusicDriver.RefusingDevice, 0, 1)]
    [InlineData(0, 2, 1)]
    [InlineData(0, 5, 1)]
    [InlineData(0, 0, 0)]
    [InlineData(0, 0, 3)]
    public void EffectsAreNotStoppedByTheDescriptorTheDeviceStateOrTheDeviceType(int descriptor, int state, int type)
    {
        var (engine, device) = WithEffects();
        engine.Music.DeviceDescriptor = (short)descriptor;
        engine.Music.DeviceState = (short)state;
        engine.Info.Type = (short)type;

        engine.StopEffects(SoundEngine.AllEffects);
        engine.StopEffects(2);

        Assert.Empty(device.Calls);
        Assert.Equal((short)3, engine.ActiveEffects);
    }

    // ---- the play-sound request (exe 0x37011)

    private static (SoundEngine Engine, SoundEngineTests.RecordingDevice Device) WithSamples()
    {
        var (engine, device, _) = Create();
        engine.Info.Flags = 1;
        foreach (var id in new[] { 6, 8 })
        {
            engine.Table[id].Kind = SoundKind.Sample;
            engine.Table[id].Descriptor.Block = 0xFFFF;
            engine.Table[id].Descriptor.Priority = 1;
        }
        return (engine, device);
    }

    [Fact]
    public void ASoundIsStartedAsRequested()
    {
        var (engine, device) = WithSamples();
        engine.Substitutes = [0, 0, 0, 0, 0, 0, 8];

        engine.Play(6, 8, 8);

        Assert.Contains("load sound 6", device.Calls);
        Assert.Equal((byte)6, engine.LoadedSound);
    }

    [Fact]
    public void InTheSubstituteSceneASoundWithASubstitutePlaysAsIt()
    {
        var (engine, device) = WithSamples();
        engine.Music.DeviceDescriptor = SoundEngine.SubstituteDevice;
        engine.Substitutes = [0, 0, 0, 0, 0, 0, 8];

        engine.Play(6, 8, 8);

        Assert.Contains("load sound 8", device.Calls);
        Assert.DoesNotContain("load sound 6", device.Calls);
        Assert.Equal((byte)8, engine.LoadedSound);
    }

    [Fact]
    public void InTheSubstituteSceneASoundWithoutOneStillPlays()
    {
        var (engine, device) = WithSamples();
        engine.Music.DeviceDescriptor = SoundEngine.SubstituteDevice;
        engine.Substitutes = [0, 0, 0, 0, 0, 0, 0];

        engine.Play(6, 8, 8);
        Assert.Contains("load sound 6", device.Calls);

        // and one beyond the table
        device.Calls.Clear();
        engine.LoadedSound = 0;
        engine.Play(8, 8, 8);
        Assert.Contains("load sound 8", device.Calls);
    }

    [Fact]
    public void SubstitutesAreOnlyUsedInTheSubstituteScene()
    {
        var (engine, device) = WithSamples();
        engine.Music.DeviceDescriptor = 0x67;
        engine.Substitutes = [0, 0, 0, 0, 0, 0, 8];

        engine.Play(6, 8, 8);

        Assert.Contains("load sound 6", device.Calls);
    }

    [Theory]
    [InlineData(MusicDriver.RefusingDevice, 0)]
    [InlineData(0, 2)]
    [InlineData(0, 5)]
    public void APlayRequestIsIgnoredByTheDescriptorAndTheDeviceState(int descriptor, int state)
    {
        var (engine, device) = WithSamples();
        engine.Music.DeviceDescriptor = (short)descriptor;
        engine.Music.DeviceState = (short)state;

        engine.Play(6, 8, 8);

        Assert.Empty(device.Calls);
    }

    [Fact]
    public void TheSoundIsABytePlayedAndLookedUpAsOne()
    {
        var (engine, device) = WithSamples();
        engine.Music.DeviceDescriptor = SoundEngine.SubstituteDevice;
        engine.Substitutes = [0, 0, 0, 0, 0, 0, 8];

        engine.Play(0x106, 8, 8);

        Assert.Contains("load sound 8", device.Calls);
    }

    // ---- the second queueing routine of the music driver (exe 0x3B617)

    [Theory]
    [InlineData(0, 3, true)]
    [InlineData(0, 34, true)]
    [InlineData(0, 0, false)]
    [InlineData(0, 35, false)]
    [InlineData(0, -1, false)]
    [InlineData(3, 3, false)]
    [InlineData(5, 3, false)]
    [InlineData(4, 3, true)]
    public void QueueTrackRefusesAsSelectTrackDoes(int deviceState, int track, bool queued)
    {
        var driver = new MusicDriver { DeviceState = (short)deviceState, Transition = 2, TrackLimits = [0, 0, 0, 0, 0, 0, 40] };
        driver.QueuePending = 9;
        driver.QueueStarted = 9;

        Assert.Equal(queued, driver.QueueTrack(track));

        Assert.Equal(queued ? track : 0, driver.QueuedTrack);
        Assert.Equal(queued ? track : 0, driver.QueueMirror);
        Assert.Equal(queued ? 0 : 9, driver.QueueStarted);
        // the difference from SelectTrack: the pending cell is never cleared
        Assert.Equal(9, driver.QueuePending);
    }

    [Fact]
    public void QueueTrackRefusesByDescriptorTransitionAndSlotLimit()
    {
        var driver = new MusicDriver { Transition = 1, TrackLimits = [0, 0, 0, 6, 0, 0] };
        Assert.True(driver.QueueTrack(6));
        Assert.False(driver.QueueTrack(7));
        driver.DeviceDescriptor = MusicDriver.RefusingDevice;
        Assert.False(driver.QueueTrack(2));
        driver.DeviceDescriptor = 0;
        driver.Transition = MusicDriver.NoTransition;
        Assert.False(driver.QueueTrack(2));
        driver.Transition = 5;
        Assert.False(driver.QueueTrack(1));
    }
}
