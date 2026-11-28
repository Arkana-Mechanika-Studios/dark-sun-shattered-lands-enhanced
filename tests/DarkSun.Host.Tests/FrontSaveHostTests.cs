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
}
