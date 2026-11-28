using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Content.World;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Inventory;
using DarkSun.Host.Sdl;
using DarkSun.Persistence;
using DarkSun.Presentation;
using Xunit.Abstractions;

namespace DarkSun.Host.Tests;

/// <summary>
/// The SDL creation window over the player's game: it draws with the game's art (a capture is written under build/runtime), the mouse reaches the creation
/// window's controls (the class buttons, the arrows, ROLL, DONE) and DONE hands back to the statistics screen with the new member in the party. Needs the player's
/// game folder and the maintainers' saved game SAVE01.SAV (not published) (which only provides the world); says NOT REPLAYABLE otherwise.
/// </summary>
[Collection(SdlCollection.Name)]
public sealed class FrontCreateHostTests(ITestOutputHelper output)
{
    private static string? Root()
    {
        // the folder that holds the save, or (the save being in the shared project folder) the checkout the tests run from
        if (TestInputs.Save("SAVE01.SAV") is null)
        {
            return null;
        }
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName)) && File.Exists(Path.Combine(dir.FullName, "DarkSun.slnx")))
            {
                return dir.FullName;
            }
        }
        return null;
    }

    internal static (GameWorld World, GuiArt Art, string Folder)? BuildForProbe(string root) => Build(root);

    private static (GameWorld World, GuiArt Art, string Folder)? Build(string root)
    {
        var folder = GameDirectory.Locate();
        if (folder is null)
        {
            return null;
        }
        GffArchive Open(string name) => GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, name)));
        var bank = SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(TestInputs.Save("SAVE01.SAV")!))).Banks[0];
        var shared = Open("GPLDATA.GFF");
        var objects = Open("SEGOBJEX.GFF");
        var resource = Open("RESOURCE.GFF");
        var world = SavedWorld.Restore(bank, shared, Open("RGN02.GFF"), new WorldRegisters(), new LoggedScriptWorld(_ => { }), new GameResources(objects, resource));
        world.LoadExecutableTables(File.ReadAllBytes(Path.Combine(folder, "DSUN.EXE")));
        // an empty party: the creation fills slot 0
        Array.Clear(world.Objects.Pool(ObjectKind.Character)!);
        Array.Clear(world.Objects.Pool(ObjectKind.Combatant)!);
        for (var handle = 0; handle < 4; handle++)
        {
            world.Objects.ClearKind(handle);
        }
        world.SceneMode = 0;
        return (world, GuiArt.Load(resource, shared, objects, resource), folder);
    }

    private static void ClickControl(CreationWindow window, int control, bool right = false)
    {
        var screen = window.Screen;
        foreach (var open in new[] { screen.Element, screen.Sphere, screen.Window })
        {
            if (open?.Controls.Find("BUTN", control) is { } at)
            {
                window.Click(open.X + at.Left + at.Width / 2, open.Y + at.Top + at.Height / 2, right);
                return;
            }
        }
        throw new InvalidOperationException($"no control {control:X}");
    }

    [Fact]
    public void TheCreationWindowDrawsAndTakesTheMouse()
    {
        var root = Root();
        if (root is null || Build(root) is not { } built)
        {
            output.WriteLine("NOT REPLAYABLE: the player's game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return;
        }
        var (world, art, folder) = built;
        var window = new CreationWindow(art, world, folder);
        window.Begin(0, edit: false);
        Assert.True(window.Active);
        Assert.Equal(3, window.Creation.Scratch[33]);

        var canvas = new IndexedCanvas(320, 200);
        window.Draw(canvas);
        Assert.True(canvas.Covered.Count(c => c) > 320 * 200 / 3, "the screen is drawn");
        var capture = Path.Combine(root, "build", "runtime", "2026-10-23-creation");
        Directory.CreateDirectory(capture);
        var shared = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "RESOURCE.GFF")));
        var palette = DarkSun.Content.Graphics.Palette.Read(shared.ReadChunk(DarkSun.Content.Graphics.Palette.PaletteType, 1000)!);
        PngWriter.WriteArgb(Path.Combine(capture, "creation-open.png"), 320, 200, canvas.ToArgb(palette));

        // a human may not take a second class: the thief button is dimmed and a click on it does nothing
        ClickControl(window, 0x7D9);
        Assert.Equal(0, window.Creation.Scratch[34]);
        // the picture arrow twice: the male dwarf, with the default class chosen anew
        ClickControl(window, 0x7D1);
        ClickControl(window, 0x7D1);
        Assert.Equal(2, window.Creation.ScratchCombat[0x18]);
        Assert.Equal(2, window.Creation.Scratch[24]);
        Assert.Equal(3, window.Creation.Scratch[33]);
        // a click on the cleric button opens the element window over the sphere window
        ClickControl(window, 0x7D2);
        Assert.True(window.Creation.ElementWindowOpen);
        Assert.NotNull(window.Screen.Element);
        Assert.Null(window.Screen.Sphere);
        window.Draw(canvas);
        PngWriter.WriteArgb(Path.Combine(capture, "creation-cleric-elements.png"), 320, 200, canvas.ToArgb(palette));
        // the chosen element dropped, another one chosen, and the close button brings the sphere window back
        ClickControl(window, 0x7FA);
        ClickControl(window, 0x7FB);
        Assert.Equal(2, window.Creation.ControlStateOf(0x7FB));
        ClickControl(window, 0x7FF);
        Assert.False(window.Creation.ElementWindowOpen);
        Assert.NotNull(window.Screen.Sphere);
        window.Draw(canvas);
        PngWriter.WriteArgb(Path.Combine(capture, "creation-cleric-closed.png"), 320, 200, canvas.ToArgb(palette));
        ClickControl(window, 0x7D2);
        // a click on the thief button: the thief joins the fighter (two classes), the experience and levels are the pair's
        ClickControl(window, 0x7D9);
        Assert.Equal(8, window.Creation.Scratch[34]);
        Assert.Equal(2, window.Creation.Scratch[36]);
        window.Draw(canvas);
        PngWriter.WriteArgb(Path.Combine(capture, "creation-dwarf-fighter-thief.png"), 320, 200, canvas.ToArgb(palette));
        // a click on the fighter: dropped, the thief moves up
        ClickControl(window, 0x7D4);
        Assert.Equal(8, window.Creation.Scratch[33]);
        Assert.Equal(0, window.Creation.Scratch[34]);
        // the picture arrow moves to the next picture (a woman) and the default class is chosen again
        ClickControl(window, 0x7D1);
        Assert.Equal(3, window.Creation.ScratchCombat[0x18]);
        Assert.Equal(2, window.Creation.Scratch[25]);
        Assert.Equal(3, window.Creation.Scratch[33]);
        window.Draw(canvas);
        PngWriter.WriteArgb(Path.Combine(capture, "creation-second-picture.png"), 320, 200, canvas.ToArgb(palette));

        // DONE: the member is in the party and the statistics screen is open
        ClickControl(window, 0x7D0);
        Assert.False(window.Active);
        Assert.Equal(CharacterScreen.Statistics, world.Screens.Open);
        var record = world.Objects.Pool(ObjectKind.Character)!.AsSpan(0, 71);
        Assert.Equal(9, record[33]);
        Assert.Equal(2, record[25]);
        Assert.Equal(ObjectKind.Combatant, world.Objects.Entry(0).Kind);
        var identity = BitConverter.ToInt16(record.Slice(16));

        // editing the member: the scratch holds the creation ids again, and DONE keeps the member and the external id
        window.Begin(0, edit: true);
        Assert.True(window.Active);
        Assert.Equal(3, window.Creation.Scratch[33]);
        ClickControl(window, 0x7D0);
        Assert.False(window.Active);
        record = world.Objects.Pool(ObjectKind.Character)!.AsSpan(0, 71);
        Assert.Equal(9, record[33]);
        Assert.Equal(identity, BitConverter.ToInt16(record.Slice(16)));
        output.WriteLine($"capture: {capture}");
    }

    [Fact]
    public void ThePortraitOfAnEmptySlotRoutesToCreation()
    {
        var root = Root();
        if (root is null || Build(root) is not { } built)
        {
            output.WriteLine("NOT REPLAYABLE: the player's game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return;
        }
        var (world, _, _) = built;
        int? slot = null;
        world.Screens.CreationRequested = (member, edit) => slot = edit ? null : member;
        world.Screens.OpenStatistics(0);
        Assert.Equal(ScreenResult.Handled, world.Screens.SelectMember(2));
        Assert.Equal(2, slot);
    }
}
