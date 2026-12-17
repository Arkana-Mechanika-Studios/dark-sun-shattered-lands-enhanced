using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Core.Scripting;
using DarkSun.Host.Sdl;
using DarkSun.Persistence;
using DarkSun.Presentation;
using Xunit.Abstractions;

namespace DarkSun.Host.Tests;

/// <summary>
/// The SDL load and save windows over the party save and the game's art: the save window writes a slot of a temporary save folder, the load window (over the
/// title, with no game) picks it and hands its path to the host, and the host's session loader opens that file as a game. A capture is written under build/runtime.
/// </summary>
[Collection(SdlCollection.Name)]
public sealed class FrontSaveHostTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "front-save-host-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private sealed class NoText : IScriptText
    {
        public void Print(ReadOnlySpan<byte> text, int mode) { }
        public void PrintValue(int value, int mode) { }
        public void NewLine() { }
        public void Continue() { }
        public int YesNo() => 0;
        public void ShowPicture(int picture) { }
        public void ClearPicture() { }
        public void MenuLine(int line, ReadOnlySpan<byte> text) { }
        public int MenuChoice() => 1;
    }

    [Fact]
    public void TheSaveWindowWritesASlotAndTheLoadWindowHandsItToTheHost()
    {
        var folder = GameDirectory.Locate();
        string? save = null;
        save = TestInputs.Save("SAVE01.SAV");
        if (folder is null || save is null || !File.Exists(Path.Combine(folder, "RESOURCE.GFF")))
        {
            output.WriteLine("NOT REPLAYABLE: the player's game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return;
        }
        GffArchive Archive(string name) => GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, name)));
        var resource = Archive("RESOURCE.GFF");
        GameSession Session(string path) => GameSession.Open(folder, path, new NoText(),
            (region, shared, objects) => new RendererWorldView(new WorldRenderer(region, shared, objects, resource)), _ => { });
        var session = Session(save);
        var gui = GuiArt.Load(resource, Archive("GPLDATA.GFF"), Archive("SEGOBJEX.GFF"), resource);
        var window = new SaveMenuWindow(gui, _folder, "C:\\");

        Assert.False(window.Open(null, load: false));
        Assert.True(window.Open(session, load: false));
        Assert.True(window.Active);
        var canvas = new IndexedCanvas(320, 200);
        window.Draw(canvas);
        Assert.Contains(canvas.Covered, c => c);
        var palette = Palette.Read(resource.ReadChunk(Palette.PaletteType, 1000)!);
        var capture = Path.Combine(Path.GetDirectoryName(save)!, "..", "runtime", "2026-10-24-s3save");
        Directory.CreateDirectory(capture);
        PngWriter.WriteArgb(Path.Combine(capture, "save-open.png"), 320, 200, canvas.ToArgb(palette));

        // slot 2's button, a caption, Enter
        var template = gui.Window(SaveMenuWindow.Template)!;
        var slot = template.Controls.First(c => c.Id == 2060);
        window.Click((320 - template.Width) / 2 + slot.X + 2, (200 - template.Height) / 2 + slot.Y + 2, right: false);
        Assert.Equal(1, window.Menu!.SelectedSlot);
        foreach (var c in "Camp")
        {
            window.Key(c);
        }
        window.Key(SdlNative.SdlKeyReturn);
        Assert.False(window.Active);
        Assert.Equal(["SAVE02.SAV"], window.Slots.Find());
        Assert.Equal("Camp", SaveSlots.CaptionText(window.Slots.ReadCaption("SAVE02.SAV")!));

        // the load window over the title lists it; Enter on it asks the host to load that file
        string? requested = null;
        var loader = new SaveMenuWindow(gui, _folder, "C:\\") { LoadRequested = p => requested = p };
        Assert.True(loader.Open(null, load: true));
        Assert.Equal("Camp", loader.Menu!.Caption(1));
        loader.Click((320 - template.Width) / 2 + slot.X + 2, (200 - template.Height) / 2 + slot.Y + 2, right: false);
        canvas = new IndexedCanvas(320, 200);
        loader.Draw(canvas);
        PngWriter.WriteArgb(Path.Combine(capture, "load-open.png"), 320, 200, canvas.ToArgb(palette));
        loader.Key(SdlNative.SdlKeyReturn);
        Assert.Equal(Path.Combine(_folder, "SAVE02.SAV"), requested);

        // the host opens the file as its game
        var again = Session(requested!);
        Assert.Equal(session.World.Region, again.World.Region);
        Assert.Equal(session.World.Registers.Read(0x2A), again.World.Registers.Read(0x2A));
        output.WriteLine("saved to SAVE02.SAV, listed, picked in the load window and opened as a session: the same region and money");
    }

    [Fact]
    public void TheDialogIsTheGamesWindow3009OnTheGuiStackAndEscapeAndTheCancelButtonLeaveIt()
    {
        var folder = GameDirectory.Locate();
        if (folder is null || !File.Exists(Path.Combine(folder, "RESOURCE.GFF")))
        {
            output.WriteLine("NOT REPLAYABLE: the player's game is not at hand");
            return;
        }
        GffArchive Archive(string name) => GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, name)));
        var resource = Archive("RESOURCE.GFF");
        var gui = GuiArt.Load(resource, Archive("GPLDATA.GFF"), Archive("SEGOBJEX.GFF"), resource);
        var left = new List<bool>();
        var window = new SaveMenuWindow(gui, _folder) { Finished = left.Add };

        // the load selector over the title: the window is on the stack, at the opener's place, with the dialog's backdrop and the load pictures
        Assert.True(window.Open(null, load: true));
        Assert.NotNull(window.Window);
        Assert.Equal((0, 10), (window.Window!.X, window.Window.Y));
        Assert.Same(window.Window, window.Stack.Windows.Active);
        var canvas = new IndexedCanvas(320, 200);
        window.Draw(canvas);
        Assert.Contains(canvas.Covered, c => c);

        // Escape is the key table's cancel: the window closes and the selector says it was left unconfirmed
        window.Key(SdlNative.SdlKeyEscape);
        Assert.False(window.Active);
        Assert.Null(window.Window);
        Assert.Equal([false], left);

        // the cancel button does the same
        var template = gui.Window(SaveMenuWindow.Template)!;
        var cancel = template.Controls.First(c => c.Id == DarkSun.Core.Frontend.SaveMenu.CancelControl);
        Assert.True(window.Open(null, load: true));
        window.Click(cancel.X + 4, 10 + cancel.Y + 4, right: false);
        Assert.False(window.Active);
        Assert.Equal([false, false], left);

        // an empty slot of the load selector is inert: a click on it does nothing, and Enter on it loads nothing
        string? requested = null;
        window.LoadRequested = path => requested = path;
        Assert.True(window.Open(null, load: true));
        var slot = template.Controls.First(c => c.Id == DarkSun.Core.Frontend.SaveMenu.FirstSlotControl + 3);
        window.Click(slot.X + 4, 10 + slot.Y + 4, right: false);
        Assert.Equal(0, window.Menu!.SelectedSlot);
        window.Key(SdlNative.SdlKeyEscape);
        Assert.Null(requested);
    }

    // the slot buttons' labels and the caption box's line are drawn in the input mode 4 colours of sub_29D26 (the selector's opener sub_7CE1D sets the mode): the ordinary label in GUI colour
    // slot 5 (0x1B, light grey), the pressed button (the selected slot, status bit 0, sub_3A5F6) in slot 9 (0x4D, red), each ink put in the glyphs' body entry 0xFE that the start-up sub_6AA78
    // stores in DS:3C02; with the image's 0xFD there the glyphs kept their own colour 0xFE and every text was black (issue #13)
    [Fact]
    public void TheSelectorsLabelsAreLightGreyAndTheSelectedSlotIsRedAsInTheOriginal()
    {
        var folder = GameDirectory.Locate();
        if (folder is null || !File.Exists(Path.Combine(folder, "RESOURCE.GFF")))
        {
            output.WriteLine("NOT REPLAYABLE: the player's game is not at hand");
            return;
        }
        GffArchive Archive(string name) => GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, name)));
        var resource = Archive("RESOURCE.GFF");
        var gui = GuiArt.Load(resource, Archive("GPLDATA.GFF"), Archive("SEGOBJEX.GFF"), resource);
        Directory.CreateDirectory(_folder);
        foreach (var (number, caption) in new[] { (1, "One"), (2, "Two"), (3, "Three") })
        {
            var bytes = new byte[45];
            System.Text.Encoding.Latin1.GetBytes(caption).CopyTo(bytes, 0);
            File.WriteAllBytes(Path.Combine(_folder, SaveSlots.SlotFile(number)), new GffBuilder().Add(GffTag.Parse("STXT"), SaveGame.CaptionId, bytes).Build().ToBytes());
        }
        const int Grey = 0x1B, Red = 0x4D, Shade = 0x11, GlyphBody = 0xFE;
        const string Button = DarkSun.Core.Frontend.GuiControlTag.Button;
        var first = DarkSun.Core.Frontend.SaveMenu.FirstSlotControl;

        var window = new SaveMenuWindow(gui, _folder);
        Assert.True(window.Open(null, load: true));
        Assert.Equal(GlyphBody, window.Stack.Text.CaptionInk);
        List<int> Pixels(string tag, int id)
        {
            var open = window.Window!;
            var control = open.Controls.Find(tag, id)!;
            var page = window.Stack.Screen;
            var found = new List<int>();
            for (var y = open.Y + control.Top; y < open.Y + control.Top + control.Height; y++)
            {
                for (var x = open.X + control.Left; x < open.X + control.Left + control.Width; x++)
                {
                    found.Add(page.Pixels[y * page.Width + x]);
                }
            }
            return found;
        }
        static int Count(List<int> pixels, int colour) => pixels.Count(p => p == colour);
        var selected = Pixels(Button, first);
        var other = Pixels(Button, first + 1);
        var empty = Pixels(Button, first + 5);
        var box = Pixels(DarkSun.Core.Frontend.GuiControlTag.Ebox, DarkSun.Core.Frontend.SaveMenu.CaptionField);
        output.WriteLine($"selected: red {Count(selected, Red)} grey {Count(selected, Grey)}; other: grey {Count(other, Grey)} red {Count(other, Red)} shade {Count(other, Shade)}; " +
            $"empty: grey {Count(empty, Grey)} red {Count(empty, Red)} shade {Count(empty, Shade)}; box: grey {Count(box, Grey)}");
        Assert.Equal((Grey, Red), (window.Stack.Colors[5], window.Stack.Colors[9]));
        Assert.True(Count(selected, Red) > Count(empty, Red), "the selected slot's label is red");
        Assert.True(Count(other, Grey) > Count(empty, Grey), "a filled slot's label is light grey");
        Assert.Equal(Count(empty, Red), Count(other, Red));
        Assert.True(Count(other, Shade) > Count(empty, Shade), "the glyphs' shade is colour 0x11");
        Assert.True(Count(box, Grey) > 0, "the caption box's line is light grey");
        Assert.All(new[] { selected, other, empty, box }, pixels => Assert.DoesNotContain(GlyphBody, pixels));
        window.Key(SdlNative.SdlKeyEscape);

        // the save selector is the same window, opener and input mode
        var save = TestInputs.Save("SAVE01.SAV");
        if (save is null)
        {
            output.WriteLine("the save selector's part needs the maintainers' saved game SAVE01.SAV (not published)");
            return;
        }
        var session = GameSession.Open(folder, save, new NoText(), (region, shared, objects) => new RendererWorldView(new WorldRenderer(region, shared, objects, resource)), _ => { });
        Assert.True(window.Open(session, load: false));
        selected = Pixels(Button, first);
        other = Pixels(Button, first + 1);
        empty = Pixels(Button, first + 5);
        Assert.True(Count(selected, Red) > Count(empty, Red), "the save selector's selected slot is red");
        Assert.True(Count(other, Grey) > Count(empty, Grey), "the save selector's labels are light grey");
        Assert.All(new[] { selected, other, empty }, pixels => Assert.DoesNotContain(GlyphBody, pixels));
        window.Key(SdlNative.SdlKeyEscape);
    }
}
