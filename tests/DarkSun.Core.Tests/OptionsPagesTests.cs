using System.Buffers.Binary;
using System.Text;
using DarkSun.Core.Audio;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Tests;

/// <summary>
/// The options window's controls page, credits page and key callback (sub_876FD, sub_87960 and sub_87A94, matched C read against the disassembly). No original case
/// captured them; the expectations are worked out from the code (the sliders' widths are the bar's 16-bit arithmetic).
/// </summary>
public sealed class OptionsPagesTests
{
    private const int DataSegment = 297312;

    private sealed class Host : IOptionsScreen
    {
        public List<string> Calls { get; } = [];

        public Func<IWindowCanvas?, int>? Callback { get; private set; }

        public void CloseWindow(IWindowCanvas window) => Calls.Add("close");

        public void PlayEffect(byte sound) => Calls.Add($"play {sound}");

        public void SetRedrawCallback(IWindowCanvas window, Func<IWindowCanvas?, int>? callback)
        {
            Callback = callback;
            Calls.Add(callback is null ? "redraw none" : "redraw set");
        }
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

    // the executable's data: the four difficulty names and the nine credits lines through their far pointer tables, and the version text
    private static byte[] Executable()
    {
        var exe = new byte[DataSegment + 0x2800];
        void Text(int at, string text) => Encoding.Latin1.GetBytes(text).CopyTo(exe, DataSegment + at);
        void Pointer(int table, int index, int at) => BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(DataSegment + table + index * 4), (ushort)at);
        string[] names = ["EASY", "BALANCED", "HARD", "HIDEOUS"];
        for (var i = 0; i < names.Length; i++)
        {
            Text(0x2400 + i * 0x10, names[i]);
            Pointer(0x2331, i, 0x2400 + i * 0x10);
        }
        for (var i = 0; i < 9; i++)
        {
            Text(0x2540 + i * 0x20, $"%C%C%CLINE{i}");
            Pointer(0x2349, i, 0x2540 + i * 0x20);
        }
        Text(0x2517, "1.10");
        return exe;
    }

    private static (OptionsPages Pages, OptionsWindow Options, PartsCanvas Canvas, AudioSettings Audio, Host Host, PartsWorld World, List<string> Log) Create()
    {
        var log = new List<string>();
        var world = new PartsWorld();
        world.World.InterfaceData = PartsData.FromExecutable(Executable());
        var buttons = new List<GuiControlRecord>();
        for (var id = OptionsPages.FirstControl; id <= OptionsPages.LastControl; id++)
        {
            buttons.Add(new GuiControlRecord("BUTN", id, 0, 0, 10, 10));
        }
        buttons.Add(new GuiControlRecord("BUTN", OptionsPages.FirstExtraControl, 0, 0, 10, 10));
        buttons.Add(new GuiControlRecord("BUTN", OptionsPages.SecondExtraControl, 0, 0, 10, 10));
        buttons.Add(new GuiControlRecord(GuiControlTag.Apfm, OptionsPages.KeyControl, 0, 0, 10, 10));
        buttons.Add(new GuiControlRecord(GuiControlTag.Apfm, HudText.DescriptionControl, 10, 20, 150, 10));
        var controls = new GuiControls(buttons) { StateChanged = (id, state) => log.Add($"state {id:X} {state}") };
        var canvas = new PartsCanvas { Log = log, Controls = controls };
        world.World.HudText.Window = canvas;
        var music = new MusicState();
        var device = new SoundEngineTests.RecordingDevice();
        var engine = new SoundEngine(new SoundTable(), device, music.Driver);
        var audio = new AudioSettings(engine, music) { MusicSetting = 1, SoundSetting = 0, Volume = 70, SliderPosition = 100, EffectsVolume = 0x40 };
        world.World.Difficulty = 2;
        var host = new Host();
        var options = new OptionsWindow(world.World.HudText, music, new SoundGate(music)) { Host = host, Window = canvas };
        var pages = new OptionsPages(options, world.World.HudText, audio, new SliderBar(new Resources(log), new Surfaces(log)), new PieceBitmaps(new Frames(log)));
        return (pages, options, canvas, audio, host, world, log);
    }

    private static IEnumerable<string> Bars(List<string> log) => log.Where(l => l.StartsWith("bar ", StringComparison.Ordinal));

    private static IEnumerable<string> States(List<string> log) => log.Where(l => l.StartsWith("state", StringComparison.Ordinal));

    private static short[] Message(int mask)
    {
        var message = new short[12];
        message[2] = (short)mask;
        return message;
    }

    [Fact]
    public void TheControlsPageCyclesTheThreeTogglesThroughTheirStates()
    {
        var (pages, _, canvas, _, _, _, log) = Create();

        Assert.Equal(0, pages.Redraw(canvas));

        // a set option cycles 4 then 5, a clear one 1 then 0; the animations option is on (1) at the start
        Assert.Equal(["state 3FAC 4", "state 3FAC 5", "state 3FAD 1", "state 3FAD 0", "state 3FAF 4", "state 3FAF 5"], States(log));
    }

    [Fact]
    public void TheSlidersShowTheMusicVolumeTheEffectsVolumeAndTheDifficulty()
    {
        var (pages, _, canvas, _, _, _, log) = Create();

        pages.Redraw(canvas);

        // the window is at (100, 50). Music: 70 of 100 = 70 * 164 / 100 / 2 = 57 at (0x4B, 0x1A); effects: 0x40 of 0x7F = 41 at (0x4B, 0x2D); difficulty 2 of 3 = 54 at (0x41, 0x40)
        Assert.Equal(["bar 176,77,233,86", "bar 176,96,217,105", "bar 166,115,220,124"], Bars(log));
    }

    [Fact]
    public void WithTheMusicOffTheMusicSliderShowsNothing()
    {
        var (pages, _, canvas, audio, _, _, log) = Create();
        audio.MusicSetting = 0;

        pages.Redraw(canvas);

        Assert.Equal("bar 176,77,176,86", Bars(log).First());
        Assert.Contains("state 3FAC 1", log);
        Assert.Contains("state 3FAC 0", log);
    }

    [Fact]
    public void TheEffectsSliderShowsItsValueWhateverTheSoundToggleSays()
    {
        var (pages, _, canvas, audio, _, _, log) = Create();
        audio.SoundSetting = 0;

        pages.Redraw(canvas);

        Assert.Equal("bar 176,96,217,105", Bars(log).ElementAt(1));
    }

    [Theory]
    [InlineData(0, "EASY", 90)]
    [InlineData(1, "BALANCED", 74)]
    [InlineData(2, "HARD", 90)]
    [InlineData(3, "HIDEOUS", 78)]
    public void TheNameComesFromTheTableOfFarPointersAndIsCentredUnderTheSlider(int difficulty, string name, int x)
    {
        var (pages, _, canvas, _, _, world, log) = Create();
        world.World.Difficulty = difficulty;

        pages.Redraw(canvas);

        // x = 0x6A - width / 2 with eight pixels a character; y 0x42; the colours 0x2F on 0x11
        Assert.Equal($"text {x},66 47/17 '{name}'", log.Single(l => l.StartsWith("text", StringComparison.Ordinal)));
    }

    [Fact]
    public void ANullWindowDrawsNothing()
    {
        var (pages, _, _, _, _, _, log) = Create();

        Assert.Equal(0, pages.Redraw(null));

        Assert.Empty(log);
    }

    [Fact]
    public void TheCreditsPageHidesTheControlsDrawsTheFrameAndTheNineLinesAndShowsTheVersion()
    {
        var (pages, _, canvas, _, host, _, log) = Create();
        pages.KeySeen = true;

        pages.ShowCredits();

        Assert.False(pages.KeySeen);
        Assert.Equal(["redraw none"], host.Calls);
        var states = States(log).ToList();
        Assert.Equal(12, states.Count);
        Assert.Equal("state 3FAC 1", states[0]);
        Assert.Equal("state 3FB5 1", states[9]);
        Assert.Equal(["state 2844 1", "state 2C2C 1"], states.Skip(10));
        Assert.Contains("draw piece12 100,50 frame 0", log);                                       // the window's frame at its origin
        var lines = log.Where(l => l.StartsWith("format 42,", StringComparison.Ordinal)).ToList();
        Assert.Equal(9, lines.Count);
        Assert.Equal("format 42,19 %C%C%CLINE0 [0,255,254,17,20,18]", lines[0]);                  // x 0x2A, y 0x13; the text and shade colours of the window
        Assert.Equal("format 42,83 %C%C%CLINE8 [0,255,254,17,20,18]", lines[8]);                  // 0x13 + 8 * 8
        Assert.Contains(log, l => l.StartsWith("format", StringComparison.Ordinal) && l.Contains("1.10", StringComparison.Ordinal));
        Assert.Equal("refresh", log[^1]);
        Assert.Equal(OptionsPages.KeyCallback, canvas.Controls.Find(GuiControlTag.Apfm, OptionsPages.KeyControl)!.UserData);
    }

    [Fact]
    public void TheCreditsPageDrawsTheFrameAfterTheStatesAndBeforeTheLines()
    {
        var (pages, _, _, _, host, _, log) = Create();

        pages.ShowCredits();

        var first = log.FindIndex(l => l == "state 3FAC 1");
        var frame = log.FindIndex(l => l.StartsWith("draw piece12", StringComparison.Ordinal));
        var line = log.FindIndex(l => l.StartsWith("format 42,19", StringComparison.Ordinal));
        Assert.True(first < frame && frame < line);
        Assert.Equal(["redraw none"], host.Calls);
    }

    [Fact]
    public void KeyFortyOnlySetsTheFlag()
    {
        var (pages, _, _, _, host, _, log) = Create();

        Assert.Equal(0, pages.Key(Message(0x40)));

        Assert.True(pages.KeySeen);
        Assert.Empty(log);
        Assert.Empty(host.Calls);
    }

    [Fact]
    public void KeyTwentyBeforeKeyFortyDoesNothing()
    {
        var (pages, _, _, _, host, _, log) = Create();

        Assert.Equal(0, pages.Key(Message(0x20)));

        Assert.Empty(log);
        Assert.Empty(host.Calls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(0x10)]
    [InlineData(0x60)]
    public void AnyOtherMaskDoesNothing(int mask)
    {
        var (pages, _, _, _, host, _, log) = Create();
        pages.KeySeen = true;

        pages.Key(Message(mask));

        Assert.Empty(log);
        Assert.Empty(host.Calls);
        Assert.True(pages.KeySeen);
    }

    [Fact]
    public void KeyTwentyAfterKeyFortyBringsTheControlsPageBack()
    {
        var (pages, _, canvas, _, host, _, log) = Create();
        pages.ShowCredits();
        log.Clear();
        host.Calls.Clear();
        pages.Key(Message(0x40));

        Assert.Equal(0, pages.Key(Message(0x20)));

        Assert.Equal(["redraw set"], host.Calls);
        Assert.Equal(OptionsPages.HoverCallback, canvas.Controls.Find(GuiControlTag.Apfm, OptionsPages.KeyControl)!.UserData);
        var states = States(log).ToList();
        Assert.Equal(12, states.Count);
        Assert.All(states, s => Assert.EndsWith(" 0", s, StringComparison.Ordinal));
        Assert.Equal(["redraw", "refresh"], log.Skip(12));                                         // sub_364D8 on DS:11A4, then sub_284FD
        Assert.True(pages.KeySeen);                                                                 // the flag is not cleared
    }

    [Fact]
    public void TheCallbackTheKeyHandlerSetsIsTheRedraw()
    {
        var (pages, _, canvas, _, host, _, log) = Create();
        pages.KeySeen = true;
        pages.Key(Message(0x20));
        log.Clear();

        Assert.Equal(0, host.Callback!(canvas));

        Assert.Contains("state 3FAC 4", log);                                                       // the controls page was drawn
    }

    [Fact]
    public void ASecondKeyTwentyRepeatsTheWholeSwitch()
    {
        var (pages, _, _, _, host, _, _) = Create();
        pages.KeySeen = true;

        pages.Key(Message(0x20));
        pages.Key(Message(0x20));

        Assert.Equal(["redraw set", "redraw set"], host.Calls);
    }

    [Fact]
    public void ACreditsPageWithoutAWindowFailsLoudly()
    {
        var (pages, options, _, _, _, _, _) = Create();
        options.Window = null;

        Assert.Throws<InvalidOperationException>(pages.ShowCredits);
    }
}
