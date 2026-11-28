using System.Buffers.Binary;
using System.Text.Json;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;
using DarkSun.Presentation.Gui;

namespace DarkSun.Presentation.Tests.Gui;

/// <summary>
/// The composed GUI stack (src/DarkSun.Presentation/Gui/GuiStack.cs) driven headless over the player's RESOURCE.GFF: windows opened through the original's window opener
/// and drawn through the original's widget routines onto the screen surface, and input records posted into the original's input queue. The original has no pixel capture of a GUI
/// window (oracle/contracts/frontend has the calls and states, text-window-pixels.json hashes of the text window only), so the screen is compared with the independent old
/// renderer's drawing of the same icons and checked against the facts the matched routines give. Without the game folder the tests report nothing to check.
/// </summary>
public sealed class GuiStackTests
{
    private const int TitleWindow = 3000;
    private const int StartGame = 2049;

    private static GuiStack? Create(Action<int>? fatal = null)
    {
        var folder = GameDirectory.Locate();
        if (folder is null || !File.Exists(Path.Combine(folder, "RESOURCE.GFF")))
        {
            return null;
        }
        return GuiStack.Create(GuiGameResources.Open(folder), new GuiStackOptions(Fatal: fatal));
    }

    private static byte[] MouseRecord(int x, int y, int bits)
    {
        var record = new byte[14];
        BinaryPrimitives.WriteUInt16LittleEndian(record, 2);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(2), 14);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(6), (ushort)x);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(8), (ushort)y);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(12), (ushort)bits);
        return record;
    }

    private static byte[] KeyRecord(int biosKey)
    {
        var record = new byte[14];
        BinaryPrimitives.WriteUInt16LittleEndian(record, 1);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(2), 14);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(6), (ushort)biosKey);
        return record;
    }

    // orig: sub_70F38 waits n vertical retraces after the page is shown (the roster's button flash 15, the spell picker's learned label 100)
    [Fact]
    public void ADelayShowsThePageAndWaitsTheRetracesOfTheHost()
    {
        if (Create() is not { } stack)
        {
            return;
        }
        var waits = new List<int>();
        stack.WaitRetraces = waits.Add;
        stack.Delay(15);
        stack.Delay(100);
        Assert.Equal([15, 100], waits);
    }

    // orig: sub_3531B installs the GUI's input queue with 0x400 bytes (2FC2:0158)
    [Fact]
    public void TheInputQueueHoldsTheOriginalsThousandAndTwentyFourBytes()
    {
        if (Create() is not { } stack)
        {
            return;
        }
        Assert.Equal(0x400, stack.Input.Capacity);
    }

    [Fact]
    public void TheStackComposesEveryPartOverOneScreen()
    {
        if (Create() is not { } stack)
        {
            return;
        }
        Assert.Equal((320, 200), (stack.Screen.Width, stack.Screen.Height));
        Assert.Same(stack.Screen, stack.Canvases.Canvas(0));
        Assert.Empty(stack.Windows.Windows);
        Assert.True(stack.Input.Installed);
        Assert.NotNull(stack.Cursor.Bitmap);
        Assert.Equal(256, stack.CurrentPalette().Entries.Count);
        Assert.Equal(stack.Resources.Chunk("PAL ", 1000)!.Take(3), new[] { stack.Dac.Read(0).Red, stack.Dac.Read(0).Green, stack.Dac.Read(0).Blue });
        Assert.Equal((short)0x1771, stack.CursorImages.Resource);
        // the party screens' seams are the kit's: a canvas needs a window, the pictures need the executable's data (GuiStackOptions.Parts)
        Assert.Throws<ArgumentNullException>(() => stack.Screens.Canvas(null!));
        Assert.Throws<NotSupportedException>(() => stack.Screens.LoadPieces(8));
    }

    [Fact]
    public void TheTitleWindowOpensThroughTheOpenerAndDrawsItsButtonIcons()
    {
        if (Create() is not { } stack)
        {
            return;
        }
        stack.SetInputMode(1);
        var window = stack.OpenWindow(TitleWindow, 0, 0)!;

        Assert.Equal(TitleWindow, (int)window.Id);
        Assert.Same(window, stack.Windows.Active);
        Assert.Equal(GuiControls.ShownWindowState, window.Flags & 0x1F);
        var buttons = window.Controls.All.Where(c => c.Tag == "BUTN").ToList();
        Assert.Equal(4, buttons.Count(b => b.IconId != 0));
        Assert.All(buttons.Where(b => b.IconId != 0), b => Assert.NotNull(b.Icon));

        // the icons on the screen are the icon frames of the file at the buttons' places, as the old renderer draws them
        var old = GuiArt.Load(stack.Resources.Archive, stack.Resources.Archive);
        var expected = new IndexedCanvas(320, 200);
        foreach (var button in buttons.Where(b => b.IconId != 0))
        {
            expected.Draw(old.Image("ICON", (int)button.IconId, 0)!, button.IconX, button.IconY, mirrored: false);
        }
        var differences = 0;
        var compared = 0;
        for (var at = 0; at < expected.Pixels.Length; at++)
        {
            if (expected.Covered[at])
            {
                compared++;
                differences += stack.Screen.Pixels[at] == expected.Pixels[at] && stack.Screen.Covered[at] ? 0 : 1;
            }
        }
        Assert.True(compared > 2000);
        Assert.Equal(0, differences);
    }

    [Fact]
    public void AClickOnAButtonReachesTheWindowsCallbackThroughTheInputQueue()
    {
        if (Create() is not { } stack)
        {
            return;
        }
        stack.SetInputMode(1);
        var messages = new List<GuiMessage>();
        var window = stack.OpenWindow(TitleWindow, 0, 0, message =>
        {
            messages.Add(message);
            return 0;
        })!;
        var start = window.Controls.Button(StartGame)!;
        var (x, y) = (start.Left + start.Width / 2, start.Top + start.Height / 2);

        Assert.Equal(0, stack.Input.Append(MouseRecord(x, y, 0)));
        Assert.Equal(0, stack.Input.Append(MouseRecord(x, y, 2)));
        Assert.Equal(0, stack.Input.Append(MouseRecord(x, y, 4)));
        for (var step = 0; step < 6 && !messages.Any(m => m.Event == GuiEvent.Control); step++)
        {
            stack.Step();
        }

        var click = Assert.Single(messages, m => m.Event == GuiEvent.Control);
        Assert.Equal(StartGame, click.ControlId);
        Assert.Equal((x, y), ((int)stack.Cursor.MouseX, (int)stack.Cursor.MouseY));
    }

    [Fact]
    public void AKeyThatNoShortcutTakesBecomesAKeyMessage()
    {
        if (Create() is not { } stack)
        {
            return;
        }
        var messages = new List<GuiMessage>();
        stack.OpenWindow(TitleWindow, 0, 0);
        // a key no shortcut takes has no window to go to: the global handler gets it
        stack.Dispatcher.SetGlobalHandler(message =>
        {
            messages.Add(message);
            return 0;
        });
        stack.Input.Append(KeyRecord(0x2C7A));
        stack.Step();

        var key = Assert.Single(messages, m => m.Event == GuiEvent.Key);
        Assert.Equal(0x2C7A, key.KeyWord);
    }

    [Fact]
    public void AnEmptyQueueIsAnIdleMessage()
    {
        if (Create() is not { } stack)
        {
            return;
        }
        var idle = new List<GuiMessage>();
        stack.Dispatcher.SetIdleCallback(message =>
        {
            idle.Add(message);
            return 0;
        });
        stack.Step();
        Assert.Equal(GuiPoll.Idle, Assert.Single(idle).Event);
        Assert.Equal(GuiPoll.Idle, stack.MessageSource.Next().Event);
    }

    [Fact]
    public void AWindowThatTheGameDoesNotHaveIsTheFatalExit()
    {
        var fatal = new List<int>();
        if (Create(fatal.Add) is not { } stack)
        {
            return;
        }
        Assert.Null(stack.OpenWindow(0x7777, 0, 0));
        Assert.Equal([WindowOpener<GuiBitmap>.OpenFailedMessage], fatal);
    }

    [Fact]
    public void AWindowThatDoesNotFitOnTheScreenIsRefusedWithTheTooLargeCode()
    {
        var fatal = new List<int>();
        if (Create(fatal.Add) is not { } stack)
        {
            return;
        }
        Assert.Null(stack.OpenWindow(TitleWindow, 100, 0));
        Assert.Equal([WindowOpener<GuiBitmap>.OpenFailedMessage], fatal);
    }

    [Fact]
    public void TheInputModeSetsTheColoursAndTheFontBody()
    {
        if (Create() is not { } stack)
        {
            return;
        }
        stack.SetInputMode(1);
        Assert.Equal(new short[] { 0x12, 0x14, 0x18, 0x1D, 0x4D, 0x2D, 0x16, 0, 0x34, 0x2F }, Enumerable.Range(0, GuiColors.Count).Select(slot => stack.Colors[slot]).ToArray());
        Assert.Equal(0x11, stack.Fonts.ColorOf(0x14));
        Assert.Equal(0x11, stack.Fonts.Text.ColorMap[0x14]);
        Assert.Same(stack.Fonts.Text, stack.TextContext.Font);
    }

    [Fact]
    public void AWindowWithAFrameAndInsetsPaintsWithTheModesColours()
    {
        if (Create() is not { } stack)
        {
            return;
        }
        stack.SetInputMode(1);
        var window = stack.OpenWindow(14001, 10, 20)!;
        Assert.Equal((137, 56), (window.Body.Width, window.Body.Height));
        // the frame covers the window's rectangle and nothing outside it
        var covered = Enumerable.Range(0, stack.Screen.Pixels.Length).Where(at => stack.Screen.Covered[at]).Select(at => (X: at % 320, Y: at / 320)).ToList();
        var inside = covered.Where(p => p.X is >= 10 and < 147 && p.Y is >= 20 and < 76).ToList();
        Assert.True(inside.Count > 137 * 56 * 3 / 4);
        Assert.DoesNotContain(covered, p => p.X >= 150 || p.Y >= 80);
    }

    [Fact]
    public void TheCursorIsDrawnOnTheScreenWithTheHostsPointer()
    {
        if (Create() is not { } stack)
        {
            return;
        }
        stack.Run(GuiRun.StartOnly, () => (100, 80));
        Assert.Equal((100, 80), ((int)stack.Cursor.X, (int)stack.Cursor.Y));
        Assert.True(stack.Screen.Covered[80 * 320 + 100]);
        Assert.NotEqual(0, stack.Interaction.Flags & 0x10);
    }

    [Fact]
    public void ARecolourTableIsOnlyUsedWhenTheFlagWordHasTheBit()
    {
        if (Create() is not { } stack)
        {
            return;
        }
        var plain = stack.Resources.LoadGuiBitmap("ICON", 0x32CE)!;
        stack.Resources.RecolourTable = new byte[256];
        stack.Resources.Prepare(plain);
        Assert.NotEqual(0, plain.Image(0)!.Pixels.Max());
    }

    [Fact]
    public void EveryWindowTemplateOfTheGameOpensAndItsControlsAreBuilt()
    {
        if (Create() is null)
        {
            return;
        }
        var folder = GameDirectory.Locate()!;
        var resources = GuiGameResources.Open(folder);
        var ids = resources.Archive.Chunks(GffTag.Parse("WIND")).Select(c => c.Id).ToList();
        Assert.True(ids.Count >= 26);
        var boxes = 0;
        foreach (var id in ids)
        {
            var stack = GuiStack.Create(GuiGameResources.Open(folder), new GuiStackOptions(Fatal: message => throw new InvalidOperationException($"WIND {id}: fatal 0x{message:X}")));
            stack.SetInputMode(1);
            var window = stack.OpenWindow(id, 0, 0)!;
            Assert.NotNull(window);
            Assert.Equal(0, stack.Errors.Code);
            Assert.Equal(GuiControls.ShownWindowState, window.Flags & 0x1F);
            foreach (var entry in window.Entries)
            {
                Assert.NotNull(entry.Resource);
                if (entry.Resource is GuiEbox box)
                {
                    boxes++;
                    Assert.NotEqual(default, entry.Result);
                    Assert.NotEqual(0, box.TextSize);
                }
                if (entry.Tag == GuiControlTag.Apfm)
                {
                    Assert.True(window.Controls.Find(GuiControlTag.Apfm, (int)entry.Id)!.StoredRectangle is not null);
                }
            }
        }
        Assert.True(boxes >= 8);
    }

    private static string? RewriteRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "DarkSun.slnx")))
            {
                return Path.Combine(dir.FullName);
            }
        }
        return null;
    }

    /// <summary>
    /// The original's capture of the text window (oracle/contracts/text-window-pixels.json, disabled_controls): the scroll arrows of the windows 3007 (at the top of the screen) and
    /// 3008 (at row 140) show the icon frame 2 at (305, 4), (305, 18), (305, 144) and (305, 158) with no pixel differing. The stack opens those windows through the original's
    /// opener, makes the arrows inert (status bit 2) and draws them through the original's button draw: the screen must hold the same frame at the same places.
    /// </summary>
    [Fact]
    public void TheTextWindowsDisabledArrowsAreTheFrameTheOriginalShowsAtThePlacesItShowsThem()
    {
        if (Create() is not { } stack || RewriteRoot() is not { } root)
        {
            return;
        }
        using var contract = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "oracle", "contracts", "text-window-pixels.json")));
        var disabled = contract.RootElement.GetProperty("disabled_controls").EnumerateArray().ToList();
        Assert.Equal(4, disabled.Count);
        stack.SetInputMode(1);
        var upper = stack.OpenWindow(3007, 0, 0)!;
        var lower = stack.OpenWindow(3008, 0, 140)!;
        foreach (var control in disabled)
        {
            var (id, x, y) = (control.GetProperty("resource_id").GetUInt32(), control.GetProperty("x").GetInt32(), control.GetProperty("y").GetInt32());
            var frame = (uint)control.GetProperty("matching_frame").GetInt32();
            var window = y < 100 ? upper : lower;
            var arrow = window.Controls.All.First(c => c.Tag == "BUTN" && c.IconId == id);
            Assert.Equal((x, y), (window.X + arrow.Left, window.Y + arrow.Top));

            window.Controls.Update(arrow, c => c with { Status = (ushort)(c.Status | GuiControls.InertStatus) });
            Assert.Equal(0, stack.Manager.DrawButton(window.Controls, arrow.Id, 2));

            var expected = ((GuiBitmap)arrow.Icon!).Image(frame)!;
            var wrong = ((GuiBitmap)arrow.Icon!).Image(0)!;
            Assert.Equal(0, Differences(stack, expected, x, y));
            Assert.NotEqual(0, Differences(stack, wrong, x, y));
        }
    }

    private static int Differences(GuiStack stack, IndexedImage image, int left, int top)
    {
        var count = 0;
        for (var row = 0; row < image.Height; row++)
        {
            for (var column = 0; column < image.Width; column++)
            {
                var covered = image.Covered[row * image.Width + column];
                var at = (top + row) * 320 + left + column;
                if (covered != stack.Screen.Covered[at] || (covered && image.Pixels[row * image.Width + column] != stack.Screen.Pixels[at]))
                {
                    count++;
                }
            }
        }
        return count;
    }
}
