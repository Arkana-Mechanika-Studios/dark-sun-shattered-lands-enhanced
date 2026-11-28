using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;
using DarkSun.Core.World.Inventory;
using DarkSun.Presentation.Gui;
using DarkSun.Presentation.Gui.Inventory;

namespace DarkSun.Presentation.Tests.Gui;

/// <summary>
/// The product implementations of the party screens' seams (src/DarkSun.Presentation/Gui/Inventory) over a GUI stack on the player's game and a saved party. The original has
/// no pixel capture of these windows (the frontend contracts hold calls and states only), so each piece is checked against the facts the matched routines give and, for pictures, against
/// the independent decoding of the resource by the content layer. Without the game and the maintainers' saved game SAVE01.SAV (not published) the tests report nothing to check.
/// </summary>
public sealed class GuiInventoryCanvasTests
{
    private const int InventoryWindow = 0x34BC;
    private const int StatisticsWindow = 0x2CEC;

    private static int Differences(IndexedCanvas actual, IndexedCanvas expected, Func<int, int, bool>? skip = null)
    {
        var count = 0;
        for (var y = 0; y < expected.Height; y++)
        {
            for (var x = 0; x < expected.Width; x++)
            {
                var at = y * expected.Width + x;
                if ((skip?.Invoke(x, y) ?? false) || (actual.Covered[at] == expected.Covered[at] && (!expected.Covered[at] || actual.Pixels[at] == expected.Pixels[at])))
                {
                    continue;
                }
                count++;
            }
        }
        return count;
    }

    private static IndexedCanvas Copy(IndexedCanvas canvas)
    {
        var copy = new IndexedCanvas(canvas.Width, canvas.Height);
        canvas.Pixels.CopyTo(copy.Pixels, 0);
        canvas.Covered.CopyTo(copy.Covered, 0);
        return copy;
    }

    [Fact]
    public void TheStacksDefaultsAreTheKitsCanvasAndPieces()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var window = rig.Stack.OpenWindow(StatisticsWindow, 0, 9)!;
        var canvas = Assert.IsType<GuiWindowCanvas>(rig.Stack.Screens.Canvas(window));
        Assert.Same(canvas, rig.Stack.Screens.Canvas(window));
        Assert.Same(window, canvas.Window);
        Assert.Equal((0, 9), (canvas.Left, canvas.Top));
        Assert.Same(window.Controls, canvas.Controls);
        Assert.Same(rig.Stack.Colors, canvas.Colors);
        Assert.NotNull(rig.Stack.Screens.LoadPieces(8));
        Assert.Null(rig.Stack.Screens.LoadPieces(46));
    }

    [Fact]
    public void TheTextAndShadeColoursStartAsTheExecutablesDataHasThem()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var window = rig.Stack.OpenWindow(StatisticsWindow, 0, 9)!;
        var canvas = rig.Stack.Inventory.Canvas(window);
        Assert.Equal(rig.World.InterfaceData!.Word(0x326E), (ushort)canvas.TextColor);
        Assert.Equal(rig.World.InterfaceData!.Word(0x3270), (ushort)canvas.ShadeColor);
        canvas.SetTextColor(0x2F);
        Assert.Equal(0x2F, rig.Stack.Inventory.Canvas(window).TextColor);
        canvas.SetMode(4);
        Assert.Equal(0x2F, canvas.TextColor);
    }

    [Fact]
    public void AFilledRectangleIsOffsetByTheWindowsOriginAndCornersAreIncluded()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var window = rig.Stack.OpenWindow(StatisticsWindow, 0, 9)!;
        var canvas = rig.Stack.Inventory.Canvas(window);
        var screen = rig.Stack.Screen;
        var before = (byte[])screen.Pixels.Clone();

        canvas.FillRectangle(300, 150, 303, 152, 0xE1);

        for (var y = 0; y < 200; y++)
        {
            for (var x = 0; x < 320; x++)
            {
                var inside = x is >= 300 and <= 303 && y is >= 159 and <= 161;
                Assert.Equal(inside ? (byte)0xE1 : before[y * 320 + x], screen.Pixels[y * 320 + x]);
            }
        }
    }

    [Fact]
    public void FormattedTextIsDrawnAtTheWindowsOriginWithTheFontsWidths()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var window = rig.Stack.OpenWindow(StatisticsWindow, 0, 9)!;
        var canvas = rig.Stack.Inventory.Canvas(window);
        var font = Font.Read(rig.Stack.Resources.FontImage);
        var width = "Rikus".Sum(c => font.Glyphs[(byte)c].Width);

        Assert.Equal(width, canvas.TextWidth("Rikus"));
        var screen = rig.Stack.Screen;
        var before = (byte[])screen.Pixels.Clone();
        canvas.FormatText(250, 140, IWindowCanvas.ColouredTextFormat, 0, 0xFF, 0xFE, 0x2F, 0x14, 0x11, "Rikus");

        // the ink lands in the glyph box: x from 250, y from 149 (the window's top is 9)
        var inked = new List<(int X, int Y)>();
        for (var at = 0; at < screen.Pixels.Length; at++)
        {
            if (screen.Pixels[at] != before[at])
            {
                inked.Add((at % 320, at / 320));
            }
        }
        Assert.True(inked.Count > 20);
        Assert.InRange(inked.Min(p => p.X), 250, 252);
        Assert.InRange(inked.Max(p => p.X), 250, 250 + width);
        Assert.InRange(inked.Min(p => p.Y), 149, 152);
        Assert.InRange(inked.Max(p => p.Y), 149, 149 + font.Height);
        Assert.Contains(inked, p => screen.Pixels[p.Y * 320 + p.X] == 0x2F);
    }

    [Fact]
    public void EveryPictureOfTheInterfaceTableLoadsAndMatchesTheContentLayersDecoding()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var resource = GffArchive.Parse(File.ReadAllBytes(Path.Combine(rig.Folder, "RESOURCE.GFF")));
        var table = new PieceBitmapTable(rig.World.InterfaceData!);
        for (var index = 0; index < PieceBitmaps.Count; index++)
        {
            var picture = rig.Stack.Screens.LoadPieces(index);
            Assert.True(picture is not null, $"picture {index}");
            Assert.True(picture.Width(0) > 0 && picture.Height(0) > 0, $"picture {index}");
            // the first two groups are BMP resources of RESOURCE.GFF
            if (table.ResourceId(index) is var id and >= 0)
            {
                var expected = Bitmap.Read(resource.ReadChunk(Bitmap.BitmapType, id)!).Frame(0)!;
                Assert.Equal((expected.Width, expected.Height), (picture.Width(0), picture.Height(0)));
            }
        }
        // the third group keeps one frame
        Assert.Equal(-1, rig.Stack.Screens.LoadPieces(40)!.Width(1));
        Assert.Null(rig.Stack.Screens.LoadPieces(-1));
    }

    [Fact]
    public void APictureIsDrawnWithItsCoveredPixelsAtThePoint()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var resource = GffArchive.Parse(File.ReadAllBytes(Path.Combine(rig.Folder, "RESOURCE.GFF")));
        var id = new PieceBitmapTable(rig.World.InterfaceData!).ResourceId(3);
        // the screen holds the software cursor at the start; the picture is drawn over the screen as it is
        var expected = Copy(rig.Stack.Screen);
        var image = Bitmap.Read(resource.ReadChunk(Bitmap.BitmapType, id)!).Frame(0)!.ToImage();
        expected.Draw(image, 40, 30, mirrored: false);

        rig.Stack.Inventory.Pieces.Draw(3, 40, 30, 0);

        Assert.Equal(0, Differences(rig.Stack.Screen, expected));
        Assert.True(image.Covered.Count(covered => covered) > 100);
    }

    [Fact]
    public void AClippedPictureShowsOnlyInsideTheBox()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var picture = rig.Stack.Screens.LoadPieces(3)!;
        var expected = new IndexedCanvas(320, 200);
        rig.Stack.Inventory.Pieces.Draw(3, 40, 30, 0);
        for (var at = 0; at < expected.Pixels.Length; at++)
        {
            (expected.Pixels[at], expected.Covered[at]) = (rig.Stack.Screen.Pixels[at], rig.Stack.Screen.Covered[at]);
        }
        Array.Clear(rig.Stack.Screen.Pixels);
        Array.Clear(rig.Stack.Screen.Covered);

        picture.DrawClipped(40, 30, 0, 50, 35, 59, 44);

        for (var y = 0; y < 200; y++)
        {
            for (var x = 0; x < 320; x++)
            {
                var inside = x is >= 50 and <= 59 && y is >= 35 and <= 44;
                var at = y * 320 + x;
                Assert.Equal(inside && expected.Covered[at], rig.Stack.Screen.Covered[at]);
                if (inside && expected.Covered[at])
                {
                    Assert.Equal(expected.Pixels[at], rig.Stack.Screen.Pixels[at]);
                }
            }
        }
    }

    [Fact]
    public void TheSliderBarFillsTheFrameToTheShareOfTheValue()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var window = rig.Stack.OpenWindow(StatisticsWindow, 0, 9)!;
        var canvas = rig.Stack.Inventory.Canvas(window);
        var resource = GffArchive.Parse(File.ReadAllBytes(Path.Combine(rig.Folder, "RESOURCE.GFF")));
        var frame = Bitmap.Read(resource.ReadChunk(Bitmap.BitmapType, SliderBar.FrameResource)!).Frame(0)!.ToImage();
        var fill = Bitmap.Read(resource.ReadChunk(Bitmap.BitmapType, SliderBar.FillResource)!).Frame(0)!.ToImage();

        // 5 of 10 is 0xA4 / 4 = 41 columns of the fill, 10 rows, from (x + 1, y + 1) of the window
        var expected = Copy(rig.Stack.Screen);
        expected.Draw(frame, 100, 109, mirrored: false);
        var bar = new IndexedCanvas(320, 200);
        bar.Draw(fill, 101, 110, mirrored: false);
        for (var y = 0; y < 200; y++)
        {
            for (var x = 0; x < 320; x++)
            {
                if (x is >= 101 and <= 101 + 41 && y is >= 110 and <= 119 && bar.Covered[y * 320 + x])
                {
                    expected.Pixels[y * 320 + x] = bar.Pixels[y * 320 + x];
                    expected.Covered[y * 320 + x] = true;
                }
            }
        }

        new SliderBar(rig.Stack.Inventory.Resources, rig.Stack.Inventory.Bars).Draw(canvas, 100, 100, 10, 5);

        Assert.Equal(0, Differences(rig.Stack.Screen, expected));
        Assert.Contains(Enumerable.Range(101, 41), x => bar.Covered[115 * 320 + x]);
    }

    [Fact]
    public void TheSliderBarsSurfaceIsGivenBack()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var bars = rig.Stack.Inventory.Bars;
        var surface = bars.CreateSubSurface(SliderBar.Screen, 10, 10, 20, 20);
        Assert.True(surface > 1);
        Assert.True(rig.Stack.Surfaces.IsAllocated((ushort)surface));
        bars.ReleaseSurface(surface);
        Assert.False(rig.Stack.Surfaces.IsAllocated((ushort)surface));
        Assert.Equal(rig.Stack.Cursor.Page, rig.Stack.Inventory.Page);
    }

    [Fact]
    public void TheItemDetailsHostReadsIconsTextsAndItemPicturesAndOpensTheDescriptionWindow()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var host = rig.Stack.Inventory.Details(rig.World);
        var resource = GffArchive.Parse(File.ReadAllBytes(Path.Combine(rig.Folder, "RESOURCE.GFF")));

        var icon = host.Icon(0x3B00)!;
        var expectedIcon = Bitmap.Read(resource.ReadChunk(Bitmap.IconType, 0x3B00)!);
        Assert.Equal((expectedIcon.Frame(3)!.Width, expectedIcon.Frame(3)!.Height), (icon.Width(3), icon.Height(3)));
        Assert.Null(host.Icon(0x7FFF));

        var text = host.Description(1)!;
        Assert.StartsWith("ARMOR:", text);
        Assert.DoesNotContain(' ', text);
        Assert.Null(host.Description(0x7FFF));

        // the party's items: the picture is the BMP the record's bitmap word, or its object definition, names
        var graph = rig.World.Contents.Gather(0);
        var pictured = 0;
        for (var at = 0; at < graph.Count; at++)
        {
            if (graph[at].Kind == DarkSun.Core.Objects.ObjectKind.Item && host.ItemPicture(graph[at].Index) is { } picture)
            {
                pictured++;
                Assert.True(picture.Width(0) > 0);
            }
        }
        Assert.True(pictured > 0);

        var window = host.OpenDescriptionWindow(0x56, 0x38);
        var canvas = Assert.IsType<GuiWindowCanvas>(window);
        Assert.Equal(0x3C8F, (int)canvas.Window.Id);
        Assert.Equal((0x56, 0x38), (window.Left, window.Top));
        host.SetControlCallback(window, 0x3B60, 0x60);
        Assert.Equal(GuiItemDetailsHost.DetailsHandle, window.Controls.Find(GuiControlTag.Apfm, 0x3B60)!.UserData);
        Assert.Equal(0x60, window.Controls.Find(GuiControlTag.Apfm, 0x3B60)!.Status & 0x60);
        window.SetTextBox(0x3C28, "     Hello");
    }

    [Fact]
    public void TheStringDialogsWindowFocusesRedrawsAndForwardsAsTheCallbackAsksFor()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var window = rig.Stack.OpenWindow(0xDAC, 0, 0)!;
        var forwarded = new List<GuiMessage>();
        var dialog = rig.Stack.Inventory.StringDialog(window, message =>
        {
            forwarded.Add(message);
            return 0;
        });
        var callback = new DarkSun.Core.Frontend.StringDialogCallback(rig.World, dialog);

        // a letter sets the input mode and goes to the text window's handler; the dialog redraws its edit control and window
        rig.World.StringReady = false;
        Assert.Equal(0, callback.Handle(GuiMessage.KeyPressed(0x1E61)));
        Assert.False(rig.World.StringReady);
        Assert.Equal(0x1E61, Assert.Single(forwarded).KeyWord);
        Assert.NotNull(rig.Stack.Highlight.Box);

        // enter accepts the line and nothing is forwarded
        Assert.Equal(0, callback.Handle(GuiMessage.KeyPressed(0x1C0D)));
        Assert.True(rig.World.StringReady);
        Assert.Single(forwarded);

        // without a handler of its own the dialog forwards nothing
        var plain = new DarkSun.Core.Frontend.StringDialogCallback(rig.World, rig.Stack.Inventory.StringDialog(window));
        Assert.Equal(0, plain.Handle(GuiMessage.KeyPressed(0x1E62)));
        Assert.Single(forwarded);
    }

    [Fact]
    public void ThePointerThePresentAndTheRedrawAreTheStacks()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var window = rig.Stack.OpenWindow(InventoryWindow, 0, 0)!;
        var canvas = rig.Stack.Inventory.Canvas(window);
        var shown = Copy(rig.Stack.Screen);

        rig.Stack.Cursor.MouseX = 123;
        rig.Stack.Cursor.MouseY = 77;
        Assert.Equal((123, 77), canvas.PointerPosition());

        // garbage over a button is gone after the window is shown again (its controls are drawn again)
        var button = window.Controls.Button(0x2C28)!;
        canvas.FillRectangle(button.Left + 2, button.Top + 2, button.Left + button.Width - 3, button.Top + button.Height - 3, 0xE1);
        Assert.NotEqual(shown.Pixels, rig.Stack.Screen.Pixels);
        canvas.Redraw();
        for (var y = button.Top; y < button.Top + button.Height; y++)
        {
            for (var x = button.Left; x < button.Left + button.Width; x++)
            {
                Assert.Equal(shown.Pixels[y * 320 + x], rig.Stack.Screen.Pixels[y * 320 + x]);
            }
        }

        // presenting a rectangle asks the display exchange for a redraw (the cursor's word; one page shows and draws, so nothing is flipped)
        rig.Stack.Cursor.RedrawPending = 0;
        canvas.Present(0, 0, 10, 10);
        Assert.Equal(1, rig.Stack.Cursor.RedrawPending);
        canvas.Refresh();
    }

    [Fact]
    public void AButtonsLabelKeepsTheRoomTheResourceGaveIt()
    {
        if (InventoryRig.Open() is not { } rig)
        {
            return;
        }
        var window = rig.Stack.OpenWindow(InventoryWindow, 0, 0)!;
        var canvas = rig.Stack.Inventory.Canvas(window);
        // the header button of the character screens is a length byte of 20 and 20 zero bytes: a label up to 20 characters fits, a longer one is cut
        Assert.Equal(20, window.Controls.Button(0x2C36)!.Label.Length);
        canvas.SetControlText(0x2C36, "TITHIAN OF THE BLACK SANDS");
        Assert.Equal("TITHIAN OF THE BLACK", window.Controls.Button(0x2C36)!.Label);
        canvas.SetControlText(0x2C36, "RIKUS");
        Assert.Equal("RIKUS" + new string(' ', 15), window.Controls.Button(0x2C36)!.Label);
    }
}
