using System.Text.Json;
using DarkSun.Content;
using DarkSun.Core.Audio;
using DarkSun.Host.Sdl;
using Xunit.Abstractions;

namespace DarkSun.Host.Tests;

/// <summary>
/// The MT-32 music: the driver's setup and reverb messages against the recording of the original's MPU-401 (oracle/contracts/mt32/), the system exclusive path of the
/// XMIDI reader and player, the ROM folder rules, the settings, and on the player's game the LSEQ sequences the sound rules load for device type 3. With the player's MT-32 ROMs
/// (MT32_ROMS, DSUN_MT32_ROMS or the "mt32roms" key of dsun.local.json) a piece is rendered through mt32emu, measured and written as a WAV under build/runtime (never committed);
/// a test without the game or the ROMs writes NOT REPLAYABLE and returns.
/// </summary>
[Collection(SdlCollection.Name)]
public sealed class Mt32MusicTests(ITestOutputHelper output)
{
    /// <summary>An MT-32 that keeps what it was sent and renders silence.</summary>
    private sealed class RecordingSynth : IMt32Synth
    {
        public List<byte[]> Messages { get; } = [];

        public bool Disposed { get; private set; }

        public void PlayShort(uint message)
        {
            var status = (byte)message;
            var length = (status & 0xF0) is 0xC0 or 0xD0 ? 2 : 3;
            Messages.Add([.. new[] { status, (byte)(message >> 8), (byte)(message >> 16) }.Take(length)]);
        }

        public void PlaySystemExclusive(ReadOnlySpan<byte> message) => Messages.Add(message.ToArray());

        public void Render(Span<short> interleavedStereo) => interleavedStereo.Clear();

        public void Dispose() => Disposed = true;
    }

    private sealed class Pcm : IPcmOutput
    {
        public bool Playing => false;
        public void Play(PcmClip clip, int volume, int pan) { }
        public void Stop() { }
        public void Dispose() { }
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

    private static string Root()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "CONTRIBUTING.md")))
        {
            root = root.Parent;
        }
        return root?.FullName ?? throw new InvalidOperationException("No checkout above the test program.");
    }

    private static JsonElement Contract(string name) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(Root(), "oracle", "contracts", "mt32", name))).RootElement;

    private static string Hex(byte[] bytes) => Convert.ToHexStringLower(bytes);

    [Theory]
    [InlineData("setup-type4.json")]
    [InlineData("setup-type3.json")]
    public void TheDriverSetsTheModuleUpAsTheOriginalsDriverDid(string contract)
    {
        var recorded = Contract(contract).GetProperty("driver_setup").EnumerateArray().Select(e => e.GetString()!).ToList();
        var synth = new RecordingSynth();
        using var driver = new Mt32Driver(synth);
        Assert.Equal(recorded, Mt32Driver.SetupMessages().Select(Hex).ToList());
        Assert.Equal(recorded, synth.Messages.Select(Hex).ToList());
        Assert.Equal(["FF", "FF", "3F"], Contract(contract).GetProperty("mpu_commands").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public void TheReverbControllersBecomeTheModulesReverbParametersAndTheRestPassesThrough()
    {
        var synth = new RecordingSynth();
        using var driver = new Mt32Driver(synth);
        synth.Messages.Clear();
        driver.Send(0xB8, Mt32Driver.ReverbModeController, 1);
        driver.Send(0xB8, Mt32Driver.ReverbTimeController, 3);
        driver.Send(0xB8, Mt32Driver.ReverbLevelController, 4);
        driver.Send(0xB8, 7, 0x63);
        driver.Send(0xC3, 0x6E, 0);
        driver.Send(0x99, 0x45, 0x18);
        Assert.Equal(["f04110161210000101" + "6e" + "f7", "f04110161210000203" + "6b" + "f7", "f04110161210000304" + "69" + "f7", "b80763", "c36e", "994518"],
            synth.Messages.Select(Hex));
        // the native run with the MT-32's sequences: after the setup, every system exclusive message is one byte to the reverb mode, time or level, with a valid checksum
        var type3 = Contract("setup-type3.json");
        var later = type3.GetProperty("sysex").EnumerateArray().Where(e => !e.GetProperty("before_first_note").GetBoolean()).ToList();
        Assert.NotEmpty(later);
        Assert.All(later, e =>
        {
            Assert.Contains(e.GetProperty("address").GetString(), new[] { "100001", "100002", "100003" });
            Assert.Equal(1, e.GetProperty("data_length").GetInt32());
            Assert.True(e.GetProperty("checksum_valid").GetBoolean());
        });
        // and no reverb controller reached the wire as a controller
        Assert.DoesNotContain("B0 ctl 61", type3.GetProperty("setup_before_first_note").EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public void ADataSetMessageCarriesTheRolandChecksum()
    {
        Assert.Equal("f0411016127f00000100f7", Hex(Mt32Driver.DataSetMessage(0x7F0000, [1])));
        var message = Mt32Driver.DataSetMessage(0x10000D, [1, 2, 3, 4, 5, 6, 7, 8, 9]);
        Assert.Equal(0, message.AsSpan(5, message.Length - 6).ToArray().Sum(b => b) & 0x7F);
    }

    [Fact]
    public void ASystemExclusiveEventIsReadWholeAndSentInItsPlace()
    {
        // FORM XMID with an EVNT track: program change, a system exclusive event (F0, length 9, the bytes after F0), a note, the end of the track
        byte[] sysex = [0x41, 0x10, 0x16, 0x12, 0x10, 0x00, 0x01, 0x02, 0x6D, 0xF7];
        byte[] events = [0xC1, 0x05, 0x02, 0xF0, (byte)sysex.Length, .. sysex, 0x91, 0x3C, 0x40, 0x04, 0xFF, 0x2F, 0x00];
        var file = Iff("FORM", [.. "XMID"u8, .. Iff("EVNT", events)]);
        var sequence = Assert.Single(Xmidi.Parse(file));
        Assert.Equal(3, sequence.Events.Count);
        var exclusive = sequence.Events[1];
        Assert.Equal(0xF0, exclusive.Status);
        Assert.Equal(2, exclusive.Delay);
        Assert.Equal([0xF0, .. sysex], exclusive.Message);
        Assert.Equal(0x91, sequence.Events[2].Status);

        var synth = new RecordingSynth();
        using var driver = new Mt32Driver(synth);
        synth.Messages.Clear();
        var player = new XmidiPlayer(sequence, driver);
        player.Start();
        player.Advance(10);
        Assert.Equal(["c105", "f0" + Hex(sysex), "913c40", "813c00"], synth.Messages.Select(Hex));
    }

    private static byte[] Iff(string id, byte[] body) =>
        [.. System.Text.Encoding.ASCII.GetBytes(id), (byte)(body.Length >> 24), (byte)(body.Length >> 16), (byte)(body.Length >> 8), (byte)body.Length, .. body, .. body.Length % 2 == 1 ? new byte[] { 0 } : []];

    [Fact]
    public void TheRomsAreFoundByTheirNamesAnMt32PairFirst()
    {
        var folder = Path.Combine(Root(), "build", "tests", "mt32-roms-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(folder, "CM32L"));
            Assert.Null(Mt32Roms.Find(folder, out var none));
            Assert.Contains("no MT-32", none);
            File.WriteAllBytes(Path.Combine(folder, "CM32L", "cm32l_ctrl_1_02.rom"), []);
            File.WriteAllBytes(Path.Combine(folder, "CM32L", "cm32l_pcm.rom"), []);
            Assert.Equal("CM-32L", Mt32Roms.Find(folder, out _)!.Module);
            File.WriteAllBytes(Path.Combine(folder, "MT32_CONTROL.ROM"), []);
            Assert.Equal("CM-32L", Mt32Roms.Find(folder, out _)!.Module);    // a control ROM alone is no pair
            File.WriteAllBytes(Path.Combine(folder, "MT32_PCM.ROM"), []);
            var roms = Mt32Roms.Find(folder, out _)!;
            Assert.Equal("MT-32", roms.Module);
            Assert.EndsWith("MT32_CONTROL.ROM", roms.Control);
            Assert.EndsWith("MT32_PCM.ROM", roms.Pcm);
            // a folder named in the settings wins; the program's own MT32_ROMS is used when it holds a pair
            Assert.Equal(Path.GetFullPath(folder), Mt32Roms.Folder(folder));
            var program = Path.Combine(folder, "program");
            Directory.CreateDirectory(Path.Combine(program, Mt32Roms.FolderName, "MT32"));
            File.WriteAllBytes(Path.Combine(program, Mt32Roms.FolderName, "MT32", "mt32_ctrl_1_07.rom"), []);
            File.WriteAllBytes(Path.Combine(program, Mt32Roms.FolderName, "MT32", "mt32_pcm.rom"), []);
            if (Environment.GetEnvironmentVariable(Mt32Roms.FolderVariable) is not { Length: > 0 })
            {
                Assert.Equal(Path.Combine(program, Mt32Roms.FolderName), Mt32Roms.Folder(null, program));
            }
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void TheMusicSettingNamesTheMt32AndItsRomFolder()
    {
        Assert.Equal(MusicDevice.Mt32, new HostSettings().ApplyArguments(["--music-device", "MT32"]).MusicDevice);
        var settings = new HostSettings().ApplyArguments(["--music-device", "mt32", "--mt32-roms", "my-roms"]);
        Assert.Equal("my-roms", settings.Mt32Roms);
        var text = settings.ToJson();
        Assert.Contains("\"musicDevice\": \"mt32\"", text);
        var again = new HostSettings();
        var warnings = new List<string>();
        again.ApplyJson(JsonDocument.Parse(text).RootElement, warnings);
        Assert.Empty(warnings);
        Assert.Equal(MusicDevice.Mt32, again.MusicDevice);
        Assert.Equal("my-roms", again.Mt32Roms);
        Assert.DoesNotContain("mt32Roms", new HostSettings().ToJson());
        Assert.Equal("Roland MT-32 (no ROMs)", LauncherForm.DeviceLabel(MusicDevice.Mt32, Path.Combine(Root(), "build", "tests", "no-such-roms")));
        Assert.Equal("General MIDI", LauncherForm.DeviceLabel(MusicDevice.GeneralMidi, null));
    }

    private bool Game(out string folder)
    {
        folder = GameDirectory.Locate() ?? "";
        if (folder.Length == 0 || !File.Exists(Path.Combine(folder, "DSUN.EXE")))
        {
            output.WriteLine("NOT REPLAYABLE: the player's game is not at hand");
            return false;
        }
        return true;
    }

    [Fact]
    public void OnTheMt32TheSoundRulesLoadTheMt32SequencesAndCapTheMusicVolume()
    {
        if (!Game(out var folder))
        {
            return;
        }
        PlayCommand.SetFolder(folder);
        var session = GameSession.NewGame(folder, new NoText(), PlayCommand.MakeView, _ => { });
        var synth = new RecordingSynth();
        using var driver = new Mt32Driver(synth);
        using var sound = session.ConnectSound(new SdlSoundOutputs(GffSoundResources.Open(folder), new Pcm(), driver, [], Mt32: true), audioThread: false);
        Assert.Equal(SoundEngine.RolandDeviceType, sound.Engine.Info.Type);
        // the original's cap for device type 3: 90 (the session starts at 100)
        Assert.Equal(90, sound.Engine.MusicVolume);
        session.World.Music(1);
        sound.Device.RunTicks(120 * 20);
        var handle = Assert.Single(sound.Device.Handles);
        var player = sound.Device.Player(handle)!;
        var resources = GffSoundResources.Open(folder);
        var data = SoundTableLoader.FromExecutable(GameFiles.ReadExecutable(folder));
        var lseq = Xmidi.Parse(resources.Read("LSEQ", data.SequenceResource(1))!)[0];
        var gseq = Xmidi.Parse(resources.Read("GSEQ", data.SequenceResource(1))!)[0];
        Assert.Equal(lseq.Events, player.Sequence.Events);
        Assert.NotEqual(gseq.Events, player.Sequence.Events);
        var sent = synth.Messages.Skip(Mt32Driver.SetupMessages().Count).ToList();
        Assert.Contains(sent, m => m[0] == 0x90 + 9 || (m[0] & 0xF0) == 0x90);
        // the sequence's reverb controllers went out as reverb parameters, never as controllers 61..63
        Assert.DoesNotContain(sent, m => (m[0] & 0xF0) == 0xB0 && m[1] is >= 61 and <= 63);
        var reverb = sent.Where(m => m[0] == 0xF0).ToList();
        output.WriteLine($"{sent.Count} messages after the setup, {reverb.Count} reverb parameters");
        Assert.All(reverb, m => Assert.Equal("f041101612100", Hex(m)[..13]));
    }

    [Fact]
    public void WithThePlayersRomsTheMt32PlaysTheMusicAudibly()
    {
        if (!Game(out var folder))
        {
            return;
        }
        if (Mt32Roms.Find(Mt32Roms.Folder(null), out var why) is not { } roms)
        {
            output.WriteLine("NOT REPLAYABLE: " + why);
            return;
        }
        const int rate = SynthAudioOutput.Rate;
        var synth = Mt32Emulation.TryOpen(roms, rate, out var description);
        Assert.True(synth is not null, description);
        output.WriteLine("MT-32: " + description);
        using var driver = new Mt32Driver(synth!);
        var resources = GffSoundResources.Open(folder);
        var data = SoundTableLoader.FromExecutable(GameFiles.ReadExecutable(folder));
        var sequence = Xmidi.Parse(resources.Read("LSEQ", data.SequenceResource(1))!)[0];
        var player = new XmidiPlayer(sequence, driver);
        player.SetVolume(90, 0);
        player.Start();
        // twenty seconds at the driver's 120 services a second, rendered a service at a time
        var seconds = 20;
        var pcm = new short[rate * 2 * seconds];
        var chunk = new short[rate / 120 * 2];
        var silenceAtStart = new short[rate / 10 * 2];
        driver.Render(silenceAtStart);
        for (var at = 0; at + chunk.Length <= pcm.Length; at += chunk.Length)
        {
            player.Advance(1);
            driver.Render(chunk);
            chunk.CopyTo(pcm, at);
        }
        var rms = Math.Sqrt(pcm.Select(s => (double)s * s).Average()) / short.MaxValue;
        var peak = pcm.Max(s => Math.Abs((int)s)) / (double)short.MaxValue;
        var loudSeconds = Enumerable.Range(0, seconds).Count(s => Math.Sqrt(pcm.Skip(s * rate * 2).Take(rate * 2).Select(v => (double)v * v).Average()) / short.MaxValue > 0.01);
        var dbfs = 20 * Math.Log10(Math.Max(rms, 1e-9));
        output.WriteLine($"LSEQ 1 over {seconds} s: RMS {dbfs:F1} dBFS, peak {peak:F3}, {loudSeconds} seconds above -40 dBFS");
        var wav = Path.Combine(Root(), "build", "runtime", "2026-11-28-mt32", "lseq01-mt32.wav");
        Directory.CreateDirectory(Path.GetDirectoryName(wav)!);
        WriteWav(wav, pcm, rate);
        output.WriteLine("listen: " + wav);
        Assert.True(dbfs > -40, $"the music is too quiet: {dbfs:F1} dBFS");
        Assert.True(peak < 1.0, "the music clips");
        Assert.True(loudSeconds >= seconds - 2, $"only {loudSeconds} of {seconds} seconds sound");
    }

    private static void WriteWav(string path, short[] pcm, int rate)
    {
        using var w = new BinaryWriter(File.Create(path));
        w.Write("RIFF"u8);
        w.Write(36 + pcm.Length * 2);
        w.Write("WAVEfmt "u8);
        w.Write(16);
        w.Write((short)1);
        w.Write((short)2);
        w.Write(rate);
        w.Write(rate * 4);
        w.Write((short)4);
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(pcm.Length * 2);
        foreach (var s in pcm)
        {
            w.Write(s);
        }
    }
}
