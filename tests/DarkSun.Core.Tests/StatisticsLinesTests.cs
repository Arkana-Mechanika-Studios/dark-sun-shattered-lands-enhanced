using System.Buffers.Binary;
using System.Text;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.Tests;

/// <summary>
/// The statistics screen's class line and weapon lines (overlay 199, sub_91AF4 from its matched C and sub_91C14 from its symbolic assembly), over
/// <see cref="PartsWorld"/>. The original has no captured case for them.
/// </summary>
public sealed class StatisticsLinesTests
{
    private const int Sword = 5;
    private const int SwordTemplate = 2;
    private const int DataSegment = 297312;
    private const int Left = 100;
    private const int Top = 50;

    // the picture table: only the frame set (index 8) is there
    private sealed class Pictures(List<string> log, bool frames = true) : IPieceBitmapSource
    {
        public IPieceBitmap? Read(int index) => index == StatisticsLines.FrameSet && frames ? new NamedBitmap("frames", 20, 20, log) : null;
    }

    private sealed class Rig
    {
        public PartsWorld Parts { get; } = new();

        public RecordingPartyPresentation Draws { get; } = new();

        public PartsCanvas Window { get; } = new() { Left = Left, Top = Top };

        public List<string> Log => Window.Log;

        public StatisticsLines Lines { get; }

        // member 0 holds the sword (a melee weapon of template 2) in the weapon hand
        public Rig(bool frames = true)
        {
            Parts.Describe(Sword, 100, SwordTemplate, 0);
            PartsWorld.Word(Parts.Items, Sword * 21 + 18, 1);
            Parts.Template(SwordTemplate)[10] = 1;
            Parts.Handle(PartsWorld.Held, ObjectKind.Item, Sword);
            PartsWorld.Word(Parts.Combat, 10, PartsWorld.Held);
            Parts.World.PartyPresentation = Draws;
            Parts.World.Inventory.State.SelectedActor = 0;
            // the three weapon lines' controls: 20 by 20 at (10, 5), (40, 5) and (70, 5)
            Window.Controls = new GuiControls(Enumerable.Range(0, 3)
                .Select(i => new GuiControlRecord("APFM", StatisticsLines.FirstLineControl + i, 10 + 30 * i, 5, 20, 20)));
            Lines = new StatisticsLines(Parts.World, new PieceBitmaps(new Pictures(Log, frames))) { Window = Window };
        }

        public void Picture(int picture, int width, int height)
        {
            PartsWorld.Word(Parts.Items, Sword * 21 + 12, picture);
            Draws.Bitmaps[picture] = new NamedBitmap($"bmp{picture}", width, height, Log);
        }
    }

    private static string Frame(int line) => $"put frames {Left + 10 + 30 * line} {Top + 5} 2";

    [Fact]
    public void AMeleeWeaponIsDrawnCentredInItsLineAndRecordedForTheHover()
    {
        var rig = new Rig();
        rig.Picture(0x77, 10, 12);

        rig.Lines.DrawWeaponLines();

        // the sword is the first melee weapon (line 1); its slot byte is 0, so it takes the place 1: the control at (40, 5); the 10 by 12 picture is centred in 16 by 16
        Assert.Equal([Frame(0), Frame(1), Frame(2), $"put bmp119 {Left + 40 + 3 + 1} {Top + 5 + 2 + 1} 0", "refresh"], rig.Log);
        Assert.Equal(["load bitmap 77"], rig.Draws.Calls);
        Assert.Equal(Sword, rig.Parts.World.StatisticsHover.Items[1]);
        Assert.Equal(1, rig.Parts.World.StatisticsHover.Texts[1]);
        Assert.Equal(-1, rig.Parts.World.StatisticsHover.Items[0]);
        Assert.Equal(-1, rig.Parts.World.StatisticsHover.Items[2]);
    }

    [Fact]
    public void ThePlaceOfALaterWeaponIsTwoWhenItsSlotByteIsTen()
    {
        var rig = new Rig();
        rig.Picture(0x77, 16, 16);
        rig.Parts.Items[Sword * 21 + 17] = 0x0A;

        rig.Lines.DrawWeaponLines();

        Assert.Equal(Sword, rig.Parts.World.StatisticsHover.Items[2]);
        Assert.Equal(-1, rig.Parts.World.StatisticsHover.Items[1]);
        Assert.Equal($"put bmp119 {Left + 70 + 1} {Top + 5 + 1} 0", rig.Log[3]);
    }

    [Fact]
    public void AnOversizePictureIsCutToTheSquareInASubSurface()
    {
        var rig = new Rig();
        rig.Picture(0x77, 30, 16);

        rig.Lines.DrawWeaponLines();

        Assert.Equal(["load bitmap 77", $"clipped bmp119 {Left + 41} {Top + 6} {Left + 41} {Top + 6} {Left + 56} {Top + 21}"], rig.Draws.Calls);
        Assert.Equal([Frame(0), Frame(1), Frame(2), "refresh"], rig.Log);
    }

    [Fact]
    public void AClipThatCannotBeMadeEndsTheDrawWithoutTheRefresh()
    {
        var rig = new Rig();
        rig.Picture(0x77, 17, 16);
        rig.Draws.ClipSucceeds = false;

        rig.Lines.DrawWeaponLines();

        Assert.Equal([Frame(0), Frame(1), Frame(2)], rig.Log);
    }

    [Fact]
    public void AWeaponWithNoPictureAsksTheDefinitionAndIsLeftUndrawnWhenThereIsNone()
    {
        var rig = new Rig();
        rig.Parts.Items[Sword * 21 + 12] = 0;

        rig.Lines.DrawWeaponLines();

        // no resource source is set, so the item has no icon word: nothing is read, nothing hovers
        Assert.Empty(rig.Draws.Calls);
        Assert.Equal(-1, rig.Parts.World.StatisticsHover.Items[1]);
        Assert.Equal([Frame(0), Frame(1), Frame(2), "refresh"], rig.Log);
    }

    [Fact]
    public void APictureThatCannotBeReadLeavesTheLineEmpty()
    {
        var rig = new Rig();
        PartsWorld.Word(rig.Parts.Items, Sword * 21 + 12, 0x77);

        rig.Lines.DrawWeaponLines();

        Assert.Equal(["load bitmap 77"], rig.Draws.Calls);
        Assert.Equal(-1, rig.Parts.World.StatisticsHover.Items[1]);
    }

    [Fact]
    public void AControlTheWindowDoesNotHaveDropsThePictureButTheHoverIsRecorded()
    {
        var rig = new Rig();
        rig.Picture(0x77, 8, 8);
        rig.Window.Controls = new GuiControls(Enumerable.Range(0, 3)
            .Where(i => i != 1)
            .Select(i => new GuiControlRecord("APFM", StatisticsLines.FirstLineControl + i, 10 + 30 * i, 5, 20, 20)));

        rig.Lines.DrawWeaponLines();

        Assert.Equal(Sword, rig.Parts.World.StatisticsHover.Items[1]);
        // the missing control leaves the last rectangle: the second frame lands on the first line's, and no picture is drawn
        Assert.Equal([Frame(0), Frame(0), Frame(2), "refresh"], rig.Log);
    }

    [Fact]
    public void WithoutTheFrameSetNoFrameIsDrawn()
    {
        var rig = new Rig(frames: false);
        rig.Picture(0x77, 16, 16);

        rig.Lines.DrawWeaponLines();

        Assert.DoesNotContain(rig.Log, l => l.StartsWith("put frames", StringComparison.Ordinal));
        Assert.Contains($"put bmp119 {Left + 41} {Top + 6} 0", rig.Log);
    }

    [Fact]
    public void ARangedWeaponTakesTheFirstLine()
    {
        var rig = new Rig();
        rig.Picture(0x77, 16, 16);
        rig.Parts.Template(SwordTemplate)[10] = 5;                                  // a range above 1: a ranged weapon

        rig.Lines.DrawWeaponLines();

        Assert.Equal(Sword, rig.Parts.World.StatisticsHover.Items[0]);
        Assert.Equal(-1, rig.Parts.World.StatisticsHover.Items[1]);
        Assert.Contains($"put bmp119 {Left + 10 + 1} {Top + 5 + 1} 0", rig.Log);
    }

    // ---- the class line

    private static PartsData ClassData()
    {
        var exe = new byte[DataSegment + 0x3600];
        void Text(int offset, string text) => Encoding.Latin1.GetBytes(text).CopyTo(exe, DataSegment + offset);
        Text(0x1CEA, "%C%C%C%s");
        Text(0x1D79, "%C%C%C%s%C/%C%s");
        // the class name table at DS:1200: sixteen far pointers to "Class 1" to "Class 16"
        for (var i = 0; i < 16; i++)
        {
            Text(0x2000 + i * 12, $"Class {i + 1}");
            BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(DataSegment + 0x1200 + i * 4), (ushort)(0x2000 + i * 12));
            BinaryPrimitives.WriteUInt16LittleEndian(exe.AsSpan(DataSegment + 0x1200 + i * 4 + 2), 0x4356);
        }
        return PartsData.FromExecutable(exe);
    }

    [Fact]
    public void TheClassLineIsWrittenWithTheNamesOfTheTableAtDs1200AndTheColoursWhileTheWindowIsOpen()
    {
        var rig = new Rig();
        rig.Parts.World.InterfaceData = ClassData();
        var character = new byte[71];
        character[33] = 2;
        character[34] = 4;

        rig.Lines.DrawClassLine(rig.Window, character, 7, 8);

        Assert.Equal(["format 7,8 %C%C%C%s%C/%C%s [0,255,254,64,20,18,Class 2,254,17,254,56,Class 4]"], rig.Log);
    }

    [Fact]
    public void WithoutTheStatisticsWindowEveryNameTakesTheTextColour()
    {
        var rig = new Rig();
        rig.Parts.World.InterfaceData = ClassData();
        rig.Lines.Window = null;
        var character = new byte[71];
        character[33] = 2;
        character[34] = 4;

        rig.Lines.DrawClassLine(rig.Window, character, 7, 8);

        Assert.Equal(["format 7,8 %C%C%C%s%C/%C%s [0,255,254,17,20,18,Class 2,254,17,254,17,Class 4]"], rig.Log);
    }

    [Fact]
    public void ACharacterWithoutAClassWritesNothing()
    {
        var rig = new Rig();
        rig.Parts.World.InterfaceData = ClassData();

        rig.Lines.DrawClassLine(rig.Window, new byte[71], 7, 8);

        Assert.Empty(rig.Log);
    }
}
