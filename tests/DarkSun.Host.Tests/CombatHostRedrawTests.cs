using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Host.Sdl;
using DarkSun.Presentation;
using Xunit.Abstractions;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Tests;

/// <summary>
/// The scene redraw combat asks of the SDL window (ICombatHost.Redraw, the turn focus's sub_292E1 / sub_284FD) makes the draw's effects on the world, as the headless host does: an actor in
/// the window without a bitmap slot gets its bitmap. Native fight gpl148-r02: a creature cloned by the new round's script had its slot in the same frame in the original, from the turn
/// focus's redraw, and only one frame later on the SDL game, whose redraw only presented the page. Needs the player's game and the arena save; otherwise it reports nothing to check.
/// </summary>
// orig: begin_turn_focus sub_290D6 exe 0x1E4D6 -> sub_292E1 exe 0x1E6E1 (sub_2DBD2's draw loop: sub_30AFF for an actor whose slot is -1), then sub_284FD exe 0x1D8FD
[Collection(SdlCollection.Name)]
public sealed class CombatHostRedrawTests(ITestOutputHelper output)
{
    [Fact]
    public void TheCombatRedrawOfTheSdlWindowPreparesTheBitmapOfAnActorInTheWindowThatHasNone()
    {
        var folder = GameDirectory.Locate();
        var save = TestInputs.Save("SAVE01.SAV");
        if (folder is null || save is null || !SDL_Init(InitVideo))
        {
            output.WriteLine("NOT REPLAYABLE: the player's game, the arena save or SDL is not at hand");
            return;
        }
        PlayCommand.SetFolder(folder);
        var resource = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "RESOURCE.GFF")));
        var shared = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "GPLDATA.GFF")));
        var art = GuiArt.Load(resource, shared, GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "SEGOBJEX.GFF"))), resource);
        var gui = new GuiSession(folder, visible: false);
        var window = new WorldWindow(TextWindowArt.Load(resource, shared), visible: false, gui);
        try
        {
            var game = GameSession.Open(folder, save, window.Text, PlayCommand.MakeView, _ => { });
            window.Attach(game, art);
            var world = game.World;
            for (var i = 0; i < 4; i++)
            {
                game.RunFrame();
            }
            // an actor the window shows (its visible record not hidden, flag 0x10) whose bitmap is loaded
            var view = world.Engine.View;
            var actor = Enumerable.Range(0, ActorTable.Capacity).First(a => world.Actors.VisibleIndex(a) >= 0 && world.Actors.BitmapSlot(a) != -1
                && (world.Resolver.Visible.Get(world.Actors.VisibleIndex(a)).Flags & 0x10) == 0
                && world.Actors.CachedPosition(a) is var (x, y) && x >= view.X && x < view.X + Viewport.Width && y >= view.Y && y < view.Y + Viewport.Height);
            var slot = world.Actors.BitmapSlot(actor);

            // the actor as a fresh clone leaves it: no slot, no frame size
            world.Actors.SetBitmapSlot(actor, -1);
            world.Actors.SetBitmapSize(actor, 0xFF, 0xFF);
            world.CombatHost.Redraw();

            Assert.Equal(slot, world.Actors.BitmapSlot(actor));
            var (width, height) = world.Actors.BitmapSize(actor);
            Assert.True(width > 0 && height > 0, $"frame size {width} x {height}");
        }
        finally
        {
            window.Dispose();
            gui.Dispose();
            SDL_Quit();
        }
    }
}
