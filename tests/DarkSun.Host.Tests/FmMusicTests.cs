using System.Diagnostics;
using DarkSun.Content;
using DarkSun.Core.Audio;
using DarkSun.Core.Audio.Fm;
using DarkSun.Host.Sdl;
using Xunit.Abstractions;

namespace DarkSun.Host.Tests;

/// <summary>
/// The FM music path on the player's game: the timbre file STDPATCH.AD, the General MIDI sequence chunks (GSEQ) the engine loads for the FM port too (the game ships no FM-specific chunk), the events they send the FM
/// port against the parsed sequence, the music setting, the wait for a fade, and a rendering to a WAV file under build/runtime to listen to (never committed). Needs the player's game;
/// otherwise a test writes NOT REPLAYABLE and returns.
/// </summary>
[Collection(SdlCollection.Name)]
public sealed class FmMusicTests(ITestOutputHelper output)
{
    private bool Game(out string folder)
    {
        folder = GameDirectory.Locate() ?? "";
        if (folder.Length == 0 || !File.Exists(Path.Combine(folder, "DSUN.EXE")) || FmTimbres.Open(folder) is null)
        {
            output.WriteLine("NOT REPLAYABLE: the player's game (with STDPATCH.AD) is not at hand");
            return false;
        }
        return true;
    }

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

    private sealed class Recording(IMidiPort inner) : IMidiPort
    {
        public List<(int Status, int Data1, int Data2)> Sent { get; } = [];

        public void Send(int status, int data1, int data2)
        {
            Sent.Add((status, data1, data2));
            inner.Send(status, data1, data2);
        }
    }

    private sealed class Pcm : IPcmOutput
    {
        public bool Playing => false;
        public void Play(PcmClip clip, int volume, int pan) { }
        public void Stop() { }
        public void Dispose() { }
    }

    private sealed record Rig(GameSession Session, SdlSound Sound, FmMidiPort Fm, Recording Port, string Folder) : IDisposable
    {
        public void Dispose() => Sound.Dispose();
    }

    private Rig? Open(bool realTime = false)
    {
        if (!Game(out var folder))
        {
            return null;
        }
        PlayCommand.SetFolder(folder);
        var session = GameSession.NewGame(folder, new NoText(), PlayCommand.MakeView, _ => { });
        var fm = new FmMidiPort(FmTimbres.Open(folder)!);
        var port = new Recording(fm);
        var sound = session.ConnectSound(new SdlSoundOutputs(GffSoundResources.Open(folder), new Pcm(), port, [], Fm: true, RealTime: realTime), audioThread: false);
        return new Rig(session, sound, fm, port, folder);
    }

    private static string MusicFolder()
    {
        // the checkout's build/runtime (found by walking up to CONTRIBUTING.md); captures there are pruned after seven days and never committed
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "CONTRIBUTING.md")))
        {
            root = root.Parent;
        }
        var folder = Path.Combine(root?.FullName ?? Path.GetTempPath(), "build", "runtime", "2026-11-20-music");
        Directory.CreateDirectory(folder);
        return folder;
    }

    [Fact]
    public void TheTimbreFileHoldsTheDocumentedBanksAndPercussion()
    {
        if (!Game(out var folder))
        {
            return;
        }
        var bank = FmTimbres.Open(folder)!;
        // 233 records: bank 0 patches 0..127, bank 1 patches 0..51, bank 127 (percussion) 53 notes
        Assert.Equal(233, bank.Count);
        Assert.All(Enumerable.Range(0, 128), patch => Assert.NotNull(bank.Find(0, patch)));
        Assert.All(Enumerable.Range(0, 128), patch => Assert.Equal(0, bank.Find(0, patch)!.Transpose));
        Assert.Equal(53, Enumerable.Range(0, 128).Count(note => bank.Find(127, note) is not null));
        // the first timbre is the byte pattern the file holds (checked against its hex: 00 21 8F F2 45 00 08 21 06 F2 76 00)
        var first = bank.Find(0, 0)!;
        Assert.Equal([0x21, 0x8F, 0xF2, 0x45, 0x00], first.Modulator);
        Assert.Equal(0x08, first.Feedback);
        Assert.Equal([0x21, 0x06, 0xF2, 0x76, 0x00], first.Carrier);
    }

    [Fact]
    public void TheGameShipsNoFmSequenceChunkSoTheFmPortPlaysTheGeneralMidiOnes()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var resources = GffSoundResources.Open(rig.Folder);
        var data = SoundTableLoader.FromExecutable(File.ReadAllBytes(Path.Combine(rig.Folder, "DSUN.EXE")));
        // sub_43644 asks for FSEQ only for device types 1 and 2; the archives hold none, and a GSEQ for every music slot the table can start
        var slots = Enumerable.Range(0, data.TrackLimits.Length / 3).Where(slot => (data.TrackLimits[slot * 3 + 1] & 4) != 0).ToList();
        Assert.NotEmpty(slots);
        Assert.All(slots, slot => Assert.Null(resources.Read("FSEQ", data.SequenceResource(slot))));
        var withGeneralMidi = slots.Count(slot => resources.Read("GSEQ", data.SequenceResource(slot)) is not null);
        output.WriteLine($"{slots.Count} startable slots, {withGeneralMidi} with a GSEQ chunk");
        Assert.True(withGeneralMidi >= 20);
        Assert.Equal(4, rig.Sound.Engine.Info.Type);
    }

    [Fact]
    public void TheFmPortReceivesTheEventsOfTheSequenceAsTheParsedChunkHoldsThem()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var data = SoundTableLoader.FromExecutable(File.ReadAllBytes(Path.Combine(rig.Folder, "DSUN.EXE")));
        var resources = GffSoundResources.Open(rig.Folder);
        var slot = Enumerable.Range(0, data.TrackLimits.Length / 3).First(s => (data.TrackLimits[s * 3 + 1] & 4) != 0 && resources.Read("GSEQ", data.SequenceResource(s)) is not null);
        var sequence = Xmidi.Parse(resources.Read("GSEQ", data.SequenceResource(slot))!)[0];
        rig.Session.World.Music(slot);
        for (var step = 0; step < 600; step++)
        {
            rig.Sound.Device.Tick(10);
        }
        // the channel messages of the sequence in order (note ons, programs, bends and the controllers that are not the sequencer's own or the volume the player scales), as many as
        // six seconds played: the port saw the same first dozen
        static bool Sounds(int status, int data1, int data2) =>
            (status & 0xF0) == 0x90 ? data2 != 0 : (status & 0xF0) is 0xC0 or 0xE0 || ((status & 0xF0) == 0xB0 && data1 is 114 or 11 or 10 or 1 or 91);
        var expected = sequence.Events.Where(e => Sounds(e.Status, e.Data1, e.Data2)).Take(12).Select(e => ((int)e.Status, (int)e.Data1)).ToList();
        var seen = rig.Port.Sent.Where(m => Sounds(m.Status, m.Data1, m.Data2)).Take(12).Select(m => (m.Status, m.Data1)).ToList();
        Assert.Equal(12, expected.Count);
        Assert.Equal(expected, seen);
        // the patch bank select reaches the FM port when the sequence has one (the General MIDI path never sends it)
        Assert.Equal(sequence.Events.Any(e => e.IsController(114)), rig.Port.Sent.Any(m => (m.Status & 0xF0) == 0xB0 && m.Data1 == 114));
        // and the chip is sounding
        Assert.Contains(Enumerable.Range(0, 9), rig.Fm.Chip.ChannelActive);
    }

    [Fact]
    public void EveryMusicSequenceOnlyNeedsTimbresTheFileHolds()
    {
        if (!Game(out var folder))
        {
            return;
        }
        var bank = FmTimbres.Open(folder)!;
        var resources = GffSoundResources.Open(folder);
        var data = SoundTableLoader.FromExecutable(File.ReadAllBytes(Path.Combine(folder, "DSUN.EXE")));
        var banks = new SortedSet<int>();
        var missing = new List<string>();
        foreach (var slot in Enumerable.Range(0, data.TrackLimits.Length / 3).Where(s => (data.TrackLimits[s * 3 + 1] & 4) != 0))
        {
            if (resources.Read("GSEQ", data.SequenceResource(slot)) is not { } chunk)
            {
                continue;
            }
            // the sequence's own timbre list and its program changes and bank selects, replayed as the port reads them
            var channelBank = new int[16];
            foreach (var e in Xmidi.Parse(chunk)[0].Events)
            {
                var channel = e.Status & 0x0F;
                if (e.IsController(114))
                {
                    channelBank[channel] = e.Data2;
                    banks.Add(e.Data2);
                }
                else if ((e.Status & 0xF0) == 0xC0 && channel != 9 && bank.Find(channelBank[channel], e.Data1) is null && bank.Find(0, e.Data1) is null)
                {
                    missing.Add($"slot {slot} patch {e.Data1}");
                }
                else if ((e.Status & 0xF0) == 0x90 && e.Data2 != 0 && channel == 9 && bank.Find(127, e.Data1) is null)
                {
                    missing.Add($"slot {slot} percussion {e.Data1}");
                }
            }
        }
        output.WriteLine($"patch banks selected: {string.Join(' ', banks)}; timbres missing: {string.Join(", ", missing.Distinct())}");
        Assert.Empty(missing);
    }

    [Fact]
    public void TheMusicSettingNamesTheSynthesizer()
    {
        Assert.Equal(MusicDevice.Auto, new HostSettings().MusicDevice);
        Assert.Equal(MusicDevice.Fm, new HostSettings().ApplyArguments(["--music-device", "fm"]).MusicDevice);
        Assert.Equal(MusicDevice.GeneralMidi, new HostSettings().ApplyArguments(["--music-device", "FM", "--music-device", "midi"]).MusicDevice);
        Assert.Equal(MusicDevice.Auto, new HostSettings().ApplyArguments(["--music-device", "fm", "--music-device", "auto"]).MusicDevice);
        // an unknown name leaves it alone
        Assert.Equal(MusicDevice.Fm, new HostSettings().ApplyArguments(["--music-device", "fm", "--music-device", "sc55"]).MusicDevice);
        var settings = new HostSettings();
        var warnings = new List<string>();
        settings.ApplyJson(System.Text.Json.JsonDocument.Parse("""{ "musicDevice": "fm" }""").RootElement, warnings);
        Assert.Equal(MusicDevice.Fm, settings.MusicDevice);
        Assert.Empty(warnings);
        settings.ApplyJson(System.Text.Json.JsonDocument.Parse("""{ "musicDevice": "sc55" }""").RootElement, warnings);
        Assert.Single(warnings);
        Assert.Equal(MusicDevice.Fm, settings.MusicDevice);
        // written back and read again
        var text = settings.ToJson();
        Assert.Contains("\"musicDevice\": \"fm\"", text);
        var again = new HostSettings();
        again.ApplyJson(System.Text.Json.JsonDocument.Parse(text).RootElement, []);
        Assert.Equal(MusicDevice.Fm, again.MusicDevice);
    }

    [Fact]
    public void ARealSessionWaitsForTheFadeTheOriginalPollsAndATestSessionDoesNot()
    {
        using var rig = Open(realTime: false);
        if (rig is null)
        {
            return;
        }
        var world = rig.Session.World;
        world.Music(1);
        var instant = Stopwatch.StartNew();
        rig.Sound.Engine.PlayMusic(400, 3);
        Assert.True(instant.ElapsedMilliseconds < 300, "a test session answers the counter at once");

        using var real = Open(realTime: true);
        real!.Session.World.Music(1);
        Assert.True(real.Sound.Device.WaitsForFades);
        var waited = Stopwatch.StartNew();
        real.Sound.Engine.PlayMusic(400, 3);
        // sub_45F75: the counter (sub_3750C adds ten a tick) is polled until it reaches the fade time, then the next music is loaded
        Assert.InRange(waited.ElapsedMilliseconds, 380, 1500);
        Assert.Equal(3, real.Session.World.Engine.Music.Driver.Transition);
    }

    /// <summary>
    /// A region's arrival music after a story scene that faded its music out (the arena's opening, movie operation 0x66): the change does not hold the black screen for the five-second
    /// fade-out; the next change waits again. (Play-test of 0.9.1: about seven seconds of black before the arena.)
    /// </summary>
    [Fact]
    public void TheMusicChangeAfterASceneFadedItsMusicOutDoesNotWait()
    {
        using var real = Open(realTime: true);
        if (real is null)
        {
            return;
        }
        real.Session.World.Music(1);
        real.Sound.SceneFade(8000, SdlSound.SceneFadeOut);
        Assert.True(real.Sound.SceneMusicFadingOut);
        var change = Stopwatch.StartNew();
        real.Sound.StartArrivalMusic(3);
        Assert.True(change.ElapsedMilliseconds < 1000, $"{change.ElapsedMilliseconds} ms: the change waited for the fade-out");
        Assert.Equal(3, real.Session.World.Engine.Music.Driver.Transition);
        Assert.True(real.Sound.Device.WaitsForFades);
        Assert.False(real.Sound.SceneMusicFadingOut);
    }

    [Fact]
    public void ThePiecesRenderToWaveFilesToListenTo()
    {
        using var rig = Open();
        if (rig is null)
        {
            return;
        }
        var data = SoundTableLoader.FromExecutable(File.ReadAllBytes(Path.Combine(rig.Folder, "DSUN.EXE")));
        var resources = GffSoundResources.Open(rig.Folder);
        var slots = Enumerable.Range(0, data.TrackLimits.Length / 3)
            .Where(s => (data.TrackLimits[s * 3 + 1] & 4) != 0 && resources.Read("GSEQ", data.SequenceResource(s)) is not null).Take(4).ToList();
        var folder = MusicFolder();
        foreach (var slot in slots)
        {
            using var each = Open()!;
            each.Session.World.Music(slot);
            var samples = new List<short>();
            var frames = new short[441 * 2];
            for (var step = 0; step < 2000; step++)
            {
                each.Sound.Device.Tick(10);
                each.Fm.Render(frames, 44100);
                samples.AddRange(frames);
            }
            var peak = samples.Max(s => Math.Abs((int)s));
            Assert.True(peak > 1000, $"music {slot} is audible");
            WriteWave(Path.Combine(folder, $"fm-music-{slot:D2}.wav"), samples);
            output.WriteLine($"music {slot}: 20 s, peak {peak}");
        }
    }

    private static void WriteWave(string path, List<short> samples)
    {
        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream);
        var bytes = samples.Count * 2;
        writer.Write("RIFF"u8);
        writer.Write(36 + bytes);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)2);
        writer.Write(44100);
        writer.Write(44100 * 4);
        writer.Write((short)4);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(bytes);
        foreach (var sample in samples)
        {
            writer.Write(sample);
        }
    }
}
