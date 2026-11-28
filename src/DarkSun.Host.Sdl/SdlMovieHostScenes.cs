using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Core.Audio;
using DarkSun.Core.Cinematics;
using DarkSun.Core.World;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;
using DarkSun.Presentation.Gui.Interface;

namespace DarkSun.Host.Sdl;

/// <summary>
/// The story scenes of the game on the GUI stack: the display and file work <see cref="StoryScenes"/> asks of its host (the screen mode of a scene, the cinematic file CINE.GFF, the
/// scenes played by the cinematic player, the screen fades, the full-screen pictures), over the player's SDL machine (<see cref="SdlMovieHost"/>) and the stack's surfaces.
/// </summary>
// orig: the calls sub_60FBE exe 0x568BE makes (IStoryScenesHost names each with its offset); the player is overlay 204 and its operation overlays, composed here as the original's jump
// table (MovieOperations) fills them
// DIVERGENCE: the mode change sub_60B90 / sub_60CF5 only frees and rebuilds the DOS memory the interface held (the visible object table goes to a file and back, the surfaces are given
// back, the sound timer stops): the stack keeps its surfaces, so a scene's mode stops the colour cycles and keeps the palette registers and the cycle table, and leaving it puts them
// back; the page the world was on is redrawn by the world's next frame. The window is the stack's; a hidden window plays no scenes (nobody could watch them)
internal sealed class SdlStoryScenesHost : IStoryScenesHost
{
    private static readonly GffTag Cmat = GffTag.Parse("CMAT");

    private readonly GuiStack _stack;
    private readonly VgaDac _dac;
    private readonly PaletteCycles _cycles;
    private readonly string _folder;
    private readonly Action<string> _log;
    private readonly ScreenFades _fades;
    private GffArchive? _cine;
    private PaletteCycleSlot[]? _savedCycles;
    private byte[]? _savedPalette;
    private byte[]? _savedPage;
    private byte[]? _still;

    private SdlStoryScenesHost(GuiStack stack, VgaDac dac, PaletteCycles cycles, string folder, Action<string> log, SdlMovieHost host, Movie movie, MovieState state, SdlMovieVideo video)
    {
        (_stack, _dac, _cycles, _folder, _log) = (stack, dac, cycles, folder, log);
        (Host, Movie, State, Video) = (host, movie, state, video);
        _fades = new ScreenFades(stack.Surfaces, stack.Canvases, stack.Painter, new RetracePalette(dac, host));
    }

    /// <summary>The player's machine (timer, keyboard, palette, pages).</summary>
    public SdlMovieHost Host { get; }

    /// <summary>The cinematic player.</summary>
    public Movie Movie { get; }

    /// <summary>The player's data.</summary>
    public MovieState State { get; }

    /// <summary>The surfaces the effects copy between.</summary>
    public SdlMovieVideo Video { get; }

    /// <summary>Whether the cinematics are switched on.</summary>
    // orig: word DS:1162, 1 in the data segment and cleared by the command-line switch -m (the table of `_main` at exe 0x1A961: the handler of 'm'); DIVERGENCE: the SDL host switches it off for a hidden window
    public bool Enabled { get; set; }

    /// <summary>Whether the opening cinematic plays when the program starts.</summary>
    // orig: word DS:1160, 1 in the data segment and cleared by the switch -i, which `_main` honours only after the debug switch -k set DS:11B0 (sub_6AA78 exe 0x60CF8 tests both words)
    public bool IntroEnabled { get; set; } = true;

    /// <summary>Whether the player closed the window during a scene.</summary>
    public bool QuitRequested => Host.QuitRequested;

    /// <summary>
    /// Composes the story scenes over a stack.
    /// </summary>
    /// <param name="stack">the GUI stack whose pages and surfaces the scenes draw on</param>
    /// <param name="dac">the palette registers</param>
    /// <param name="cycles">the game's palette colour-cycle table</param>
    /// <param name="shell">the clock, the window and its events</param>
    /// <param name="folder">the game folder (CINE.GFF is read)</param>
    /// <param name="sound">the sound rules the scripts' music and sound cues call; none gives the player a silent device of its own</param>
    /// <param name="log">where the notes go</param>
    /// <param name="enabled">whether the cinematics are on</param>
    public static SdlStoryScenesHost Create(GuiStack stack, VgaDac dac, PaletteCycles cycles, IMovieShell shell, string folder, SoundEngine? sound, Action<string>? log, bool enabled)
    {
        var state = new MovieState();
        var host = new SdlMovieHost(state, stack, dac, cycles, shell);
        var video = new SdlMovieVideo(stack);
        // DIVERGENCE: until the sound host connects its engine the player's music and sound cues run on a silent device (the engine's state still changes)
        var movie = new Movie(state, host, sound ?? new SoundEngine(new SoundTable(), new SilentSoundDevice(), new MusicDriver()));
        var transition = new Transition(new TransitionState(), video, new SdlLineTracer(), movie);
        MovieOperations.Install(movie, transition, new MovieTransition(movie, video, host), new MovieScene(movie, video, host));
        host.TimerTick = movie.PumpColorCycle;
        host.RolandSequences = () => sound?.Info.Type == SoundEngine.RolandDeviceType;
        // the start-music operation also starts the clock the movie runs on (the sequence's callbacks); the operation itself is the player's
        var startMusic = movie.Operations[0x64]!.Value;
        movie.Operations[0x64] = startMusic with
        {
            Handler = () =>
            {
                var answer = startMusic.Handler();
                host.MusicStarted(state.MusicCue);
                return answer;
            },
        };
        var note = log ?? (_ => { });
        host.Log = note;
        return new SdlStoryScenesHost(stack, dac, cycles, folder, note, host, movie, state, video) { Enabled = enabled };
    }

    // ---------------------------------------------------------------- the screen mode of a scene

    /// <inheritdoc />
    // orig: sub_60B90 exe 0x56490 (the colour cycles stop, sub_333C7; the rest is the DOS memory)
    public bool EnterMode(int mode)
    {
        _savedCycles = new PaletteCycleSlot[PaletteCycles.SlotCount];
        for (var slot = 0; slot < _savedCycles.Length; slot++)
        {
            _savedCycles[slot] = _cycles[slot];
        }
        _savedPalette = _dac.Colors.ToArray();
        Host.StopColorCycles();
        return true;
    }

    /// <inheritdoc />
    // orig: sub_60CF5 exe 0x56595 (the reload of the interface and, for mode 0, the scene opening sub_277F3(1), which starts the scene's colour cycles again and shows the world's palette)
    public void LeaveMode(int again)
    {
        if (_savedCycles is { } slots)
        {
            for (var slot = 0; slot < slots.Length; slot++)
            {
                _cycles[slot] = slots[slot];
            }
        }
        if (_savedPalette is { } palette)
        {
            _dac.WriteRange(palette, 0, Palette.Colors);
        }
        (_savedCycles, _savedPalette) = (null, null);
        Host.Show();
    }

    // ---------------------------------------------------------------- the cinematic file and the player

    /// <inheritdoc />
    // orig: sub_6BBAD(0x53C, &handle, 0): the name at DS:053C is "CINE.GFF"
    public bool OpenSceneFile()
    {
        try
        {
            var path = Path.Combine(_folder, "CINE.GFF");
            if (_cine is null)
            {
                _cine = GameFiles.TryOpen(_folder, "CINE.GFF");
                if (_cine is null)
                {
                    _log($"{path}: the cinematic file is not in the game folder");
                    return false;
                }
            }
            Host.Archive = _cine;
            return true;
        }
        catch (Exception x) when (x is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _log($"CINE.GFF: {x.Message}");
            return false;
        }
    }

    /// <inheritdoc />
    // orig: sub_348B2(handle)
    public void CloseSceneFile() => Host.Archive = null;

    /// <inheritdoc />
    // orig: sub_98640(scene) exe 0x91D10 (Movie.Run: the scene is the ACF script's id; its stream is the BMA resource of the same id)
    // DIVERGENCE: a movie that cannot go on (a malformed frame, a divide error of the original's) ends the scene instead of the program
    public bool PlayScene(int scene)
    {
        try
        {
            return Movie.Run((uint)scene) == 1;
        }
        catch (Exception x) when (x is InvalidDataException or InvalidOperationException or DivideByZeroException or IndexOutOfRangeException or ArgumentException)
        {
            _log($"Scene {scene}: stopped: {x.Message} (error {Movie.LastError:X})");
            return false;
        }
    }

    /// <inheritdoc />
    // orig: sub_98C52 exe 0x92322 (Movie.Shutdown)
    public void EndPlayer()
    {
        Movie.Shutdown();
        Host.Show();
    }

    // ---------------------------------------------------------------- the screen

    /// <inheritdoc />
    // orig: sub_1DF23(1); sub_1DF23(0) exe 0x13323
    public void ClearPages()
    {
        Host.FillSurface(VideoPages.Hidden, 0);
        Host.FillSurface(VideoPages.Visible, 0);
        Host.Show();
    }

    /// <inheritdoc />
    // orig: sub_1DF23(1); sub_1E7EB(0) exe 0x13BEB (ScreenFades.FadeToColour); sub_1DF23(0)
    public void FadeToBlack()
    {
        Host.FillSurface(VideoPages.Hidden, 0);
        _fades.FadeToColour(VideoPages.Visible, 0);
        Host.FillSurface(VideoPages.Visible, 0);
        Host.Show();
    }

    /// <inheritdoc />
    // orig: sub_2932F; UNCERTAIN (see IStoryScenesHost.PrepareDisplay): not modelled, as the heap probes the Request 7 arm brackets its helper with
    public void PrepareDisplay()
    {
    }

    // ---------------------------------------------------------------- the full-screen pictures

    /// <inheritdoc />
    // orig: sub_27B2A, then sub_2849C (the scene suspended, the display held): the page and the palette the world had are kept and put back by ResumeScene
    public void HoldScene()
    {
        _savedPage = _stack.Screen.Pixels.ToArray();
        _savedPalette = _dac.Colors.ToArray();
    }

    /// <inheritdoc />
    // orig: vm_resource_read("CMAT", id), then "CPAL" id: vga_write_palette_range(palette, 0x1000000L), the 256 colours from colour 0
    public bool LoadStill(int id)
    {
        _still = _stack.Resources.Archive.ReadChunk(Cmat, id);
        if (_still is null)
        {
            return false;
        }
        if (_stack.Resources.Archive.ReadChunk(Palette.StillPaletteType, id) is { } palette)
        {
            Host.WritePalette(palette, 0, Palette.Colors);
        }
        return true;
    }

    /// <inheritdoc />
    // orig: gfx_draw_bitmap_checked(1, 0, bitmap, 0): frame 0 at the corner of the working page; sub_1E409(1L) exe 0x13809: ScreenFades.FadeIn(1, 0)
    public void ShowStill()
    {
        if (_still is not null)
        {
            Host.DrawBitmap(VideoPages.Hidden, 0, 0, 0, _still, 0);
            _fades.FadeIn(VideoPages.Hidden, VideoPages.Visible);
            Host.Show();
        }
        _still = null;
    }

    /// <inheritdoc />
    // orig: sub_70F38 exe 0x67948: that many vertical retraces
    public void Wait(int ticks) => Host.WaitRetraces(ticks);

    /// <inheritdoc />
    // orig: sub_27CC9, sub_284FD(1), sub_284BD(0): the world's page and palette come back
    public void ResumeScene()
    {
        if (_savedPage is { } page)
        {
            page.CopyTo(_stack.Screen.Pixels, 0);
        }
        if (_savedPalette is { } palette)
        {
            _dac.WriteRange(palette, 0, Palette.Colors);
        }
        (_savedPage, _savedPalette) = (null, null);
        Host.Show();
    }

    // the palette registers with the retrace wait of the screen fades: a fade step waits for the next 1/70 s, showing the page
    private sealed class RetracePalette(VgaDac dac, SdlMovieHost host) : IFadePalette
    {
        public (byte Red, byte Green, byte Blue) Read(int index) => dac.Read(index);

        public void Write(int index, byte red, byte green, byte blue) => dac.Write(index, red, green, blue);

        public void WaitRetrace() => host.WaitRetrace();
    }
}
