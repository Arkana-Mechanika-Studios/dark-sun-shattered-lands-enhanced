using System.Security.Cryptography;
using System.Text.Json;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Content.Scripting;
using DarkSun.Core;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Persistence;
using DarkSun.Presentation;
using DarkSun.Presentation.Gui;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays oracle/contracts/text-window-pixels.json (oracle/TEXT_WINDOW_FINDINGS.md): the first open menu of GPL 175 entry 1
/// and GPL 186 entry 1 over the saved party, drawn by the C# <see cref="TextWindowRenderer"/> (the original oracle's ScreenProbe path: the
/// production TextWindow, the script machine over the capture's save, stopped at the first ChooseItem), the four disabled scroll arrows
/// and the text the original left pending. The text window is the game's own windows on the GUI stack now (<see cref="GuiTextWindow"/>: WIND 3007 and 3008, the text box EBOX 4002 laid out by
/// GuiEbox), so the frame is drawn by the ported paint handlers and controls, not by a renderer of the host. What the contract keeps of the original is its counts (the frames themselves were
/// pruned), so: the cases that are equal (the arrows' frame, the pending text) assert equality against the original; the frame itself is pinned at what the stack draws.
/// </summary>
public sealed class TextWindowPixelReplayTests(ITestOutputHelper output)
{
    // the text window on a GUI stack of its own over RESOURCE.GFF (no SDL): the first menu a script opens is drawn by the stack and captured
    private sealed class FirstMenu : ITextWindowInput, IGuiTextWindowHost
    {
        private readonly Palette _palette;

        public FirstMenu(string game, TextWindowArt art, Palette palette)
        {
            _palette = palette;
            Stack = GuiStack.Create(GuiGameResources.Open(game));
            // the frame is the window's: the software cursor is where the original's captures had the mouse, between the two panels
            Stack.Cursor.Erase();
            (Stack.Cursor.X, Stack.Cursor.Y, Stack.Cursor.MouseX, Stack.Cursor.MouseY) = (150, 110, 150, 110);
            Stack.Cursor.Draw();
            for (var index = 0; index < Palette.Colors; index++)
            {
                Stack.Dac.Write(index, palette[index].Red, palette[index].Green, palette[index].Blue);
            }
            Windows = new GuiTextWindow(Stack, art, this);
        }

        public GuiStack Stack { get; }

        public GuiTextWindow Windows { get; }

        public IndexedCanvas? Canvas { get; private set; }

        public ReplayFrame? Frame { get; private set; }

        public void WaitForDismiss(TextWindow window)
        {
        }

        public int ChooseItem(TextWindow window)
        {
            Windows.ShowMenu(window);
            Canvas = Stack.Screen;
            Frame = ReplayFrame.From(Canvas, _palette);
            throw new OperationCanceledException("first menu captured");
        }

        public void PictureChanged(TextWindow window) => Windows.Picture(window.Picture);

        public void TitleChanged(TextWindow window) => Windows.TitleChanged();

        public void RedrawBehind()
        {
        }

        public void Refresh() => Stack.Display.Present();
    }

    private sealed class AutoInput : ITextWindowInput
    {
        public void WaitForDismiss(TextWindow window)
        {
        }

        public int ChooseItem(TextWindow window) => window.Choose(0);
    }

    private static ScriptMachine Machine(GffArchive gpl, SaveBank bank, TextWindow text)
    {
        var names = new WorldRegisters();
        var services = new LoggedScriptWorld(_ => { });
        var world = SavedWorld.Read(bank, gpl, null, names, services);
        return new ScriptMachine(new ScriptLibrary(gpl), new ScriptHost(names, world.Objects, text, world, new BorlandRandom().Next),
            SavedScriptVariables.Read(bank));
    }

    private (PixelReplayEnvironment Environment, JsonDocument Contract, string Save, GffArchive Gpl, GffArchive Resource)? Setup()
    {
        if (PixelReplayEnvironment.Locate() is not { } environment)
        {
            output.WriteLine("NOT REPLAYABLE: the game folder or test saves folder is not at hand");
            return null;
        }
        var contract = JsonDocument.Parse(File.ReadAllText(Path.Combine(PixelReplayEnvironment.Contracts, "text-window-pixels.json")));
        var root = contract.RootElement;
        Assert.Equal("dsun.text-window-pixels.v1", root.GetProperty("schema").GetString());
        if (environment.Binding(root.GetProperty("original_exe_sha256").GetString(), root.GetProperty("gpldata_sha256").GetString(),
            root.GetProperty("resource_sha256").GetString()) is { } wrongFiles)
        {
            output.WriteLine("NOT REPLAYABLE: " + wrongFiles);
            return null;
        }
        var save = environment.SaveWith(root.GetProperty("save_sha256").GetString()!);
        if (save is null)
        {
            output.WriteLine("NOT REPLAYABLE: the capture's save is not in test saves folder");
            return null;
        }
        return (environment, contract, save, environment.Open("GPLDATA.GFF"), environment.Open("RESOURCE.GFF"));
    }

    private static (ReplayFrame Frame, IndexedCanvas Canvas, TextWindowArt Art) FirstMenuOf(string game, GffArchive gpl, GffArchive resource, string save, int chunk, int entry)
    {
        var art = TextWindowArt.Load(resource, gpl);
        var input = new FirstMenu(game, art, Palette.Read(gpl.ReadChunk(Palette.PaletteType, 1)!));
        var bank = SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(save))).Banks[0];
        var machine = Machine(gpl, bank, new TextWindow(input));
        try
        {
            machine.Run(chunk, entry, 1);
        }
        catch (OperationCanceledException)
        {
        }
        return (input.Frame ?? throw new InvalidDataException($"GPL {chunk} entry {entry} did not reach a menu"), input.Canvas!, art);
    }

    // What the stack draws, by window panel (rows 0..57 and 140..197: the contract's 37,120 window pixels), as the hash of the palette indices. They did not
    // move with the move to the stack: the windows drawn by the game's own controls (the panel picture of the paint handler sub_84CD0, the text box EBOX 4002 with its
    // picture BMP 4002, the scroll buttons, the item buttons with the title of sub_8589E, the portrait of sub_86010) are pixel for pixel what the host's renderer drew. The original's counts at the baseline the contract was recorded at (4cef8d3), for reference: window pixels
    // different after palette normalisation 2,154 (GPL 175) and 3,383 (GPL 186); 732 and 1,845 with narration shadow 0x14 remapped to 0x11;
    // the shadow, scroll arrow and control-frame corrections since then (bc9ed0b) lower them, by an amount the pruned frames no longer show.
    // GPL 186 also wraps one narration line differently from the original (the word that moves to the next line), which is cause enough
    // for its panel to stay different.
    private static readonly Dictionary<int, (string Top, string Menu)> Pins = new()
    {
        [175] = ("74d0372d95a161be79d295a748776432268304018f19a8672cd51132731aad15", "4ce7057b7e11b6f493788b553d806a0f514655400cc44b490a15e02c2e033f5e"),
        [186] = ("8a44a4e45fe69e5676e05222f561313e8556c931324d4690e3ab7ab55db038f6", "c197247ec146cb55ab985c6ce7eaef6036193060a29e0ba51772ce45a8c1a98c"),
    };

    [Theory]
    [InlineData(175)]
    [InlineData(186)]
    public void TheFirstMenuPanelsOnTheStackAreAtTheirPin(int chunk)
    {
        if (Setup() is not { } setup)
        {
            return;
        }
        using var contract = setup.Contract;
        var row = contract.RootElement.GetProperty("cases").EnumerateArray().Single(c => c.GetProperty("chunk").GetInt32() == chunk);
        Assert.Equal(1, row.GetProperty("entry").GetInt32());
        Assert.Equal(37120, row.GetProperty("window_pixels").GetInt32());
        var (frame, _, _) = FirstMenuOf(setup.Environment.Game, setup.Gpl, setup.Resource, setup.Save, chunk, 1);
        frame.Save($"text-window-{chunk}");
        var top = frame.RegionSha256(0, 0, 320, 58);
        var menu = frame.RegionSha256(0, GuiTextWindow.LowerTop, 320, 58);
        // the software cursor is between the panels (the original's captures had the mouse at (150, 110)); only the two panels count
        var drawn = Enumerable.Range(0, ReplayFrame.Width * ReplayFrame.Height).Count(i => frame.Covered[i] && i / ReplayFrame.Width is < 58 or (>= GuiTextWindow.LowerTop and < GuiTextWindow.LowerTop + 58));
        output.WriteLine($"GPL {chunk}:1 C# draws {drawn} pixels (the two panels are 37120); panel top {top}, panel menu {menu}");
        output.WriteLine($"  original (4cef8d3 baseline): {row.GetProperty("window_palette_rgb_differences").GetInt32()} window pixels differ after palette normalisation, " +
            $"{row.GetProperty("window_palette_rgb_after_shadow_fix").GetInt32()} with the shadow remapped");
        // outside the two panels the original keeps the world and the frame leaves it undrawn; inside them 96 of the 37,120 pixels
        // are the panel art's transparent ones
        Assert.Equal(37024, drawn);
        Assert.Equal(Pins[chunk], (top, menu));
    }

    [Fact]
    public void TheDisabledScrollArrowsAreTheOriginalsFrameTwoExactly()
    {
        if (Setup() is not { } setup)
        {
            return;
        }
        using var contract = setup.Contract;
        var controls = contract.RootElement.GetProperty("disabled_controls").EnumerateArray().ToList();
        Assert.Equal(4, controls.Count);
        var frameMap = contract.RootElement.GetProperty("frame_map");
        Assert.Equal(0, frameMap.GetProperty("normal").GetInt32());
        Assert.Equal(1, frameMap.GetProperty("hover").GetInt32());
        Assert.Equal(2, frameMap.GetProperty("disabled").GetInt32());
        Assert.Equal(3, frameMap.GetProperty("pressed").GetInt32());
        foreach (var chunk in new[] { 175, 186 })
        {
            var (_, canvas, _) = FirstMenuOf(setup.Environment.Game, setup.Gpl, setup.Resource, setup.Save, chunk, 1);
            foreach (var control in controls)
            {
                var id = control.GetProperty("resource_id").GetInt32();
                var (x, y) = (control.GetProperty("x").GetInt32(), control.GetProperty("y").GetInt32());
                var matching = control.GetProperty("matching_frame").GetInt32();
                var differences = control.GetProperty("frame_differences").EnumerateArray().Select(v => v.GetInt32()).ToArray();
                Assert.Equal(0, differences[matching]);
                var bitmap = Bitmap.Read(setup.Resource.ReadChunk(Bitmap.IconType, id)!);
                var expected = new IndexedCanvas(ReplayFrame.Width, ReplayFrame.Height);
                expected.Draw(bitmap.Frame(matching)!.ToImage(), x, y, mirrored: false);
                var covered = 0;
                var wrong = 0;
                for (var i = 0; i < expected.Pixels.Length; i++)
                {
                    if (expected.Covered[i])
                    {
                        covered++;
                        wrong += canvas.Pixels[i] == expected.Pixels[i] ? 0 : 1;
                    }
                }
                output.WriteLine($"GPL {chunk}: ICON {id} at ({x}, {y}): {covered} pixels of frame {matching}, {wrong} differ");
                Assert.True(covered > 0);
                Assert.Equal(0, wrong);
            }
        }
    }

    [Fact]
    public void TheTextTheScriptLeavesPendingIsTheOriginalsByLengthAndHash()
    {
        if (Setup() is not { } setup)
        {
            return;
        }
        using var contract = setup.Contract;
        var pending = contract.RootElement.GetProperty("pending_at_return");
        Assert.True(pending.GetProperty("matches").GetBoolean());
        var bank = SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(setup.Save))).Banks[0];
        var text = new TextWindow(new AutoInput());
        var machine = Machine(setup.Gpl, bank, text);
        machine.Run(pending.GetProperty("chunk").GetInt32(), pending.GetProperty("entry").GetInt32(), 1);
        var buffer = text.Buffer.ToArray();
        output.WriteLine($"GPL {pending.GetProperty("chunk").GetInt32()}:{pending.GetProperty("entry").GetInt32()} leaves {buffer.Length} bytes pending, shown {text.TextVisible}, menu {text.MenuVisible}");
        Assert.Equal(pending.GetProperty("original_pending_length").GetInt32(), buffer.Length);
        Assert.Equal(pending.GetProperty("original_pending_sha256").GetString(), Convert.ToHexStringLower(SHA256.HashData(buffer)));
        Assert.Equal(pending.GetProperty("text_visible").GetBoolean(), text.TextVisible);
        Assert.Equal(pending.GetProperty("menu_visible").GetBoolean(), text.MenuVisible);
    }
}
