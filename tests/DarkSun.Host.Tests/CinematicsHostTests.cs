using System.Security.Cryptography;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Core.Cinematics;
using DarkSun.Host.Sdl;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;
using Xunit.Abstractions;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Tests;

/// <summary>
/// The SDL side of the cinematics (SdlStoryScenesHost over the GUI stack: the player's clock, keyboard, palette, pages and the scene operations) played headless over the player's
/// CINE.GFF on a shell with a clock of its own, frame by frame; and the game's call sites of the story scenes reaching that host. Without the game folder there is nothing to play.
/// The page hashes are of the indexed pixels (the game's pictures are never stored).
/// </summary>
[Collection(SdlCollection.Name)]
public sealed class CinematicsHostTests(ITestOutputHelper output)
{
    private sealed class Rig
    {
        public required string Folder { get; init; }
        public required VgaDac Dac { get; init; }
        public required GuiStack Stack { get; init; }
        public required PaletteCycles Cycles { get; init; }
        public required ManualMovieShell Shell { get; init; }
        public required SdlStoryScenesHost Scenes { get; init; }
        public List<string> Log { get; } = [];
    }

    private Rig? Open()
    {
        var folder = GameDirectory.Locate();
        if (folder is null || !File.Exists(Path.Combine(folder, "CINE.GFF")) || !File.Exists(Path.Combine(folder, "RESOURCE.GFF")))
        {
            output.WriteLine("NOT REPLAYABLE: the player's game (CINE.GFF) is not at hand");
            return null;
        }
        var dac = new VgaDac();
        var stack = GuiStack.Create(GuiGameResources.Open(folder), new GuiStackOptions(Dac: dac));
        var cycles = new PaletteCycles();
        var shell = new ManualMovieShell();
        var log = new List<string>();
        var scenes = SdlStoryScenesHost.Create(stack, dac, cycles, shell, folder, null, log.Add, enabled: true);
        return new Rig { Folder = folder, Dac = dac, Stack = stack, Cycles = cycles, Shell = shell, Scenes = scenes };
    }

    private static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes))[..16];

    private static bool Play(Rig rig, int scene)
    {
        Assert.True(rig.Scenes.OpenSceneFile());
        var played = rig.Scenes.PlayScene(scene);
        rig.Scenes.CloseSceneFile();
        return played;
    }

    [Fact]
    public void TheMusicSequencesCarryTheCallbacksThatPaceTheMovies()
    {
        var folder = GameDirectory.Locate();
        if (folder is null || !File.Exists(Path.Combine(folder, "CINE.GFF")))
        {
            output.WriteLine("NOT REPLAYABLE: the player's game (CINE.GFF) is not at hand");
            return;
        }
        var cine = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "CINE.GFF")));
        // the callbacks with the value 127 (controller 119 only, the recorded cinematics and sound) of the four cues the scenes name, and the sequence lengths in 1/120 s units
        var expected = new Dictionary<int, (int Callbacks, double Length)> { [26] = (1024, 156300), [27] = (320, 40866.7), [28] = (544, 83816.7), [29] = (964, 153350) };
        foreach (var (cue, (callbacks, length)) in expected)
        {
            var timeline = XmidiCallbacks.Read(cine.ReadChunk(GffTag.Parse("GSEQ"), cue)!);
            Assert.NotNull(timeline);
            Assert.Equal(callbacks, timeline.Callbacks.Length);
            Assert.Equal(0, timeline.Callbacks[0]);
            Assert.Equal(length, timeline.Length, 0.1);
            Assert.True(timeline.Callbacks.Zip(timeline.Callbacks.Skip(1), (a, b) => b >= a).All(ascending => ascending));
            // the pace is about ten a second: the movies' frames and waits are counted in these
            Assert.InRange(timeline.Callbacks.Length / (timeline.Callbacks[^1] / 1000), 7, 12);
        }
        Assert.Null(XmidiCallbacks.Read(new byte[] { 1, 2, 3 }));
    }

    [Fact]
    public void TheOpeningScenesPlayFrameByFrameOnTheCallbacksOfTheMusic()
    {
        if (Open() is not { } rig)
        {
            return;
        }
        var frames = new List<(int Number, string Page)>();
        rig.Scenes.Host.OnFrame = (number, page) =>
        {
            if (number is 1 or 2 or 40 or 80)
            {
                frames.Add((number, Hash(page.Pixels)));
            }
        };
        var frameCounts = new List<int>();
        for (var scene = 1; scene <= 8; scene++)
        {
            Assert.True(Play(rig, scene), $"scene {scene}: error {rig.Scenes.Movie.LastError:X}");
            frameCounts.Add(rig.Scenes.Host.FramesDrawn);
            if (scene == 1)
            {
                // the first scene is stills with fades and dissolves: no stream frame is drawn, the music clock is started by its first operation
                Assert.Equal(0, rig.Scenes.Host.FramesDrawn);
                Assert.Equal([26], rig.Scenes.Host.MusicCues);
                Assert.True(rig.Scenes.Host.MusicPlaying);
            }
        }
        // the frames of the stream drawn on the visible page, the same every run (hashes of the indexed pixels)
        Assert.Equal([0, 80, 117, 129, 180, 210, 224, 309], frameCounts);
        Assert.Equal([(1, "23D6CAEA9CA3E1AC"), (2, "23D6CAEA9CA3E1AC"), (40, "BE1AC404869EF012"), (80, "1DE191F22DCFC346")], frames);
        // the movie ran for as long as its music's callbacks say: the 309 frames and the waits are some 88 seconds, in about as many callbacks as they were counted
        Assert.InRange(rig.Shell.Now, 80_000, 100_000);
        Assert.Equal([26], rig.Scenes.Host.MusicCues);
        // the tick counter follows the callbacks of the sequence that plays (one cue, started once, still playing at the end of the eighth scene)
        Assert.True(rig.Scenes.Host.MusicPlaying);
        Assert.Equal(0u, rig.Scenes.Movie.LastError);
        Assert.Empty(rig.Log);
    }

    [Fact]
    public void TheOpeningLoadsItsPalettesAndRunsItsColourCyclesOnTheGamesTable()
    {
        if (Open() is not { } rig)
        {
            return;
        }
        var palettes = new List<string>();
        rig.Scenes.Host.OnFrame = (_, _) => { };
        var before = rig.Dac.Colors.ToArray();
        Assert.True(Play(rig, 1));
        // scene 1 loads PAL 1, 3 ... of CINE.GFF into the registers, starts a cycle in slot 1 (colours 80..95) and stops it again
        Assert.NotEqual(Hash(before), Hash(rig.Dac.Colors));
        Assert.Equal(0, rig.Scenes.State.ColorCycleWord);
        Assert.True(rig.Cycles[1].Flags is not PaletteCycles.Running);
        // the pump timer was started by the cycle start and is left running (the stop operation does not stop it); the player ends it
        Assert.True(rig.Scenes.Host.TimerRunning);
        rig.Scenes.EndPlayer();
        Assert.False(rig.Scenes.Host.TimerRunning);
        Assert.False(rig.Scenes.State.Initialised);
        palettes.Add(Hash(rig.Dac.Colors));
        Assert.Single(palettes);
    }

    [Fact]
    public void AKeyPressStopsTheMovieOnlyWhileItHoldsTheKeyboard()
    {
        if (Open() is not { } rig)
        {
            return;
        }
        // before the player claims the keyboard (its first operation) a press is not delivered; the scene plays through
        rig.Shell.PressKeyAt(0);
        Assert.True(Play(rig, 1));
        rig.Scenes.EndPlayer();

        var stopped = Open()!;
        stopped.Shell.PressKeyAt(5_000);
        Assert.False(Play(stopped, 1));
        Assert.NotEqual(0u, stopped.Scenes.Movie.LastError);
        // the press at 5 s lands in the scene's 66-tick wait (the wait operation does not look at the keyboard, 6.9 s of music callbacks): it stops the scene when the wait is over
        Assert.InRange(stopped.Shell.Now, 5_000, 9_000);
        // the opening skips every scene after the one a key stopped (StoryScenes.PlayInOrder)
        stopped.Scenes.EndPlayer();
        var skipped = Open()!;
        skipped.Shell.PressKeyAt(5_000);
        new StoryScenes(skipped.Scenes).Show(StoryScenes.Opening);
        Assert.InRange(skipped.Shell.Now, 5_000, 9_000);
        Assert.Equal(0, skipped.Scenes.Host.FramesDrawn);
        Assert.False(skipped.Scenes.State.Initialised);
    }

    [Fact]
    public void ClosingTheWindowEndsTheScenesAtOnce()
    {
        if (Open() is not { } rig)
        {
            return;
        }
        rig.Shell.CloseRequested = true;
        new StoryScenes(rig.Scenes).Show(StoryScenes.Opening);
        Assert.True(rig.Scenes.QuitRequested);
        Assert.InRange(rig.Shell.Now, 0, 2_000);
    }

    [Fact]
    public void TheScreenModeOfASceneStopsTheColourCyclesAndPutsThemBack()
    {
        if (Open() is not { } rig)
        {
            return;
        }
        rig.Cycles.Start(0, 1, 5, 2);
        rig.Cycles.Start(4, 20, 3, 1);
        rig.Dac.Write(3, 10, 20, 30);
        var palette = Hash(rig.Dac.Colors);
        Assert.True(rig.Scenes.EnterMode(1));
        // the stop (sub_333C7) clears only the running bit: the slot stays defined (differential cine-v1-3)
        Assert.Equal(PaletteCycles.Defined, rig.Cycles[0].Flags);
        rig.Dac.Write(3, 1, 1, 1);
        rig.Scenes.LeaveMode(1);
        Assert.Equal(PaletteCycles.Running | PaletteCycles.Defined, rig.Cycles[0].Flags);
        Assert.Equal((byte)20, rig.Cycles[4].First);
        Assert.Equal(palette, Hash(rig.Dac.Colors));
    }

    [Fact]
    public void ABlackFadeClearsBothPagesAndTheColoursTheScreenUsed()
    {
        if (Open() is not { } rig)
        {
            return;
        }
        rig.Dac.Write(0, 0, 0, 0);
        rig.Dac.Write(9, 40, 50, 60);
        rig.Stack.Screen.Pixels.AsSpan().Fill(9);
        rig.Scenes.FadeToBlack();
        Assert.All(rig.Stack.Screen.Pixels, pixel => Assert.Equal(0, pixel));
        Assert.Equal((0, 0, 0), rig.Dac.Read(9));
        // the fade took retraces: 63 steps of 1/70 s at least (the largest component distance is 60)
        Assert.True(rig.Shell.Now >= 60 * 1000 / SdlMovieHost.RefreshHertz - 20);
    }

    [Fact]
    public void AStillPictureIsFadedInHeldAndTheWorldsScreenComesBack()
    {
        if (Open() is not { } rig)
        {
            return;
        }
        var archive = rig.Stack.Resources.Archive;
        if (archive.ReadChunk(GffTag.Parse("CMAT"), 200) is null)
        {
            output.WriteLine("NOT REPLAYABLE: the game has no picture 200");
            return;
        }
        rig.Stack.Screen.Pixels.AsSpan().Fill(3);
        rig.Dac.Write(3, 5, 6, 7);
        var page = Hash(rig.Stack.Screen.Pixels);
        var palette = Hash(rig.Dac.Colors);
        var scenes = new StoryScenes(rig.Scenes);
        scenes.Show(200);
        // the world's screen and palette are back; the picture was held for 1000 retraces (14 seconds)
        Assert.Equal(page, Hash(rig.Stack.Screen.Pixels));
        Assert.Equal(palette, Hash(rig.Dac.Colors));
        Assert.True(rig.Shell.Now >= 1000 * 1000 / SdlMovieHost.RefreshHertz);
        Assert.Empty(rig.Log);
    }

    [Fact]
    public void ADisabledHostPlaysNothing()
    {
        if (Open() is not { } rig)
        {
            return;
        }
        rig.Scenes.Enabled = false;
        new StoryScenes(rig.Scenes).Show(StoryScenes.Opening);
        new StoryScenes(rig.Scenes).Request(200);
        Assert.Equal(0, rig.Shell.Now);
        Assert.Equal(0, rig.Shell.Shown);
    }

    // ---------------------------------------------------------------- the game's call sites

    private sealed record Game(string Folder, GuiSession Gui, GameSession Session, SdlStoryScenesHost Movies, ManualMovieShell Shell);

    private Game? OpenGame()
    {
        var folder = GameDirectory.Locate();
        if (folder is null || !File.Exists(Path.Combine(folder, "CINE.GFF")) || !File.Exists(Path.Combine(folder, "RGN2A.GFF")) || !File.Exists(Path.Combine(folder, "DSUN.EXE"))
            || !SDL_Init(InitVideo))
        {
            output.WriteLine("NOT REPLAYABLE: the player's game is not at hand");
            return null;
        }
        PlayCommand.SetFolder(folder);
        var gui = new GuiSession(folder, visible: false);
        var session = GameSession.NewGame(folder, new AppCommand.ForwardingText(), PlayCommand.MakeView, _ => { });
        var shell = new ManualMovieShell();
        var movies = session.ConnectMovies(gui, shell: shell);
        return new Game(folder, gui, session, movies, shell);
    }

    [Fact]
    public void AHiddenWindowPlaysNoScenesAndTheGamesCallSitesFindAHostAllTheSame()
    {
        if (OpenGame() is not { } game)
        {
            return;
        }
        try
        {
            using var gui = game.Gui;
            // a hidden window cannot be watched: the cinematics are off, so Request 6 and the arena's opening do nothing
            Assert.False(game.Movies.Enabled);
            Assert.Same(game.Movies, game.Session.Movies);
            game.Session.World.Request(6, 0, 200, 0);
            game.Session.StartGame();
            Assert.Equal(0, game.Shell.Now);
            Assert.NotEqual(0, game.Session.World.SceneMode);
        }
        finally
        {
            SDL_Quit();
        }
    }

    [Fact]
    public void RequestSixPlaysTheStoryScenesOfItsSelectorThroughTheHost()
    {
        if (OpenGame() is not { } game)
        {
            return;
        }
        try
        {
            using var gui = game.Gui;
            if (gui.Stack.Resources.Archive.ReadChunk(GffTag.Parse("CMAT"), 200) is null)
            {
                output.WriteLine("NOT REPLAYABLE: the game has no picture 200");
                return;
            }
            game.Movies.Enabled = true;
            // orig: the Request 6 arm of exe 0x7FF30 calls sub_88637 with the low word of the first operand: 200 is a full-screen picture, held for 1000 retraces
            Assert.Equal(0, game.Session.World.Request(6, 0, 200, 0));
            Assert.True(game.Shell.Now >= 1000 * 1000 / SdlMovieHost.RefreshHertz);
            // another selector does nothing
            var after = game.Shell.Now;
            game.Session.World.Request(6, 0, 7, 0);
            Assert.Equal(after, game.Shell.Now);
        }
        finally
        {
            SDL_Quit();
        }
    }

    [Fact]
    public void OpeningTheArenasSceneWithNoPartyPlaysTheArenaIntroduction()
    {
        if (OpenGame() is not { } game)
        {
            return;
        }
        try
        {
            using var gui = game.Gui;
            game.Movies.Enabled = true;
            Assert.Equal(42, game.Session.World.Region);
            // orig: sub_277F3 exe 0x1CBF3: DS:1F72 (the visible count) at most 4 and DS:117C = 42: sub_60FBE(1) before anything else; scenes 9 and 10 of the cinematic file play
            game.Session.StartGame();
            Assert.True(game.Shell.Now > 5_000, $"the scenes took {game.Shell.Now} ms");
            Assert.True(game.Movies.Host.FramesDrawn > 0);
            Assert.Equal(0u, game.Movies.Movie.LastError);
            // the scene then opens as it always does, and the story scenes left the screen mode (the colour cycles are the world's again: slots 0..3 started by the opening)
            Assert.NotEqual(0, game.Session.World.SceneMode);
            Assert.False(game.Movies.Host.TimerRunning);
            Assert.Equal(PaletteCycles.Running | PaletteCycles.Defined, game.Session.Cycles[0].Flags);
        }
        finally
        {
            SDL_Quit();
        }
    }
}
