using System.Text;
using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.Text;

namespace DarkSun.Core.Tests;

/// <summary>
/// The options window's help callback (sub_877F8, symbolic assembly, read against the disassembly): the pointer position decides the help text written into the
/// main window's description line. No original case captured it.
/// </summary>
public sealed class OptionsHelpTests
{
    private const int DataSegment = 297312;
    private const int Left = 100;                                          // PartsCanvas: the window's origin
    private const int Top = 50;

    private static readonly (int Offset, string Text)[] Texts =
    [
        (0x2391, OriginalText.Get(OriginalMessage.HelpMusicToggle)), (0x23A5, OriginalText.Get(OriginalMessage.HelpMusicVolume)), (0x23B2, OriginalText.Get(OriginalMessage.HelpEffectsToggle)), (0x23C7, OriginalText.Get(OriginalMessage.HelpEffectsVolume)),
        (0x23DB, OriginalText.Get(OriginalMessage.HelpDifficulty)), (0x23EB, OriginalText.Get(OriginalMessage.HelpAnimations)), (0x23FD, "ABOUT"), (0x2403, "GAME MENU"), (0x240D, OriginalText.Get(OriginalMessage.HelpReturnToGame)),
    ];

    private static (OptionsHelp Help, PartsCanvas Canvas, PartsWorld World) Create()
    {
        var w = new PartsWorld();
        var exe = new byte[DataSegment + 0x2500];
        foreach (var (offset, text) in Texts)
        {
            Encoding.Latin1.GetBytes(text).CopyTo(exe, DataSegment + offset);
        }
        w.World.InterfaceData = PartsData.FromExecutable(exe);
        var canvas = new PartsCanvas { Controls = new GuiControls([new GuiControlRecord(GuiControlTag.Apfm, 0x2C06, 10, 20, 150, 10)]) };
        w.World.HudText.Window = canvas;
        return (new OptionsHelp(w.World.HudText), canvas, w);
    }

    // the text of the caption drawn after a hover at a position relative to the window, or null when nothing was drawn
    private static string? Shown(int dx, int dy, short action = 2, bool somethingShownBefore = false)
    {
        var (help, canvas, w) = Create();
        if (somethingShownBefore)
        {
            w.World.HudText.DrawDescription(canvas, 0x2C06, "OLD");
            canvas.Log.Clear();
        }
        var message = new short[12];
        message[2] = action;
        message[6] = (short)(Left + dx);
        message[7] = (short)(Top + dy);

        Assert.Equal(0, help.Hover(message));

        var line = canvas.Log.SingleOrDefault(l => l.StartsWith("format", StringComparison.Ordinal));
        return line?[(line.LastIndexOf(',') + 1)..^1];
    }

    [Theory]
    [InlineData(0x28, 0x18, OriginalMessage.HelpMusicToggle)]
    [InlineData(0x40, 0x27, OriginalMessage.HelpMusicToggle)]
    [InlineData(0x41, 0x18, OriginalMessage.HelpMusicVolume)]
    [InlineData(0xAB, 0x27, OriginalMessage.HelpMusicVolume)]
    [InlineData(0x28, 0x2B, OriginalMessage.HelpEffectsToggle)]
    [InlineData(0x41, 0x3A, OriginalMessage.HelpEffectsVolume)]
    [InlineData(0x28, 0x3E, OriginalMessage.HelpDifficulty)]
    [InlineData(0xAB, 0x4D, OriginalMessage.HelpDifficulty)]
    [InlineData(0x28, 0x4E, OriginalMessage.HelpAnimations)]
    [InlineData(0x40, 0x5D, OriginalMessage.HelpAnimations)]
    [InlineData(0x41, 0x50, "ABOUT")]
    [InlineData(0x53, 0x50, "ABOUT")]
    [InlineData(0x6D, 0x50, "GAME MENU")]
    [InlineData(0x88, 0x50, "GAME MENU")]
    [InlineData(0x8B, 0x50, OriginalMessage.HelpReturnToGame)]
    [InlineData(0xAB, 0x5D, OriginalMessage.HelpReturnToGame)]
    public void EachControlsRectangleShowsItsOwnText(int dx, int dy, object expected)
    {
        if (!OriginalText.Available)
        {
            return;                                  // the format and the wording of the game's messages are read from its EXE: needs the game
        }

        Assert.Equal(expected is OriginalMessage message ? OriginalText.Get(message) : (string)expected, Shown(dx, dy));
    }

    [Theory]
    [InlineData(0x27, 0x18)]                    // left of the columns
    [InlineData(0xAC, 0x18)]                    // right of the columns
    [InlineData(0x30, 0x17)]                    // above the first row
    [InlineData(0x30, 0x28)]                    // between the music row and the sound row
    [InlineData(0x30, 0x2A)]
    [InlineData(0x30, 0x3B)]                    // between the sound row and the difficulty
    [InlineData(0x30, 0x3D)]
    [InlineData(0x30, 0x5E)]                    // below the last row
    [InlineData(0x54, 0x50)]                    // the gaps between the three buttons
    [InlineData(0x6C, 0x50)]
    [InlineData(0x89, 0x50)]
    [InlineData(0x8A, 0x50)]
    public void APositionOverNoControlShowsTheDefaultEmptyText(int dx, int dy) => Assert.Equal("", Shown(dx, dy, somethingShownBefore: true));

    [Theory]
    [InlineData((short)2)]
    [InlineData((short)4)]
    [InlineData((short)8)]
    public void TheActionsTwoFourAndEightShowHelp(short action) => Assert.Equal("GAME MENU", Shown(0x70, 0x50, action));

    [Theory]
    [InlineData((short)0)]
    [InlineData((short)1)]
    [InlineData((short)3)]
    [InlineData((short)6)]
    [InlineData((short)0x40)]
    public void OtherActionsDoNothing(short action) => Assert.Null(Shown(0x70, 0x50, action));

    [Fact]
    public void ThePointerLeftOfTheWindowWrapsAsASignedWordAndShowsTheDefault()
    {
        var (help, canvas, w) = Create();
        w.World.HudText.DrawDescription(canvas, 0x2C06, "OLD");
        canvas.Log.Clear();
        var message = new short[12];
        message[2] = 2;
        message[6] = 0;                         // dx = -100
        message[7] = (short)(Top + 0x18);

        help.Hover(message);

        Assert.Equal(1, canvas.Log.Count(l => l.StartsWith("format", StringComparison.Ordinal)));
        Assert.EndsWith(",]", canvas.Log.Single(l => l.StartsWith("format", StringComparison.Ordinal)));
    }

    [Fact]
    public void TheSameTextTwiceIsDrawnOnce()
    {
        var (help, canvas, _) = Create();
        var message = new short[12];
        message[2] = 2;
        message[6] = (short)(Left + 0x70);
        message[7] = (short)(Top + 0x50);

        help.Hover(message);
        help.Hover(message);

        Assert.Equal(1, canvas.Log.Count(l => l.StartsWith("format", StringComparison.Ordinal)));
    }

    [Fact]
    public void WithoutAMainWindowTheCallbackThrows()
    {
        var w = new PartsWorld();
        var help = new OptionsHelp(w.World.HudText);
        var message = new short[12];
        message[2] = 2;
        Assert.Throws<InvalidOperationException>(() => help.Hover(message));
    }
}
