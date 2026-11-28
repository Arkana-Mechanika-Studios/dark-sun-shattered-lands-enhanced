using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Core.Cinematics;
using DarkSun.Core.Frontend;
using DarkSun.Core.Scripting;
using DarkSun.Host.Sdl;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;
using Xunit.Abstractions;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Tests;

/// <summary>
/// the title work: what the 2026-11-02 play-test found on the way into the game. The title shows the arrow cursor at the mouse driver's position (not the wait cursor at
/// the corner), and a wait of the cinematic player that does not read the keyboard holds a key press until it is over, as the original does (the opt-in <c>--quick-skip</c> ends it at once).
/// </summary>
[Collection(SdlCollection.Name)]
public sealed class TitleAndIntroPlaytestTests(ITestOutputHelper output)
{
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

    private static GuiArt Art(string folder)
    {
        GffArchive Archive(string name) => GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, name)));
        var resource = Archive("RESOURCE.GFF");
        return GuiArt.Load(resource, Archive("GPLDATA.GFF"), Archive("SEGOBJEX.GFF"), resource);
    }

    [Fact]
    public void TheTitleShowsTheArrowCursorAtThePointerNotTheWaitCursorAtTheCorner()
    {
        var folder = GameDirectory.Locate();
        if (folder is null || !File.Exists(Path.Combine(folder, "SEGOBJEX.GFF")) || !SDL_Init(InitVideo))
        {
            output.WriteLine("NOT REPLAYABLE: the player's game is not at hand");
            return;
        }
        try
        {
            PlayCommand.SetFolder(folder);
            using var session = new GuiSession(folder, visible: false);
            var title = new StackTitle(session, GameSession.NewGame(folder, new NoText(), PlayCommand.MakeView, output.WriteLine), Art(folder));
            title.Open();
            var stack = session.Stack;
            // orig: sub_80388 chooses 0x1771 again after the window open (which chose the wait cursor 0x177A); `_main`'s sub_3595C(2) puts the cursor under the driver's pointer (the centre)
            Assert.Equal(0x1771, stack.CursorImages.Resource);
            Assert.Equal(1, stack.CursorImages.Service);
            Assert.Equal(session.Input.Pointer, ((int)stack.Cursor.MouseX, (int)stack.Cursor.MouseY));
            Assert.Equal((160, 100), session.Input.Pointer);
            Assert.Equal((160, 100), ((int)stack.Cursor.X, (int)stack.Cursor.Y));
            Assert.NotEqual(-1, stack.Cursor.DrawnKind);

            // the title opened again (a cancelled load) keeps the arrow
            title.Choose("load");
            title.Key(SdlKeyEscape);
            Assert.True(title.Title.IsOpen);
            Assert.Equal(0x1771, stack.CursorImages.Resource);
        }
        finally
        {
            SDL_Quit();
        }
    }

    private (ManualMovieShell Shell, SdlStoryScenesHost Scenes)? Open(bool quick)
    {
        var folder = GameDirectory.Locate();
        if (folder is null || !File.Exists(Path.Combine(folder, "CINE.GFF")) || !File.Exists(Path.Combine(folder, "RESOURCE.GFF")))
        {
            output.WriteLine("NOT REPLAYABLE: the player's game (CINE.GFF) is not at hand");
            return null;
        }
        var dac = new VgaDac();
        var stack = GuiStack.Create(GuiGameResources.Open(folder), new GuiStackOptions(Dac: dac));
        var shell = new ManualMovieShell();
        var scenes = SdlStoryScenesHost.Create(stack, dac, new PaletteCycles(), shell, folder, null, null, enabled: true);
        scenes.Host.QuickSkip = quick;
        return (shell, scenes);
    }

    [Fact]
    public void AKeyInTheFirstHoldOfTheOpeningIsActedOnWhenTheHoldIsOver_AndByQuickSkipAtOnce()
    {
        // the first scene's first hold (the picture of the publisher, 66 ticks of the music's callbacks, about 6.8 s from 0.6 s) is a wait that does not read the keyboard
        // orig: sub_990D1 exe 0x927A1; the key is queued and the poll after the instruction (sub_98640) stops the scene
        if (Open(quick: false) is not { } plain)
        {
            return;
        }
        plain.Shell.PressKeyAt(2_000);
        Assert.True(plain.Scenes.OpenSceneFile());
        Assert.False(plain.Scenes.PlayScene(1));
        Assert.InRange(plain.Shell.Now, 6_500, 8_000);

        var quick = Open(quick: true)!.Value;
        quick.Shell.PressKeyAt(2_000);
        Assert.True(quick.Scenes.OpenSceneFile());
        Assert.False(quick.Scenes.PlayScene(1));
        Assert.InRange(quick.Shell.Now, 2_000, 3_500);

        // without a key the switch changes nothing: the scene plays through in the same time
        var untouched = Open(quick: true)!.Value;
        Assert.True(untouched.Scenes.OpenSceneFile());
        Assert.True(untouched.Scenes.PlayScene(1));
        Assert.InRange(untouched.Shell.Now, 31_000, 33_000);
    }
}
