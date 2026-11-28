using DarkSun.Host.Sdl;
using DarkSun.Presentation.Gui;
using Xunit.Abstractions;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Tests;

/// <summary>
/// Replays the recording track's original indexed frames of the arena screens that open over the world (the maintainers' notes (not published): inventory, automap, save menu, the draw service) through the product code:
/// the same arena state as <see cref="OriginalFrameReplayTests"/>, then the screen's own opener, and compares the page's indices and the palette. Ratchets hold the measured counts.
/// </summary>
[Collection(SdlCollection.Name)]
public sealed class ScreenFrameReplayTests(ITestOutputHelper output)
{
    internal const int InventoryRatchet = 0, InventoryPaletteRatchet = 0;
    internal const int AutomapRatchet = 0, AutomapPaletteRatchet = 0;
    internal const int SaveMenuRatchet = 0, SaveMenuPaletteRatchet = 0;
    internal const int WorldDrawRatchet = 0, WorldDrawPaletteRatchet = 0;

    private void Replay(string index, string id, int ratchet, int paletteRatchet, Action<GameSession, GuiSession, DarkSun.Presentation.Gui.Interface.GuiInterface, List<DarkSun.Content.Gff.GffArchive>> screen)
    {
        var original = FrameReplayKit.Load(index, id, out var reason);
        if (original is null)
        {
            output.WriteLine("NOT REPLAYABLE: " + reason);
            return;
        }
        if (FrameReplayKit.Open(output) is not var (game, gui, ui, objects))
        {
            return;
        }
        try
        {
            using (gui)
            {
                OriginalFrameReplayTests.DrawWorldPage(game, gui, ui);
                // orig: the openers run inside the display hold (sub_2849C / sub_284BD): the pointer is lifted while the screen is painted and drawn again over it
                ui.Hold.Around(() => screen(game, gui, ui, objects));
                var (pixels, palette) = FrameReplayKit.Measure(output, id, original, gui);
                FrameReplayKit.Ratchet(id, pixels, ratchet, palette, paletteRatchet);
            }
        }
        finally
        {
            SDL_Quit();
        }
    }

    [Fact]
    public void TheInventoryWithPortraitsIsMeasuredAgainstTheOriginalFrame() =>
        Replay("inventory-dialogue", "inventory", InventoryRatchet, InventoryPaletteRatchet, (game, gui, ui, objects) =>
        {
            var screens = gui.CharacterScreens(game, DarkSun.Content.GameDirectory.Locate()!, objects);
            screens.OpenInventory(0);
        });

    [Fact]
    public void TheAutomapIsMeasuredAgainstTheOriginalFrame() =>
        Replay("automap-save", "automap", AutomapRatchet, AutomapPaletteRatchet, (game, gui, ui, objects) =>
        {
            var map = new AutomapWindow(DarkSun.Presentation.GuiArt.Load(OriginalFrameReplayTests.Archive("RESOURCE.GFF"), OriginalFrameReplayTests.Archive("GPLDATA.GFF")), game);
            map.Open();
            map.Paint(gui.Stack);
        });

    [Fact]
    public void TheSaveMenuIsMeasuredAgainstTheOriginalFrame() =>
        Replay("automap-save", "save-menu", SaveMenuRatchet, SaveMenuPaletteRatchet, (game, gui, ui, objects) =>
        {
            var menu = new SaveMenuWindow(gui.Stack, Path.Combine(FrameReplayKit.Checkout()!, "build", "tmp", "frames-saves"));
            menu.Open(game, load: false);
        });

    [Fact]
    public void TheDrawServiceWorldIsMeasuredAgainstTheOriginalFrame() =>
        Replay("world-draw-service", "world-draw", WorldDrawRatchet, WorldDrawPaletteRatchet, (game, gui, ui, objects) => { });
}
