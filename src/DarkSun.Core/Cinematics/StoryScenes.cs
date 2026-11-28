using DarkSun.Core.World;

namespace DarkSun.Core.Cinematics;

/// <summary>
/// The display and file work the story scenes need: the screen mode of a scene, the cinematic file and its scripts, the still pictures. The player's script
/// interpreter is <see cref="Movie"/>; everything that touches the screen is the host's.
/// </summary>
// orig: the calls sub_60FBE exe 0x568BE makes; the mode change sub_60B90 exe 0x56490 and its undo sub_60CF5 exe 0x56595 (matching/auto/ovl_155) are the host's
// (replaced.csv: EnterMode, LeaveMode); tests: StoryScenesTests
public interface IStoryScenesHost
{
    /// <summary>Whether the cinematics are switched on.</summary>
    // orig: word DS:1162 (tested first by sub_60FBE and by sub_88637)
    bool Enabled { get; }

    /// <summary>Puts the screen into the mode the scenes play in: the colour cycles stop, the interface surfaces and buffers are given back, the page for the scenes is made.</summary>
    /// <param name="mode">0 or 1 (1 from the arena)</param>
    /// <returns>false when the mode cannot be entered (the original then restores the interface itself)</returns>
    // orig: sub_60B90 exe 0x56490 (a0): sub_333C7 (colour cycles off), sub_45ADE, sub_27EA1 when a0 is 0, sub_24321, the release of the interface surface DS:116C and the
    // frees of its buffers, the file open sub_6BBAD(0x466) and the sound setup; returns 1, or after a failed open restores (sub_242F9, sub_277F3(1) when a0 is 0) and returns 0
    bool EnterMode(int mode);

    /// <summary>Brings the interface back after the scenes: the buffers and surfaces are made again.</summary>
    /// <param name="again">1 when the scene was entered with mode 1</param>
    // orig: sub_60CF5 exe 0x56595 (a0): the reload of the interface resources and surfaces, ending with sub_277F3(1) when a0 is 0
    void LeaveMode(int again);

    /// <summary>Opens the file the cinematic scripts are read from.</summary>
    /// <returns>false when it does not open</returns>
    // orig: sub_6BBAD(0x53C, &handle, 0); the name is the string at DS:053C
    bool OpenSceneFile();

    /// <summary>Closes the scene file (also when it never opened).</summary>
    // orig: sub_348B2(handle)
    void CloseSceneFile();

    /// <summary>Plays one scene of the cinematic file.</summary>
    /// <param name="scene">the scene number (1 to 13)</param>
    /// <returns>false when the player reports a failure or the keyboard stops it</returns>
    // orig: sub_98640(scene) exe 0x91D10 (Movie.Run)
    bool PlayScene(int scene);

    /// <summary>Ends the player: its timer, colour cycles and buffers.</summary>
    // orig: sub_98C52 exe 0x92322 (Movie.Shutdown)
    void EndPlayer();

    /// <summary>Clears both screen pages to colour 0.</summary>
    // orig: sub_1DF23(1); sub_1DF23(0) exe 0x13323
    void ClearPages();

    /// <summary>Fades the screen to black: the working page is cleared, the visible page's colours are faded to colour 0, the visible page is cleared.</summary>
    // orig: sub_1DF23(1); sub_1E7EB(0) (ScreenFades.FadeToColour); sub_1DF23(0)
    void FadeToBlack();

    /// <summary>The display preparation that comes before the scenes of the finale.</summary>
    // orig: sub_2932F, called first by sub_277F3 as well; its result is ignored here
    // UNCERTAIN: what it does was not traced further (it takes no argument and is called at the start of screen changes)
    void PrepareDisplay();

    /// <summary>Suspends the running scene and holds the display for the still pictures.</summary>
    // orig: sub_27B2A, then sub_2849C
    void HoldScene();

    /// <summary>Loads a still picture and, when it has one, its palette (set at once); the picture stays for <see cref="ShowStill"/>.</summary>
    /// <param name="id">the resource id (200 or 300, the selector)</param>
    /// <returns>false when the picture's resource is not there</returns>
    // orig: vm_resource_read('TAMC' 0x54414D43, id) == 0; then 'CPAL' (0x4C415043, id) == 0 gives vga_write_palette_range(palette, 0x1000000L), freed
    bool LoadStill(int id);

    /// <summary>Draws the loaded still on the working page, fades it in onto the visible page and gives it back.</summary>
    // orig: gfx_draw_bitmap_checked(1, 0, bitmap, 0), sub_1E409(1L) (ScreenFades.FadeIn), sub_3FB3C(bitmap)
    void ShowStill();

    /// <summary>Waits.</summary>
    /// <param name="ticks">the original's count (1000)</param>
    // orig: sub_70F38 exe 0x67948 (replaced.csv: the host's frame pacing)
    void Wait(int ticks);

    /// <summary>Resumes the scene after the still pictures and redraws.</summary>
    // orig: sub_27CC9, sub_284FD(1), sub_284BD(0)
    void ResumeScene();
}

/// <summary>The story scenes: the opening cinematic, the arena's introduction, the cinematic before the final battle and the full-screen pictures.</summary>
/// <param name="host">the display and files</param>
/// <param name="world">the world whose scene the mode changes close and open again (sub_27EA1 on entering the mode 0, sub_277F3 on leaving it); none for a host that only shows</param>
// orig: sub_60FBE exe 0x568BE (no matching source file: the function sits in the night group of overlay 155, the unpublished byte-exact C reconstruction) and
// its wrapper sub_88637 exe 0x809F7; tests: StoryScenesTests
public sealed class StoryScenes(IStoryScenesHost host, GameWorld? world = null)
{
    /// <summary>The selector of the opening cinematic the front end starts the game with.</summary>
    public const int Opening = 0;

    /// <summary>The selector of the arena's introduction, played when the arena region opens.</summary>
    public const int Arena = 1;

    /// <summary>The selector of the closing cinematic.</summary>
    public const int Finale = 100;

    /// <summary>The selector of a full-screen picture (the other is <see cref="SecondPicture"/>).</summary>
    public const int Picture = 200;

    /// <summary>The selector of the other full-screen picture; it is shown as <see cref="Picture"/> is.</summary>
    public const int SecondPicture = 300;

    // the selector the wrapper passes with the cinematics off: no scene answers it
    private const int NoScenes = 1000;

    // how long a full-screen picture is held after it fades in
    private const int PictureHold = 1000;

    /// <summary>
    /// Plays the scenes of a selector: 0 the opening (scenes 1 to 8), 1 the arena (9 and 10), 100 the finale (11, 12, a fade to black, then 13), 200 and 300 a full-screen
    /// picture of that resource id with its palette, faded in and held. Nothing happens with the cinematics off.
    /// </summary>
    /// <param name="selector">the selector</param>
    // orig: sub_60FBE exe 0x568BE: DS:1162 off returns at once; case 0: no mode change, the scene file opens and scenes 1..8 play in order, the first one that fails
    // (the open or a scene returning 0) skips the rest, the last one's result is ignored; case 1: EnterMode(1) (failed: return with nothing done), the file, scenes 9
    // and 10 (the second's result is ignored); case 100: fade to black, sub_2932F, EnterMode(0) (failed: return), the file, scenes 11 and 12, a second fade to black,
    // scene 13; cases 200 and 300: the scene suspended and the display held, a fade to black, the picture of that id (when it exists: its palette, the drawing, the
    // fade in, a wait of 1000), a second fade to black, the scene resumed; any other selector does nothing. The tail of the first three: both pages cleared, the file
    // closed, the player ended and, for every selector but 0, the mode left (1 for case 1, else 0)
    // C: the tail runs after a failed open as well, with the handle still 0
    // UNVERIFIED: no original case; ported from the matched C of the function. The callers are the front end's start-up (selector 0 when DS:1160 is set, sub_6AA78) and
    // the region opening (selector 1 in region 42, sub_277F3); the other selectors come from the world's story requests through sub_88637.
    public void Show(int selector)
    {
        if (!host.Enabled)
        {
            return;
        }
        var again = 0;
        switch (selector)
        {
            case Opening:
                if (host.OpenSceneFile())
                {
                    PlayInOrder(1, 8);
                }
                break;
            case Arena:
                again = 1;
                if (!EnterScene(1))
                {
                    return;
                }
                if (host.OpenSceneFile() && host.PlayScene(9))
                {
                    host.PlayScene(10);
                }
                break;
            case Finale:
                host.FadeToBlack();
                host.PrepareDisplay();
                if (!EnterScene(0))
                {
                    return;
                }
                if (host.OpenSceneFile() && host.PlayScene(11) && host.PlayScene(12))
                {
                    host.FadeToBlack();
                    host.PlayScene(13);
                }
                break;
            case Picture:
            case SecondPicture:
                host.HoldScene();
                host.FadeToBlack();
                if (host.LoadStill(selector))
                {
                    host.ShowStill();
                    host.Wait(PictureHold);
                }
                host.FadeToBlack();
                host.ResumeScene();
                return;
            default:
                return;
        }
        host.ClearPages();
        host.CloseSceneFile();
        host.EndPlayer();
        if (selector != Opening)
        {
            LeaveScene(again);
        }
    }

    /// <summary>
    /// The controlled entry recorded-session records for a story scene: the original's own lifecycle around one <c>Movie.Run</c>, whatever the cinematics switch says
    /// (the recorder calls the routines directly).
    /// </summary>
    /// <param name="scene">the 32-bit scene / resource id (the recorder's low and high word)</param>
    /// <returns>whether <c>Movie.Run</c> played the scene (1); the teardown below ran either way</returns>
    // orig: cr15_scenes.play (the recorder (not published)): EnterMode(0) sub_60B90 exe 0x56490, OpenCINE sub_6BBAD exe 0x6205D, Movie.Run sub_98640 exe 0x91D10, then in a finally
    // ClearPage 1 and 0 (sub_1DF23 exe 0x13323), Close sub_348B2 exe 0x29CB2 (only when the file opened), Shutdown sub_98C52 exe 0x92322, LeaveMode(0) sub_60CF5 exe 0x565F5;
    // after LeaveMode's Timer.Start the recorder suspends the recreated world timer (Timer.Suspend sub_44347 exe 0x39747) so that no ticks are assigned
    // DIVERGENCE: the world timer is not a timer here: the world's clock (Engine.Animations.Clock) moves only through the frame clock, which a scene never runs, so the suspension is
    // the check below that the lifecycle left the clock where it was (the recorder checks the same of the native manual clock)
    public bool Play(uint scene)
    {
        var clock = world?.Engine.Animations.Clock;
        if (!EnterScene(0))
        {
            throw new InvalidOperationException("EnterMode refused mode 0");
        }
        var opened = false;
        var played = false;
        try
        {
            opened = host.OpenSceneFile();
            if (!opened)
            {
                throw new InvalidOperationException("the cinematic file did not open");
            }
            played = host.PlayScene(unchecked((int)scene));
        }
        finally
        {
            host.ClearPages();
            if (opened)
            {
                host.CloseSceneFile();
            }
            host.EndPlayer();
            LeaveScene(0);
        }
        if (world is not null && world.Engine.Animations.Clock != clock)
        {
            throw new InvalidOperationException("the scene lifecycle moved the world clock");
        }
        return played;
    }

    // orig: sub_60B90 exe 0x56490 (a0): for mode 0 the scene is torn down (sub_27EA1 exe 0x1D2A1, GameWorld.TearDownScene) before the surfaces go; a refused mode 0 (the file did
    // not open) restores the scene (sub_242F9, sub_277F3(1))
    private bool EnterScene(int mode)
    {
        if (mode == 0)
        {
            world?.TearDownScene();
        }
        if (host.EnterMode(mode))
        {
            return true;
        }
        if (mode == 0)
        {
            world?.Regions.OpenScene(true);
        }
        return false;
    }

    // orig: sub_60CF5 exe 0x56595 (a0) ends with the scene opening sub_277F3(1) exe 0x1CBF3 (RegionTransition.OpenScene, force fresh) when a0 is 0
    private void LeaveScene(int again)
    {
        host.LeaveMode(again);
        if (again == 0)
        {
            world?.Regions.OpenScene(true);
        }
    }

    /// <summary>
    /// The wrapper the world's story requests call: the scenes of the selector with the cinematics on; with them off the selector 1000 is passed, which does nothing
    /// either.
    /// </summary>
    /// <param name="selector">the selector</param>
    // orig: sub_88637 exe 0x809F7: DS:1162 tested, then sub_60FBE(a0), else sub_60FBE(0x3E8); both end at the same test inside sub_60FBE, so the wrapper is a
    // pass-through that keeps the selector the original would pass
    public void Request(int selector) => Show(host.Enabled ? selector : NoScenes);

    // scenes first..last in order; the first failing one stops the rest (the last one's result is not tested)
    private void PlayInOrder(int first, int last)
    {
        for (var scene = first; scene < last; scene++)
        {
            if (!host.PlayScene(scene))
            {
                return;
            }
        }
        host.PlayScene(last);
    }
}

/// <summary>A host with the cinematics off.</summary>
// C: the default; the SDL host installs SdlStoryScenesHost (GameSession.ConnectMovies, from AppCommand and WorldWindow.Attach)
public sealed class NullStoryScenesHost : IStoryScenesHost
{
    /// <summary>The one instance; the host keeps no state.</summary>
    public static NullStoryScenesHost Instance { get; } = new();

    /// <inheritdoc/>
    public bool Enabled => false;

    /// <inheritdoc/>
    public bool EnterMode(int mode) => false;

    /// <inheritdoc/>
    public void LeaveMode(int again)
    {
    }

    /// <inheritdoc/>
    public bool OpenSceneFile() => false;

    /// <inheritdoc/>
    public void CloseSceneFile()
    {
    }

    /// <inheritdoc/>
    public bool PlayScene(int scene) => false;

    /// <inheritdoc/>
    public void EndPlayer()
    {
    }

    /// <inheritdoc/>
    public void ClearPages()
    {
    }

    /// <inheritdoc/>
    public void FadeToBlack()
    {
    }

    /// <inheritdoc/>
    public void PrepareDisplay()
    {
    }

    /// <inheritdoc/>
    public void HoldScene()
    {
    }

    /// <inheritdoc/>
    public bool LoadStill(int id) => false;

    /// <inheritdoc/>
    public void ShowStill()
    {
    }

    /// <inheritdoc/>
    public void Wait(int ticks)
    {
    }

    /// <inheritdoc/>
    public void ResumeScene()
    {
    }
}
