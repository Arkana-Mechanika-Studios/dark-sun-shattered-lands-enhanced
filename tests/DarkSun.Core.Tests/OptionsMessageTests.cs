using System.Buffers.Binary;
using System.Text;
using DarkSun.Core.Audio;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Tests;

/// <summary>
/// The options window's message callback (sub_871DF, symbolic assembly read against the disassembly and its jump table) over <see cref="PartsWorld"/>, a window that logs what is drawn and
/// the music and sound rules. No original case captured it; the expectations are worked out from the code (the slider bars are logged by their rectangles, as in
/// <see cref="OptionsPagesTests"/>).
/// </summary>
public sealed class OptionsMessageTests
{
    private const int DataSegment = 297312;

    private sealed class Host : IOptionsScreen
    {
        public List<string> Calls { get; } = [];

        public void CloseWindow(IWindowCanvas window) => Calls.Add("close");

        public void PlayEffect(byte sound) => Calls.Add($"play {sound}");
    }

    private sealed class Resources(List<string> log) : IPieceBitmapResources
    {
        public IPieceBitmap? Read(int resourceId, bool firstFrameOnly) => new PartsBitmap($"bmp{resourceId}", 164, 12, log);

        public int ObjectBitmap(int objectId) => -1;
    }

    private sealed class Surfaces(List<string> log) : IBarSurfaces
    {
        public int CreateSubSurface(int parent, int left, int top, int right, int bottom)
        {
            log.Add($"bar {left},{top},{right},{bottom}");
            return 7;
        }

        public void DrawBitmap(int surface, int x, int y, IPieceBitmap bitmap, int frame)
        {
        }

        public void ReleaseSurface(int surface)
        {
        }
    }

    private sealed class Frames(List<string> log) : IPieceBitmapSource
    {
        public IPieceBitmap? Read(int index) => new PartsBitmap($"piece{index}", 10, 10, log);
    }

    private sealed class Rig
    {
        public Rig()
        {
            World = new PartsWorld();
            var exe = new byte[DataSegment + 0x2800];
            void Text(int at, string text) => Encoding.Latin1.GetBytes(text).CopyTo(exe, DataSegment + at);
            string[] names = ["EASY", "BALANCED", "HARD", "HIDEOUS"];
            for (var i = 0; i < names.Length; i++)
            {
                Text(0x2400 + i * 0x10, names[i]);
                BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(DataSegment + 0x2331 + i * 4), (ushort)(0x2400 + i * 0x10));
                exe[DataSegment + 0x2341 + i * 2] = (byte)(0x50 + i);
            }
            World.World.InterfaceData = PartsData.FromExecutable(exe);
            var buttons = new List<GuiControlRecord>();
            foreach (var id in Enumerable.Range(OptionsPages.FirstControl, 10).Append(OptionsPages.FirstExtraControl).Append(OptionsPages.SecondExtraControl))
            {
                buttons.Add(new GuiControlRecord("BUTN", id, 0, 0, 10, 10));
            }
            Canvas = new PartsCanvas { Log = Log, Controls = new GuiControls(buttons) { StateChanged = (id, state) => Log.Add($"state {id:X} {state}") } };
            World.World.HudText.Window = Canvas;
            Music = new MusicState();
            var engine = new SoundEngine(new SoundTable(), new SoundEngineTests.RecordingDevice(), Music.Driver);
            Audio = new AudioSettings(engine, Music) { MusicSetting = 1, SoundSetting = 1, Volume = 70, SliderPosition = 100, EffectsVolume = 0x40 };
            Music.Enabled = false;
            World.World.Difficulty = 1;
            var options = new OptionsWindow(World.World.HudText, Music, new SoundGate(Music)) { Host = Host, Window = Canvas };
            var sliders = new SliderBar(new Resources(Log), new Surfaces(Log));
            var pages = new OptionsPages(options, World.World.HudText, Audio, sliders, new PieceBitmaps(new Frames(Log)));
            Hud = new EffectScreenMessageTests.Hud();
            Callback = new OptionsMessage(World.World, options, pages, Audio, Music, engine, sliders,
                new OptionsMessageServices(Hud, () => Log.Add("refresh display"), () => Log.Add("command bar"), () => Log.Add("present"), () => Log.Add("flush"),
                    (track, volume) => Log.Add($"track {track:X} {volume}")));
        }

        public PartsWorld World { get; }

        public List<string> Log { get; } = [];

        public PartsCanvas Canvas { get; }

        public MusicState Music { get; }

        public AudioSettings Audio { get; }

        public Host Host { get; } = new();

        public EffectScreenMessageTests.Hud Hud { get; }

        public OptionsMessage Callback { get; }

        public int Press(int control) => Callback.Message(GuiMessage.ControlPressed(control));

        public IEnumerable<string> Bars() => Log.Where(entry => entry.StartsWith("bar ", StringComparison.Ordinal));
    }

    [Fact]
    public void ACloseRequestClosesTheWindowAndAnswersMinusOneWithoutFlushingTheInput()
    {
        var rig = new Rig();

        Assert.Equal(-1, rig.Callback.Message(GuiMessage.CloseRequest()));

        Assert.Equal(["close"], rig.Host.Calls);
        Assert.DoesNotContain("flush", rig.Log);
    }

    [Fact]
    public void AKeyGoesToTheMainCallbackWithTheWindowsCloserAndTheInputIsFlushed()
    {
        var rig = new Rig();

        Assert.Equal(0, rig.Callback.Message(GuiMessage.KeyPressed(0x1C0D)));

        Assert.Equal(["main 6"], rig.Hud.Calls);
        rig.Hud.LastCloser!();
        Assert.Equal(["close"], rig.Host.Calls);
        Assert.Equal("flush", rig.Log[^1]);
    }

    [Fact]
    public void AnEventNoControlOrKeyIsFlushedAndAnswered0()
    {
        var rig = new Rig();

        Assert.Equal(0, rig.Callback.Message(GuiMessage.Of(4)));

        Assert.Equal(["flush"], rig.Log);
    }

    [Fact]
    public void AControlTheWindowDoesNotKnowOnlyFlushesTheInput()
    {
        var rig = new Rig();

        Assert.Equal(0, rig.Press(0x1234));

        Assert.Equal(["flush"], rig.Log);
    }

    [Fact]
    public void TheExitButtonClosesTheWindowResumesTheSceneAndRefreshesTheDisplay()
    {
        var rig = new Rig();

        rig.Press(OptionsMessage.ExitButton);

        Assert.Equal(["close"], rig.Host.Calls);
        Assert.Equal(["refresh display", "flush"], rig.Log);
    }

    [Fact]
    public void TheCommandBarButtonClosesTheWindowAndOpensTheBar()
    {
        var rig = new Rig();

        rig.Press(OptionsMessage.CommandsButton);

        Assert.Equal(["close"], rig.Host.Calls);
        Assert.Equal(["command bar", "flush"], rig.Log);
    }

    [Fact]
    public void TheMusicUpArrowRaisesTheVolumeBySixAndDrawsTheSlider()
    {
        var rig = new Rig();

        rig.Press(OptionsMessage.MusicUp);

        Assert.Equal(76, rig.Audio.Volume);
        // 76 of 100: 76 * 164 / 100 / 2 = 62 at (0x4B, 0x1A) of the window at (100, 50)
        Assert.Equal(["bar 176,77,238,86"], rig.Bars());
        Assert.Equal(["present", "flush"], rig.Log.TakeLast(2));
    }

    [Fact]
    public void TheMusicVolumeIsHeldToTheEndOfTheSlider()
    {
        var rig = new Rig();
        rig.Audio.Volume = 98;

        rig.Press(OptionsMessage.MusicUp);

        Assert.Equal(100, rig.Audio.Volume);
    }

    [Fact]
    public void TheMusicDownArrowLowersTheVolumeBySixAndAVolumeOfSixOrLessGoesToZeroAndTurnsTheMusicOff()
    {
        var rig = new Rig();
        rig.Press(OptionsMessage.MusicDown);
        Assert.Equal(64, rig.Audio.Volume);

        rig.Audio.Volume = 6;
        rig.Log.Clear();
        rig.Press(OptionsMessage.MusicDown);

        Assert.Equal(0, rig.Audio.Volume);
        Assert.Equal(0, rig.Audio.MusicSetting);
        // the toggle is cycled (a clear option: 1 then 0), and the slider shows nothing
        Assert.Equal(["state 3FAC 1", "state 3FAC 0"], rig.Log.Where(entry => entry.StartsWith("state", StringComparison.Ordinal)));
        Assert.Equal(["bar 176,77,176,86"], rig.Bars());
    }

    [Fact]
    public void TheMusicUpArrowWithTheMusicOffTurnsItOnAtTheStepAndRaisesItOnce()
    {
        var rig = new Rig();
        rig.Music.Enabled = true;
        rig.Audio.MusicSetting = 0;
        rig.Audio.Volume = 40;

        rig.Press(OptionsMessage.MusicUp);

        Assert.Equal(1, rig.Audio.MusicSetting);
        Assert.Equal(12, rig.Audio.Volume);                                 // the volume becomes the step, then grows by it
        Assert.Contains("state 3FAC 4", rig.Log);
    }

    [Fact]
    public void TheMusicDownArrowWithTheMusicOffDoesNotTurnItOn()
    {
        var rig = new Rig();
        rig.Audio.MusicSetting = 0;
        rig.Audio.Volume = 40;

        rig.Press(OptionsMessage.MusicDown);

        Assert.Equal(0, rig.Audio.MusicSetting);
        Assert.Equal(34, rig.Audio.Volume);
    }

    [Fact]
    public void WithTheSoundGateOnTheSoundRulesTakeTheVolume()
    {
        var rig = new Rig();
        rig.Music.Enabled = true;
        rig.Audio.MusicSetting = 1;
        rig.Audio.SliderPosition = 50;
        rig.Audio.Volume = 50;

        rig.Press(OptionsMessage.MusicDown);

        // the rules keep what they are given, so the slider's end stays
        Assert.Equal(44, rig.Audio.Volume);
        Assert.Equal(50, rig.Audio.SliderPosition);
    }

    [Fact]
    public void TheMusicToggleFlipsTheMusicCyclesTheButtonAndDrawsTheSliderWithoutShowingIt()
    {
        var rig = new Rig();

        rig.Press(OptionsMessage.MusicToggle);

        Assert.Equal(0, rig.Audio.MusicSetting);
        Assert.Equal(["state 3FAC 1", "state 3FAC 0"], rig.Log.Where(entry => entry.StartsWith("state", StringComparison.Ordinal)));
        Assert.Equal(["bar 176,77,176,86"], rig.Bars());
        Assert.DoesNotContain("present", rig.Log);
    }

    [Fact]
    public void TheSoundToggleFlipsTheEffectsAndWithTheGateOnPlaysTheTrackAtTheVolume()
    {
        var rig = new Rig();
        rig.Audio.SoundSetting = 0;
        rig.Music.Enabled = true;

        rig.Press(OptionsMessage.SoundToggle);

        Assert.Equal(1, rig.Audio.SoundSetting);
        Assert.Contains("track 47 64", rig.Log);
        Assert.Contains("state 3FAD 4", rig.Log);
        // 64 of 127: 64 * 164 / 127 / 2 = 41 at (0x4B, 0x2D)
        Assert.Equal(["bar 176,96,217,105"], rig.Bars());
    }

    [Fact]
    public void TurningTheEffectsOffPlaysNothingAndShowsAnEmptySlider()
    {
        var rig = new Rig();
        rig.Music.Enabled = true;

        rig.Press(OptionsMessage.SoundToggle);

        Assert.Equal(0, rig.Audio.SoundSetting);
        Assert.DoesNotContain(rig.Log, entry => entry.StartsWith("track", StringComparison.Ordinal));
        Assert.Equal(["bar 176,96,176,105"], rig.Bars());
    }

    [Fact]
    public void TheEffectsUpArrowRaisesTheVolumeBySevenAndHearsIt()
    {
        var rig = new Rig();
        rig.Music.Enabled = true;

        rig.Press(OptionsMessage.EffectsUp);

        Assert.Equal(0x47, rig.Audio.EffectsVolume);
        Assert.Contains("track 47 71", rig.Log);
        Assert.Equal(["present", "flush"], rig.Log.TakeLast(2));
    }

    [Fact]
    public void TheEffectsVolumeIsHeldTo127AndTheDownArrowGoesToZeroFromSevenOrLess()
    {
        var rig = new Rig();
        rig.Audio.EffectsVolume = 0x7C;
        rig.Press(OptionsMessage.EffectsUp);
        Assert.Equal(0x7F, rig.Audio.EffectsVolume);

        rig.Audio.EffectsVolume = 7;
        rig.Press(OptionsMessage.EffectsDown);

        Assert.Equal(0, rig.Audio.EffectsVolume);
        Assert.Equal(0, rig.Audio.SoundSetting);
    }

    [Fact]
    public void TheEffectsUpArrowWithTheEffectsOffTurnsThemOnAtOneAndRaisesThem()
    {
        var rig = new Rig();
        rig.Music.Enabled = true;
        rig.Audio.SoundSetting = 0;
        rig.Audio.EffectsVolume = 40;

        rig.Press(OptionsMessage.EffectsUp);

        Assert.Equal(1, rig.Audio.SoundSetting);
        Assert.Equal(8, rig.Audio.EffectsVolume);                             // 1, then 7 more
        Assert.Contains("state 3FAD 4", rig.Log);
    }

    [Fact]
    public void TheEffectsDownArrowWithTheEffectsOffLeavesThemOff()
    {
        var rig = new Rig();
        rig.Audio.SoundSetting = 0;
        rig.Audio.EffectsVolume = 40;

        rig.Press(OptionsMessage.EffectsDown);

        Assert.Equal(0, rig.Audio.SoundSetting);
        Assert.Equal(33, rig.Audio.EffectsVolume);
    }

    [Theory]
    [InlineData(OptionsMessage.DifficultyUp, 1, 2)]
    [InlineData(OptionsMessage.DifficultyUp, 3, 3)]
    [InlineData(OptionsMessage.DifficultyDown, 2, 1)]
    [InlineData(OptionsMessage.DifficultyDown, 0, 0)]
    public void TheDifficultyArrowsStepByOneWithinZeroAndThree(int control, int from, int to)
    {
        var rig = new Rig();
        rig.World.World.Difficulty = from;

        rig.Press(control);

        Assert.Equal(to, rig.World.World.Difficulty);
    }

    [Fact]
    public void TheDifficultySliderIsDrawnWithItsNameCentredAndTheTrackOfTheDifficultyIsPlayedWithTheSoundOn()
    {
        var rig = new Rig();
        rig.Music.Enabled = true;

        rig.Press(OptionsMessage.DifficultyUp);

        // 2 of 3 = 54 at (0x41, 0x40); "HARD" is 33 wide: 0x6A - 33 / 2 = 90 at y 0x42, in the colours 0x2F and 0x11
        Assert.Equal(["bar 166,115,220,124"], rig.Bars());
        Assert.Contains("text 90,66 47/17 'HARD'", rig.Log);
        Assert.Equal(["present", "track 52 64", "flush"], rig.Log.TakeLast(3));
    }

    [Fact]
    public void TheDifficultyTrackIsNotPlayedWithTheEffectsOff()
    {
        var rig = new Rig();
        rig.Music.Enabled = true;
        rig.Audio.SoundSetting = 0;

        rig.Press(OptionsMessage.DifficultyUp);

        Assert.DoesNotContain(rig.Log, entry => entry.StartsWith("track", StringComparison.Ordinal));
    }

    [Fact]
    public void TheAnimationsToggleFlipsTheOptionSetsTheScrollStepsAndCyclesTheButton()
    {
        var rig = new Rig();
        rig.World.World.CombatState.AnimationMode = 0;

        rig.Press(OptionsMessage.AnimationsToggle);

        Assert.Equal(1, rig.World.World.CombatState.AnimationMode);
        Assert.Equal((4, 4, 16, 16), (rig.World.World.Camera.DrawStepX, rig.World.World.Camera.DrawStepY, rig.World.World.Camera.StepX, rig.World.World.Camera.StepY));
        Assert.Contains("state 3FAF 4", rig.Log);

        rig.Press(OptionsMessage.AnimationsToggle);

        Assert.Equal(0, rig.World.World.CombatState.AnimationMode);
        Assert.Equal((16, 16, 16, 16), (rig.World.World.Camera.DrawStepX, rig.World.World.Camera.DrawStepY, rig.World.World.Camera.StepX, rig.World.World.Camera.StepY));
        Assert.Contains("state 3FAF 1", rig.Log);
    }
}
