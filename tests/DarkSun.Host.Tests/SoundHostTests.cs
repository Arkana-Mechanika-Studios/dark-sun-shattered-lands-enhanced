using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Core.Audio;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Host.Sdl;
using Xunit.Abstractions;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Tests;

/// <summary>
/// The SDL host's sound: the tables read from the player's DSUN.EXE, the voice-file and XMIDI readers on the installed chunks, the sequencer on synthetic sequences, and the sound
/// engine's calls into the device for a scripted sound and a music change (needs the player's game; otherwise a test writes NOT REPLAYABLE and returns).
/// </summary>
[Collection(SdlCollection.Name)]
public sealed class SoundHostTests(ITestOutputHelper output)
{
    private static string? Folder()
    {
        var folder = GameDirectory.Locate();
        return folder is not null && File.Exists(Path.Combine(folder, "DSUN.EXE")) && File.Exists(Path.Combine(folder, "RESOURCE.GFF")) ? folder : null;
    }

    private bool Game(out string folder)
    {
        folder = Folder() ?? "";
        if (folder.Length == 0)
        {
            output.WriteLine("NOT REPLAYABLE: the player's game is not at hand");
            return false;
        }
        return true;
    }

    private static SoundData Data(string folder) => SoundTableLoader.FromExecutable(File.ReadAllBytes(Path.Combine(folder, "DSUN.EXE")));

    // ---- the tables

    [Fact]
    public void TheSoundTableIsReadFromTheExecutable()
    {
        if (!Game(out var folder))
        {
            return;
        }
        var data = Data(folder);
        // 3A98:08A2: entries 0..130 are digital samples (kind 5), 131..180 voices (kind 4), the 182nd is data that follows the table (kind 0, null pointer)
        for (var id = 0; id <= 130; id++)
        {
            Assert.Equal(SoundKind.Sample, data.Table[id].Kind);
            Assert.Equal(0, data.Table[id].State);
        }
        for (var id = 131; id <= 180; id++)
        {
            Assert.Equal(SoundKind.Voice, data.Table[id].Kind);
        }
        Assert.Equal(0, data.Table[181].Kind);
        // sound 9: the record 11 00 ff ff 00 15 09 09 00 01 6e 40
        var nine = data.Table[9].Descriptor;
        Assert.Equal(0xFFFF, nine.Block);
        Assert.Equal(0x15, nine.Bytes[5]);
        Assert.Equal(9, nine.Priority);
        Assert.Equal(9, nine.Resource);
        Assert.Equal(0x6E, nine.SampleVolume);
        Assert.Equal(0x40, nine.SamplePan);
        // the substitutes are byte +4 of each record: 0 for every sample, and the velocity of each voice (the original reads the same byte for every kind)
        Assert.Equal(SoundTable.Capacity, data.Substitutes.Length);
        for (var id = 0; id <= 130; id++)
        {
            Assert.Equal(0, data.Substitutes[id]);
        }
        for (var id = 131; id <= 180; id++)
        {
            Assert.Equal(data.Table[id].Descriptor.Velocity, data.Substitutes[id]);
        }
    }

    [Fact]
    public void TheMusicRowsGiveTheSequenceChunkTheTrackLimitAndTheFlags()
    {
        if (!Game(out var folder))
        {
            return;
        }
        var data = Data(folder);
        Assert.Equal(31 * 3, data.MusicRows.Length);
        // DS:1674: rows (1, 4, 4) (1, 4, 4) (2, 4, 4) (3, 6, 4) (4, 2, 4) (5, 8, 4) (6, 2, 4) (7, 1, 4) ...
        Assert.Equal(new byte[] { 1, 4, 4, 1, 4, 4, 2, 4, 4, 3, 6, 4, 4, 2, 4, 5, 8, 4, 6, 2, 4, 7, 1, 4 }, data.MusicRows[..24]);
        Assert.Equal(3, data.SequenceResource(3));
        Assert.Equal(0, data.SequenceResource(31));
        Assert.Equal(data.MusicRows.Length - 1, data.TrackLimits.Length);
        Assert.Equal(6, data.TrackLimits[9]);
        // every row starts a track (bit 2)
        for (var slot = 0; slot < 31; slot++)
        {
            Assert.Equal(4, data.MusicRows[slot * 3 + 2]);
        }
    }

    [Fact]
    public void EachSampleNamesAChunkOfTheResourceFileAndTheMissingOnesAreCounted()
    {
        if (!Game(out var folder))
        {
            return;
        }
        var data = Data(folder);
        var resources = GffSoundResources.Open(folder);
        var missing = new List<int>();
        for (var id = 0; id <= 130; id++)
        {
            if (resources.Read("BVOC", data.Table[id].Descriptor.Resource) is not { } file || VocSample.Parse(file) is null)
            {
                missing.Add(id);
            }
        }
        output.WriteLine($"samples without a readable BVOC chunk: {missing.Count} of 131: {string.Join(", ", missing)}");
        // the first fourteen sounds all have theirs
        Assert.DoesNotContain(missing, id => id is >= 1 and <= 14);
        Assert.True(missing.Count < 40);
    }

    [Fact]
    public void TheDeviceIdIsTheWordAtEightOfSoundCfgAndAnythingElseKeepsTheDefault()
    {
        if (!Game(out var folder) || !File.Exists(Path.Combine(folder, "SOUND.CFG")))
        {
            return;
        }
        Assert.Equal(0x78, SoundConfig.DeviceId(File.ReadAllBytes(Path.Combine(folder, "SOUND.CFG"))));
        Assert.Equal(SoundConfig.DefaultDeviceId, SoundConfig.DeviceId([1, 2, 3]));
        Assert.Equal(SoundConfig.DefaultDeviceId, SoundConfig.DeviceId([0, 0, 0, 0, 0, 0, 0, 0, 0x71, 0]));
        Assert.Equal(0x55, SoundConfig.DeviceId([0, 0, 0, 0, 0, 0, 0, 0, 0x55, 0]));
    }

    // ---- the voice files

    [Fact]
    public void TheInstalledSamplesAreSingleBlockVoiceFilesAt8000Hz()
    {
        if (!Game(out var folder))
        {
            return;
        }
        var resources = GffSoundResources.Open(folder);
        var clip = VocSample.Parse(resources.Read("BVOC", 1)!);
        Assert.NotNull(clip);
        Assert.Equal(8000, clip.Rate);
        Assert.Equal(396 - 26 - 4 - 2 - 1, clip.Pcm.Length);
        Assert.Equal(0x80, clip.Pcm[0]);
        // a marker that is not in the file: nothing plays
        Assert.Null(VocSample.Parse(resources.Read("BVOC", 1)!, 3));
    }

    private static byte[] Voc(params byte[][] blocks)
    {
        var file = new List<byte>("Creative Voice File"u8.ToArray()) { 0x1A, 26, 0, 0x0A, 1, 0x29, 0x11 };
        foreach (var block in blocks)
        {
            file.AddRange(block);
        }
        file.Add(0);
        return [.. file];
    }

    private static byte[] Block(byte type, params byte[] body) => [type, (byte)body.Length, (byte)(body.Length >> 8), 0, .. body];

    [Fact]
    public void AVoiceFileStartsAtAMarkerRepeatsAndSilencesAsTheBlocksSay()
    {
        var file = Voc(Block(4, 1, 0), Block(1, 0x83, 0, 0x90, 0x91), Block(4, 2, 0), Block(6, 1, 0), Block(1, 0x83, 0, 0xA0), Block(7), Block(3, 1, 0, 0x83), Block(1, 0x83, 0, 0xB0));
        var whole = VocSample.Parse(file)!;
        Assert.Equal(8000, whole.Rate);
        // marker 1, 0x90 0x91, marker 2, repeat twice (count 1 = one more pass) of 0xA0, silence of two, 0xB0
        Assert.Equal(new byte[] { 0x90, 0x91, 0xA0, 0xA0, 0x80, 0x80, 0xB0 }, whole.Pcm);
        Assert.Equal(new byte[] { 0xA0, 0xA0, 0x80, 0x80, 0xB0 }, VocSample.Parse(file, 2)!.Pcm);
        Assert.Null(VocSample.Parse(file, 9));
        Assert.Null(VocSample.Parse("not a voice file at all, padded to look long enough"u8));
        // 16-bit or compressed data is refused
        Assert.Null(VocSample.Parse(Voc(Block(1, 0x83, 4, 1, 2))));
    }

    // ---- XMIDI

    [Fact]
    public void TheInstalledSequencesAreOneTrackWithLoopsAndTheMarkersTheTrackLimitsCount()
    {
        if (!Game(out var folder))
        {
            return;
        }
        var data = Data(folder);
        var resources = GffSoundResources.Open(folder);
        var withMarkers = 0;
        for (var slot = 0; slot < 31; slot++)
        {
            var file = resources.Read("GSEQ", data.SequenceResource(slot));
            if (file is null)
            {
                // the slots past 23 name sequences the installed game does not have
                Assert.True(slot > 23, $"slot {slot}");
                continue;
            }
            var sequences = Xmidi.Parse(file);
            Assert.Single(sequences);
            var sequence = sequences[0];
            Assert.True(sequence.Events.Count > 100);
            if (sequence.MarkerCount > 0)
            {
                withMarkers++;
                // every track a slot accepts has its marker (slot 8 has a file with one more than its limit)
                Assert.True(data.TrackLimits[slot * 3] <= sequence.MarkerCount, $"slot {slot}");
                if (data.TrackLimits[slot * 3] != sequence.MarkerCount)
                {
                    output.WriteLine($"slot {slot}: limit {data.TrackLimits[slot * 3]}, markers {sequence.MarkerCount}");
                }
            }
        }
        output.WriteLine($"{withMarkers} of 31 music slots have branch markers");
        Assert.True(withMarkers >= 20);
        var first = Xmidi.Parse(resources.Read("GSEQ", 1)!)[0];
        Assert.Equal(14985, first.Ticks);
        Assert.Equal(1232, first.Events.Count(e => (e.Status & 0xF0) == 0x90));
        Assert.Equal(4, first.MarkerCount);
        // the default sequence is a few events long
        Assert.Single(Xmidi.Parse(resources.Read("CSEQ", 1000)!));
    }

    [Fact]
    public void ABrokenFileGivesNoSequences()
    {
        Assert.Empty(Xmidi.Parse("nothing"u8));
        Assert.Empty(Xmidi.Parse([]));
        Assert.Empty(Xmidi.Parse("FORM\0\0\0\x04XDIR"u8));
    }

    private sealed class Port : IMidiPort
    {
        public List<(int Status, int Data1, int Data2)> Sent { get; } = [];

        public void Send(int status, int data1, int data2) => Sent.Add((status, data1, data2));
    }

    private static XmidiEvent Note(int delay, int channel, int note, int duration) => new(delay, (byte)(0x90 | channel), (byte)note, 100, duration);

    private static XmidiEvent Control(int delay, int channel, int controller, int value) => new(delay, (byte)(0xB0 | channel), (byte)controller, (byte)value, 0);

    [Fact]
    public void TheSequencerSendsEventsOnTheirTicksAndEndsNotesAfterTheirDuration()
    {
        var port = new Port();
        var player = new XmidiPlayer(new XmidiSequence([Note(0, 0, 60, 10), Note(5, 1, 64, 3)]), port);
        player.Start();
        // one service a tick: the events of time t go out at the (t + 1)-th service; no volume is sent that the file does not send (music12-o3)
        player.Advance(5);
        Assert.Equal(new[] { (0x90, 60, 100) }, port.Sent);
        player.Advance(1);
        Assert.Equal(new[] { (0x90, 60, 100), (0x91, 64, 100) }, port.Sent);
        player.Advance(3);
        Assert.Equal((0x81, 64, 0), port.Sent[^1]);
        Assert.True(player.Playing);
        player.Advance(2);
        Assert.Equal((0x80, 60, 0), port.Sent[^1]);
        Assert.False(player.Playing);
        Assert.True(player.Finished);
    }

    [Fact]
    public void ALoopRepeatsItsCountAndAnUnendingOneNeverEnds()
    {
        var counted = new Port();
        var loop = new XmidiSequence([Control(0, 0, XmidiEvent.ForLoop, 3), Note(0, 0, 60, 1), Control(4, 0, XmidiEvent.NextLoop, 127), Note(1, 0, 72, 1)]);
        var player = new XmidiPlayer(loop, counted);
        player.Start();
        player.Advance(100);
        Assert.Equal(3, counted.Sent.Count(m => m is (0x90, 60, _)));
        Assert.Equal(1, counted.Sent.Count(m => m is (0x90, 72, _)));
        Assert.True(player.Finished);
        var endless = new Port();
        var forever = new XmidiPlayer(new XmidiSequence([Control(0, 0, XmidiEvent.ForLoop, 0), Note(0, 0, 60, 1), Control(4, 0, XmidiEvent.NextLoop, 127)]), endless);
        forever.Start();
        forever.Advance(1000);
        Assert.True(forever.Playing);
        // the times 0..999: a note every 4 ticks
        Assert.Equal(250, endless.Sent.Count(m => m is (0x90, 60, _)));
    }

    [Fact]
    public void ABranchJumpsToItsMarkerAtOnce()
    {
        var port = new Port();
        var sequence = new XmidiSequence([
            Control(0, 0, XmidiEvent.BranchMarker, 1),
            Control(0, 0, XmidiEvent.ForLoop, 0),
            Note(0, 0, 60, 1),
            Control(9, 0, XmidiEvent.NextLoop, 127),
            Control(0, 0, XmidiEvent.BranchMarker, 2),
            Note(0, 0, 72, 1),
            Control(9, 0, XmidiEvent.NextLoop, 127),
        ]);
        Assert.Equal(5, sequence.MarkerAfter(2));
        Assert.Equal(-1, sequence.MarkerAfter(3));
        var player = new XmidiPlayer(sequence, port);
        player.Start();
        player.Advance(25);
        Assert.DoesNotContain(port.Sent, m => m is (0x90, 72, _));
        Assert.False(player.Branch(7));
        Assert.True(player.Branch(2));
        // The recorded cinematics and sound: the jump is taken when requested, not at the loop end (the loop ends are at 9, 18, 27): the marker's events go out before the call returns
        player.Advance(0);
        Assert.Contains(port.Sent, m => m is (0x90, 72, _));
    }

    [Fact]
    public void TheVolumeScalesTheChannelVolumeAndARampStepsIt()
    {
        var port = new Port();
        var player = new XmidiPlayer(new XmidiSequence([Control(0, 0, 7, 100), Note(0, 0, 60, 500)]), port);
        player.SetVolume(0, 0);
        player.Start();
        player.Advance(1);
        Assert.Equal((0xB0, 7, 0), port.Sent[0]);
        // a ramp over 1000 ms: after n services the volume is 100 * (n + 1) * 8300 / 1000000 rounded down (music12-o3), the channel's 100 scaled by volume / 100
        player.SetVolume(100, 1000);
        port.Sent.Clear();
        player.Advance(60);
        Assert.Equal(50, player.Volume);
        Assert.Equal((0xB0, 7, 50), port.Sent[^1]);
        player.Advance(60);
        Assert.Equal(100, player.Volume);
        Assert.Equal((0xB0, 7, 100), port.Sent[^1]);
        Assert.False(player.FadingOut);
        // the scale goes above the file's volume and stops at 127
        player.SetVolume(127, 0);
        Assert.Equal((0xB0, 7, 127), port.Sent[^1]);
        player.SetVolume(0, 1000);
        Assert.True(player.FadingOut);
    }

    // ---- the engine over the device

    private sealed class NoText : DarkSun.Core.Scripting.IScriptText
    {
        public void Print(ReadOnlySpan<byte> text, int mode) { }
        public void PrintValue(int value, int mode) { }
        public void NewLine() { }
        public void Continue() { }
        public int YesNo() => 0;
        public void ShowPicture(int picture) { }
        public void ClearPicture() { }
        public void MenuLine(int line, ReadOnlySpan<byte> text) { }
        public int MenuChoice() => 1;
    }

    private sealed class Pcm : IPcmOutput
    {
        public List<(PcmClip Clip, int Volume, int Pan)> Played { get; } = [];
        public int Stops { get; private set; }
        public bool Playing { get; set; }

        public void Play(PcmClip clip, int volume, int pan)
        {
            Played.Add((clip, volume, pan));
            Playing = true;
        }

        public void Stop()
        {
            Stops++;
            Playing = false;
        }

        public void Dispose()
        {
        }
    }

    /// <summary>Every call the sound engine makes into the device, in order, delegating to the real device.</summary>
    private sealed class Recorder(ISoundDevice inner) : ISoundDevice
    {
        public List<string> Calls { get; } = [];

        public bool TimbreLoaded(int bank, int patch) => inner.TimbreLoaded(bank, patch);
        public void LoadTimbre(int bank, int patch) => inner.LoadTimbre(bank, patch);
        public void SendChannelMessage(int status, int data1, int data2) { Calls.Add($"message {status:X} {data1} {data2}"); inner.SendChannelMessage(status, data1, data2); }
        public int LockChannel() => inner.LockChannel();
        public void ReleaseChannel(int channel) { Calls.Add($"release channel {channel}"); inner.ReleaseChannel(channel); }
        public int SequenceStatus(int sequence) { var status = inner.SequenceStatus(sequence); Calls.Add($"status {sequence} = {status}"); return status; }
        public void StartSequence(int sequence) { Calls.Add($"start {sequence}"); inner.StartSequence(sequence); }
        public void StopSequence(int sequence) { Calls.Add($"stop {sequence}"); inner.StopSequence(sequence); }
        public void ReleaseSequence(int sequence) { Calls.Add($"release {sequence}"); inner.ReleaseSequence(sequence); }
        public void SetSequenceVolume(int sequence, int volume, int milliseconds) { Calls.Add($"volume {sequence} {volume} {milliseconds}"); inner.SetSequenceVolume(sequence, volume, milliseconds); }
        public int PrepareSequence(int index) => inner.PrepareSequence(index);
        public int LoadMusic(int sound) { var handle = inner.LoadMusic(sound); Calls.Add($"load music {sound} = {handle}"); return handle; }
        public int LoadDefaultMusic() => inner.LoadDefaultMusic();
        public void ResetCounter() { Calls.Add("reset counter"); inner.ResetCounter(); }
        public int Counter { get { Calls.Add("counter"); return inner.Counter; } }
        public int DigitalStatus() { var status = inner.DigitalStatus(); Calls.Add($"digital status {status}"); return status; }
        public void StopDigital() { Calls.Add("stop digital"); inner.StopDigital(); }
        public void StartDigital() { Calls.Add("start digital"); inner.StartDigital(); }
        public void SetDigitalVolume(int volume) { Calls.Add($"digital volume {volume}"); inner.SetDigitalVolume(volume); }
        public void SetDigitalPan(int pan) { Calls.Add($"digital pan {pan}"); inner.SetDigitalPan(pan); }
        public void FormatSample(int block) { Calls.Add($"format {block}"); inner.FormatSample(block); }
        public void RegisterSample(int block) { Calls.Add($"register {block}"); inner.RegisterSample(block); }
        public bool LoadSound(int sound) { var done = inner.LoadSound(sound); Calls.Add($"load sound {sound} = {done}"); return done; }
    }

    private sealed class Rig : IDisposable
    {
        public required GameSession Session { get; init; }
        public required SdlSound Sound { get; init; }
        public required Recorder Calls { get; init; }
        public required Pcm Pcm { get; init; }
        public required Port Midi { get; init; }

        public void Dispose() => Sound.Dispose();
    }

    private Rig? Open()
    {
        if (!Game(out var folder))
        {
            return null;
        }
        PlayCommand.SetFolder(folder);
        var session = GameSession.NewGame(folder, new NoText(), PlayCommand.MakeView, _ => { });
        var pcm = new Pcm();
        var midi = new Port();
        Recorder? recorder = null;
        var sound = session.ConnectSound(new SdlSoundOutputs(GffSoundResources.Open(folder), pcm, midi, []), audioThread: false, wrap: device => recorder = new Recorder(device));
        recorder!.Calls.Clear();
        return new Rig { Session = session, Sound = sound, Calls = recorder, Pcm = pcm, Midi = midi };
    }

    [Fact]
    public void AScriptedSoundReachesTheDigitalPlayerWithTheCallsTheOriginalsPathMakes()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        // the Sound opcode (0x5D) -> GameWorld.Sound -> the gate -> sub_41C11 -> sub_41C93: three status tests, the load, the registration for block 0xFFFF, then sub_4577B
        // (volume = the record's 0x6E, balance = its 0x40, both sent because the cache is 0), the file formatter, the start
        rig.Session.World.Sound(1);
        Assert.Equal(new[]
        {
            "digital status 3", "digital status 3", "digital status 3", "load sound 1 = True", "register 65535",
            "digital volume 110", "digital pan 64", "format 65535", "start digital",
        }, rig.Calls.Calls);
        var (clip, volume, pan) = Assert.Single(rig.Pcm.Played);
        Assert.Equal(8000, clip.Rate);
        Assert.Equal(363, clip.Pcm.Length);
        Assert.Equal((110, 64), (volume, pan));
        Assert.Equal(1, rig.Sound.Engine.LoadedSound);
        Assert.Equal(10, rig.Sound.Engine.CurrentPriority);
    }

    [Fact]
    public void ASoundOfTheSamePriorityRestartsAndALowerOneWaitsForTheFirst()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        rig.Session.World.Sound(1);
        rig.Calls.Calls.Clear();
        // sound 1 (priority 10) is still sounding: the same priority stops it and starts again, with the cached volume and balance not sent again and no load
        rig.Session.World.Sound(1);
        Assert.Equal(new[] { "digital status 2", "digital status 2", "stop digital", "format 65535", "start digital" }, rig.Calls.Calls);
        Assert.Equal(2, rig.Pcm.Played.Count);
        rig.Calls.Calls.Clear();
        // sound 9 has priority 9: it does not interrupt
        rig.Session.World.Sound(9);
        Assert.Equal(new[] { "digital status 2" }, rig.Calls.Calls);
        Assert.Equal(2, rig.Pcm.Played.Count);
        // when the first has ended a lower priority sound plays, loading its own chunk
        rig.Pcm.Playing = false;
        rig.Calls.Calls.Clear();
        rig.Session.World.Sound(9);
        Assert.Equal(new[] { "digital status 3", "digital status 3", "digital status 3", "load sound 9 = True", "register 65535", "format 65535", "start digital" }, rig.Calls.Calls);
        Assert.Equal(3, rig.Pcm.Played.Count);
    }

    [Fact]
    public void TheSoundGateKeepsAnEffectBackWhenSoundIsOffEffectsAreOffOrTheSoundIsNone()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        rig.Session.World.Sound(0xFF);
        Assert.Empty(rig.Calls.Calls);
        rig.Session.World.Engine.Music.Enabled = false;
        rig.Session.World.Sound(1);
        Assert.Empty(rig.Calls.Calls);
        Assert.Empty(rig.Pcm.Played);
    }

    [Fact]
    public void ASoundWhoseChunkIsMissingIsSkippedWhereTheOriginalWouldExit()
    {
        var folder = Folder();
        if (folder is null)
        {
            output.WriteLine("NOT REPLAYABLE: the player's game is not at hand");
            return;
        }
        using var rig = Open()!;
        var data = Data(folder);
        var resources = GffSoundResources.Open(folder);
        var missing = Enumerable.Range(1, 130).First(id => resources.Read("BVOC", data.Table[id].Descriptor.Resource) is null);
        rig.Session.World.Sound(missing);
        Assert.Empty(rig.Pcm.Played);
        Assert.Contains(rig.Calls.Calls, c => c == $"load sound {missing} = False");
    }

    [Fact]
    public void TheMusicOpcodeLoadsStartsAndFadesTheSequenceIn()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var music = rig.Session.World.Engine.Music;
        // the Music opcode (0x5F) -> the cache test (DS:1671) -> sub_45F75(5000, 1): no sequence is playing, so load it, start it silent, ramp it up over the five seconds
        rig.Session.World.Music(1);
        Assert.Equal(new[]
        {
            "load music 1 = 0", "volume 0 0 0", "start 0", "status 0 = 1", "volume 0 0 0", "volume 0 100 5000",
        }, rig.Calls.Calls);
        Assert.Equal(1, music.Driver.Transition);
        Assert.Equal(0, rig.Sound.Engine.ActiveSequence);
        Assert.True(rig.Sound.Device.Player(0)!.Sequence.MarkerCount > 0);
        // the same music again does nothing (the opcode's cache)
        rig.Calls.Calls.Clear();
        rig.Session.World.Music(1);
        Assert.Empty(rig.Calls.Calls);
        Assert.Equal(0, rig.Sound.Engine.MusicSlot);   // the Music opcode does not write 3931:028C (the region setup does)
    }

    [Fact]
    public void ANewMusicWhileOneIsPlayingFadesItOutWaitsPumpsAndStartsTheNext()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        rig.Session.World.Music(1);
        rig.Calls.Calls.Clear();
        // sub_45F75: counter reset, the fade-out to silence over 5000, the poll of the counter, the pump (status test, stop of the old sequence), the load of the next, its
        // start and its fade in
        rig.Session.World.Music(3);
        Assert.Equal(new[]
        {
            "status 0 = 1", "reset counter", "status 0 = 1", "volume 0 0 5000", "counter", "status 0 = 1", "stop 0", "load music 3 = 1", "start 1", "status 1 = 1",
            "volume 1 0 0", "volume 1 100 5000",
        }, rig.Calls.Calls);
        Assert.Equal(1, rig.Sound.Engine.ActiveSequence);
        Assert.Equal(3, rig.Session.World.Engine.Music.Driver.Transition);
        // the old sequence reads as stopped (AIL_sequence_status 0, as the native sound witness of music 12 shows after a stop) at once but goes on fading in the background until it is silent
        Assert.Equal(0, rig.Sound.Device.SequenceStatus(0));
    }

    [Fact]
    public void TheStoppedSequenceFinishesItsFadeInTheBackgroundAndThenLetsGo()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        rig.Session.World.Music(1);
        rig.Sound.Device.Tick(2000);
        var volumes = rig.Midi.Sent.Count(m => (m.Status & 0xF0) == 0xB0 && m.Data1 == 7);
        Assert.True(volumes > 0);
        rig.Session.World.Music(3);
        var before = rig.Midi.Sent.Count;
        rig.Sound.Device.Tick(1000);
        // the faded sequence's channels still change volume while the new one starts up
        Assert.True(rig.Midi.Sent.Count > before);
        rig.Sound.Device.Tick(6000);
        // after the five seconds the old sequence is silent and let go (the loader released its handle, sub_45A12); the new one plays on
        Assert.Null(rig.Sound.Device.Player(0));
        Assert.Equal([1], rig.Sound.Device.Handles);
        Assert.True(rig.Sound.Device.Player(1)!.Playing);
    }

    // ---- GitHub issue #12: the title's music went on under the arena scene and into the game

    // the game's resources for three music slots, each an unending loop of one held note on a channel of its own (synthetic sequences, no game bytes)
    private sealed class LoopingMusic : ISoundResources
    {
        public static readonly Dictionary<int, int> Channels = new() { [17] = 0, [27] = 1, [2] = 2 };

        public byte[]? Read(string type, int id)
        {
            if (type != "GSEQ" || !Channels.TryGetValue(id, out var channel))
            {
                return null;
            }
            // controller 7 = 100, FOR (unending), the note held 120 ticks (always one sounding), 120 ticks later NEXT, the end of the track
            byte[] events = [(byte)(0xB0 | channel), 7, 100, (byte)(0xB0 | channel), XmidiEvent.ForLoop, 0, (byte)(0x90 | channel), (byte)(60 + channel), 100, 120,
                120, (byte)(0xB0 | channel), XmidiEvent.NextLoop, 127, 0xFF, 0x2F, 0x00];
            return Iff("FORM", [.. "XMID"u8, .. Iff("EVNT", events)]);
        }

        private static byte[] Iff(string id, byte[] body) =>
            [.. System.Text.Encoding.ASCII.GetBytes(id), (byte)(body.Length >> 24), (byte)(body.Length >> 16), (byte)(body.Length >> 8), (byte)body.Length, .. body,
                .. body.Length % 2 == 1 ? new byte[] { 0 } : []];
    }

    // orig: sub_46402 exe 0x3B802 (the movie's music cue, op 0x64: the arena scene 9 starts music 27 over the title's 17) loads with sub_43644 exe 0x38A44, whose first step
    // is the release sub_45A12 exe 0x3AE12: AIL_stop_sequence on the held sequence while it plays, then AIL_release_sequence_handle. The device's loader left the held
    // sequence playing, so the title's music, with no handle the rules knew, played on under the scene's cue and every music after it
    [Fact]
    public void AMusicCueStopsTheMusicPlayingAndAfterTheNextChangeNoOldSequenceSends()
    {
        var rows = new byte[3 * 28];
        foreach (var slot in LoopingMusic.Channels.Keys)
        {
            (rows[3 * slot], rows[3 * slot + 1], rows[3 * slot + 2]) = ((byte)slot, 1, 4);
        }
        var data = new SoundData(new SoundTable(), [], rows);
        var midi = new Port();
        var device = new SdlSoundDevice(new LoopingMusic(), new Pcm(), midi, data);
        var engine = new SoundEngine(data.Table, device, new MusicDriver { TrackLimits = data.TrackLimits }) { DriverStarted = true };
        device.Bind(engine);
        engine.Info.Type = 4;
        engine.SetSoundMode(4);
        engine.SetMusicVolume(100);
        List<(int Status, int Data1, int Data2)> On(int channel, int from, int to = int.MaxValue) =>
            [.. midi.Sent.Take(Math.Min(to, midi.Sent.Count)).Skip(from).Where(m => (m.Status & 0x0F) == channel)];

        // the title's music 17 (sub_45F75 from the title)
        engine.PlayMusic(SdlSound.MusicTransition, 17);
        device.Tick(6000);
        Assert.Contains(On(0, 0), m => m == (0x90, 60, 100));

        // the arena scene's music cue 27 (Movie.StartMusicCue -> sub_46402): the title's held note ends at once, and the title sends nothing more
        var cue = midi.Sent.Count;
        engine.StartMusic(27);
        var loaded = midi.Sent.Count;
        Assert.Equal([(0x80, 60, 0)], On(0, cue, loaded));
        Assert.Single(device.Handles);
        device.Tick(3000);
        Assert.Contains(On(1, loaded), m => m == (0x91, 61, 100));

        // the scene's fade to silence (op 0x66) and the region's arrival music 2 (sub_6BE8E -> sub_45F75; the tests' counter answers at once): the cue fades out in the
        // background and lets go; afterwards only the arrival's channel sends
        engine.FadeMusic(8000, SdlSound.SceneFadeOut);
        engine.PlayMusic(SdlSound.MusicTransition, 2);
        device.Tick(8000);
        var settled = midi.Sent.Count;
        device.Tick(10000);
        Assert.Empty(On(0, loaded));
        Assert.Empty(On(1, settled));
        Assert.Contains(On(2, settled), m => m == (0x92, 62, 100));
        Assert.Single(device.Handles);
        // every note the title and the cue started has ended
        foreach (var channel in new[] { 0, 1 })
        {
            var sent = On(channel, 0);
            Assert.Equal(sent.Count(m => (m.Status & 0xF0) == 0x90 && m.Data2 > 0), sent.Count(m => (m.Status & 0xF0) == 0x80));
        }
    }

    [Fact]
    public void ATrackTheScriptsQueueBranchesTheMusicAtItsNextLoopEnd()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var world = rig.Session.World;
        rig.Session.World.Music(1);
        rig.Sound.ServiceQueue();
        // StartMusic queued nothing (the track of a start is 1 by the mirror only); a Request 16 for track 3 queues it
        world.Engine.Music.Request(3);
        Assert.Equal(3, world.Engine.Music.Driver.QueuedTrack);
        Assert.Equal(0, world.Engine.Music.Driver.QueueStarted);
        rig.Sound.ServiceQueue();
        // The recorded cinematics and sound: the service only publishes the track (control-table entry 0); the sequence's own 115/0 + 119/0 trigger takes the branch, notes it started and clears the queue
        Assert.Equal(0, world.Engine.Music.Driver.QueueStarted);
        var player = rig.Sound.Device.Player(0)!;
        rig.Sound.Device.Tick(70_000);
        Assert.Equal(1, world.Engine.Music.Driver.QueueStarted);
        Assert.Equal(0, world.Engine.Music.Driver.QueuedTrack);
        Assert.Equal(3, world.Engine.Music.Driver.QueueMirror);
        // the cells the original's callback left after a Request 16 for track 3 (controls.json: pending track 0, flag 1, selector 3, transition count 127)
        Assert.Equal(127, world.Engine.Music.Driver.QueuePending);
        Assert.True(player.Playing);
        Assert.True(player.Now > 7733);
    }

    [Fact]
    public void TheCombatHostsSoundAndMusicCallsReachTheEngineAndKeepTheMusicByteInStep()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var world = rig.Session.World;
        var window = new RecordingCombatHost();
        world.CombatHost = window;
        rig.Sound.RouteCombat();
        rig.Sound.RouteCombat();
        // wrapped once, the window's own calls still reach the window
        world.CombatHost.Message("hello");
        world.CombatHost.Redraw();
        Assert.Equal(new[] { "message hello", "redraw" }, window.Calls);
        world.CombatHost.Sound(1);
        Assert.Single(rig.Pcm.Played);
        // the combat start raises the music volume by 15 (sub_61787: 3931:02AE + 0xF into sub_45D1A) and the end lowers it by 15
        rig.Sound.Engine.SetMusicVolume(60);
        rig.Sound.RouteCombat();
        world.CombatHost.Music(world.CombatState.MusicByte + 0x0F);
        Assert.Equal(75, rig.Sound.Engine.MusicVolume);
        world.CombatHost.Music(world.CombatState.MusicByte - 0x0F);
        Assert.Equal(60, rig.Sound.Engine.MusicVolume);
    }

    private sealed class RecordingCombatHost : ICombatHost
    {
        public List<string> Calls { get; } = [];
        public void Pump() => Calls.Add("pump");
        public void Redraw() => Calls.Add("redraw");
        public void CenterOn(int actor) => Calls.Add("center");
        public int Menu(string title, IReadOnlyList<string> options) => 0;
        public void Message(string text) => Calls.Add($"message {text}");
        public void Sound(int id) => Calls.Add("sound");
        public void Music(int id) => Calls.Add("music");
    }

    [Fact]
    public void TheAnimationPassAndThePowerPresentationReachTheEngineToo()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        rig.Session.Update.Host.PlaySound(1);
        Assert.Single(rig.Pcm.Played);
        rig.Session.Update.Host.PlaySound(0xFF);
        Assert.Single(rig.Pcm.Played);
        rig.Calls.Calls.Clear();
        rig.Pcm.Playing = false;
        // connecting again replaces the engine: one per session at a time, the old one is disposed
        var second = rig.Session.ConnectSound(SdlSoundOutputs.Silent(rig.Session.Folder), audioThread: false);
        Assert.Same(second, rig.Session.Sound);
        Assert.NotSame(rig.Sound, second);
        // the animation pass's sounds now reach the new engine
        rig.Session.Update.Host.PlaySound(1);
        Assert.Equal(1, second.Engine.LoadedSound);
        Assert.Single(rig.Pcm.Played);
    }

    [Fact]
    public void LoadingASavedGameFromTheTitleReleasesTheTitlesSoundFirst()
    {
        // issue #7: the title's session kept its sound playing while the loaded game connected its own, so the title music went on under the region's
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var title = rig.Sound;
        var disposedWhenOpened = false;
        var opened = AppCommand.OpenLoaded(title, () =>
        {
            disposedWhenOpened = title.Disposed;
            return rig.Session;
        });
        Assert.Same(rig.Session, opened);
        Assert.True(disposedWhenOpened);
        // the title's owner releases it again at the end of the title loop: nothing happens the second time
        title.Dispose();
        Assert.True(title.Disposed);
    }

    [Fact]
    public void TheCinematicPlayersMusicRampsAreTheEnginesFadeAndItsScenesUseTheSessionsEngine()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        if (!SDL_Init(InitVideo))
        {
            output.WriteLine("NOT REPLAYABLE: SDL does not start");
            return;
        }
        using var gui = new GuiSession(rig.Session.Folder, visible: false);
        var movies = rig.Session.ConnectMovies(gui);
        rig.Session.World.Music(1);
        rig.Calls.Calls.Clear();
        // movie operation 0x66 / 0x65 -> IMovieHost.FadeSequence(ms, mode) -> sub_45E3D: mode 0x33 ramps down to silence, 0x32 drops to silence and ramps up to the music volume
        movies.Host.FadeSequence(2000, 0x33);
        Assert.Equal(new[] { "status 0 = 1", "volume 0 0 2000" }, rig.Calls.Calls);
        rig.Calls.Calls.Clear();
        movies.Host.FadeSequence(1500, 0x32);
        Assert.Equal(new[] { "status 0 = 1", "volume 0 0 0", "volume 0 100 1500" }, rig.Calls.Calls);
    }

    [Fact]
    public void TheEngineStartsAsTheHostConfiguresTheDevice()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var engine = rig.Sound.Engine;
        Assert.Equal(1, engine.Info.Flags);
        Assert.Equal(4, engine.Info.Type);
        Assert.Equal(0, engine.Info.SequenceMode);
        Assert.Equal(4, engine.Music.DeviceState);
        Assert.Equal(0x78, engine.Music.DeviceDescriptor);
        Assert.Equal(100, engine.MusicVolume);
        Assert.Equal(SoundEngine.NoSequence, engine.ActiveSequence);
        Assert.Same(rig.Session.World.Engine.Music.Driver, engine.Music);
        Assert.Equal((byte)0x3F, rig.Sound.Settings.EffectsVolume);
        Assert.Equal(92, engine.Music.TrackLimits.Length);
    }

    [Fact]
    public void ThePcmConversionAppliesVolumeAndBalanceAndResamplesTo44100()
    {
        var clip = new PcmClip([0x80, 0xC0, 0x80, 0x40], 8000);
        var centre = SdlPcmOutput.Convert(clip, 127, 64);
        Assert.Equal(4 * 44100 / 8000 * 2, centre.Length);
        Assert.Equal(0, centre[0]);
        Assert.Equal(centre[^2], centre[^1]);
        var peak = centre.Max(s => (int)s);
        Assert.InRange(peak, 12000, 16500);
        var left = SdlPcmOutput.Convert(clip, 127, 0);
        Assert.Equal(0, left.Where((_, i) => i % 2 == 1).Max(s => (int)Math.Abs(s)));
        Assert.InRange(left.Where((_, i) => i % 2 == 0).Max(s => (int)s), 12000, 16500);
        var quiet = SdlPcmOutput.Convert(clip, 64, 64);
        Assert.InRange(quiet.Max(s => (int)s), 6000, 8300);
        Assert.Empty(SdlPcmOutput.Convert(new PcmClip([], 8000), 127, 64));
    }
}

/// <summary>The real SDL audio device (needs an audio device, or SDL's dummy driver; otherwise the test writes NOT REPLAYABLE).</summary>
[Collection(SdlCollection.Name)]
public sealed class SdlAudioDeviceTests(ITestOutputHelper output)
{
    [Fact]
    public void TheDeviceTakesAQueuedClipAndTheQueueEmptiesAsItPlays()
    {
        SdlPcmOutput? opened;
        string? error;
        try
        {
            opened = SdlPcmOutput.Open(out error);
        }
        catch (DllNotFoundException e)
        {
            (opened, error) = (null, e.Message);
        }
        using var pcm = opened;
        if (pcm is null)
        {
            output.WriteLine($"NOT REPLAYABLE: no SDL audio device ({error})");
            return;
        }
        // 0.4 s of a quiet 440 Hz tone at 8000 Hz
        var clip = new PcmClip(Enumerable.Range(0, 3200).Select(i => (byte)(128 + 40 * Math.Sin(2 * Math.PI * 440 * i / 8000))).ToArray(), 8000);
        Assert.False(pcm.Playing);
        pcm.Play(clip, 60, 64);
        Assert.True(pcm.Playing);
        Assert.True(pcm.Queued > 0);
        var deadline = Environment.TickCount64 + 3000;
        while (pcm.Playing && Environment.TickCount64 < deadline)
        {
            Thread.Sleep(10);
        }
        Assert.False(pcm.Playing);
        pcm.Play(clip, 60, 64);
        pcm.Stop();
        Assert.False(pcm.Playing);
    }
}
