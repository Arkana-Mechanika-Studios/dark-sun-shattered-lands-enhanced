using System.Buffers.Binary;
using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Tests;

/// <summary>
/// The experience line of the character sheets (sub_712C9 exe 0x67CD9) and the coloured text routine it ends with (sub_29C30 exe 0x1F030), worked out by hand from
/// the disassembly and the matched C. The original has no captured case for them.
/// </summary>
public sealed class ExperienceLineTests
{
    private const int Segment = 0x38F0;

    // a stand-in for the executable: only the class tables' segment, 38F0, has content
    private static byte[] Exe() => new byte[Segment * 16 + 0x5400 + 0x1000];

    private static void Threshold(byte[] exe, int cls, int level, ushort hundreds) =>
        BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(Segment * 16 + 0x5400 + 0x27C + 0x28 * cls + 2 * level), hundreds);

    private static byte[] Character(int experience, (int Class, int Level)[] classes, byte race = 2)
    {
        var record = new byte[71];
        BinaryPrimitives.WriteInt32LittleEndian(record, experience);
        record[0x18] = race;
        for (var slot = 0; slot < 3; slot++)
        {
            record[0x21 + slot] = (byte)(slot < classes.Length ? classes[slot].Class : 0);
            record[0x24 + slot] = (byte)(slot < classes.Length ? classes[slot].Level : 9);
        }
        return record;
    }

    private static ExperienceLine Line(byte[] exe) => new(CreationTables.FromExecutable(exe));

    [Fact]
    public void TheNextLevelsThresholdIsHundredTimesTheTablesWordForTheClassAndLevel()
    {
        var exe = Exe();
        Threshold(exe, 4, 3, 50);
        Assert.Equal("EXP:1234 (5000) ", Line(exe).Text(Character(1234, [(4, 3)])));
    }

    [Fact]
    public void TheSmallestThresholdThatIsNotZeroOfTheClassesIsShown()
    {
        var exe = Exe();
        Threshold(exe, 4, 3, 50);
        Threshold(exe, 5, 2, 30);
        Threshold(exe, 6, 4, 0);
        Assert.Equal("EXP:900 (3000) ", Line(exe).Text(Character(900, [(4, 3), (5, 2), (6, 4)])));
    }

    [Fact]
    public void AZeroThresholdOfTheFirstClassGivesWayToALaterOneOfAnySize()
    {
        var exe = Exe();
        Threshold(exe, 5, 2, 70);
        Assert.Equal("EXP:10 (7000) ", Line(exe).Text(Character(10, [(4, 3), (5, 2)])));
    }

    [Fact]
    public void AHumanCountsOnlyItsFirstClass()
    {
        var exe = Exe();
        Threshold(exe, 4, 3, 50);
        Threshold(exe, 5, 2, 30);
        Assert.Equal("EXP:900 (5000) ", Line(exe).Text(Character(900, [(4, 3), (5, 2)], race: 1)));
    }

    [Fact]
    public void ASlotWithLevelNineOrNoClassIsSkippedAndNoThresholdLeavesOnlyTheSpace()
    {
        var exe = Exe();
        Threshold(exe, 4, 9, 99);
        Assert.Equal("EXP:900 ", Line(exe).Text(Character(900, [(4, 9)])));
        Assert.Equal("EXP:900 ", Line(exe).Text(Character(900, [(0, 3)])));
        Assert.Equal("EXP:900 ", Line(exe).Text(Character(900, [])));
    }

    [Fact]
    public void ANumberBelowTenGetsTheLabelsPaddingSpace()
    {
        Assert.Equal("EXP: 7 ", Line(Exe()).Text(Character(7, [])));
    }

    [Fact]
    public void TheClassIsASignedByteSoTheTablesIndexWrapsInSixteenBits()
    {
        var exe = Exe();
        // class 0xFF is -1: the word at 0x27C - 0x28 + 2 * 3
        BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(Segment * 16 + 0x5400 + 0x27C - 0x28 + 6), 12);
        Assert.Equal("EXP:55 (1200) ", Line(exe).Text(Character(55, [(0xFF, 3)])));
    }

    [Fact]
    public void DrawWritesTheTextInTheModesTextColourAndShade()
    {
        var exe = Exe();
        Threshold(exe, 4, 3, 50);
        var canvas = new PartsCanvas { TextColor = 0x2F, ShadeColor = 0x03 };
        Line(exe).Draw(canvas, Character(1234, [(4, 3)]), 12, 34);
        Assert.Equal(["text 12,34 47/3 'EXP:1234 (5000) '"], canvas.Log);
    }

    /// <summary>A window that does not draw text itself, so the default of <see cref="IWindowCanvas.DrawText"/> shows.</summary>
    private sealed class FormatOnlyCanvas : IWindowCanvas
    {
        public List<string> Log { get; } = [];

        public int Left => 0;

        public int Top => 0;

        public GuiControls Controls { get; } = new([]);

        public GuiColors Colors { get; } = new();

        public int TextColor => 0;

        public int ShadeColor => 0;

        public (int X, int Y) PointerPosition() => (0, 0);

        public void SetMode(int mode)
        {
        }

        public void FillRectangle(int left, int top, int right, int bottom, int color)
        {
        }

        public void FormatText(int x, int y, string format, params object[] arguments) =>
            Log.Add($"{x},{y} {format} [{string.Join(",", arguments)}]");

        public int TextWidth(string text) => 0;

        public void Present(int left, int top, int right, int bottom)
        {
        }

        public void Redraw()
        {
        }

        public void SetControlText(int control, string text)
        {
        }

        public void SetTextBox(int control, string text)
        {
        }

        public void Refresh()
        {
        }
    }

    [Fact]
    public void TheDefaultTextRoutineRemapsThreeFontColoursAndWritesTheText()
    {
        var canvas = new FormatOnlyCanvas();
        ((IWindowCanvas)canvas).DrawText("HELLO", 5, 6, 0x2F, 0x03);
        // the remaps are 0 -> 0xFF (the low word of the dword 0xFE00FF), 0xFE -> the foreground and 0x14 -> the background
        Assert.Equal(["5,6 %C%C%C%s [0,255,254,47,20,3,HELLO]"], canvas.Log);
    }

    [Fact]
    public void TheExperienceLineEndsWithTheSameWindowCallAsTheDefaultTextRoutine()
    {
        var exe = Exe();
        var canvas = new FormatOnlyCanvas();
        Line(exe).Draw(canvas, Character(7, []), 1, 2);
        Assert.Equal(["1,2 %C%C%C%s [0,255,254,0,20,0,EXP: 7 ]"], canvas.Log);
    }
}
