using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Host.Sdl;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;
using DarkSun.Presentation.Gui.Interface;
using Xunit.Abstractions;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Tests;

/// <summary>
/// Replays the recording track's original frames of the two arena text windows (GPL 175 entry 1 and GPL 186 entry 1, the maintainers' notes (not published): "GUI poll entered after opening the native screen; modal call still active")
/// through the product code: the arena after the load, the world and interface drawn, then the script run by the game's own machine with the text window of the stack (GuiTextWindow) as its text; the frame is the
/// page at the first wait the script reaches. Compares the page's indices and the palette; the ratchets hold the measured counts.
/// </summary>
[Collection(SdlCollection.Name)]
public sealed class TextFrameReplayTests(ITestOutputHelper output)
{
    internal const int Gpl175Ratchet = 0, Gpl175PaletteRatchet = 0;
    internal const int IdleRatchet = 0, IdlePaletteRatchet = 0;
    internal const int Gpl186Ratchet = 0, Gpl186PaletteRatchet = 0;

    // the text window's host over the session: the world redrawn behind it as the SDL host does, and the page captured at the first wait
    private sealed class Rig : ITextWindowInput, IGuiTextWindowHost
    {
        public Rig(GuiSession gui, TextWindowArt art)
        {
            Gui = gui;
            Windows = new GuiTextWindow(gui.Stack, art, this);
            Window = new TextWindow(this);
            Windows.Attach(Window);
        }

        public GuiSession Gui { get; }

        public GuiTextWindow Windows { get; }

        public TextWindow Window { get; }

        public Action Behind { get; set; } = () => { };

        public byte[]? Captured { get; private set; }

        public string Wait { get; private set; } = "";

        private void Capture(string wait)
        {
            Captured = (byte[])Gui.Stack.Screen.Pixels.Clone();
            Wait = wait;
            throw new OperationCanceledException("first wait captured");
        }

        public void WaitForDismiss(TextWindow window)
        {
            Prepare();
            Windows.Show(window);
            Capture("dismiss");
        }

        public int ChooseItem(TextWindow window)
        {
            Prepare();
            Windows.ShowMenu(window);
            Capture("menu");
            return 0;
        }

        private void Prepare()
        {
            if (!Windows.Open)
            {
                RedrawBehind();
            }
        }

        public void TitleChanged(TextWindow window) => Windows.TitleChanged();

        public void PictureChanged(TextWindow window) => Windows.Picture(window.Picture);

        public void Closed(TextWindow window) => Windows.Close();

        public void RedrawBehind() => Behind();

        public void Refresh() => Gui.Stack.Display.Present();
    }

    private void Replay(string index, string id, string save, int chunk, int ratchet, int paletteRatchet, bool idle = false, short partyMode = 0, string? name = null, string? sceneFile = null, (short X, short Y)? pointer = null, int pumps = 1)
    {
        var original = FrameReplayKit.Load(index, id, out var reason);
        if (original is null)
        {
            output.WriteLine("NOT REPLAYABLE: " + reason);
            return;
        }
        Rig? rig = null;
        if (FrameReplayKit.Open(output, save, gui =>
        {
            var resource = OriginalFrameReplayTests.Archive("RESOURCE.GFF");
            var gpl = OriginalFrameReplayTests.Archive("GPLDATA.GFF");
            rig = new Rig(gui, TextWindowArt.Load(resource, gpl));
            return rig.Window;
        }) is not var (game, gui, ui, _))
        {
            return;
        }
        try
        {
            using (gui)
            {
                // orig: the party-mode word DS:09039C (loaded with the save by the interface work's loader); the name plate shows for a mode other than 0 and 1
                ui.PartyMode = partyMode;
                if (sceneFile is not null)
                {
                    WorldClickFrameReplayTests.ApplyScene(game, WorldClickFrameReplayTests.ReadScene(Path.Combine(OriginalFrame.RewriteFolder()!, "oracle", "contracts", "world_frame", sceneFile + ".json")));
                }
                OriginalFrameReplayTests.DrawWorldPage(game, gui, ui);
                for (var pump = 1; pump < pumps; pump++)
                {
                    // the colour-cycle tick again (sub_333FC, run by _main each time the timer routine makes it due)
                    gui.StepCycles(game.Cycles);
                }
                if (pointer is { } at)
                {
                    // the pointer where the capture had the mouse (the legacy text recipe's mouse event)
                    var cursor = gui.Stack.Cursor;
                    cursor.Erase();
                    (cursor.X, cursor.Y, cursor.MouseX, cursor.MouseY) = (at.X, at.Y, at.X, at.Y);
                    cursor.Draw();
                }
                // the world behind the windows, as the SDL host redraws it: the pointer lifted, the page cleared, the world and the interface, the pointer again
                rig!.Behind = () =>
                {
                    var cursor = gui.Stack.Cursor;
                    var drawn = cursor.DrawnKind != -1;
                    if (drawn)
                    {
                        cursor.Erase();
                    }
                    var page = gui.Stack.Screen;
                    Array.Clear(page.Pixels);
                    Array.Clear(page.Covered);
                    var view = game.World.Engine.View;
                    game.View.Draw(page, game.World, view.X, view.Y);
                    ui.Draw(gui.Stack);
                    if (drawn)
                    {
                        cursor.Draw();
                    }
                };
                try
                {
                    if (idle)
                    {
                        // orig: the native idle service 0x1CA61 (sub_27661 through the main loop's frame) called once after the scene opens
                        game.RunFrame();
                    }
                    else
                    {
                        game.Machine.Run(chunk, 1, 1);
                    }
                }
                catch (OperationCanceledException)
                {
                }
                Assert.NotNull(rig.Captured);
                output.WriteLine($"{id} reached a {rig.Wait} wait");
                var (pixels, palette) = FrameReplayKit.Measure(output, name ?? id, original, gui, rig.Captured);
                FrameReplayKit.Ratchet(id, pixels, ratchet, palette, paletteRatchet);
            }
        }
        finally
        {
            SDL_Quit();
        }
    }

    [Fact]
    public void TheFirstMenuOfGpl175IsMeasuredAgainstTheOriginalFrame() =>
        Replay("inventory-dialogue", "text-175", "SAVE01.SAV", 175, Gpl175Ratchet, Gpl175PaletteRatchet);

    [Fact]
    public void TheFirstWaitOfGpl186IsMeasuredAgainstTheOriginalFrame() =>
        Replay("inventory-dialogue", "text-186", "SAVE01.SAV", 186, Gpl186Ratchet, Gpl186PaletteRatchet);

    [Fact]
    public void TheFirstArenaAnnouncementOfTheIdleServiceIsMeasuredAgainstTheOriginalFrame() =>
        Replay("world-idle-service", "world-idle", "SAVE01.SAV", 2, IdleRatchet, IdlePaletteRatchet, idle: true);

    // the legacy text recipe's frames (the native interpreter path, shot at virtual millisecond 300 after a load snapshot of another run): the world is the scene of the shot's
    // own world observation. The recipe records no pump count of the colour-cycle tick since the scene opened; the frame's palette fixes it: the six running slots (0..2: 5 colours,
    // rates 2, 2, 1; 3: 9 colours, rate 2; the region's 4 and 5: 8 colours, rate 2) stepped 0, 0, 0, 4, 5 and 5 times modulo their sizes, which one count meets, 170
    // (85 steps of the rate-2 slots, 170 of slot 2). That six congruences agree is the check of the cycle model; the count itself is read from the frame, not derived.
    internal const int Region02Pumps = 170;
    // the scene of each frame is the world observation of its own shot (world_frame/region02-text-175.json and -186.json, projected from the snapshot at the shot)
    internal const int Region02Gpl175Ratchet = 0, Region02Gpl175PaletteRatchet = 0;
    internal const int Region02Gpl186Ratchet = 0, Region02Gpl186PaletteRatchet = 0;

    [Fact]
    public void TheRegion02FirstMenuOfGpl175IsMeasuredAgainstTheOriginalFrame() =>
        Replay("legacy-region02-text", "text-175", "region02-contract.SAV", 175, Region02Gpl175Ratchet, Region02Gpl175PaletteRatchet, partyMode: 2, name: "region02-text-175", sceneFile: "region02-text-175", pointer: (150, 110), pumps: Region02Pumps);

    [Fact]
    public void TheRegion02FirstWaitOfGpl186IsMeasuredAgainstTheOriginalFrame() =>
        Replay("legacy-region02-text", "text-186", "region02-contract.SAV", 186, Region02Gpl186Ratchet, Region02Gpl186PaletteRatchet, partyMode: 2, name: "region02-text-186", sceneFile: "region02-text-186", pointer: (150, 110), pumps: Region02Pumps);
}
