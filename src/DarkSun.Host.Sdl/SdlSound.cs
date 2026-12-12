using DarkSun.Content;
using System.Diagnostics;
using DarkSun.Core.Audio;
using DarkSun.Core.Audio.Fm;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;

namespace DarkSun.Host.Sdl;

/// <summary>The outputs a session's sound plays through.</summary>
/// <param name="Resources">where the sound chunks are read from</param>
/// <param name="Pcm">the digital player</param>
/// <param name="Midi">the music synthesizer: a General MIDI port, the FM port when <paramref name="Fm"/> is set, the MT-32 driver when <paramref name="Mt32"/> is</param>
/// <param name="Notes">what could not be opened (shown by the caller)</param>
/// <param name="Fm">the music plays on the FM synthesizer (the same General MIDI sequences, GSEQ, with the game's own FM timbres), not on a General MIDI port</param>
/// <param name="SynthOutput">the audio device the FM synthesizer or the MT-32 renders to (null for a silent or test port)</param>
/// <param name="RealTime">a real session: the engine's wait for a music fade is a real wait</param>
/// <param name="Mt32">the music plays on an MT-32: the sound rules see device type 3 and the MT-32's own sequences (LSEQ) are played</param>
internal sealed record SdlSoundOutputs(ISoundResources Resources, IPcmOutput Pcm, IMidiPort Midi, IReadOnlyList<string> Notes, bool Fm = false, SynthAudioOutput? SynthOutput = null,
    bool RealTime = false, bool Mt32 = false)
{
    /// <summary>One line for the log: what plays the music (and the effects' device), so a report says where the sound went.</summary>
    public string Device { get; init; } = "";

    /// <summary>
    /// The installed game's sound resources, the SDL audio device and the music synthesizer the settings choose; a missing device is replaced by a silent one and noted.
    /// </summary>
    /// <param name="folder">the game folder</param>
    /// <param name="effects">false = the sound effects are silent by choice (the settings), no device is opened for them</param>
    /// <param name="music">false = the music is silent by choice (the settings), no synthesizer is opened</param>
    /// <param name="device">the music synthesizer: automatic (the MT-32 when the player's ROMs are there, else the Windows MIDI synthesizer on Windows and FM elsewhere),
    /// MT-32, General MIDI or FM</param>
    /// <param name="mt32Roms">the MT-32 ROM folder the settings name (null: the default of <see cref="Mt32Roms.Folder"/>)</param>
    public static SdlSoundOutputs Open(string folder, bool effects = true, bool music = true, MusicDevice device = MusicDevice.Auto, string? mt32Roms = null)
    {
        var notes = new List<string>();
        IPcmOutput pcm = !effects ? new SilentPcmOutput() : SdlPcmOutput.Open(out var error) ?? (IPcmOutput)new SilentPcmOutput();
        string Line(string music) => $"Sound: music on {music}; effects {(!effects ? "off (the settings)" : pcm is SilentPcmOutput ? "silent (no audio device)" : "on")}";
        if (effects && pcm is SilentPcmOutput)
        {
            notes.Add("No digital audio: the sound effects are silent.");
        }
        if (!music)
        {
            return new SdlSoundOutputs(GffSoundResources.Open(folder), pcm, new SilentMidiPort(), notes, RealTime: true) { Device = Line("off (the settings)") };
        }
        if (device is MusicDevice.Mt32 or MusicDevice.Auto)
        {
            if (OpenMt32(mt32Roms, out var reason) is { } mt32)
            {
                return new SdlSoundOutputs(GffSoundResources.Open(folder), pcm, mt32.Driver, notes, SynthOutput: mt32.Output, RealTime: true, Mt32: true) { Device = Line("the emulated MT-32") };
            }
            if (device == MusicDevice.Mt32)
            {
                // asked for and not there: the automatic choice plays instead, and the player is told why
                notes.Add($"No MT-32 ({reason}): the music plays on another synthesizer.");
                device = MusicDevice.Auto;
            }
        }
        IMidiPort? midi = null;
        if (device != MusicDevice.Fm)
        {
            midi = WinMidiPort.Open();
            if (midi is null && device == MusicDevice.GeneralMidi)
            {
                notes.Add("No MIDI synthesizer: the music is silent.");
                return new SdlSoundOutputs(GffSoundResources.Open(folder), pcm, new SilentMidiPort(), notes, RealTime: true) { Device = Line("none (no MIDI synthesizer)") };
            }
        }
        if (midi is not null)
        {
            return new SdlSoundOutputs(GffSoundResources.Open(folder), pcm, midi, notes, RealTime: true) { Device = Line($"Windows MIDI ({WinMidiPort.Devices()})") };
        }
        // the FM synthesizer: the game's own timbres (STDPATCH.AD) on an OPL2 chip emulation
        var timbres = FmTimbres.Open(folder);
        if (timbres is null)
        {
            notes.Add("STDPATCH.AD (the game's FM timbres) was not found: the music is silent.");
            return new SdlSoundOutputs(GffSoundResources.Open(folder), pcm, new SilentMidiPort(), notes, RealTime: true) { Device = Line("none (no FM timbres)") };
        }
        var port = new FmMidiPort(timbres);
        var output = SynthAudioOutput.Open(port, out var fmError);
        if (output is null)
        {
            notes.Add($"No audio device for the FM music ({fmError}): the music is silent.");
        }
        return new SdlSoundOutputs(GffSoundResources.Open(folder), pcm, port, notes, Fm: true, SynthOutput: output, RealTime: true) { Device = Line(output is null ? "none (no audio device for FM)" : "the FM synthesizer") };
    }

    /// <summary>The emulated MT-32 with the player's ROMs and its audio device; null (and why) when the ROMs, the library or the device are missing.</summary>
    private static (Mt32Driver Driver, SynthAudioOutput Output)? OpenMt32(string? romFolder, out string reason)
    {
        if (Mt32Roms.Find(Mt32Roms.Folder(romFolder), out reason) is not { } roms || Mt32Emulation.TryOpen(roms, SynthAudioOutput.Rate, out reason) is not { } synth)
        {
            return null;
        }
        var driver = new Mt32Driver(synth);
        if (SynthAudioOutput.Open(driver.Render, out var error) is not { } output)
        {
            driver.Dispose();
            reason = $"no audio device: {error}";
            return null;
        }
        return (driver, output);
    }

    /// <summary>Outputs that play nothing but answer every call (a hidden run).</summary>
    public static SdlSoundOutputs Silent(string folder) => new(GffSoundResources.Open(folder), new SilentPcmOutput(), new SilentMidiPort(), []);
}

/// <summary>
/// The sound of one game session: a <see cref="SoundEngine"/> over its world's music state and driver, the device behind it (<see cref="SdlSoundDevice"/>), the tables read from the
/// player's DSUN.EXE, and the routing of the game's sound calls to the engine. The audio thread advances the music and takes the driver's queued track.
/// </summary>
/// <remarks>
/// The calls that reach it: the Sound opcode (0x5D), the combat host's Sound, the power presentation's Sound and the animation pass's PlaySound all end in the sound gate sub_29C5F
/// and the engine's play request; the Music opcode (0x5F) starts the music transition sub_45F75 with 5000 milliseconds; the combat host's "Music" is the music volume setter
/// sub_45D1A (the combat start raises it by 15, the end lowers it by 15).
/// </remarks>
// orig: sub_29C5F exe 0x1F05F (the gate, SoundGate.Play) then sub_41C11 exe 0x37011 (SoundEngine.Play) with the long 0x17711770; the script handlers PlaySound exe 0xB33B (far 1A0A:0663)
// and PlayMusic exe 0xB351 (far 1A0A:0672 = sub_2A712 exe 0x1FB12, then sub_45F75 exe 0x3B375 with 5000); sub_61787 exe 0x57167 calls sub_45D1A with 3931:02AE + 0xF / - 0xF
// A sound whose sample cannot be loaded is skipped silently, as in the original (sub_4541F(0xB, 0x4006A) exits only for its second argument 0x69); a missing default music still ends the process there (SoundFatalException, Guard logs it).
// The music slot (3931:028C) the options window restarts when the music toggle changes is the region's: byte 0x2F of the RDAT block the region setup reads (MusicDriver.RegionMusic);
// the Music opcode does not write it.
internal sealed class SdlSound : IDisposable
{
    /// <summary>The loudest music volume the settings, the options window and the Music opcode allow.</summary>
    public const int MaxMusicVolume = 127;

    /// <summary>The music volume at the start of a game (DS:232E in the executable's image).</summary>
    public const int InitialMusicVolume = 100;

    /// <summary>The music volume a session starts with: <see cref="InitialMusicVolume"/> unless the settings name another (DIVERGENCE: the original always starts at DS:232E's 100).</summary>
    public static int StartingMusicVolume { get; set; } = InitialMusicVolume;

    /// <summary>The milliseconds the Music opcode's transition takes.</summary>
    public const int MusicTransition = 5000;

    private const int VoiceLimit = 8;
    private const int GeneralMidiType = 4;
    // orig: the device type 3 of the music loader sub_43644: the LSEQ sequences, the MT-32's (the installed SOUND.CFG says 4, the General MIDI ones, with the MT-32 driver)
    private const int RolandType = SoundEngine.RolandDeviceType;
    private const int DigitalFlag = 1;
    private const int BothOn = 4;

    private readonly GameWorld _world;
    private readonly SdlSoundOutputs _outputs;
    private readonly Action<string> _log;
    private readonly SoundGate _gate;
    private readonly Thread? _thread;
    private volatile bool _stop;

    private bool _disposed;

    /// <summary>Whether the sound was released (<see cref="Dispose"/>).</summary>
    internal bool Disposed => _disposed;

    /// <summary>Makes the sound of a session.</summary>
    /// <param name="world">the game whose music state and driver the sound rules share</param>
    /// <param name="data">the tables of the player's executable</param>
    /// <param name="outputs">where the sound plays</param>
    /// <param name="deviceId">the device id the rules compare with 0x71 and 0x68 (<see cref="SoundConfig.DeviceId"/>)</param>
    /// <param name="log">where a refused or failed sound is noted</param>
    /// <param name="audioThread">whether a thread advances the music (tests call <see cref="SdlSoundDevice.Tick"/> themselves)</param>
    /// <param name="wrap">puts a decorator between the engine and the device (the tests record the engine's calls with it)</param>
    public SdlSound(GameWorld world, SoundData data, SdlSoundOutputs outputs, int deviceId, Action<string> log, bool audioThread = true, Func<ISoundDevice, ISoundDevice>? wrap = null)
    {
        (_world, _outputs, _log) = (world, outputs, log);
        var music = world.Engine.Music;
        Device = new SdlSoundDevice(outputs.Resources, outputs.Pcm, outputs.Midi, data);
        Engine = new SoundEngine(data.Table, wrap?.Invoke(Device) ?? Device, music.Driver) { Substitutes = data.Substitutes, DriverStarted = true };
        Device.Bind(Engine);
        Device.WaitsForFades = outputs.RealTime;
        Device.WhileWaiting = outputs.RealTime ? PumpWindowEvents : null;
        Device.SequenceCallback += OnSequenceCallback;
        // the device descriptor DS:3D04 as the host fills it: digital samples, General MIDI sequences (also with the FM port: the game ships no FM-specific sequence chunk) or, on the MT-32,
        // the MT-32's sequences (type 3, which also caps the music volume at 90 as the original does), the digital voice independent of the sequences
        Engine.Info.Flags = DigitalFlag;
        Engine.Info.Type = (short)(outputs.Mt32 ? RolandType : GeneralMidiType);
        Engine.Info.VoiceLimit = VoiceLimit;
        Engine.Info.SequenceMode = 0;
        music.Driver.DeviceDescriptor = (short)deviceId;
        music.Driver.TrackLimits = data.TrackLimits;
        Engine.SetSoundMode(BothOn);
        Engine.SetMusicVolume(StartingMusicVolume);
        _gate = new SoundGate(music);
        Settings = new AudioSettings(Engine, music) { MusicSetting = 1, SoundSetting = 1, Volume = (byte)StartingMusicVolume, SliderPosition = (byte)StartingMusicVolume, EffectsVolume = 0x3F };
        if (audioThread)
        {
            _thread = new Thread(Run) { IsBackground = true, Name = "DarkSun audio" };
            _thread.Start();
        }
    }

    /// <summary>The sound rules of this session.</summary>
    public SoundEngine Engine { get; }

    /// <summary>The options window's audio settings over the engine, at the values of the executable's image.</summary>
    // orig: DS:11AA (the music toggle, 1), DS:232E (the music volume, 0x64), DS:232F (the effects volume, 0x3F), DS:2330 (the slider position, 0x64) in the image of the player's DSUN.EXE
    public AudioSettings Settings { get; }

    /// <summary>The device behind the rules.</summary>
    public SdlSoundDevice Device { get; }

    /// <summary>The notes about outputs that could not be opened.</summary>
    public IReadOnlyList<string> Notes => _outputs.Notes;

    /// <summary>Reads the tables from the game folder's DSUN.EXE and SOUND.CFG and makes the sound of a session.</summary>
    /// <param name="world">the game</param>
    /// <param name="folder">the installed game's folder</param>
    /// <param name="outputs">where it plays</param>
    /// <param name="log">where the notes go</param>
    /// <param name="audioThread">whether a thread advances the music</param>
    public static SdlSound Create(GameWorld world, string folder, SdlSoundOutputs outputs, Action<string> log, bool audioThread = true, Func<ISoundDevice, ISoundDevice>? wrap = null)
    {
        var data = SoundTableLoader.FromExecutable(GameFiles.ReadExecutable(folder));
        var deviceId = GameFiles.TryRead(folder, "SOUND.CFG") is { } config ? SoundConfig.DeviceId(config) : SoundConfig.DefaultDeviceId;
        return new SdlSound(world, data, outputs, deviceId, log, audioThread, wrap);
    }

    /// <summary>A sound effect asked for by id: through the gate (sound on, not 0xFF, effects on), then the engine's play request.</summary>
    // orig: sub_29C5F exe 0x1F05F: sub_41C11(sound, 0x17711770)
    public void Effect(int sound)
    {
        var id = (byte)sound;
        if (!_gate.Play(id))
        {
            return;
        }
        Guard($"sound {id}", () => Engine.Play(id, SoundEngine.DefaultVolume, SoundEngine.DefaultPan));
    }

    /// <summary>The Music opcode's start of a music: the transition of five seconds to the music of a slot.</summary>
    // orig: sub_45F75(5000, sound) exe 0x3B375 after sub_2A712's gate
    public void StartMusic(int sound)
    {
        Guard($"music {sound}", () => ChangeMusic(sound));
    }

    /// <summary>The music a region setup starts on arrival: the transition of five seconds to the region's music slot.</summary>
    // orig: sub_6BE8E exe 0x6233E, first step (sound on): "if (sub_455B4()) sub_455F9(); sub_45F75(0x1388, byte 3931:028C)"; sub_455B4 / sub_455F9 are the host's AIL status housekeeping
    // (replaced.csv: they decide no game rule), so only the transition start is done here; the gate DS:1162 is the caller's
    public void StartArrivalMusic(int slot) => Guard($"arrival music {slot}", () => ChangeMusic(slot));

    /// <summary>The fade mode of the player's music ramp that lowers the music to silence (sub_45E3D with 0x33, movie operation 0x66).</summary>
    internal const int SceneFadeOut = 0x33;

    /// <summary>A story scene has faded its music out (the player's ramp to silence) and no music change has come since.</summary>
    internal bool SceneMusicFadingOut { get; set; }

    /// <summary>The player's music ramp (movie operations 0x65 and 0x66): the engine's fade, noting a fade to silence for the next music change.</summary>
    public void SceneFade(int milliseconds, int mode)
    {
        Engine.FadeMusic(milliseconds, mode);
        SceneMusicFadingOut = mode == SceneFadeOut;
    }

    // the transition of five seconds to another music. orig: sub_45F75 fades the playing music out and polls the millisecond counter until the fade time has passed, with the screen as it is
    // and the game stopped. DIVERGENCE: after a story scene that faded its music out itself, the change does not wait for its fade-out (the old music goes on fading to silence in the
    // background, as when the counter answers at once): the arena's opening ends on a black screen, and the original's wait held it there five seconds longer while the region loaded (play-test
    // of 0.9.1: about seven seconds of black before the arena)
    private void ChangeMusic(int sound)
    {
        var waits = Device.WaitsForFades;
        if (SceneMusicFadingOut)
        {
            Device.WaitsForFades = false;
        }
        try
        {
            Engine.PlayMusic(MusicTransition, sound);
        }
        finally
        {
            Device.WaitsForFades = waits;
            SceneMusicFadingOut = false;
        }
    }

    /// <summary>The combat host's music call: the music volume (the combat start raises it by 15, the end lowers it by 15).</summary>
    // orig: sub_45D1A exe 0x3B11A (SoundEngine.SetMusicVolume); CombatState.MusicByte is the byte 3931:02AE the combat code adds to and subtracts from
    public void MusicVolume(int volume)
    {
        Engine.SetMusicVolume(volume);
        _world.CombatState.MusicByte = Engine.MusicVolume;
    }

    /// <summary>Makes the combat host's sound and music calls reach this sound: the world's combat host is wrapped (once; call again after the host is replaced).</summary>
    public void RouteCombat()
    {
        // the host in place is wrapped once; one this sound already wraps is left, one an earlier sound of the session wrapped is wrapped again for this
        if (_world.CombatHost is not SoundCombatHost { Owner: var owner } || owner != this)
        {
            _world.CombatHost = new SoundCombatHost(_world.CombatHost is SoundCombatHost old ? old.Inner : _world.CombatHost, this);
        }
        _world.CombatState.MusicByte = Engine.MusicVolume;
    }

    /// <summary>Makes the animation pass's sounds reach this sound.</summary>
    public void RouteUpdate(WorldUpdate update)
    {
        if (update.Host is not SoundUpdateHost { Owner: var owner } || owner != this)
        {
            update.Host = new SoundUpdateHost(update.Host is SoundUpdateHost old ? old.Inner : update.Host, this);
        }
    }

    /// <summary>Publishes the driver's queued track to the sequences' control table, where their indirect callbacks (controller 115, then 119) read it.</summary>
    // orig: Recorded-cinematic ail-driver.json / controls.json: the game's music sequences carry 115/0 before their 119/0 trigger events, so the callback value is control-table entry 0, which the driver
    // keeps at the queued track (DS:A37E; sub_461A0 exe 0x3B5A0 queues it); the branch itself is taken by the callback (OnSequenceCallback), at the sequence's own trigger, not here
    // orig: table entry 0 is DS:A37E: Recorded-cinematic shows the callback receiving the queued track 3, 186 BIOS ticks after the request; the native sound witness of music 12
    // (sweeps/music/music12-o3) has the callback's branch (AIL id 0xB5, called from exe 0x36AFB inside sub_41675) to marker 2 while the queued track was 2, and the
    // C# replay, which publishes the queued track before each service as this host's audio thread does, takes the same branch at the same music service
    public void ServiceQueue() => Device.SetControl(0, _world.Engine.Music.Driver.QueuedTrack);

    /// <summary>A music sequence's trigger callback: a queued track's value branches the sequence and notes the track as started.</summary>
    // orig: sub_41675 exe 0x36A73 (read from the executable's bytes): value 0x23 clears DS:A37E and sets DS:A3FD = 0x7F (the packet's transition count 127, MusicDriver.QueuePending); 0x7F stores 3931:02C9 and counts 3931:02C5 (the movie clock, XmidiCallbacks);
    // 0x7E sets 3931:02BF = 1; 0x24..0x4C stores 3931:02CB; 1..0x22 calls AIL branch (value) and sets 02BF = 0, 02C7 = 1 (pending flag), 02C8 = value (selector), then DS:A37E = 0 (pending track)
    // C: the cells 02BF, 02C9 and 02CB are not modelled: 02C9 and 02CB have no reader, and 02BF is read only in sequence mode 1, which the host never uses
    private void OnSequenceCallback(int handle, int value)
    {
        var driver = _world.Engine.Music.Driver;
        if (value is >= 1 and <= 0x22)
        {
            Device.Branch(handle, value);
            driver.QueueStarted = 1;
            driver.QueueMirror = (byte)value;
        }
        if (value is >= 1 and <= 0x23)
        {
            driver.QueuedTrack = 0;
            driver.QueuePending = 0x7F;
        }
    }

    /// <summary>Runs a sound call; a sound that cannot be loaded is noted and skipped.</summary>
    private void Guard(string what, Action call)
    {
        try
        {
            call();
        }
        catch (SoundFatalException x)
        {
            _log($"{what}: {x.Message} (code {x.Code})");
        }
    }

    // the wait for a music fade (sub_45F75) holds the game thread, as the original's does; the window keeps answering the system meanwhile
    private static void PumpWindowEvents() => SdlNative.SDL_PumpEvents();

    private void Run()
    {
        var clock = Stopwatch.StartNew();
        var last = clock.Elapsed.TotalMilliseconds;
        while (!_stop)
        {
            Thread.Sleep(5);
            var now = clock.Elapsed.TotalMilliseconds;
            ServiceQueue();
            Device.Tick(now - last);
            _outputs.SynthOutput?.Pump();
            last = now;
        }
    }

    public void Dispose()
    {
        // a second call (the title's sound is released before a loaded game connects its own, then again by its owner) does nothing
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _stop = true;
        _thread?.Join(200);
        _outputs.Pcm.Dispose();
        (_outputs.Midi as IDisposable)?.Dispose();
        _outputs.SynthOutput?.Dispose();
    }

    // the combat services with sound and music sent here
    private sealed class SoundCombatHost(ICombatHost inner, SdlSound sound) : ICombatHost
    {
        public ICombatHost Inner => inner;

        public SdlSound Owner => sound;

        public void Pump() => inner.Pump();

        public void Animate(int actor, int cycles) => inner.Animate(actor, cycles);

        public void Passes(int count) => inner.Passes(count);

        public void Missile(int missile, int target) => inner.Missile(missile, target);

        public void Redraw() => inner.Redraw();

        public void CenterOn(int actor) => inner.CenterOn(actor);

        public int Menu(string title, IReadOnlyList<string> options) => inner.Menu(title, options);

        public void Message(string text) => inner.Message(text);

        public void Sound(int id) => sound.Effect(id);

        public void Music(int id) => sound.MusicVolume(id);
    }

    // the animation pass's host with its sounds sent here
    private sealed class SoundUpdateHost(IWorldUpdateHost inner, SdlSound sound) : IWorldUpdateHost
    {
        public IWorldUpdateHost Inner => inner;

        public SdlSound Owner => sound;

        public void PlaySound(byte id) => sound.Effect(id);

        public void Introduced(int actor) => inner.Introduced(actor);

        public void HuntArrived(int tileX, int tileY) => inner.HuntArrived(tileX, tileY);

        public void Greeted(int actor, int target) => inner.Greeted(actor, target);

        public void Scrolled(int direction) => inner.Scrolled(direction);

        public void Changed(IReadOnlyList<UpdateRect> rectangles) => inner.Changed(rectangles);
    }
}
