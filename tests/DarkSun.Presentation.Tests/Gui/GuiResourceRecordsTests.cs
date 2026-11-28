using System.Text;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Core.Frontend;
using DarkSun.Presentation.Gui;

namespace DarkSun.Presentation.Tests.Gui;

/// <summary>
/// The resource readers of the GUI stack (src/DarkSun.Presentation/Gui/GuiResourceRecords.cs, GuiGameResources.cs): synthetic resources that put every field at the offset
/// the ported records name, and the player's RESOURCE.GFF (without it those tests report nothing to check). There is no original capture of a decoded record; the real-file tests
/// check the readers against the old GuiArt reader (an independent reading of the same bytes) and against the facts the window code relies on (every template entry loads).
/// </summary>
public sealed class GuiResourceRecordsTests
{
    private static GuiGameResources? Game()
    {
        var folder = GameDirectory.Locate();
        return folder is null || !File.Exists(Path.Combine(folder, "RESOURCE.GFF")) ? null : GuiGameResources.Open(folder);
    }

    private static void Put(byte[] bytes, int at, int value, int size)
    {
        for (var k = 0; k < size; k++)
        {
            bytes[at + k] = (byte)(value >> (8 * k));
        }
    }

    [Fact]
    public void AButtonResourceFillsTheRecordFromItsOffsets()
    {
        var bytes = new byte[0x72];
        Encoding.ASCII.GetBytes("BUTN").CopyTo(bytes, 0);
        Put(bytes, 8, 0x33F4, 4);
        Put(bytes, 0x0C, 0x1234, 2);
        Put(bytes, 0x0E, 0x0011, 2);
        Put(bytes, 0x28, 42, 2);
        Put(bytes, 0x2A, 12, 2);
        Put(bytes, 0x2C, 0x4E20, 4);
        Put(bytes, 0x34, 0x4E21, 4);
        Encoding.ASCII.GetBytes("Cap").CopyTo(bytes, 0x3C);
        Put(bytes, 0x58, 0x00A0, 2);
        Put(bytes, 0x64, 0x32CE, 4);
        bytes[0x6C] = (byte)'D';
        bytes[0x6D] = 4;
        Encoding.ASCII.GetBytes("DROP").CopyTo(bytes, 0x6E);

        var control = GuiResourceRecords.Control(bytes)!;

        Assert.Equal(("BUTN", 0x33F4, 42, 12), (control.Tag, control.Id, control.Width, control.Height));
        Assert.Equal((0x1234, 0x0011, 0x00A0), (control.Flags, control.DrawFlags, control.Status));
        Assert.Equal((0x4E20u, 0x4E21u, 0x32CEu), (control.BitmapId, control.SecondBitmapId, control.IconId));
        Assert.Equal(("Cap", (byte)'D', "DROP"), (control.Caption, control.Hotkey, control.Label));
    }

    [Fact]
    public void AnApfmResourceTakesThePortedTagAndItsOwnFields()
    {
        var bytes = new byte[0x74];
        Encoding.ASCII.GetBytes("APFM").CopyTo(bytes, 0);
        Put(bytes, 8, 0x2BD0, 4);
        Put(bytes, 0x28, 18, 2);
        Put(bytes, 0x2A, 18, 2);
        Put(bytes, 0x62, 0x01020304, 4);
        Put(bytes, 0x66, 7, 2);
        Put(bytes, 0x68, 0xFFFE, 2);
        Put(bytes, 0x6A, 3, 2);

        var control = GuiResourceRecords.Control(bytes)!;

        Assert.Equal(GuiControlTag.Apfm, control.Tag);
        Assert.Equal((0x01020304u, 7, -2, 3), (control.UserData, control.HoverId, control.DragOffsetX, control.DragOffsetY));
        Assert.Equal(0u, control.IconId);
        Assert.Equal("APFM", control.Tag);
    }

    [Fact]
    public void ATooShortResourceIsNoRecord()
    {
        Assert.Null(GuiResourceRecords.Control(new byte[0x20]));
        Assert.Null(GuiResourceRecords.Ebox(new byte[0x20]));
        Assert.Null(GuiResourceRecords.Window(new byte[0x20]));
        Assert.Null(GuiResourceRecords.Accelerators(new byte[4]));
    }

    [Fact]
    public void AnAcceleratorTableReadsItsFiveByteEntries()
    {
        var bytes = new byte[0x0E + 2 * 5];
        Put(bytes, 0x0C, 2, 2);
        Put(bytes, 0x0E + 1, 0x53, 2);
        Put(bytes, 0x0E + 3, 0x1FA4, 2);
        Put(bytes, 0x0E + 5 + 1, 0x73, 2);
        Put(bytes, 0x0E + 5 + 3, 0x1FA5, 2);

        var table = GuiResourceRecords.Accelerators(bytes)!;

        Assert.Equal([new GuiAccelerator(0x53, 0x1FA4), new GuiAccelerator(0x73, 0x1FA5)], table.Entries);
    }

    [Fact]
    public void AWindowResourceReadsItsSubRecordNameAndEntries()
    {
        var name = "Title";
        var bytes = new byte[0x105 + name.Length + 2 * 30];
        Encoding.ASCII.GetBytes("WIND").CopyTo(bytes, 0);
        Put(bytes, 8, 3011, 4);
        Put(bytes, 0x9E, 0x0100, 2);
        Put(bytes, 0xA2, 0x0002, 2);
        Put(bytes, 0xA4, 0x0003, 2);
        Put(bytes, 0xBE, 110, 2);
        Put(bytes, 0xC0, 64, 2);
        Put(bytes, 0xC2, 20087, 4);
        bytes[0xF2] = (byte)name.Length;
        bytes[0xF3] = 2;
        Encoding.ASCII.GetBytes(name).CopyTo(bytes, 0x105);
        var first = 0x105 + name.Length;
        Encoding.ASCII.GetBytes("BUTN").CopyTo(bytes, first + 4);
        Put(bytes, first + 8, 2049, 4);
        Put(bytes, first + 0x0C, 12, 2);
        Put(bytes, first + 0x0E, 0xFFFB, 2);
        Encoding.ASCII.GetBytes("APFM").CopyTo(bytes, first + 30 + 4);
        Put(bytes, first + 30 + 8, 0x2BD0, 4);
        Put(bytes, first + 30 + 0x1C, 0x8000, 2);

        var window = GuiResourceRecords.Window(bytes)!;

        Assert.Equal((3011u, (ushort)0x0100, "Title"), (window.Id, window.Flags, window.Title));
        Assert.Equal(("WIND", 110, 64, (ushort)2, (ushort)3, 20087u), (window.Body.Tag, window.Body.Width, window.Body.Height, window.Body.Flags, window.Body.DrawFlags, window.Body.BitmapId));
        Assert.Equal(2, window.Entries.Count);
        Assert.Equal(("BUTN", 2049u, (short)12, (short)-5), (window.Entries[0].Tag, window.Entries[0].Id, window.Entries[0].Left, window.Entries[0].Top));
        Assert.Equal((GuiControlTag.Apfm, 0x2BD0u, (ushort)0x8000), (window.Entries[1].Tag, window.Entries[1].Id, window.Entries[1].Flags));
    }

    [Fact]
    public void AnEntryCountThatPassesTheEndIsNoWindow()
    {
        var bytes = new byte[0x105 + 30];
        bytes[0xF3] = 2;
        Assert.Null(GuiResourceRecords.Window(bytes));
    }

    [Fact]
    public void TheGamesWindowTemplatesAgreeWithTheOldReader()
    {
        if (Game() is not { } game)
        {
            return;
        }
        var folder = GameDirectory.Locate()!;
        var gpl = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "GPLDATA.GFF")));
        var old = GuiArt.Load(game.Archive, gpl);
        foreach (var id in new[] { 0x34BC, 0x2CEC, 0x34BD, 0x3C8E })
        {
            var window = game.Read(id)!;
            var expected = old.Window(id)!;
            Assert.Equal((expected.Width, expected.Height), (window.Body.Width, window.Body.Height));
            Assert.Equal(expected.Controls.Count, window.Entries.Count);
            for (var k = 0; k < expected.Controls.Count; k++)
            {
                Assert.Equal((expected.Controls[k].Tag, (uint)expected.Controls[k].Id, expected.Controls[k].X, expected.Controls[k].Y),
                    (window.Entries[k].Tag, window.Entries[k].Id, (int)window.Entries[k].Left, (int)window.Entries[k].Top));
            }
        }
    }

    [Fact]
    public void TheGamesControlResourcesAgreeWithTheOldReader()
    {
        if (Game() is not { } game)
        {
            return;
        }
        var folder = GameDirectory.Locate()!;
        var old = GuiArt.Load(game.Archive, GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "GPLDATA.GFF"))));
        var drop = (GuiControlRecord)game.Read("BUTN", 0x33F4)!;
        Assert.Equal(("DROP", 42, 12, 0x32CEu), (drop.Label, drop.Width, drop.Height, drop.IconId));
        var cell = (GuiControlRecord)game.Read(GuiControlTag.Apfm, 0x2BD0)!;
        Assert.Equal((18, 18), (cell.Width, cell.Height));
        foreach (var chunk in game.Archive.Chunks(GffTag.Parse("BUTN")))
        {
            var record = (GuiControlRecord)game.Read("BUTN", (uint)chunk.Id)!;
            var expected = old.Control("BUTN", chunk.Id)!;
            Assert.Equal((expected.Width, expected.Height, (uint)expected.IconId), (record.Width, record.Height, record.IconId));
            // the old reader keeps a label only when its length byte is below 32 and every character prints; the length byte may also be longer than the text it counts
            // (a placeholder such as XXXXX followed by a NUL), which the ported initialiser measures up to the NUL
            if (expected.Label.Length != 0)
            {
                Assert.Equal(expected.Label, record.Label);
            }
        }
    }

    [Fact]
    public void TheGamesTextBoxAndAcceleratorTableDecode()
    {
        if (Game() is not { } game)
        {
            return;
        }
        var ebox = (GuiEboxResource)game.Read("EBOX", 4001)!;
        Assert.Equal((4001, 0, 0, 165, 13), (ebox.Control.Id, ebox.Control.Left, ebox.Control.Top, ebox.Control.Width, ebox.Control.Height));
        Assert.Equal((1, 1, 1, 64), (ebox.Box.LineCapacity, ebox.Box.RecordCapacity, ebox.Box.PointCapacity, ebox.Box.TextSize));
        var accelerators = (GuiAcceleratorTable)game.Read("ACCL", 8100)!;
        Assert.Equal(8, accelerators.Entries.Count);
        Assert.Equal(new GuiAccelerator('S', 0x1FA4), accelerators.Entries[0]);
        Assert.Equal(new GuiAccelerator('s', 0x1FA5), accelerators.Entries[1]);
    }

    [Fact]
    public void EveryEntryOfEveryGameWindowLoads()
    {
        if (Game() is not { } game)
        {
            return;
        }
        var windows = game.Archive.Chunks(GffTag.Parse("WIND")).ToList();
        Assert.True(windows.Count >= 26);
        foreach (var chunk in windows)
        {
            var window = game.Read(chunk.Id)!;
            foreach (var entry in window.Entries)
            {
                Assert.True(game.Read(entry.Tag, entry.Id) is not null, $"WIND {chunk.Id}: {entry.Tag} {entry.Id} has no resource");
            }
            if (window.Body.BitmapId != 0)
            {
                Assert.NotNull(game.LoadGuiBitmap("BMP ", window.Body.BitmapId));
            }
        }
    }

    [Fact]
    public void TheGameHasNoMenuResources()
    {
        if (Game() is not { } game)
        {
            return;
        }
        Assert.DoesNotContain(game.Archive.Types, t => t.Tag == GffTag.Parse("MENU"));
        Assert.Null(game.LoadMenu(1));
    }

    [Fact]
    public void ABitmapMeasuresItsFramesAndRefusesTheOthers()
    {
        if (Game() is not { } game)
        {
            return;
        }
        var icon = game.LoadGuiBitmap("ICON", 0x32CE)!;
        Assert.True(icon.FrameCount >= 1);
        Assert.True(icon.Width(0) > 0 && icon.Height(0) > 0);
        Assert.Equal(-1, icon.Width((uint)icon.FrameCount));
        Assert.Equal(-1, icon.Height(0xFFFF_FFFF));
        Assert.Null(game.LoadGuiBitmap("WIND", 3000));
        Assert.Null(game.LoadGuiBitmap("ICON", 0x7FFF_0000));
        Assert.NotNull(game.Size(true, 0x32CE));
        Assert.Null(game.Size(false, 0x7FFF_0000));
    }

    [Fact]
    public void TheRecolourGateChangesABitmapOnlyWhenTheFlagAndTableAreSet()
    {
        if (Game() is not { } game)
        {
            return;
        }
        var flags = 0;
        var resources = new GuiGameResources(game.Archive, () => flags) { RecolourTable = Enumerable.Range(0, 256).Select(i => (byte)(255 - i)).ToArray() };
        var plain = resources.LoadGuiBitmap("ICON", 0x32CE)!;
        var before = plain.Image(0)!.Pixels.ToArray();
        Assert.Equal(0, resources.Prepare(plain));
        Assert.Equal(before, plain.Image(0)!.Pixels);
        flags = 8;
        var recoloured = resources.LoadGuiBitmap("ICON", 0x32CE)!;
        Assert.Equal(0, resources.Prepare(recoloured));
        var after = recoloured.Image(0)!.Pixels;
        Assert.Equal(before.Select(p => (byte)(255 - p)).ToArray(), after);
        Assert.Equal(-1, resources.Prepare("not a bitmap"));
    }

    [Fact]
    public void TheFontSetMeasuresAndRemapsBothShapes()
    {
        if (Game() is not { } game)
        {
            return;
        }
        var fonts = new GuiFontSet(game.FontImage);
        Assert.Equal(fonts.Text.Height, fonts.FontHeight);
        Assert.Equal(fonts.Text.Width((byte)'H'), fonts.GlyphWidth((sbyte)'H'));
        Assert.Equal(fonts.Text.TextWidth("HELLO"u8), fonts.TextWidth("HELLO\0IGNORED"u8));
        Assert.Equal(fonts.Text.MaxGlyphWidth(out _), fonts.MaxGlyphWidth());
        fonts.SetColor(0x14, 0x1D);
        Assert.Equal(0x1D, fonts.ColorOf(0x14));
        Assert.Equal(0x1D, fonts.Text.ColorMap[0x14]);
        Assert.Equal(fonts.Text.RemapCount, fonts.Ui.WordAt(6));
        Assert.NotEqual(0, fonts.Text.RemapCount);
        fonts.Reset();
        Assert.Equal(0x14, fonts.ColorOf(0x14));
        Assert.Equal(fonts.Text.RemapCount, fonts.Ui.WordAt(6));
    }
}
