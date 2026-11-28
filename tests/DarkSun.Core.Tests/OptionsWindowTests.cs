using DarkSun.Core.Frontend;
using DarkSun.Core.World;

namespace DarkSun.Core.Tests;

/// <summary>
/// Closing the options window (sub_87631, matched C): the sound that was playing when it opened is handed back to the sound gate, the window is taken away and
/// the window pointers are cleared. No original case captured it.
/// </summary>
public sealed class OptionsWindowTests
{
    private sealed class Spy : IOptionsScreen
    {
        public List<string> Calls { get; } = [];

        public void CloseWindow(DarkSun.Core.World.Inventory.IWindowCanvas window) => Calls.Add("close");

        public void PlayEffect(byte sound) => Calls.Add($"play {sound}");
    }

    private static (OptionsWindow Options, Spy Host, PartsCanvas Window, MusicState Music, SoundGate Gate, PartsWorld World) Create()
    {
        var world = new PartsWorld();
        var music = new MusicState();
        var gate = new SoundGate(music);
        var host = new Spy();
        var window = new PartsCanvas();
        var options = new OptionsWindow(world.World.HudText, music, gate) { Host = host, Window = window, MusicWasPlaying = true, MusicSound = 7 };
        world.World.HudText.Window = window;
        return (options, host, window, music, gate, world);
    }

    [Fact]
    public void ClosingHandsBackTheSoundThenTakesTheWindowAway()
    {
        var (options, host, _, _, _, _) = Create();

        options.Close();

        Assert.Equal(["play 7", "close"], host.Calls);
    }

    [Fact]
    public void ClosingClearsTheWindowAndTheMainWindowPointer()
    {
        var (options, _, _, _, _, world) = Create();

        options.Close();

        Assert.Null(options.Window);
        Assert.Null(world.World.HudText.Window);
    }

    [Fact]
    public void WithSoundOffNothingIsPlayedButTheWindowIsClosed()
    {
        var (options, host, _, music, _, _) = Create();
        music.Enabled = false;

        options.Close();

        Assert.Equal(["close"], host.Calls);
    }

    [Fact]
    public void WithoutMusicPlayingWhenItOpenedNothingIsPlayed()
    {
        var (options, host, _, _, _, _) = Create();
        options.MusicWasPlaying = false;

        options.Close();

        Assert.Equal(["close"], host.Calls);
    }

    [Fact]
    public void TheSoundGateStillDecidesWhetherTheSoundIsPlayed()
    {
        var (options, host, _, _, gate, _) = Create();
        gate.EffectsEnabled = false;
        options.Close();
        Assert.Equal(["close"], host.Calls);

        var (none, noneHost, _, _, _, _) = Create();
        none.MusicSound = 0xFF;                                  // -1 is no sound
        none.Close();
        Assert.Equal(["close"], noneHost.Calls);
    }

    [Fact]
    public void SoundZeroIsASound()
    {
        var (options, host, _, _, _, _) = Create();
        options.MusicSound = 0;

        options.Close();

        Assert.Equal(["play 0", "close"], host.Calls);
    }

    [Fact]
    public void ClosingWithNoWindowCallsNoHostWindowButStillClearsTheMainWindow()
    {
        var (options, host, _, _, _, world) = Create();
        options.Window = null;

        options.Close();

        Assert.Equal(["play 7"], host.Calls);
        Assert.Null(world.World.HudText.Window);
    }

    [Fact]
    public void TheNullHostIgnoresBothCalls()
    {
        var (options, _, window, _, _, _) = Create();
        options.Host = NullOptionsScreen.Instance;

        options.Close();

        Assert.Null(options.Window);
        Assert.Empty(window.Log);
    }
}
