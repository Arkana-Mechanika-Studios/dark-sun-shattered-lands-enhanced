using DarkSun.Core.Audio;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>
/// The sound rules over a recording device: the slot picker and release, the MIDI channel set-up and volumes, the digital player, the sound trigger and the sequence
/// pump. Expected calls are those the symbolic assembly makes in order (the maintainers' notes (not published) names the family; the original has no cases for it).
/// </summary>
public sealed class SoundEngineTests
{
    internal sealed class RecordingDevice : ISoundDevice
    {
        public List<string> Calls { get; } = [];
        public HashSet<(int, int)> Timbres { get; } = [];
        public Queue<int> DigitalStatuses { get; } = new();
        public Dictionary<int, int> SequenceStatuses { get; } = [];
        public bool Loads { get; set; } = true;
        public int Channel { get; set; } = 3;
        public int Prepared { get; set; } = 40;
        public int Music { get; set; } = 61;
        public int CounterStep { get; set; } = 1000;
        private int _counter;

        public int LoadMusic(int sound)
        {
            Calls.Add($"load music {sound}");
            return Music;
        }

        public int DefaultMusic { get; set; } = 77;

        public int LoadDefaultMusic()
        {
            Calls.Add("load default music");
            return DefaultMusic;
        }

        public void ResetCounter()
        {
            Calls.Add("reset counter");
            _counter = 0;
        }

        public int Counter
        {
            get
            {
                _counter += CounterStep;
                Calls.Add($"counter {_counter}");
                return _counter;
            }
        }

        public bool TimbreLoaded(int bank, int patch)
        {
            Calls.Add($"timbre? {bank} {patch}");
            return Timbres.Contains((bank, patch));
        }

        public void LoadTimbre(int bank, int patch) => Calls.Add($"load timbre {bank} {patch}");

        public void SendChannelMessage(int status, int data1, int data2) => Calls.Add($"midi {status:X} {data1} {data2}");

        public int LockChannel()
        {
            Calls.Add("lock");
            return Channel;
        }

        public void ReleaseChannel(int channel) => Calls.Add($"release channel {channel}");

        public int SequenceStatus(int sequence)
        {
            Calls.Add($"status {sequence}");
            return SequenceStatuses.GetValueOrDefault(sequence);
        }

        public void StartSequence(int sequence) => Calls.Add($"start sequence {sequence}");

        public void StopSequence(int sequence) => Calls.Add($"stop sequence {sequence}");

        public void ReleaseSequence(int sequence) => Calls.Add($"release sequence {sequence}");

        public void SetSequenceVolume(int sequence, int volume, int milliseconds) => Calls.Add($"sequence volume {sequence} {volume} {milliseconds}");

        public int PrepareSequence(int index)
        {
            Calls.Add($"prepare {index}");
            return Prepared;
        }

        public int DigitalStatus()
        {
            var status = DigitalStatuses.Count > 0 ? DigitalStatuses.Dequeue() : 0;
            Calls.Add($"digital? {status}");
            return status;
        }

        public void StopDigital() => Calls.Add("stop digital");

        public void StartDigital() => Calls.Add("start digital");

        public void SetDigitalVolume(int volume) => Calls.Add($"digital volume {volume}");

        public void SetDigitalPan(int pan) => Calls.Add($"digital pan {pan}");

        public void FormatSample(int block) => Calls.Add($"format {block:X}");

        public void RegisterSample(int block) => Calls.Add($"register {block:X}");

        public bool LoadSound(int sound)
        {
            Calls.Add($"load sound {sound}");
            return Loads;
        }
    }

    private static (SoundEngine Engine, RecordingDevice Device, MusicDriver Music) Create()
    {
        var device = new RecordingDevice();
        var music = new MusicDriver();
        return (new SoundEngine(new SoundTable(), device, music), device, music);
    }

    private static SoundSlot Voice(SoundEngine engine, int id, byte kind = SoundKind.Voice, byte state = 1, short length = 0, short elapsed = 0)
    {
        var slot = engine.Table[id];
        slot.Kind = kind;
        slot.State = state;
        slot.Descriptor.Length = length;
        slot.Descriptor.Elapsed = elapsed;
        return slot;
    }

    [Fact]
    public void TheSlotPickerChoosesThePlayingVoiceWithTheMostTimeLeftAndTheFirstOnATie()
    {
        var (engine, _, _) = Create();
        Voice(engine, 5, length: 100, elapsed: 40);                          // 60 left
        Voice(engine, 9, SoundKind.SequenceVoice, length: 100, elapsed: 20); // 80 left
        Voice(engine, 11, length: 100, elapsed: 20);                         // 80 left: not greater, the first stays
        Voice(engine, 20, SoundKind.Sample, length: 500);                    // wrong kind
        Voice(engine, 30, state: 0, length: 900);                            // idle
        Voice(engine, 181, length: 90, elapsed: 0);                          // the last entry is scanned
        Assert.Equal(181, engine.LongestRemaining());
        engine.Table[181].State = 0;
        Assert.Equal(9, engine.LongestRemaining());
    }

    [Fact]
    public void TheSlotPickerAnswersZeroWhenNothingHasTimeLeft()
    {
        var (engine, _, _) = Create();
        Voice(engine, 7, length: 10, elapsed: 10);
        Voice(engine, 8, length: 10, elapsed: 30);     // negative remaining never beats the starting 0
        Assert.Equal(0, engine.LongestRemaining());
    }

    [Fact]
    public void StoppingAnIdleSlotDoesNothingAndAPlayingOneReleasesItsChannel()
    {
        var (engine, device, _) = Create();
        engine.ActiveSounds = 4;
        var slot = Voice(engine, 5, state: 0, length: 100, elapsed: 30);
        engine.StopSlot(5);
        Assert.Empty(device.Calls);
        Assert.Equal((short)4, engine.ActiveSounds);
        slot.State = 1;
        slot.Descriptor.Channel = 6;
        engine.StopSlot(5);
        Assert.Equal(["release channel 6"], device.Calls);
        Assert.Equal((byte)0, slot.State);
        Assert.Equal((short)3, engine.ActiveSounds);
        Assert.Equal((short)100, slot.Descriptor.Elapsed);
    }

    private static SoundDescriptor Described(SoundEngine engine, int id, byte channel = 3)
    {
        var d = engine.Table[id].Descriptor;
        (d.Channel, d.Key, d.Velocity, d.Bank, d.Patch, d.DefaultVolume, d.DefaultPan) = (channel, 60, 100, 2, 17, 90, 64);
        return d;
    }

    [Fact]
    public void SettingUpAChannelLoadsAMissingTimbreAndSendsSixMessages()
    {
        var (engine, device, _) = Create();
        Described(engine, 8);
        engine.SetUpChannel(8, 9, 8);
        Assert.Equal(
        [
            "timbre? 2 17", "load timbre 2 17",
            "midi B2 114 2",          // bank select: controller 0x72 with the bank
            "midi C2 17 0",           // program change to the patch
            "midi E2 0 64",           // pitch bend centred
            "midi B2 7 71",           // volume (9 << 3) - 1
            "midi B2 10 63",          // balance (8 << 3) - 1
            "midi 92 60 100",         // note on
        ], device.Calls);
    }

    [Fact]
    public void ALoadedTimbreIsNotLoadedAgainAndDefaultsReadTheDescriptor()
    {
        var (engine, device, _) = Create();
        Described(engine, 8);
        device.Timbres.Add((2, 17));
        engine.SetUpChannel(8, SoundEngine.DefaultVolume, SoundEngine.DefaultPan);
        Assert.DoesNotContain("load timbre 2 17", device.Calls);
        Assert.Contains("midi B2 7 90", device.Calls);
        Assert.Contains("midi B2 10 64", device.Calls);
    }

    [Fact]
    public void VolumeIsFlooredAtThirtyAndLevelsAboveSixteenAreSixteen()
    {
        var (engine, device, _) = Create();
        Described(engine, 8);
        engine.SetVolumes(8, 1, 100);       // (1 << 3) - 1 = 7, floored to 0x30; balance level 16: 127
        Assert.Equal(["midi B2 7 48", "midi B2 7 127"], device.Calls);    // BUG: the explicit balance goes out on controller 7
        device.Calls.Clear();
        engine.SetVolumes(8, 6, 3);         // (6 << 3) - 1 = 47 -> 48; balance 23
        Assert.Equal(["midi B2 7 48", "midi B2 7 23"], device.Calls);
        device.Calls.Clear();
        engine.SetVolumes(8, 0, 0);         // level 0 wraps to 255 in a byte: the volume is not floored; the balance is 255 too
        Assert.Equal(["midi B2 7 255", "midi B2 7 255"], device.Calls);
    }

    [Fact]
    public void TheDefaultBalanceUsesControllerTenAndTheDefaultVolumeTheDescriptor()
    {
        var (engine, device, _) = Create();
        Described(engine, 8);
        engine.SetVolumes(8, SoundEngine.DefaultVolume, SoundEngine.DefaultPan);
        Assert.Equal(["midi B2 7 90", "midi B2 10 64"], device.Calls);
    }

    [Fact]
    public void AChannelOfZeroGivesAStatusOfFFFF()
    {
        var (engine, device, _) = Create();
        Described(engine, 8, channel: 0);
        engine.SetVolumes(8, 2, SoundEngine.DefaultPan);
        Assert.Equal(["midi FFFF 7 48", "midi FFFF 10 64"], device.Calls);
    }

    private static SoundDescriptor Digital(SoundEngine engine, int id, byte volume = 100, byte pan = 20, ushort block = 0xFFFF, byte priority = 5)
    {
        var slot = engine.Table[id];
        slot.Kind = SoundKind.Sample;
        var d = slot.Descriptor;
        (d.SampleVolume, d.SamplePan, d.Block, d.Priority) = (volume, pan, block, priority);
        return d;
    }

    [Fact]
    public void ADigitalSoundSendsTheClampedVolumeOnlyWhenItChanges()
    {
        var (engine, device, _) = Create();
        Digital(engine, 2, volume: 100);
        engine.MasterVolume = 10;
        engine.PlayDigital(2, SoundEngine.DefaultVolume, SoundEngine.DefaultPan);
        Assert.Equal(["digital volume 110", "digital pan 20", "format FFFF", "start digital"], device.Calls);
        device.Calls.Clear();
        engine.PlayDigital(2, SoundEngine.DefaultVolume, SoundEngine.DefaultPan);       // both cached
        Assert.Equal(["format FFFF", "start digital"], device.Calls);
        Assert.Equal((byte)110, engine.CachedVolume);
        Assert.Equal((byte)20, engine.CachedPan);
    }

    [Fact]
    public void TheDigitalVolumeIsClampedToFifteenAndOneTwentySeven()
    {
        var (engine, device, _) = Create();
        Digital(engine, 2, volume: 200);
        engine.PlayDigital(2, SoundEngine.DefaultVolume, SoundEngine.DefaultPan);
        Assert.Contains("digital volume 127", device.Calls);
        device.Calls.Clear();
        engine.MasterVolume = -300;
        engine.PlayDigital(2, SoundEngine.DefaultVolume, SoundEngine.DefaultPan);
        Assert.Contains("digital volume 15", device.Calls);
    }

    [Fact]
    public void ALevelledDigitalVolumeAndBalance()
    {
        var (engine, device, _) = Create();
        Digital(engine, 2, block: 7);
        engine.PlayDigital(2, 10, 4);        // (10 << 3) - 1 = 79; balance (4 << 3) - 1 - 127 = -96
        Assert.Equal(["digital volume 79", "digital pan -96", "format 7", "start digital"], device.Calls);
        device.Calls.Clear();
        engine.PlayDigital(2, 99, 99);       // 16: 127, and balance 0
        Assert.Equal(["digital volume 127", "digital pan 0", "format 7", "start digital"], device.Calls);
        device.Calls.Clear();
        engine.PlayDigital(2, 0, 0);         // level 0: (0 << 3) - 1 = 0xFFFF in a word, plus the master offset 0 wraps to -1 and is clamped to 15; balance -128
        Assert.Equal(["digital volume 15", "digital pan -128", "format 7", "start digital"], device.Calls);
    }

    [Fact]
    public void AnExplicitBalanceIsSentEveryTime()
    {
        var (engine, device, _) = Create();
        Digital(engine, 2);
        engine.PlayDigital(2, 4, 8);
        engine.PlayDigital(2, 4, 8);
        Assert.Equal(2, device.Calls.Count(c => c == "digital pan -64"));
        Assert.Equal(1, device.Calls.Count(c => c.StartsWith("digital volume", StringComparison.Ordinal)));
    }

    [Fact]
    public void PlayingATrackIsRefusedForTheRefusingDeviceAndStates2And5()
    {
        var (engine, device, music) = Create();
        Digital(engine, 2);
        music.DeviceDescriptor = MusicDriver.RefusingDevice;
        engine.PlayTrack(2, 50);
        music.DeviceDescriptor = 0;
        music.DeviceState = 5;
        engine.PlayTrack(2, 50);
        music.DeviceState = 2;
        engine.PlayTrack(2, 50);
        Assert.Empty(device.Calls);
        Assert.Equal((short)0, engine.MasterVolume);
    }

    [Fact]
    public void PlayingATrackInModeZeroLoadsSetsTheVolumeAndStarts()
    {
        var (engine, device, _) = Create();
        Digital(engine, 2, volume: 30, block: 0x1234);
        engine.Info.SequenceMode = 0;
        engine.PlayTrack(2, 200);                     // the volume is clamped to 127
        Assert.Equal(["digital? 0", "load sound 2", "digital volume 127", "format 1234", "start digital"], device.Calls);
        Assert.Equal((byte)2, engine.CurrentSound);
        Assert.Equal((byte)2, engine.LoadedSound);
        Assert.Equal((short)97, engine.MasterVolume);   // 127 - the descriptor's 30
    }

    [Fact]
    public void ALoadedTrackIsNotLoadedAgainAndAPlayingOneIsStoppedFirst()
    {
        var (engine, device, _) = Create();
        Digital(engine, 2, block: 0xFFFF);
        engine.LoadedSound = 2;
        device.DigitalStatuses.Enqueue(2);
        engine.PlayTrack(2, 40);
        Assert.Equal(["digital? 2", "stop digital", "digital volume 40", "format FFFF", "start digital"], device.Calls);
    }

    [Fact]
    public void ANewTrackWithTheWholeSampleBlockIsRegisteredAfterLoading()
    {
        var (engine, device, _) = Create();
        Digital(engine, 2, block: 0xFFFF);
        engine.PlayTrack(2, 40);
        Assert.Equal(["digital? 0", "load sound 2", "register FFFF", "digital volume 40", "format FFFF", "start digital"], device.Calls);
    }

    [Fact]
    public void ATrackThatCannotBeLoadedIsSilentlySkipped()
    {
        var (engine, device, _) = Create();
        Digital(engine, 2);
        device.Loads = false;
        engine.PlayTrack(2, 40);
        Assert.Equal((short)0, engine.MasterVolume);
    }

    [Fact]
    public void SequenceModeOneHoldsTheVolumeBackWhileASequencePlaysAndTheFlagIsClear()
    {
        var (engine, device, _) = Create();
        Digital(engine, 2, volume: 10, block: 3);
        engine.LoadedSound = 2;
        engine.Info.SequenceMode = 1;
        engine.ActiveSequence = 4;
        device.SequenceStatuses[4] = 1;
        engine.PlayTrack(2, 20);
        Assert.Equal(["digital? 0", "status 4", "format 3", "start digital"], device.Calls);
        device.Calls.Clear();
        engine.SequenceFlag = 1;
        engine.PlayTrack(2, 20);
        Assert.Equal(["digital? 0", "status 4", "digital volume 20", "format 3", "start digital"], device.Calls);
    }

    [Fact]
    public void SequenceModesAboveOnePlayNothingButStillSetTheMasterVolume()
    {
        var (engine, device, _) = Create();
        Digital(engine, 2, volume: 10);
        engine.LoadedSound = 2;
        engine.Info.SequenceMode = 2;
        engine.PlayTrack(2, 20);
        Assert.Equal(["digital? 0"], device.Calls);
        Assert.Equal((short)10, engine.MasterVolume);
    }

    [Fact]
    public void ASampleStartsWhenTheDeviceIsDigitalAndRecordsItsPriority()
    {
        var (engine, device, _) = Create();
        Digital(engine, 6, volume: 50, pan: 9, block: 0xFFFF, priority: 7);
        engine.Info.Flags = 1;
        engine.Start(6, SoundEngine.DefaultVolume, SoundEngine.DefaultPan);
        Assert.Equal(
        [
            "digital? 0", "digital? 0", "digital? 0",             // the three status tests
            "load sound 6", "register FFFF",
            "digital volume 50", "digital pan 9", "format FFFF", "start digital",
        ], device.Calls);
        Assert.Equal((byte)7, engine.CurrentPriority);
        Assert.Equal((byte)6, engine.LoadedSound);
    }

    [Fact]
    public void AnAudibleSampleOfHigherPriorityIsNotInterrupted()
    {
        var (engine, device, _) = Create();
        Digital(engine, 6, priority: 3);
        engine.Info.Flags = 1;
        engine.CurrentPriority = 5;
        device.DigitalStatuses.Enqueue(2);
        engine.Start(6, 8, 8);
        Assert.Equal(["digital? 2"], device.Calls);
        Assert.Equal((byte)0, engine.LoadedSound);
        // an equal or higher priority takes over: the player is stopped
        device.Calls.Clear();
        engine.Table[6].Descriptor.Priority = 5;
        device.DigitalStatuses.Enqueue(2);
        device.DigitalStatuses.Enqueue(2);
        engine.Start(6, 8, 8);
        Assert.Equal(["digital? 2", "digital? 2", "stop digital"], device.Calls.Take(3));
        Assert.Equal((byte)5, engine.CurrentPriority);
    }

    [Fact]
    public void TheSecondStatusTestAlsoGuardsThePriority()
    {
        var (engine, device, _) = Create();
        Digital(engine, 6, priority: 3);
        engine.Info.Flags = 1;
        engine.CurrentPriority = 5;
        device.DigitalStatuses.Enqueue(0);
        device.DigitalStatuses.Enqueue(2);
        engine.Start(6, 8, 8);
        Assert.Equal(["digital? 0", "digital? 2"], device.Calls);
    }

    [Fact]
    public void ASampleWithoutADigitalDeviceDoesNothing()
    {
        var (engine, device, _) = Create();
        Digital(engine, 6);
        engine.Info.Flags = 2;
        engine.Start(6, 8, 8);
        Assert.Empty(device.Calls);
    }

    [Fact]
    public void ASampleThatCannotBeLoadedIsSilentlySkipped()
    {
        var (engine, device, _) = Create();
        Digital(engine, 6);
        engine.Info.Flags = 1;
        device.Loads = false;
        engine.Start(6, 8, 8);
        Assert.Equal((byte)0, engine.CurrentPriority);
    }

    [Fact]
    public void TheSampleModeGatesThePlayAndTheRecording()
    {
        var (engine, device, _) = Create();
        Digital(engine, 6, priority: 9);
        engine.Info.Flags = 1;
        engine.LoadedSound = 6;
        engine.Info.SequenceMode = 2;
        engine.Start(6, 8, 8);
        Assert.Equal(["digital? 0", "digital? 0", "digital? 0"], device.Calls);
        Assert.Equal((byte)0, engine.CurrentPriority);            // mode 2 returns before the priority is recorded
        device.Calls.Clear();
        engine.Info.SequenceMode = 1;
        engine.ActiveSequence = 1;
        device.SequenceStatuses[1] = 1;
        engine.Start(6, 8, 8);
        Assert.DoesNotContain("start digital", device.Calls);
        Assert.Equal((byte)9, engine.CurrentPriority);            // held back, but recorded
    }

    [Theory]
    [InlineData(SoundKind.Voice)]
    [InlineData(SoundKind.SequenceVoice)]
    [InlineData(SoundKind.Sequence)]
    public void TheVoiceAndSequencePathsNeverRunBecauseTheirDeviceTestCannotHold(byte kind)
    {
        var (engine, device, _) = Create();
        var slot = Voice(engine, 12, kind, state: 0);
        slot.Descriptor.HasSequence = 1;
        foreach (short type in new short[] { 0, 1, 2, 3, 4 })
        {
            engine.Info.Type = type;
            engine.Info.Flags = 3;
            engine.Start(12, 8, 8);
        }
        Assert.Empty(device.Calls);
        Assert.Equal((byte)0, slot.State);
        Assert.Equal((short)0, engine.ActiveSounds);
    }

    [Fact]
    public void UnknownKindsDoNothing()
    {
        var (engine, device, _) = Create();
        engine.Table[3].Kind = 9;
        engine.Start(3, 1, 1);
        Assert.Empty(device.Calls);
    }

    [Fact]
    public void ThePumpIsRefusedAndCanRunTheServiceCallback()
    {
        var (engine, device, music) = Create();
        engine.ActiveSequence = 2;
        music.DeviceDescriptor = MusicDriver.RefusingDevice;
        engine.Pump();
        music.DeviceDescriptor = 0;
        music.DeviceState = 3;
        engine.Pump();
        music.DeviceState = 5;
        engine.Pump();
        Assert.Empty(device.Calls);
        music.DeviceState = 0;
        var called = 0;
        engine.ServiceCallback = () => called++;
        engine.Pump();                         // the flag is clear: the callback is ignored
        Assert.Equal(0, called);
        Assert.Contains("status 2", device.Calls);
        device.Calls.Clear();
        engine.Info.Flags = 2;
        engine.Pump();
        Assert.Equal(1, called);
        Assert.Empty(device.Calls);
    }

    [Fact]
    public void AFinishedActiveSequenceIsForgottenAndWithNothingPendingThePumpEnds()
    {
        var (engine, device, music) = Create();
        engine.ActiveSequence = 2;
        music.Transition = 3;
        music.QueueMirror = 9;
        device.SequenceStatuses[2] = 2;
        engine.Pump();
        Assert.Equal(["status 2"], device.Calls);
        Assert.Equal(SoundEngine.NoSequence, engine.ActiveSequence);
        Assert.Equal((byte)3, music.Transition);          // only a stopped sequence clears these
        Assert.Equal((byte)9, music.QueueMirror);
    }

    [Fact]
    public void AnActiveSequenceStillPlayingIsStoppedAndTheTransitionAndMirrorAreCleared()
    {
        var (engine, device, music) = Create();
        engine.ActiveSequence = 2;
        engine.ActiveHandle = 31;
        music.Transition = 3;
        music.QueueMirror = 9;
        device.SequenceStatuses[2] = 1;
        engine.Pump();
        Assert.Equal(["status 2", "stop sequence 31"], device.Calls);
        Assert.Equal(SoundEngine.NoSequence, engine.ActiveSequence);
        Assert.Equal(MusicDriver.NoTransition, music.Transition);
        Assert.Equal((byte)0, music.QueueMirror);
    }

    [Fact]
    public void AFinishedPendingSequenceHasItsHandleReleasedAndItsBufferFreed()
    {
        var (engine, device, _) = Create();
        engine.PendingSequence = 5;
        engine.PendingHandle = 44;
        engine.SequenceBuffer = new byte[10];
        engine.SequenceBufferOwned = true;
        device.SequenceStatuses[5] = 0;
        engine.Pump();
        Assert.Equal(["status 5", "release sequence 44"], device.Calls);
        Assert.Equal(SoundEngine.NoSequence, engine.PendingSequence);
        Assert.Null(engine.SequenceBuffer);
        Assert.False(engine.SequenceBufferOwned);
    }

    [Fact]
    public void ABufferTheEngineDoesNotOwnIsKept()
    {
        var (engine, device, _) = Create();
        engine.PendingSequence = 5;
        engine.SequenceBuffer = new byte[10];
        engine.SequenceBufferOwned = false;
        device.SequenceStatuses[5] = 2;
        engine.Pump();
        Assert.NotNull(engine.SequenceBuffer);
    }

    [Fact]
    public void APendingSequenceStillPlayingGetsTheMusicVolumeThenIsStoppedAndReleased()
    {
        var (engine, device, _) = Create();
        engine.PendingSequence = 5;
        engine.PendingHandle = 44;
        engine.MusicVolume = 90;
        device.SequenceStatuses[5] = 1;
        engine.Pump();
        Assert.Equal(["status 5", "sequence volume 44 90 0", "stop sequence 44", "release sequence 44"], device.Calls);
        Assert.Equal(SoundEngine.NoSequence, engine.PendingSequence);
    }

    [Fact]
    public void AFinishedActiveSequenceWithAPendingOneContinuesToThePendingOne()
    {
        var (engine, device, _) = Create();
        engine.ActiveSequence = 2;
        engine.PendingSequence = 5;
        engine.PendingHandle = 44;
        device.SequenceStatuses[2] = 0;
        device.SequenceStatuses[5] = 2;
        engine.Pump();
        Assert.Equal(["status 2", "status 5", "release sequence 44"], device.Calls);
    }

    [Fact]
    public void MusicDriverRecordsTheQueueMirrorWhenATrackIsQueued()
    {
        var music = new MusicDriver { Transition = 0, TrackLimits = [34, 0, 0] };
        Assert.True(music.SelectTrack(7));
        Assert.Equal((byte)7, music.QueuedTrack);
        Assert.Equal((byte)7, music.QueueMirror);
        Assert.False(music.SelectTrack(99));
        Assert.Equal((byte)7, music.QueueMirror);
    }
}
